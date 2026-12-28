'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowRight, Check, Loader2, Pencil, Play, Plus, Trash2, Undo2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Textarea } from '@/components/ui/textarea';
import { useToast } from '@/components/ui/toast';
import { useAuth } from '@/contexts/AuthContext';
import { useCachedState } from '@/lib/admin-cache';
import { toLocalDateInput } from '@/lib/format';
import {
  addTask,
  columnTasks,
  deleteTask,
  dueLabel,
  getBoard,
  updateTask,
  type Board,
  type DailyBrief,
  type OwnerTask,
  type TaskDraft,
  type TaskStatus,
} from '@/lib/owner-desk';

const COLUMNS: { status: TaskStatus; label: string; empty: string }[] = [
  { status: 'todo', label: 'To do', empty: 'Nothing to do.' },
  { status: 'doing', label: 'Doing', empty: 'Press Start on a task to move it here.' },
  { status: 'done', label: 'Done', empty: 'Finished tasks stay here for two weeks.' },
];

const SOURCE_LABEL: Record<OwnerTask['source'], string | null> = {
  owner: null,
  shop: 'From the shop',
  brief: 'From the brief',
};

const messageOf = (error: unknown) => (error as { message?: string }).message || 'Something went wrong.';

export default function TasksPage() {
  const { isAdmin, isLoading: authLoading } = useAuth();
  const { showToast } = useToast();
  const [board, setBoard, hadBoard] = useCachedState<Board>('admin:board', { tasks: [], brief: null });
  const [loading, setLoading] = useState(!hadBoard);
  const [error, setError] = useState<string | null>(null);
  const [column, setColumn] = useState<TaskStatus>('todo');
  const [quick, setQuick] = useState('');
  const [adding, setAdding] = useState(false);
  const [editing, setEditing] = useState<OwnerTask | null>(null);

  const load = useCallback(async () => {
    try {
      setBoard(await getBoard());
      setError(null);
    } catch (err) {
      setError(messageOf(err));
    } finally {
      setLoading(false);
    }
  }, [setBoard]);

  useEffect(() => {
    if (!isAdmin) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the board from the server
    load();
    window.addEventListener('focus', load);
    return () => window.removeEventListener('focus', load);
  }, [isAdmin, load]);

  if (!isAdmin) {
    return <p className="py-16 text-center text-foreground/60">{authLoading ? 'Loading…' : 'This page is for the shop owner.'}</p>;
  }

  const replace = (task: OwnerTask) =>
    setBoard({ ...board, tasks: board.tasks.map((t) => (t.id === task.id ? task : t)) });

  const move = async (task: OwnerTask, status: TaskStatus) => {
    // On screen at once; put right from the server if the save fails.
    replace({ ...task, status, completedAt: status === 'done' ? new Date().toISOString() : null });
    try {
      await updateTask(task.id, { ...task, status });
    } catch (err) {
      showToast(messageOf(err), 'error');
      load();
    }
  };

  const addQuick = async (e: React.FormEvent) => {
    e.preventDefault();
    const title = quick.trim();
    if (!title || adding) return;
    setAdding(true);
    try {
      const task = await addTask({ title, notes: '', status: 'todo', dueDate: null });
      setBoard({ ...board, tasks: [task, ...board.tasks] });
      setQuick('');
      setColumn('todo');
    } catch (err) {
      showToast(messageOf(err), 'error');
    } finally {
      setAdding(false);
    }
  };

  const save = async (task: OwnerTask, draft: TaskDraft) => {
    replace(await updateTask(task.id, draft));
    setEditing(null);
  };

  const remove = async (task: OwnerTask) => {
    await deleteTask(task.id);
    setBoard({ ...board, tasks: board.tasks.filter((t) => t.id !== task.id) });
    setEditing(null);
  };

  return (
    <div className="space-y-6">
      {board.brief && <BriefPanel brief={board.brief} />}

      <form onSubmit={addQuick} className="flex gap-2">
        <Input
          value={quick}
          onChange={(e) => setQuick(e.target.value)}
          maxLength={200}
          placeholder="Add a task"
          aria-label="New task"
        />
        <Button type="submit" disabled={adding || !quick.trim()}>
          <Plus /> Add
        </Button>
      </form>

      {error && (
        <p role="alert" className="border border-destructive/40 bg-destructive/5 px-4 py-3 text-sm">
          {error}{' '}
          <button type="button" onClick={load} className="cursor-pointer font-semibold text-primary underline">
            Try again
          </button>
        </p>
      )}

      <div className="flex border border-foreground lg:hidden">
        {COLUMNS.map(({ status, label }) => (
          <button
            key={status}
            type="button"
            aria-pressed={column === status}
            onClick={() => setColumn(status)}
            className={`h-11 flex-1 cursor-pointer text-sm font-semibold ${column === status ? 'bg-foreground text-background' : ''}`}
          >
            {label} {columnTasks(board.tasks, status).length}
          </button>
        ))}
      </div>

      {loading ? (
        <Loader2 className="mx-auto my-12 h-6 w-6 animate-spin text-foreground/50" aria-label="Loading tasks" />
      ) : (
        <div className="grid items-start gap-5 lg:grid-cols-3">
          {COLUMNS.map(({ status, label, empty }) => {
            const tasks = columnTasks(board.tasks, status);
            return (
              <section key={status} aria-label={label} className={`min-w-0 ${column === status ? '' : 'hidden lg:block'}`}>
                <h2 className="mb-3 hidden items-baseline justify-between border-b-2 border-foreground pb-2 lg:flex">
                  <span className="font-heading text-lg uppercase">{label}</span>
                  <span className="font-mono text-xs text-foreground/55">{tasks.length}</span>
                </h2>
                {tasks.length === 0 && <p className="py-6 text-center text-sm text-foreground/55">{empty}</p>}
                <ul className="space-y-2">
                  {tasks.map((task) => (
                    <TaskCard key={task.id} task={task} onMove={move} onEdit={setEditing} />
                  ))}
                </ul>
              </section>
            );
          })}
        </div>
      )}

      {editing && <TaskDialog key={editing.id} task={editing} onClose={() => setEditing(null)} onSave={save} onDelete={remove} />}
    </div>
  );
}

