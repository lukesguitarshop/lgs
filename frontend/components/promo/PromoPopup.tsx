'use client';

import { useEffect, useState } from 'react';
import { usePathname } from 'next/navigation';
import { Eye, EyeOff } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { StateBlock } from '@/components/ui/state-block';
import { event } from '@/lib/analytics';
import { api } from '@/lib/api';
import {
  isSnoozed,
  OPEN_PROMO_EVENT,
  popupAllowedOn,
  promoEndLabel,
  PROMO_SNOOZE_KEY,
  SNOOZE_CLOSED_MS,
  SNOOZE_SIGNED_UP_MS,
  type Promo,
} from '@/lib/promo';

/** Long enough to have looked at a guitar before being asked for anything. */
const DELAY_MS = 8_000;
/** When another dialog or a form has the visitor's attention, wait and look again. */
const RETRY_MS = 5_000;

function snooze(ms: number) {
  try {
    localStorage.setItem(PROMO_SNOOZE_KEY, String(Date.now() + ms));
  } catch {
    // Storage can be blocked; the popup still stays closed until the next page load.
  }
}

function snoozed(): boolean {
  try {
    return isSnoozed(localStorage.getItem(PROMO_SNOOZE_KEY), Date.now());
  } catch {
    return false;
  }
}

/** Something else is open, or they are halfway through typing. */
function visitorIsBusy(): boolean {
  if (document.querySelector('[role="dialog"]')) return true;
  return !!document.activeElement?.matches('input, textarea, select, [contenteditable="true"]');
}

/**
 * The new-customer offer, shown once to a signed-out visitor after a few seconds of
 * browsing, with the signup form right in it. The code itself arrives in the
 * verification email. Clicking the banner at the top of the page opens it too, at any
 * time, closed before or not. Mounted once in the root layout; whether an offer is running, and
 * what it is, comes from the API.
 */
