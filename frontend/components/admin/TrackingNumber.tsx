import { getTrackingUrl } from '@/lib/orders';
import { CopyButton } from '@/components/ui/copy-button';

/** A shipment's carrier and number, linked to the carrier's tracking page where there is one. */
export function TrackingNumber({ carrier, number }: { carrier: string | null; number: string }) {
  const href = getTrackingUrl(carrier ?? '', number);
  return (
    <div className="text-xs">
      <p className="font-medium text-[#020E1C]">{carrier}</p>
      <div className="flex items-center gap-1 font-mono text-gray-600">
        {href ? (
          <a href={href} target="_blank" rel="noopener noreferrer" className="break-all hover:underline">
            {number}
          </a>
        ) : (
          <span className="break-all">{number}</span>
        )}
        <CopyButton value={number} label="Copy tracking number" className="md:h-6 md:w-6" />
      </div>
    </div>
  );
}
