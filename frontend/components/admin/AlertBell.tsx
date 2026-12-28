'use client';

import { useCallback, useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import { ArrowLeftRight, Bell, Bookmark, MessageSquare, Newspaper, Receipt, Tag, type LucideIcon } from 'lucide-react';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { useToast } from '@/components/ui/toast';
import { useCachedState } from '@/lib/admin-cache';
import { formatTimeAgo } from '@/lib/notifications';
import {
  getAlerts,
  getPopupState,
  markAlertRead,
  markAllAlertsRead,
  turnOffPopups,
  turnOnPopups,
  type OwnerAlert,
  type PopupState,
} from '@/lib/owner-desk';

const ICONS: Record<OwnerAlert['type'], LucideIcon> = {
  order: Receipt,
  offer: Tag,
  message: MessageSquare,
  trade_in: ArrowLeftRight,
  hold: Bookmark,
  brief: Newspaper,
};

const POPUP_HELP: Partial<Record<PopupState, string>> = {
  blocked: "Pop-ups are blocked for this site in your browser's settings.",
  'needs-home-screen': 'For pop-ups on an iPhone: tap Share, then Add to Home Screen, and open the shop from there.',
  unsupported: "This browser can't show pop-ups.",
  'not-set-up': 'Pop-ups need the shop’s pop-up keys set on the server first.',
};

/** The owner's bell: what happened in the shop, and the switch for pop-ups on this device. */
export function AlertBell({ enabled }: { enabled: boolean }) {
  const router = useRouter();
  const { showToast } = useToast();
  const [data, setData] = useCachedState<{ unread: number; alerts: OwnerAlert[] }>('admin:alerts', { unread: 0, alerts: [] });
  const [popups, setPopups] = useState<PopupState | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setData(await getAlerts());
    } catch {
      // The last known list stands; the next poll tries again.
    }
  }, [setData]);

  useEffect(() => {
    if (!enabled) return;
    load();
    const interval = setInterval(load, 60000);
    window.addEventListener('focus', load);
    return () => {
      clearInterval(interval);
      window.removeEventListener('focus', load);
    };
  }, [enabled, load]);

  const onOpenChange = (open: boolean) => {
    if (!open) return;
    load();
    getPopupState().then(setPopups, () => setPopups(null));
  };

  const open = (alert: OwnerAlert) => {
    if (!alert.readAt) {
      setData({
        unread: Math.max(0, data.unread - 1),
        alerts: data.alerts.map((a) => (a.id === alert.id ? { ...a, readAt: new Date().toISOString() } : a)),
      });
      markAlertRead(alert.id).catch(load);
    }
    router.push(alert.path);
  };

  const readAll = () => {
    const now = new Date().toISOString();
    setData({ unread: 0, alerts: data.alerts.map((a) => ({ ...a, readAt: a.readAt ?? now })) });
    markAllAlertsRead().catch(load);
  };

  const switchPopups = async () => {
    setBusy(true);
    try {
      setPopups(popups === 'on' ? await turnOffPopups() : await turnOnPopups());
    } catch (error) {
      showToast((error as { message?: string }).message || "Couldn't change pop-ups on this device.", 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <DropdownMenu onOpenChange={onOpenChange}>
      <DropdownMenuTrigger
        aria-label={data.unread > 0 ? `Alerts, ${data.unread} new` : 'Alerts'}
        className="relative ml-auto flex h-11 w-11 shrink-0 cursor-pointer items-center justify-center focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-current lg:ml-0 lg:h-9 lg:w-9"
      >
        <Bell className="h-5 w-5" strokeWidth={1.75} />
        {data.unread > 0 && (
          <span className="absolute right-0.5 top-0.5 min-w-[18px] rounded-full bg-primary px-1 text-center font-mono text-[10px] font-semibold leading-[18px] text-background lg:-right-1 lg:-top-1">
            {data.unread > 99 ? '99+' : data.unread}
          </span>
        )}
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" collisionPadding={8} className="w-[min(380px,calc(100vw-1rem))] p-0">
        <div className="flex items-center justify-between border-b border-border px-4 py-2">
          <span className="font-heading text-lg uppercase">Alerts</span>
          {data.unread > 0 && (
            <button type="button" onClick={readAll} className="h-9 cursor-pointer text-[13px] text-primary hover:underline">
              Mark all read
            </button>
          )}
        </div>
        <div className="max-h-[min(420px,55vh)] overflow-y-auto">
          {data.alerts.length === 0 && (
            <p className="px-4 py-8 text-center text-sm text-foreground/60">Nothing yet. New orders, offers and messages show up here.</p>
          )}
          {data.alerts.map((alert) => {
            const Icon = ICONS[alert.type] ?? Bell;
            return (
              <DropdownMenuItem
                key={alert.id}
                onSelect={() => open(alert)}
                className={`cursor-pointer items-start gap-3 rounded-none border-b border-border/60 px-4 py-3 ${alert.readAt ? '' : 'bg-primary/[0.06]'}`}
              >
                <Icon className="mt-0.5 h-4 w-4 shrink-0 text-foreground/55" strokeWidth={1.75} />
                <span className="min-w-0 flex-1">
                  <span className={`block break-words text-sm ${alert.readAt ? '' : 'font-semibold'}`}>{alert.title}</span>
                  {alert.body && <span className="line-clamp-2 break-words text-[13px] text-foreground/65">{alert.body}</span>}
                  <span className="mt-0.5 block text-xs text-foreground/50">{formatTimeAgo(alert.createdAt)}</span>
                </span>
              </DropdownMenuItem>
            );
          })}
        </div>
        {popups && (
          <div className="border-t border-border px-4 py-2 text-[13px]">
            {popups === 'on' || popups === 'off' ? (
              <button
                type="button"
                onClick={switchPopups}
                disabled={busy}
                className="flex h-9 w-full cursor-pointer items-center justify-between disabled:opacity-50"
              >
                <span>Pop-ups on this device: {popups === 'on' ? 'on' : 'off'}</span>
                <span className="font-semibold text-primary">{busy ? 'One moment…' : popups === 'on' ? 'Turn off' : 'Turn on'}</span>
              </button>
            ) : (
              <p className="py-1 text-foreground/65">{POPUP_HELP[popups]}</p>
            )}
          </div>
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
