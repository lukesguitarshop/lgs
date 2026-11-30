'use client';

import { usePathname } from 'next/navigation';
import { isAdminRoute, isSellerRoute } from '@/lib/admin-nav';
import { useAuth } from '@/contexts/AuthContext';

/**
 * Wraps the storefront header and footer. On admin routes the wrapper is marked so
 * globals.css can drop them for the owner, whose admin pages carry their own navigation
 * (see AdminShell). `display: contents` keeps the wrapper out of layout, so the sticky header still
 * sticks to the page rather than to this box.
 *
 * Once the viewer is known to be the owner, the header and footer are not rendered on
 * admin routes at all. Hidden by CSS alone they were still mounted, and the header kept
 * polling the customer notifications, inbox and cart endpoints behind every admin page.
 * The CSS rule stays for the first paint, before auth has resolved.
 */
export default function SiteChrome({ children }: { children: React.ReactNode }) {
  const pathname = usePathname();
  const { isAdmin } = useAuth();
  const adminRoute = isAdminRoute(pathname);
  return (
    <div
      className="site-chrome"
      data-admin-route={adminRoute ? '' : undefined}
      data-seller-route={isSellerRoute(pathname) ? '' : undefined}
    >
      {adminRoute && isAdmin ? null : children}
    </div>
  );
}