export default function PromoPopup() {
  const { isAuthenticated, isLoading, register, setShowLoginModal } = useAuth();
  const pathname = usePathname();
  const [promo, setPromo] = useState<Promo | null>(null);
  const [open, setOpen] = useState(false);
  const [done, setDone] = useState(false);
  const [sentTo, setSentTo] = useState<string | null>(null);

  const eligible = !isLoading && !isAuthenticated && !done && popupAllowedOn(pathname);

  useEffect(() => {
    if (!eligible || snoozed()) return;
    let timer: ReturnType<typeof setTimeout>;
    let cancelled = false;

    const tryOpen = async () => {
      if (visitorIsBusy()) {
        timer = setTimeout(tryOpen, RETRY_MS);
        return;
      }
      try {
        const offer = await api.get<Promo | null>('/promo');
        // Another tab may have closed it while this one was waiting.
        if (cancelled || !offer || snoozed()) return;
        if (visitorIsBusy()) {
          timer = setTimeout(tryOpen, RETRY_MS);
          return;
        }
        setPromo(offer);
        setOpen(true);
        event('promo_popup_shown');
      } catch {
        // No offer to show is not worth telling anyone about.
      }
    };

    timer = setTimeout(tryOpen, DELAY_MS);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [eligible]);

  useEffect(() => {
    const onRequest = (e: Event) => {
      setPromo((e as CustomEvent<Promo>).detail);
      setOpen(true);
      // They have seen it now, so it need not open itself later.
      setDone(true);
      event('promo_banner_click');
    };
    window.addEventListener(OPEN_PROMO_EVENT, onRequest);
    return () => window.removeEventListener(OPEN_PROMO_EVENT, onRequest);
  }, []);

  const close = () => {
    if (!sentTo) snooze(SNOOZE_CLOSED_MS);
    setDone(true);
    setOpen(false);
  };

  const signIn = () => {
    close();
    setShowLoginModal(true);
  };

  if (!promo) return null;

  const ends = promoEndLabel(promo.lastDay);

  return (
    <Dialog open={open} onOpenChange={(next) => !next && close()}>
      <DialogContent
        className="sm:max-w-[440px]"
        // Focusing the first field would throw the keyboard up over the offer on a phone.
        onOpenAutoFocus={(e) => {
          e.preventDefault();
          (e.currentTarget as HTMLElement).focus();
        }}
      >
        {sentTo ? (
          <>
            <DialogHeader className="text-left">
              <p className="label-mono text-primary">One more step</p>
              <DialogTitle className="font-heading text-[34px] leading-[0.98]">Check your email</DialogTitle>
              <DialogDescription className="pt-2 text-[15px] leading-[1.5] text-foreground/75">
                We sent your code to <strong className="break-words text-foreground">{sentTo}</strong>. Click the link in
                that email to verify your account, then sign in. We&apos;ll apply the code at checkout.
              </DialogDescription>
            </DialogHeader>
            <p className="text-sm text-foreground/60">Not there? Look in your spam folder.</p>
            <Button onClick={close} className="w-full">
              Keep browsing
            </Button>
          </>
        ) : (
          <>
            <DialogHeader className="pr-8 text-left">
              <p className="label-mono text-primary">New customers · Ends {ends}</p>
              <DialogTitle className="font-heading text-[40px] leading-[0.98] sm:text-[48px]">
                {promo.percentOff}% off your first guitar
              </DialogTitle>
              <DialogDescription className="pt-2 text-[15px] leading-[1.5] text-foreground/75">
                {promo.maxAmountOff != null && <>Up to ${promo.maxAmountOff} off. </>}
                Create an account and we&apos;ll email you the code.
              </DialogDescription>
            </DialogHeader>
            <SignupForm
              onSignedUp={(email) => {
                snooze(SNOOZE_SIGNED_UP_MS);
                setSentTo(email);
                event('promo_signup');
              }}
              register={register}
            />
            <div className="flex flex-wrap items-center justify-between gap-x-4 text-sm text-foreground/65">
              <button
                type="button"
                onClick={signIn}
                className="inline-flex min-h-11 cursor-pointer items-center hover:text-primary"
              >
                Already have an account?
              </button>
              <button
                type="button"
                onClick={close}
                className="inline-flex min-h-11 cursor-pointer items-center hover:text-primary"
              >
                No thanks
              </button>
            </div>
            <p className="text-xs leading-[1.5] text-foreground/60">
              For customers who haven&apos;t bought a guitar from us before. One use. Doesn&apos;t apply to merch,
              accepted offers, holds or deposits.
            </p>
          </>
        )}
      </DialogContent>
    </Dialog>
  );
}

function SignupForm({
  register,
  onSignedUp,
}: {
  register: (email: string, password: string, fullName: string) => Promise<void>;
  onSignedUp: (email: string) => void;
}) {
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [error, setError] = useState('');
  const [sending, setSending] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setSending(true);
    try {
      await register(email.trim(), password, fullName);
      onSignedUp(email.trim());
    } catch (err) {
      setError(err instanceof Error ? err.message : "Couldn't create your account. Please try again.");
      setSending(false);
    }
  };

  return (
    <form onSubmit={submit} className="space-y-3">
      {error && <StateBlock variant="error">{error}</StateBlock>}
      <div className="space-y-1.5">
        <Label htmlFor="promoName">Full name</Label>
        <Input
          id="promoName"
          autoComplete="name"
          value={fullName}
          onChange={(e) => setFullName(e.target.value)}
          required
          maxLength={40}
          disabled={sending}
        />
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="promoEmail">Email</Label>
        <Input
          id="promoEmail"
          type="email"
          autoComplete="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          required
          disabled={sending}
        />
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="promoPassword">Password (8 characters or more)</Label>
        <div className="relative">
          <Input
            id="promoPassword"
            type={showPassword ? 'text' : 'password'}
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            required
            minLength={8}
            disabled={sending}
            className="pr-12"
          />
          <button
            type="button"
            onClick={() => setShowPassword(!showPassword)}
            aria-label={showPassword ? 'Hide password' : 'Show password'}
            className="absolute right-0 top-1/2 flex h-11 w-11 -translate-y-1/2 cursor-pointer items-center justify-center text-foreground/60 hover:text-foreground"
          >
            {showPassword ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
          </button>
        </div>
      </div>
      <Button type="submit" className="w-full" disabled={sending}>
        {sending ? 'Creating account...' : 'Email me the code'}
      </Button>
    </form>
  );
}
