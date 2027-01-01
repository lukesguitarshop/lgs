import type { BookMarketplace } from '@/lib/book-sales';
import { Button } from '@/components/ui/button';

export type OrderSource = 'shop' | 'reverb' | 'ebay' | BookMarketplace;

const SOURCES: { value: OrderSource; label: string }[] = [
  { value: 'shop', label: 'Shop' },
  { value: 'reverb', label: 'Reverb' },
  { value: 'ebay', label: 'eBay' },
  { value: 'sweetwater', label: 'Sweetwater' },
];

/** Each marketplace is its own list: Reverb's is read live from Reverb, eBay's from its emails and reports, Sweetwater's from the books. */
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
