'use client';

import { useEffect, useRef, useState } from 'react';
import { Loader2, Paperclip, Trash2 } from 'lucide-react';
import {
  deleteReceipt,
  fetchReceipt,
  listReceipts,
  RECEIPT_ACCEPT,
  uploadReceipt,
  type Receipt,
  type ReceiptOwner,
} from '@/lib/receipts';
import { Button } from '@/components/ui/button';
import { useToast } from '@/components/ui/toast';

interface ReceiptsFieldProps {
  owner: ReceiptOwner;
  onCountChange: (count: number) => void;
}

const message = (err: unknown, fallback: string) => (err instanceof Error && err.message) || fallback;

/** The receipts on one transaction or expense. Each upload or delete saves on its own, apart from the form. */
export function ReceiptsField({ owner: { kind, id }, onCountChange }: ReceiptsFieldProps) {
  const { showToast } = useToast();
  const [receipts, setReceipts] = useState<Receipt[] | null>(null);
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);
  const input = useRef<HTMLInputElement>(null);

  useEffect(() => {
    let current = true;
    listReceipts({ kind, id })
      .then((list) => current && setReceipts(list))
      .catch(() => current && setFailed(true));
    return () => {
      current = false;
    };
  }, [kind, id]);

  const update = (next: Receipt[]) => {
    setReceipts(next);
    onCountChange(next.length);
  };

  const upload = async (files: File[]) => {
    setBusy(true);
    let next = receipts ?? [];
    for (const file of files) {
      try {
        next = [...next, await uploadReceipt({ kind, id }, file)];
        update(next);
      } catch (err) {
        showToast(`${file.name}: ${message(err, 'not uploaded')}`, 'error');
      }
    }
    setBusy(false);
  };

  const open = async (receipt: Receipt) => {
    // Opened before the download, while the click still counts, or the browser blocks it.
    const tab = window.open('', '_blank');
    try {
      const url = URL.createObjectURL(await fetchReceipt({ kind, id }, receipt.id));
      if (tab) {
        tab.opener = null;
        tab.location.href = url;
      } else {
        window.location.assign(url);
      }
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (err) {
      tab?.close();
      showToast(message(err, 'The receipt could not be opened'), 'error');
    }
  };

  const remove = async (receipt: Receipt) => {
    if (!window.confirm(`Delete the receipt "${receipt.fileName}"? This can't be undone.`)) return;
    setBusy(true);
    try {
      await deleteReceipt({ kind, id }, receipt.id);
      update((receipts ?? []).filter((r) => r.id !== receipt.id));
    } catch (err) {
      showToast(message(err, 'The receipt was not deleted'), 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-2">
      <p className="text-sm font-medium">Receipts</p>
      {failed && <p role="alert" className="text-xs text-red-700">Receipts could not be loaded. Close this and try again.</p>}
      {receipts?.map((receipt) => (
        <div key={receipt.id} className="flex items-center gap-2 border border-gray-200 pl-3">
          <button
            type="button"
            onClick={() => open(receipt)}
            className="flex min-h-10 min-w-0 flex-1 cursor-pointer items-center gap-2 text-left text-sm text-[#6E0114] hover:underline"
          >
            <Paperclip className="h-4 w-4 shrink-0" />
            <span className="truncate">{receipt.fileName}</span>
          </button>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={busy}
            aria-label={`Delete ${receipt.fileName}`}
            className="text-red-600"
            onClick={() => remove(receipt)}
          >
            <Trash2 className="h-4 w-4" />
          </Button>
        </div>
      ))}
      <input
        ref={input}
        type="file"
        multiple
        accept={RECEIPT_ACCEPT}
        aria-label="Add receipts"
        className="hidden"
        onChange={(e) => {
          const files = Array.from(e.target.files ?? []);
          e.target.value = '';
          if (files.length > 0) upload(files);
        }}
      />
      <Button type="button" variant="outline" size="sm" disabled={busy || !receipts} onClick={() => input.current?.click()}>
        {busy || (!receipts && !failed) ? <Loader2 className="mr-2 h-4 w-4 animate-spin" /> : <Paperclip className="mr-2 h-4 w-4" />}
        Add receipt
      </Button>
      <p className="text-xs text-gray-500">PDF or photo, up to 8MB. Private to you, and saved as soon as it uploads.</p>
    </div>
  );
}
