import { describe, expect, it } from 'vitest';
import { columnTasks, dueLabel, type OwnerTask } from './owner-desk';

const task = (id: string, over: Partial<OwnerTask> = {}): OwnerTask => ({
  id,
  title: id,
  notes: '',
  status: 'todo',
  dueDate: null,
  path: null,
  source: 'owner',
  createdAt: '2026-12-01T00:00:00Z',
  completedAt: null,
  ...over,
});

describe('columnTasks', () => {
  it('puts the soonest due first, then undated ones newest first', () => {
    const tasks = [
      task('old'),
      task('new', { createdAt: '2026-12-20T00:00:00Z' }),
      task('later', { dueDate: '2027-01-04' }),
      task('soon', { dueDate: '2026-12-29' }),
      task('from the old Doing column', { status: 'doing', createdAt: '2026-11-01T00:00:00Z' }),
      task('finished', { status: 'done' }),
    ];
    expect(columnTasks(tasks, 'todo').map((t) => t.id)).toEqual(['soon', 'later', 'new', 'old', 'from the old Doing column']);
  });

  it('puts urgent tasks ahead of anything due sooner', () => {
    const tasks = [
      task('late', { dueDate: '2026-12-01' }),
      task('sold today', { dueDate: '2026-12-31', urgent: true }),
      task('sold yesterday', { dueDate: '2026-12-30', urgent: true }),
    ];
    expect(columnTasks(tasks, 'todo').map((t) => t.id)).toEqual(['sold yesterday', 'sold today', 'late']);
  });

  it('puts the latest finished first', () => {
    const tasks = [
      task('first', { status: 'done', completedAt: '2026-12-02T00:00:00Z', dueDate: '2026-12-01' }),
      task('last', { status: 'done', completedAt: '2026-12-09T00:00:00Z' }),
    ];
    expect(columnTasks(tasks, 'done').map((t) => t.id)).toEqual(['last', 'first']);
  });
});

describe('dueLabel', () => {
  it.each([
    ['2026-12-26', '2 days late', true],
    ['2026-12-27', '1 day late', true],
    ['2026-12-28', 'Due today', false],
    ['2026-12-29', 'Due tomorrow', false],
    ['2027-01-04', 'Due Jan 4', false],
  ])('%s', (due, text, late) => {
    expect(dueLabel(due, '2026-12-28')).toEqual({ text, late });
  });
});
