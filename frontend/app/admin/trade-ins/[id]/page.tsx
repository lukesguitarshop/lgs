'use client';
import { useEffect, useState, use } from 'react';
import { useCachedState } from '@/lib/admin-cache';
import Image from 'next/image';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { Button } from '@/components/ui/button';
import { Loader2, ArrowLeft, Upload, ExternalLink, X, Copy, Mail } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { useToast } from '@/components/ui/toast';
import { ImageLightbox } from '@/components/ImageLightbox';
import {
  getAdminTradeIn, adminCreateTradeInOffer, adminUploadTradeInLabel,
  adminUploadTradeInCustoms, adminRemoveTradeInCustoms, adminUndoTradeInReceived,
  adminResendTradeInLabelEmail, adminRemoveTradeInLabel, adminMarkTradeInReceived,adminMarkTradeInInspected, adminCompleteTradeIn,
  adminMarkTradeInPaid, adminCancelTradeIn, adminRejectTradeIn,
} from '@/lib/api';
import type { AdminTradeInDetail } from '@/lib/types/trade-in';
import { TradeInPricing } from '@/components/admin/TradeInPricing';

function formatPrice(n: number) {
  return new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' }).format(n);
}

/** The trade-in as plain text, for pasting into an AI chat. Leaves out the customer's contact details. */
function tradeInAsText(t: AdminTradeInDetail) {
  const lines = [
    `Guitar trade-in request: ${t.brand} ${t.model}`,
    `Condition (as described by the customer): ${t.condition}`,
    `Status: ${t.status}`,
    `Submitted: ${new Date(t.createdAt).toLocaleDateString()}`,
    '',
    `Notes from the customer: ${t.notes?.trim() || '(none)'}`,
  ];
  if (t.inspectionNotes) lines.push(`Inspection notes: ${t.inspectionNotes}`);
  if (t.allOffers.length > 0) {
    lines.push('', 'Offers sent:');
    t.allOffers.forEach((o, i) => {
      const outcome = o.acceptedType ? `accepted as ${o.acceptedType}`
        : o.declinedAt ? 'declined'
        : o.isExpired ? 'expired'
        : 'pending';
      lines.push(`${i + 1}. Cash ${formatPrice(o.cashOffer)} / store credit ${formatPrice(o.storeCreditOffer)} (${outcome})`);
    });
  }
  lines.push('', `Photos (${t.photos.length}):`);
  t.photos.forEach((p, i) => lines.push(`${i + 1}. ${p.url}`));
  return lines.join('\n');
}