function BriefPanel({ brief }: { brief: DailyBrief }) {
  const today = brief.day === toLocalDateInput();
  const day = new Date(`${brief.day}T00:00:00Z`).toLocaleDateString('en-US', {
    weekday: 'long', month: 'long', day: 'numeric', timeZone: 'UTC',
  });
  return (
    <details open={today} className="group border border-border bg-muted/40">
      <summary className="cursor-pointer list-none px-5 py-4 [&::-webkit-details-marker]:hidden">
        <span className="flex items-baseline justify-between gap-3 text-[13px] text-foreground/60">
          <span>{today ? "Today's brief" : `Brief from ${day}`}</span>
          <span className="shrink-0 text-primary">
            <span className="group-open:hidden">Show</span>
            <span className="hidden group-open:inline">Hide</span>
          </span>
        </span>
        <span className="mt-1 block text-lg font-semibold leading-snug">{brief.headline}</span>
      </summary>
      <div className="grid gap-x-8 gap-y-5 border-t border-border px-5 py-4 md:grid-cols-2 xl:grid-cols-3">
        {brief.sections.map((section, index) => (
          <section key={index} className="min-w-0">
            <h3 className="text-sm font-semibold">{section.title}</h3>
            <ul className="mt-1.5 list-disc space-y-1 pl-4 text-sm text-foreground/80">
              {section.items.map((item, i) => (
                <li key={i} className="break-words">{item}</li>
              ))}
            </ul>
          </section>
        ))}
      </div>
    </details>
  );
}

