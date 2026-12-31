import { api } from './api';

/** The owner's alerts, task board and daily brief (backend: AdminDeskController). */

export interface OwnerAlert {
  id: string;
  type: 'order' | 'offer' | 'message' | 'trade_in' | 'hold' | 'brief';
  title: string;
  body: string;
  path: string;
  readAt: string | null;
  createdAt: string;
}

export type TaskStatus = 'todo' | 'done';

export interface OwnerTask {
  id: string;
  title: string;
  notes: string;
  /** 'doing' is from when the board had a third column; those tasks show under To do. */
  status: TaskStatus | 'doing';
  /** A calendar day, "yyyy-MM-dd". */
  dueDate: string | null;
  path: string | null;
  /** Taking a sold guitar off the other platforms: until then it can be sold twice. */
  urgent?: boolean;
  /** The Gmail link of the email it came from. */
  email?: string | null;
  source: 'owner' | 'shop' | 'brief';
  /** Set when the brief ticked off one of the owner's own tasks: what showed it was done, and the email if there was one. */
  doneNote?: string | null;
  doneEmail?: string | null;
  createdAt: string;
  completedAt: string | null;
}

export interface DailyBrief {
  day: string;
  headline: string;
  /** `emails` holds the Gmail link behind each item, in the same order. Briefs from before the links have none. */
  sections: { title: string; items: string[]; emails?: (string | null)[] }[];
  createdAt: string;
}

export interface Board {
  tasks: OwnerTask[];
  brief: DailyBrief | null;
  /** A rerun is under way, and its brief has not arrived yet. */
  briefRunning?: boolean;
}

export type TaskDraft = Pick<OwnerTask, 'title' | 'notes' | 'status' | 'dueDate'>;

const DESK = '/admin/desk';

export const getAlerts = () => api.authGet<{ unread: number; alerts: OwnerAlert[] }>(`${DESK}/alerts`);
export const markAlertRead = (id: string) => api.authPost<null>(`${DESK}/alerts/${id}/read`);
export const markAllAlertsRead = () => api.authPost<null>(`${DESK}/alerts/read-all`);
export const getBoard = () => api.authGet<Board>(`${DESK}/board`);
export const runBrief = () => api.authPost<null>(`${DESK}/brief/run`);
export const addTask = (task: TaskDraft) => api.authPost<OwnerTask>(`${DESK}/tasks`, task);
export const updateTask = (id: string, { title, notes, status, dueDate }: TaskDraft) =>
  api.authPut<OwnerTask>(`${DESK}/tasks/${id}`, { title, notes, status, dueDate });
export const deleteTask = (id: string) => api.authDelete<null>(`${DESK}/tasks/${id}`);

/** The tasks of one column: open ones urgent first, then by due date (undated last), then newest; done ones by when they were finished. */
export function columnTasks(tasks: OwnerTask[], status: TaskStatus): OwnerTask[] {
  const newest = (a: string | null, b: string | null) => (b ?? '').localeCompare(a ?? '');
  return tasks
    .filter((t) => (t.status === 'done') === (status === 'done'))
    .sort((a, b) =>
      status === 'done'
        ? newest(a.completedAt, b.completedAt)
        : Number(!!b.urgent) - Number(!!a.urgent) ||
          (a.dueDate ?? '9999').localeCompare(b.dueDate ?? '9999') || newest(a.createdAt, b.createdAt),
    );
}

/** "Due today", "2 days late", "Due Jan 4". Days are compared as plain dates, so the time of day cannot shift them. */
export function dueLabel(dueDate: string, today: string): { text: string; late: boolean } {
  const day = (value: string) => Date.parse(`${value}T00:00:00Z`);
  const days = Math.round((day(dueDate) - day(today)) / 86_400_000);
  if (days < 0) return { text: days === -1 ? '1 day late' : `${-days} days late`, late: true };
  if (days === 0) return { text: 'Due today', late: false };
  if (days === 1) return { text: 'Due tomorrow', late: false };
  const date = new Date(day(dueDate)).toLocaleDateString('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' });
  return { text: `Due ${date}`, late: false };
}

// ---- Pop-ups (Web Push) ----

export type PopupState =
  | 'on'
  | 'off'
  /** Turned off for this site in the browser's own settings. */
  | 'blocked'
  /** An iPhone or iPad, where pop-ups only work from the home screen app. */
  | 'needs-home-screen'
  | 'unsupported'
  /** The shop's key pair has not been set on the server. */
  | 'not-set-up';

const SERVICE_WORKER = '/sw.js';

export async function getPopupState(): Promise<PopupState> {
  if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) {
    return /iPhone|iPad/.test(navigator.userAgent) ? 'needs-home-screen' : 'unsupported';
  }
  if (Notification.permission === 'denied') return 'blocked';
  const { key } = await api.authGet<{ key: string | null }>(`${DESK}/push-key`);
  if (!key) return 'not-set-up';
  const registration = await navigator.serviceWorker.getRegistration(SERVICE_WORKER);
  return (await registration?.pushManager.getSubscription()) ? 'on' : 'off';
}

/** Asks the browser for permission, so it has to be called from a click. */
export async function turnOnPopups(): Promise<PopupState> {
  if ((await Notification.requestPermission()) !== 'granted') {
    return Notification.permission === 'denied' ? 'blocked' : 'off';
  }
  const { key } = await api.authGet<{ key: string | null }>(`${DESK}/push-key`);
  if (!key) return 'not-set-up';
  await navigator.serviceWorker.register(SERVICE_WORKER);
  const registration = await navigator.serviceWorker.ready;
  const subscription = await registration.pushManager.subscribe({
    userVisibleOnly: true,
    applicationServerKey: key,
  });
  await api.authPost<null>(`${DESK}/devices`, deviceOf(subscription));
  await api.authPost(`${DESK}/devices/test`);
  return 'on';
}

export async function turnOffPopups(): Promise<PopupState> {
  const registration = await navigator.serviceWorker.getRegistration(SERVICE_WORKER);
  const subscription = await registration?.pushManager.getSubscription();
  if (subscription) {
    await api.authPost<null>(`${DESK}/devices/remove`, deviceOf(subscription));
    await subscription.unsubscribe();
  }
  return 'off';
}

function deviceOf(subscription: PushSubscription) {
  const { endpoint, keys } = subscription.toJSON();
  return { endpoint, p256dh: keys?.p256dh ?? '', auth: keys?.auth ?? '' };
}
