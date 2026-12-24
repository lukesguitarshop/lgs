'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Check, Loader2 } from 'lucide-react';
import { getDealFinderSettings, saveDealFinderSettings } from '@/lib/api';
import { ghostBtn, inputClass } from './deal-finder-shared';

const MAX_MESSAGE_LENGTH = 1000;

const errorText = (err: unknown, fallback: string) => (err as { message?: string })?.message ?? fallback;

/** Shop-wide deal finder settings, applied to every offer sent after saving. */
export function DealFinderSettingsForm() {
  // The message as last saved; null until it loads, so a failed load can't be saved over.
  const [savedMessage, setSavedMessage] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [justSaved, setJustSaved] = useState(false);

  useEffect(() => {
    let cancelled = false;
    getDealFinderSettings()
      .then(settings => {
        if (cancelled) return;
        setSavedMessage(settings.offerMessage);
        setMessage(settings.offerMessage);
      })
      .catch(err => {
        if (!cancelled) setLoadError(errorText(err, 'Try reloading the page'));
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving) return;
    setSaving(true);
    setSaveError(null);
    try {
      const settings = await saveDealFinderSettings({ offerMessage: message });
      setSavedMessage(settings.offerMessage);
      setMessage(settings.offerMessage);
      setJustSaved(true);
    } catch (err) {
      setSaveError(errorText(err, 'The settings were not saved'));
    } finally {
      setSaving(false);
    }
  };

  return (
    <section className="border border-foreground/15 bg-background">
      <div className="flex flex-wrap items-end justify-between gap-4 border-t-4 border-b border-t-primary border-b-foreground/15 px-4 pt-5 pb-4 sm:px-6">
        <div className="min-w-0">
          <p className="label-mono text-primary">Deal finder</p>
          <h2 className="font-heading mt-1.5 text-[34px] leading-none text-foreground uppercase sm:text-[42px]">Settings</h2>
        </div>
        <Link href="/deal-finder" className={ghostBtn}>
          <ArrowLeft className="h-3.5 w-3.5" />
          Back to deals
        </Link>
      </div>

      {loadError && (
        <div role="alert" className="m-4 border-l-4 border-primary bg-primary/5 px-3 py-2.5 text-sm text-primary sm:m-6">
          <strong>Couldn&apos;t load settings:</strong> {loadError}
        </div>
      )}
      {savedMessage == null && !loadError && (
        <div className="flex items-center justify-center gap-2 py-16 text-sm text-muted-foreground">
          <Loader2 className="h-4 w-4 animate-spin" /> Loading settings…
        </div>
      )}

      {savedMessage != null && (
        <form onSubmit={save} className="px-4 py-6 sm:px-6">
          <label htmlFor="offer-message" className="label-mono-sm text-foreground/80">Offer message</label>
          <textarea
            id="offer-message"
            aria-describedby="offer-message-hint"
            rows={4}
            maxLength={MAX_MESSAGE_LENGTH}
            value={message}
            onChange={e => {
              setMessage(e.target.value);
              setJustSaved(false);
            }}
            disabled={saving}
            className={`${inputClass} mt-2 !h-auto py-2`}
          />
          <p id="offer-message-hint" className="mt-1.5 text-[12px] leading-snug text-muted-foreground">
            Sent to the seller with every Reverb offer. Leave it empty to send offers without a message.
          </p>
          <div className="mt-4 flex items-center gap-3">
            <button
              type="submit"
              disabled={saving || message.trim() === savedMessage}
              className="font-btn inline-flex h-9 cursor-pointer items-center gap-1.5 bg-primary px-3 text-[11px] text-primary-foreground transition-colors hover:bg-primary/85 disabled:cursor-not-allowed disabled:opacity-50"
            >
              {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
              Save
            </button>
            {justSaved && (
              <span role="status" className="flex items-center gap-1.5 text-[13px] text-emerald-800">
                <Check className="h-3.5 w-3.5" aria-hidden /> Saved
              </span>
            )}
          </div>
          {saveError && <p className="mt-2 text-[13px] text-primary" role="alert">{saveError}</p>}
        </form>
      )}
    </section>
  );
}
