import type { Metadata } from 'next';

// The page is a client component and cannot export metadata itself.
export const metadata: Metadata = {
  title: 'Merch checkout',
  robots: { index: false },
};

export default function MerchCheckoutLayout({ children }: { children: React.ReactNode }) {
  return children;
}
