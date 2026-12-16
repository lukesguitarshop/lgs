import Link from 'next/link';
import { RatingSquares } from '@/components/ui/rating-squares';
import { isFirstPartyReview, type ShopReview } from '@/lib/reviews';

function reviewMonth(date: string): string {
  return new Date(date).toLocaleDateString('en-US', {
    month: 'short',
    year: 'numeric',
    timeZone: 'UTC',
  });
}

/**
 * What the person who bought this guitar said about it. Rendered on the server, so it
 * is part of the page a search engine reads, and it is the visible counterpart of the
 * review in the page's structured data.
 */
export function BuyerReviews({ reviews }: { reviews: ShopReview[] }) {
  if (reviews.length === 0) return null;

  return (
    <section
      aria-labelledby="buyer-review"
      className="mx-auto max-w-[1320px] px-5 pt-[clamp(36px,5vw,64px)]"
    >
      <p className="label-mono flex items-center gap-3 text-primary">
        <span className="inline-block h-px w-[34px] bg-primary" />
        From the buyer
      </p>
      <h2 id="buyer-review" className="mt-3 font-heading text-[clamp(28px,4.2vw,48px)]">
        What the buyer <span className="text-primary">said</span>
      </h2>
      <div className="mt-6 grid gap-5 md:grid-cols-2">
        {reviews.map((review) => (
          <figure key={review.id} className="receipt m-0">
            <div className="receipt-rule" />
            <div className="p-5">
              <div className="flex items-center justify-between gap-4">
                <RatingSquares rating={review.rating} />
                <span className="label-mono-sm text-foreground/55">{reviewMonth(review.review_date)}</span>
              </div>
              {review.review_text && (
                <blockquote className="mt-4 text-[17px] leading-[1.55] text-pretty">
                  {review.review_text}
                </blockquote>
              )}
              <figcaption className="label-mono-sm mt-4 text-foreground/60">
                {review.reviewer_name || 'Verified buyer'}
                {isFirstPartyReview(review) ? ' · bought here' : ' · bought through Reverb'}
              </figcaption>
            </div>
          </figure>
        ))}
      </div>
      <p className="mt-5 text-[15px] text-foreground/70">
        <Link href="/shop-info?tab=reviews" className="underline hover:text-primary">
          Read every review of the shop
        </Link>
      </p>
    </section>
  );
}
