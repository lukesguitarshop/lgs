import { Suspense } from 'react';

/**
 * Layout for pages addressed by an id whose contents the browser loads itself. The server
 * only ever sends an empty frame, the same for everyone, so generateStaticParams lets that
 * frame be cached rather than rendered on every visit and every link prefetch. Suspense is
 * required because some of these pages read the query string.
 */
export function generateStaticParams() {
  return [];
}

export default function ClientRouteLayout({ children }: { children: React.ReactNode }) {
  return <Suspense fallback={null}>{children}</Suspense>;
}
