import type { ReactNode } from 'react';

/** The frame and the headline tile every section of the admin Analytics page shares. */

export function Section({ title, hint, actions, children }: {
  title: string;
  hint?: string;
  actions?: ReactNode;
  children: ReactNode;
}) {
  return (
    <section className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 className="text-xl font-semibold text-[#020E1C]">{title}</h2>
          {hint && <p className="mt-1 text-sm text-gray-600">{hint}</p>}
        </div>
        {actions}
      </div>
      {children}
    </section>
  );
}

export function StatTile({ label, value, note }: { label: string; value: number | string; note?: string }) {
  return (
    <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4">
      <p className="text-sm text-gray-600">{label}</p>
      <p className="mt-1 text-2xl font-semibold tabular-nums text-[#020E1C]">{value.toLocaleString()}</p>
      {note && <p className="mt-1 text-xs text-gray-500">{note}</p>}
    </div>
  );
}
