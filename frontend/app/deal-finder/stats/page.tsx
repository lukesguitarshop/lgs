'use client';

import Link from 'next/link';
import { ArrowLeft } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { Button } from '@/components/ui/button';
import { DealOfferStats } from '@/components/admin/DealOfferStats';

export default function DealOfferStatsPage() {
  const { isAdmin, isLoading } = useAuth();

  if (isLoading) return null;

  if (!isAdmin) {
    return (
      <div className="max-w-2xl mx-auto text-center py-16 px-4">
        <h1 className="text-2xl font-bold text-[#020E1C] mb-4">Admin access required</h1>
        <Link href="/">
          <Button variant="outline">
            <ArrowLeft className="h-4 w-4 mr-2" />
            Back to Home
          </Button>
        </Link>
      </div>
    );
  }

  return (
    <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
      <DealOfferStats />
    </div>
  );
}
