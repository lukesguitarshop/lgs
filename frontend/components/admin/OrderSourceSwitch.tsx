import { Button } from '@/components/ui/button';

export type OrderSource = 'shop' | 'reverb';

const SOURCES: { value: OrderSource; label: string }[] = [
  { value: 'shop', label: 'Shop' },
  { value: 'reverb', label: 'Reverb' },
];

/** Reverb's orders are read live from Reverb, a page at a time, so they sit beside the shop's own list. */
export function OrderSourceSwitch({ source, onChange }: { source: OrderSource; onChange: (source: OrderSource) => void }) {
  return (
    <div className="mb-4 grid grid-cols-2 gap-2 sm:flex" role="group" aria-label="Where the orders came from">
      {SOURCES.map(({ value, label }) => (
        <Button
          key={value}
          variant={source === value ? 'default' : 'outline'}
          aria-pressed={source === value}
          onClick={() => onChange(value)}
          className="h-11 text-sm md:h-9"
        >
          {label}
        </Button>
      ))}
    </div>
  );
}
