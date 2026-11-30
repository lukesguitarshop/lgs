'use client';

import { useEffect, useLayoutEffect } from 'react';
import dynamic from 'next/dynamic';
import Link from 'next/link';
import { useAuth } from '@/contexts/AuthContext';
import { Button } from '@/components/ui/button';
import { Tabs, TabsContent } from '@/components/ui/tabs';
import { ArrowLeft, Loader2 } from 'lucide-react';
import { resolveFinanceTab } from '@/lib/finance-tab';
import { setAdminTab, useAdminTab } from '@/lib/admin-nav';

// Each tab is its own chunk, so opening Finances downloads the tab being shown rather
// than all five (the Dashboard alone brings the charting library). The rest are warmed
// up in the background a moment later, so switching tabs is still immediate.
const TabSpinner = () => (
  <div className="flex items-center justify-center py-20">
    <Loader2 className="h-8 w-8 animate-spin text-[#6E0114]" />
  </div>
);
const tabLoaders = {
  transactions: () => import('@/components/admin/TransactionsTab'),
  dashboard: () => import('@/components/admin/DashboardTab'),
  monthly: () => import('@/components/admin/MonthlyBreakdownTab'),
  expenses: () => import('@/components/admin/ExtraExpensesTab'),
  flipCalc: () => import('@/components/admin/FlipCalculatorTab'),
};
const TransactionsTab = dynamic(tabLoaders.transactions, { ssr: false, loading: TabSpinner });
const DashboardTab = dynamic(tabLoaders.dashboard, { ssr: false, loading: TabSpinner });
const MonthlyBreakdownTab = dynamic(tabLoaders.monthly, { ssr: false, loading: TabSpinner });
const ExtraExpensesTab = dynamic(tabLoaders.expenses, { ssr: false, loading: TabSpinner });
const FlipCalculatorTab = dynamic(tabLoaders.flipCalc, { ssr: false, loading: TabSpinner });

export default function FinancesPage() {
  const { isAdmin, isLoading } = useAuth();
  // Shared with the desktop sidebar, which restores the last-used tab on its own.
  const financeTab = useAdminTab('finances');

  // A deep link (?editTxn=<id> or ?txn=<id>) has to win over the last-used tab --
  // otherwise the restored tab unmounts TransactionsTab and the link is dropped.
  useLayoutEffect(() => {
    setAdminTab('finances', resolveFinanceTab(window.location.search, localStorage.getItem('adminFinanceTab')));
  }, []);

  const handleFinanceTabChange = (value: string) => setAdminTab('finances', value);

  useEffect(() => {
    if (!isAdmin) return;
    const timer = setTimeout(() => {
      for (const load of Object.values(tabLoaders)) load().catch(() => {});
    }, 1200);
    return () => clearTimeout(timer);
  }, [isAdmin]);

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
      <Tabs value={financeTab} onValueChange={handleFinanceTabChange} className="w-full">
        <TabsContent value="transactions">
          <TransactionsTab />
        </TabsContent>
        <TabsContent value="dashboard">
          <DashboardTab />
        </TabsContent>
        <TabsContent value="monthly">
          <MonthlyBreakdownTab />
        </TabsContent>
        <TabsContent value="expenses">
          <ExtraExpensesTab />
        </TabsContent>
        <TabsContent value="flip-calc">
          <FlipCalculatorTab />
        </TabsContent>
      </Tabs>
    </div>
  );
}