/** A photo as a PNG (the only image type the clipboard takes), scaled down so it pastes quickly. */
async function photoAsPng(url: string): Promise<Blob> {
  const res = await fetch(url);
  if (!res.ok) throw new Error(`Photo fetch failed (${res.status})`);
  const bitmap = await createImageBitmap(await res.blob());
  const scale = Math.min(1, 2048 / Math.max(bitmap.width, bitmap.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(bitmap.width * scale);
  canvas.height = Math.round(bitmap.height * scale);
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();
  return new Promise((resolve, reject) =>
    canvas.toBlob(b => (b ? resolve(b) : reject(new Error('Could not convert photo'))), 'image/png'));
}

export default function AdminTradeInDetail({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const router = useRouter();
  const { isAdmin } = useAuth();
  const { showToast } = useToast();
  const [data, setData, hadData] = useCachedState<AdminTradeInDetail | null>(`admin:trade-in:${id}`, null);
  const [loading, setLoading] = useState(!hadData);
  const [busy, setBusy] = useState(false);
  const [cashOffer, setCashOffer] = useState('');
  const [creditOffer, setCreditOffer] = useState('');
  const [expirationDays, setExpirationDays] = useState('7');
  const [inspectionNotes, setInspectionNotes] = useState('');
  const [paypalTxn, setPaypalTxn] = useState('');
  const [lightboxIndex, setLightboxIndex] = useState<number | null>(null);

  // Decline panel state
  const [decliningOpen, setDecliningOpen] = useState(false);
  const [declineReason, setDeclineReason] = useState('');

  const reload = async () => setData(await getAdminTradeIn(id));

  useEffect(() => {
    if (!isAdmin) { setLoading(false); return; }
    reload().finally(() => setLoading(false));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, isAdmin]);

  if (!isAdmin) return <div className="text-center py-16">Admin access required.</div>;
  if (loading) return <div className="flex justify-center py-16"><Loader2 className="h-8 w-8 animate-spin text-gray-400" /></div>;
  if (!data) return <div className="text-center py-16">Not found.</div>;

  const wrap = async (fn: () => Promise<void>) => {
    setBusy(true);
    try { await fn(); await reload(); }
    catch (e: unknown) { showToast(e instanceof Error ? e.message : 'Failed', 'error'); }
    finally { setBusy(false); }
  };

  const handleSendOffer = () => wrap(async () => {
    const c = parseFloat(cashOffer); const sc = parseFloat(creditOffer); const d = parseInt(expirationDays, 10);
    if (isNaN(c) || isNaN(sc) || isNaN(d)) { showToast('Enter valid numbers', 'error'); return; }
    await adminCreateTradeInOffer(id, c, sc, d);
    showToast('Offer sent', 'success');
    setCashOffer(''); setCreditOffer('');
  });

  const handleLabelUpload = (file: File | null) => {
    if (!file) return;
    wrap(async () => { await adminUploadTradeInLabel(id, file); showToast('Label uploaded', 'success'); });
  };

  const handleCustomsUpload = (file: File | null) => {
    if (!file) return;
    wrap(async () => { await adminUploadTradeInCustoms(id, file); showToast('Customs forms uploaded', 'success'); });
  };

  const handleDecline = async () => {
    setBusy(true);
    try {
      await adminRejectTradeIn(id, declineReason.trim() || undefined);
      showToast('Trade-in declined — user notified', 'success');
      router.push('/admin/trade-ins');
    } catch (e: unknown) {
      showToast(e instanceof Error ? e.message : 'Decline failed', 'error');
      setBusy(false);
    }
  };

  const canDecline = data.status === 'submitted' && data.allOffers.length === 0;

  const copyTradeIn = () => {
    navigator.clipboard.writeText(tradeInAsText(data)).then(
      () => showToast('Trade-in copied', 'success'),
      () => showToast('Could not copy', 'error'),
    );
  };

  const copyPhoto = async (url: string, n: number) => {
    try {
      // The blob is handed over as a promise so the clipboard write still counts as part of the click.
      await navigator.clipboard.write([new ClipboardItem({ 'image/png': photoAsPng(url) })]);
      showToast(`Photo ${n} copied`, 'success');
    } catch {
      // The photo itself couldn't be read (or this browser can't copy images): fall back to its link.
      try {
        await navigator.clipboard.writeText(url);
        showToast(`Couldn't copy the image — copied photo ${n}'s link instead`, 'error');
      } catch {
        showToast('Could not copy photo', 'error');
      }
    }
  };

  return (
    <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
      <div className="mb-6">
        <Link href="/admin/trade-ins" className="inline-flex items-center text-gray-600 hover:text-[#020E1C] transition-colors">
          <ArrowLeft className="h-4 w-4 mr-2" />
          All trade-ins
        </Link>
      </div>

      <div className="mb-6">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <h1 className="text-3xl font-bold text-[#020E1C]">{data.brand} {data.model}</h1>
          <Button onClick={copyTradeIn} variant="outline">
            <Copy className="h-4 w-4 mr-2" />Copy trade-in
          </Button>
        </div>
        <p className="text-gray-600">
          {data.condition} ·{' '}
          <Link href={`/admin/user/${data.userId}`} className="text-[#6E0114] underline underline-offset-2 break-all" title="Open customer account">
            {data.fullName ? `${data.fullName} (${data.email})` : data.email}
          </Link>{' '}
          · <span className="capitalize font-medium">{data.status}</span>
        </p>
      </div>

      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3 mb-6">
        {data.photos.map((p, i) => (
          <div key={i}>
            <button
              type="button"
              onClick={() => setLightboxIndex(i)}
              className="relative aspect-square w-full rounded overflow-hidden bg-gray-100 block cursor-pointer hover:opacity-90 transition-opacity"
            >
              <Image src={p.url} alt={`photo ${i + 1}`} fill sizes="200px" className="object-cover" />
            </button>
            <button
              type="button"
              onClick={() => copyPhoto(p.url, i + 1)}
              className="mt-1 inline-flex items-center text-sm text-[#6E0114] hover:underline"
            >
              <Copy className="h-3.5 w-3.5 mr-1" />Copy photo
            </button>
          </div>
        ))}
      </div>

      {data.notes && (
        <p className="text-sm text-gray-700 mb-6">
          <span className="font-medium">Notes from user:</span> {data.notes}
        </p>
      )}

      {/* Active offer summary */}
      {data.activeOffer && (
        <div className="bg-[#FFFFF3] border border-gray-200 rounded-lg p-4 mb-4">
          <h2 className="font-semibold mb-2">Active offer</h2>
          <p>Cash: {formatPrice(data.activeOffer.cashOffer)} · Credit: {formatPrice(data.activeOffer.storeCreditOffer)} · Expires {new Date(data.activeOffer.expiresAt).toLocaleDateString()}</p>
          {data.activeOffer.acceptedType && <p className="mt-1">Accepted as <strong>{data.activeOffer.acceptedType}</strong> on {new Date(data.activeOffer.acceptedAt!).toLocaleString()}</p>}
          {data.paypalEmail && <p className="mt-1">User PayPal: <code>{data.paypalEmail}</code></p>}
          {data.activeOffer.declinedAt && <p className="mt-1 text-red-700">Declined on {new Date(data.activeOffer.declinedAt).toLocaleString()}</p>}
          {data.activeOffer.isExpired && <p className="mt-1 text-yellow-700">Offer expired without action</p>}
        </div>
      )}

      {data.photos.length === 0 && (
        <p className="mb-6 rounded border border-red-300 bg-red-50 px-4 py-3 text-sm text-red-800">
          This request has no photos. It was created by a failed upload before the submit fix; the customer may have a later request with photos.
        </p>
      )}

      {/* Reverb sold prices and a suggested offer, while an offer can still be sent */}
      {data.canOffer && (
        <TradeInPricing
          key={id}
          tradeInId={id}
          condition={data.condition}
          onUse={(cash, credit) => { setCashOffer(String(cash)); setCreditOffer(String(credit)); }}
        />
      )}

      {/* Send offer form (shown whenever a new offer is allowed, so admin can re-offer) */}
      {data.canOffer && <div className="bg-[#FFFFF3] border border-gray-200 rounded-lg p-4 mb-4">
        <h2 className="font-semibold mb-3">Send {data.allOffers.length > 0 ? 'new ' : ''}offer</h2>
        <div className="grid grid-cols-3 gap-3">
          <div>
            <label className="block text-xs text-gray-600 mb-1">Cash $</label>
            <input type="number" step="0.01" value={cashOffer} onChange={e => setCashOffer(e.target.value)} className="w-full border border-gray-300 rounded px-2 py-1 bg-[#FFFFF3]" />
          </div>
          <div>
            <label className="block text-xs text-gray-600 mb-1">Credit $</label>
            <input type="number" step="0.01" value={creditOffer} onChange={e => setCreditOffer(e.target.value)} className="w-full border border-gray-300 rounded px-2 py-1 bg-[#FFFFF3]" />
          </div>
          <div>
            <label className="block text-xs text-gray-600 mb-1">Expires (days)</label>
            <input type="number" value={expirationDays} onChange={e => setExpirationDays(e.target.value)} className="w-full border border-gray-300 rounded px-2 py-1 bg-[#FFFFF3]" />
          </div>
        </div>
        <Button onClick={handleSendOffer} disabled={busy} className="mt-3 bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]">Send offer</Button>
      </div>}

      {/* Decline panel — only when no offers have been sent yet */}
      {canDecline && (
        decliningOpen ? (
          <div className="bg-[#FFFFF3] border border-red-300 rounded-lg p-4 mb-4">
            <div className="flex items-center justify-between mb-2">
              <h2 className="font-semibold text-red-700">Decline this trade-in</h2>
              <button onClick={() => { setDecliningOpen(false); setDeclineReason(''); }} className="text-gray-500 hover:text-gray-700"><X className="h-5 w-5" /></button>
            </div>
            <p className="text-sm text-gray-600 mb-3">Politely tell the user why you can&apos;t take this guitar. They&apos;ll get an email.</p>
            <textarea
              value={declineReason}
              onChange={e => setDeclineReason(e.target.value)}
              rows={3}
              placeholder="Optional reason (e.g. 'we already have a few of these in stock')"
              className="w-full border border-gray-300 rounded px-3 py-2 bg-[#FFFFF3] mb-3"
            />
            <div className="flex gap-2">
              <Button onClick={handleDecline} disabled={busy} className="bg-red-700 hover:bg-red-800 text-white">
                {busy ? <><Loader2 className="h-4 w-4 mr-2 animate-spin" />Declining...</> : 'Decline trade-in'}
              </Button>
              <Button onClick={() => { setDecliningOpen(false); setDeclineReason(''); }} disabled={busy} variant="outline">Cancel</Button>
            </div>
          </div>
        ) : (
          <div className="mb-4">
            <Button onClick={() => setDecliningOpen(true)} disabled={busy} variant="outline" className="text-red-700 border-red-300">
              Decline trade-in (no offer)
            </Button>
          </div>
        )
      )}

      {/* Shipping section — visible after acceptance */}
      {(data.status === 'accepted' || data.status === 'received' || data.status === 'inspected' || data.status === 'completed') && (
        <div className="bg-[#FFFFF3] border border-gray-200 rounded-lg p-4 mb-4">
          <h2 className="font-semibold mb-3">Shipping & inspection</h2>
          {data.shipping?.returnAddress ? (
            <div className="mb-3 text-sm">
              <div className="flex items-center gap-3">
                <span className="font-medium">Return address</span>
                <button
                  type="button"
                  onClick={() => {
                    const a = data.shipping!.returnAddress!;
                    const text = [a.fullName, a.line1, a.line2, `${a.city}, ${a.state} ${a.postalCode}`, a.country].filter(Boolean).join('\n');
                    navigator.clipboard.writeText(text).then(() => showToast('Address copied', 'success'));
                  }}
                  className="inline-flex items-center text-[#6E0114] hover:underline"
                >
                  <Copy className="h-3.5 w-3.5 mr-1" />Copy
                </button>
              </div>
              <address className="not-italic text-gray-700">
                {data.shipping.returnAddress.fullName}<br />
                {data.shipping.returnAddress.line1}<br />
                {data.shipping.returnAddress.line2 && <>{data.shipping.returnAddress.line2}<br /></>}
                {data.shipping.returnAddress.city}, {data.shipping.returnAddress.state} {data.shipping.returnAddress.postalCode}<br />
                {data.shipping.returnAddress.country}
              </address>
            </div>
          ) : data.status === 'accepted' ? (
            <p className="mb-3 rounded border border-yellow-300 bg-yellow-50 px-3 py-2 text-sm text-yellow-900">
              Waiting on the customer&apos;s return address. They&apos;re asked for it right after accepting; you&apos;ll get an email when it&apos;s in.
            </p>
          ) : null}
          {data.shipping?.labelUrl ? (
            <p className="text-sm mb-2">Label: <a href={data.shipping.labelUrl} target="_blank" rel="noopener" className="text-[#6E0114] underline inline-flex items-center">View PDF <ExternalLink className="h-3 w-3 ml-1" /></a>
              {data.status === 'accepted' && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => wrap(async () => { const r = await adminResendTradeInLabelEmail(id); showToast(`Label email sent to ${r.sentTo}`, 'success'); })}
                  className="ml-3 inline-flex items-center text-[#6E0114] underline disabled:opacity-50"
                >
                  <Mail className="h-3 w-3 mr-1" />Email label link to customer
                </button>
              )}
              {data.status === 'accepted' && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => {
                    if (!window.confirm('Remove this label? The customer loses the download until you upload a new one.')) return;
                    wrap(async () => { await adminRemoveTradeInLabel(id); showToast('Label removed — upload the new one', 'success'); });
                  }}
                  className="ml-3 inline-flex items-center text-[#6E0114] underline disabled:opacity-50"
                >
                  <X className="h-3 w-3 mr-1" />Remove label
                </button>
              )}
            </p>
          ) : data.status === 'accepted' ? (
            <label className="inline-flex items-center gap-2 cursor-pointer text-sm border border-dashed rounded p-3 mb-3">
              <Upload className="h-4 w-4" />Upload label PDF
              <input type="file" accept="application/pdf" className="hidden" onChange={e => handleLabelUpload(e.target.files?.[0] ?? null)} />
            </label>
          ) : null}
          {/* Customs forms — only for a guitar shipping in from outside the US */}
          {data.shipping?.customsUrl ? (
            <p className="text-sm mb-2">Customs forms: <a href={data.shipping.customsUrl} target="_blank" rel="noopener" className="text-[#6E0114] underline inline-flex items-center">View PDF <ExternalLink className="h-3 w-3 ml-1" /></a>
              {data.status === 'accepted' && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => {
                    if (!window.confirm('Remove these customs forms? The customer loses the download until you upload new ones.')) return;
                    wrap(async () => { await adminRemoveTradeInCustoms(id); showToast('Customs forms removed', 'success'); });
                  }}
                  className="ml-3 inline-flex items-center text-[#6E0114] underline disabled:opacity-50"
                >
                  <X className="h-3 w-3 mr-1" />Remove customs forms
                </button>
              )}
            </p>
          ) : data.status === 'accepted' && data.shipping?.needsCustomsForms ? (
            <div className="mb-3">
              <label className="inline-flex items-center gap-2 cursor-pointer text-sm border border-dashed rounded p-3">
                <Upload className="h-4 w-4" />Upload customs forms PDF
                <input type="file" accept="application/pdf" className="hidden" onChange={e => handleCustomsUpload(e.target.files?.[0] ?? null)} />
              </label>
              <p className="mt-1 text-xs text-gray-600">
                Shipping from {data.shipping.returnAddress?.country}. The customer gets the &quot;label is ready&quot; email once both the label and the customs forms are up.
              </p>
            </div>
          ) : null}
          <div className="flex flex-wrap gap-2">
            {data.status === 'accepted' && <Button onClick={() => wrap(async () => { await adminMarkTradeInReceived(id); })} disabled={busy} variant="outline">Mark Received</Button>}
            {data.status === 'received' && (
              <>
                <input type="text" value={inspectionNotes} onChange={e => setInspectionNotes(e.target.value)} placeholder="Inspection notes (optional)" className="border border-gray-300 rounded px-2 py-1 flex-1 bg-[#FFFFF3]" />
                <Button onClick={() => wrap(async () => { await adminMarkTradeInInspected(id, inspectionNotes); setInspectionNotes(''); })} disabled={busy} variant="outline">Mark Inspected</Button>
                <Button
                  onClick={() => {
                    if (!window.confirm('Undo received? The trade-in goes back to accepted. The "we got your guitar" email was already sent and can\'t be recalled.')) return;
                    wrap(async () => { await adminUndoTradeInReceived(id); showToast('Back to accepted', 'success'); });
                  }}
                  disabled={busy}
                  variant="outline"
                  className="text-red-700 border-red-300"
                >
                  Undo received
                </Button>
              </>
            )}
            {data.status === 'inspected' && <Button onClick={() => wrap(async () => { await adminCompleteTradeIn(id); })} disabled={busy} className="bg-green-700 text-white hover:bg-green-800">Complete</Button>}
            {data.status === 'completed' && data.activeOffer?.acceptedType === 'credit' && (
              <p className="text-sm text-gray-700">
                Completing doesn&apos;t issue credit. Add the ${data.activeOffer.storeCreditOffer.toLocaleString()} store credit on the{' '}
                <Link href={`/admin/user/${data.userId}`} className="text-[#6E0114] underline">customer&apos;s account page</Link>.
              </p>
            )}
            {data.status === 'completed' && data.activeOffer?.acceptedType === 'cash' && !data.payout?.paidAt && (
              <>
                <input type="text" value={paypalTxn} onChange={e => setPaypalTxn(e.target.value)} placeholder="PayPal txn ID" className="border border-gray-300 rounded px-2 py-1 flex-1 bg-[#FFFFF3]" />
                <Button onClick={() => wrap(async () => { await adminMarkTradeInPaid(id, paypalTxn); setPaypalTxn(''); })} disabled={busy} className="bg-green-700 text-white">Mark Paid</Button>
              </>
            )}
          </div>
        </div>
      )}

      {/* Cancel escape hatch (post-offer, pre-completion) */}
      {data.canCancel && data.status !== 'submitted' && data.status !== 'rejected' && (
        <div className="mt-8 pt-6 border-t border-gray-200">
          <Button onClick={() => { if (confirm('Cancel this trade-in?')) wrap(async () => { await adminCancelTradeIn(id); }); }}
            disabled={busy} variant="outline" className="text-red-700 border-red-300">Cancel trade-in</Button>
        </div>
      )}

      <ImageLightbox
        images={data.photos.map(p => p.url)}
        index={lightboxIndex}
        onClose={() => setLightboxIndex(null)}
        onIndexChange={setLightboxIndex}
        alt={`${data.brand} ${data.model} photo`}
      />
    </div>
  );
}