function TaskCard({
  task,
  onMove,
  onEdit,
}: {
  task: OwnerTask;
  onMove: (task: OwnerTask, status: TaskStatus) => void;
  onEdit: (task: OwnerTask) => void;
}) {
  const done = task.status === 'done';
  const due = task.dueDate && !done ? dueLabel(task.dueDate, toLocalDateInput()) : null;
  const source = SOURCE_LABEL[task.source];
  const action = 'flex h-11 cursor-pointer items-center gap-1.5 px-2 hover:text-primary lg:h-8';

  return (
    <li className="border border-border bg-background px-4 pb-1 pt-3">
      <p className={`break-words text-[15px] font-medium leading-snug ${done ? 'text-foreground/50 line-through' : ''}`}>{task.title}</p>
      {task.notes && !done && <p className="mt-1 whitespace-pre-line break-words text-[13px] text-foreground/65">{task.notes}</p>}
      {(due || source) && (
        <p className="mt-1.5 flex flex-wrap gap-x-3 text-xs text-foreground/55">
          {due && <span className={due.late ? 'font-semibold text-primary' : ''}>{due.text}</span>}
          {source && <span>{source}</span>}
        </p>
      )}
      <div className="-mx-2 mt-1 flex items-center text-[13px] text-foreground/75">
        {done ? (
          <button type="button" className={action} onClick={() => onMove(task, 'todo')}>
            <Undo2 className="h-4 w-4" /> Not done
          </button>
        ) : (
          <button type="button" className={action} onClick={() => onMove(task, 'done')}>
            <Check className="h-4 w-4" /> Done
          </button>
        )}
        {task.status === 'todo' && (
          <button type="button" className={action} onClick={() => onMove(task, 'doing')}>
            <Play className="h-3.5 w-3.5" /> Start
          </button>
        )}
        {task.status === 'doing' && (
          <button type="button" className={action} onClick={() => onMove(task, 'todo')}>
            <Undo2 className="h-4 w-4" /> To do
          </button>
        )}
        <button type="button" className={action} onClick={() => onEdit(task)}>
          <Pencil className="h-3.5 w-3.5" /> Edit
        </button>
        {task.path && !done && (
          <Link href={task.path} className={`${action} ml-auto`}>
            Open <ArrowRight className="h-3.5 w-3.5" />
          </Link>
        )}
      </div>
    </li>
  );
}

function TaskDialog({
  task,
  onClose,
  onSave,
  onDelete,
}: {
  task: OwnerTask;
  onClose: () => void;
  onSave: (task: OwnerTask, draft: TaskDraft) => Promise<void>;
  onDelete: (task: OwnerTask) => Promise<void>;
}) {
  const [title, setTitle] = useState(task.title);
  const [notes, setNotes] = useState(task.notes);
  const [dueDate, setDueDate] = useState(task.dueDate ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async (work: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (err) {
      setError(messageOf(err));
      setBusy(false);
    }
  };

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent aria-describedby={undefined}>
        <DialogHeader>
          <DialogTitle>Edit task</DialogTitle>
        </DialogHeader>
        <form
          className="space-y-4"
          onSubmit={(e) => {
            e.preventDefault();
            run(() => onSave(task, { title, notes, status: task.status, dueDate: dueDate || null }));
          }}
        >
          <div className="space-y-1.5">
            <Label htmlFor="task-title">Task</Label>
            <Input id="task-title" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} required />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="task-due">Due date</Label>
            <Input id="task-due" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="task-notes">Notes</Label>
            <Textarea id="task-notes" value={notes} onChange={(e) => setNotes(e.target.value)} rows={4} />
          </div>
          {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
          <DialogFooter className="gap-2 sm:justify-between">
            <Button type="button" variant="outline" disabled={busy} onClick={() => run(() => onDelete(task))}>
              <Trash2 /> Delete
            </Button>
            <Button type="submit" disabled={busy || !title.trim()}>Save</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
