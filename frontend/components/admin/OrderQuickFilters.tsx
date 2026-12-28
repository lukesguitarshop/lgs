import {
  filterOrders,
  ORDER_CHANNELS,
  ORDER_STATUSES,
  type FilterableOrder,
  type OrderFilterState,
} from '@/lib/order-filters';

interface OrderQuickFiltersProps {
  orders: FilterableOrder[];
  filters: OrderFilterState;
  onChange: (filters: OrderFilterState) => void;
}

/** Each count is what a tap would show, so it takes the other row's choice into account. */
export function OrderQuickFilters({ orders, filters, onChange }: OrderQuickFiltersProps) {
  return (
    <div className="mb-4 space-y-2 border-b border-gray-100 pb-4">
      <ChipRow
        label="Filter by channel"
        options={ORDER_CHANNELS}
        selected={filters.channel}
        count={(channel) => filterOrders(orders, { ...filters, channel }).length}
        onSelect={(channel) => onChange({ ...filters, channel })}
      />
      <ChipRow
        label="Filter by status"
        options={ORDER_STATUSES}
        selected={filters.status}
        count={(status) => filterOrders(orders, { ...filters, status }).length}
        onSelect={(status) => onChange({ ...filters, status })}
      />
    </div>
  );
}

function ChipRow<T extends string>({
  label,
  options,
  selected,
  count,
  onSelect,
}: {
  label: string;
  options: { value: T; label: string }[];
  selected: T;
  count: (value: T) => number;
  onSelect: (value: T) => void;
}) {
  return (
    <div className="flex flex-wrap gap-2" role="group" aria-label={label}>
      {options.map((option) => {
        const active = option.value === selected;
        return (
          <button
            key={option.value}
            type="button"
            aria-pressed={active}
            onClick={() => onSelect(option.value)}
            className={`inline-flex min-h-9 cursor-pointer items-center gap-1.5 rounded-full border px-3 text-sm font-medium whitespace-nowrap transition-colors ${
              active
                ? 'border-[#020E1C] bg-[#020E1C] text-white'
                : 'border-gray-300 bg-white text-gray-700 hover:border-gray-500'
            }`}
          >
            {option.label}
            <span className={`text-xs tabular-nums ${active ? 'text-white/80' : 'text-gray-500'}`}>
              {count(option.value)}
            </span>
          </button>
        );
      })}
    </div>
  );
}
