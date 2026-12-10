'use client';

import { useEffect } from 'react';
import { recordVisitSource } from '@/lib/visit-source';

/**
 * Tells the server where each visitor arrived from. Runs once per page load, which is
 * when a visitor can have arrived from somewhere else; moving around the site doesn't
 * reload it. recordVisitSource then only speaks on the first landing of a session, or
 * when a link naming a new source (?from=tiktok) brings the visitor back.
 */
export default function VisitSourceTracker() {
  useEffect(() => {
    recordVisitSource();
  }, []);

  return null;
}
