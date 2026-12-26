import type { NextConfig } from "next";

// Sent with every page. Kept to rules that cannot break a working page: the site may
// not be shown inside another site's frame (clickjacking), browsers may not guess a
// file's type, and plugins and <base> rewrites are off. A script allowlist is a bigger
// job (inline scripts, Stripe, PayPal, Google) and is deliberately not attempted here.
const securityHeaders = [
  { key: 'X-Frame-Options', value: 'DENY' },
  { key: 'X-Content-Type-Options', value: 'nosniff' },
  { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
  { key: 'Permissions-Policy', value: 'camera=(), microphone=(), geolocation=()' },
  { key: 'Strict-Transport-Security', value: 'max-age=63072000; includeSubDomains' },
  { key: 'Content-Security-Policy', value: "frame-ancestors 'none'; object-src 'none'; base-uri 'self'" },
];

const nextConfig: NextConfig = {
  poweredByHeader: false,
  async headers() {
    return [{ source: '/:path*', headers: securityHeaders }];
  },
  images: {
    unoptimized: true,
    remotePatterns: [
      {
        protocol: 'https',
        hostname: 'rvb-img.reverb.com',
        pathname: '/**',
      },
      {
        protocol: 'https',
        hostname: 'media.sweetwater.com',
        pathname: '/**',
      },
    ],
  },
  // The API only allows the bare domain (CORS), and logins live in localStorage,
  // which is per-origin. Send www visitors to the bare domain so the site works
  // the same no matter which one they typed.
  async redirects() {
    return [
      {
        source: '/:path*',
        has: [{ type: 'host', value: 'www.lukesguitarshop.com' }],
        destination: 'https://lukesguitarshop.com/:path*',
        permanent: true,
      },
      // The filter page became a sheet over the home page's grid. Older links and indexed
      // addresses still point at it; their filters ride along in the query string.
      {
        source: '/filter',
        destination: '/#inventory',
        permanent: false,
      },
    ];
  },
  async rewrites() {
    return [
      {
        source: '/feed.xml',
        destination: '/api/feed',
      },
      {
        source: '/products.xml',
        destination: '/api/feed',
      },
    ];
  },
};

export default nextConfig;
