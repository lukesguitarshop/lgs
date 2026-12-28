import type { Metadata } from 'next';

/** Lets the owner add the back office to a phone's home screen, which iPhones need for pop-ups. */
export const metadata: Metadata = {
  manifest: '/admin.webmanifest',
  appleWebApp: { capable: true, title: 'LGS Admin' },
  robots: { index: false },
};

export default function AdminLayout({ children }: { children: React.ReactNode }) {
  return children;
}
