'use client';

import { useEffect, useState } from 'react';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { Loader2 } from 'lucide-react';
import { getSalesAnalytics, type SalesAnalytics, type SalesBucket } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import { formatPrice } from '@/lib/format';
import {
  MONTHS,
  WEEKDAYS,
  best,
  metricValue,
  monthValue,
  priceBandLabel,
  type SalesMetric,
} from '@/lib/sales-analytics';
import { Section, StatTile } from './AnalyticsParts';

const METRICS: { key: SalesMetric; label: string }[] = [
  { key: 'sales', label: 'Sales' },
  { key: 'profit', label: 'Profit' },
  { key: 'average_profit', label: 'Profit per sale' },
];

function formatMetric(value: number, metric: SalesMetric): string {
  if (metric === 'sales') return value.toLocaleString('en-US', { maximumFractionDigits: 1 });
  return formatPrice(value);
}

function Card({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    // min-w-0: inside a grid, a card would otherwise grow to fit its widest table
    // instead of letting that table scroll.
    <div className="min-w-0 rounded-lg border border-gray-200 bg-[#FFFFF3] p-4 sm:p-6">
      <h3 className="text-lg font-semibold text-[#020E1C]">{title}</h3>
      {hint && <p className="mt-1 text-sm text-gray-600">{hint}</p>}
      <div className="mt-4">{children}</div>
    </div>
  );
}

function MetricBars({ data, metric, seriesName, everyLabel = false }: {
  data: { label: string; short: string; value: number }[];
  metric: SalesMetric;
  seriesName: string;
  /** Show a label under every bar even when tight; otherwise crowded ones are skipped. */
  everyLabel?: boolean;
}) {
  return (
    <ResponsiveContainer width="100%" height={260}>
      <BarChart data={data} margin={{ top: 4, right: 4, bottom: 0, left: metric === 'sales' ? -16 : 4 }}>
        <CartesianGrid vertical={false} stroke="#e5e7eb" />
        <XAxis
          dataKey="short"
          tick={{ fontSize: 12, fill: '#6b7280' }}
          tickLine={false}
          axisLine={{ stroke: '#d1d5db' }}
          interval={everyLabel ? 0 : 'preserveStartEnd'}
          minTickGap={4}
        />
        <YAxis
          allowDecimals={metric === 'sales'}
          tickFormatter={(v: number) => formatMetric(v, metric)}
          tick={{ fontSize: 12, fill: '#6b7280' }}
          tickLine={false}
          axisLine={false}
        />
        <Tooltip
          cursor={{ fill: 'rgba(2, 14, 28, 0.06)' }}
          labelFormatter={(_, payload) => payload?.[0]?.payload?.label ?? ''}
          formatter={(value: number | undefined) => [formatMetric(value ?? 0, metric), seriesName]}
          contentStyle={{ backgroundColor: '#FFFFF3', border: '1px solid #e5e7eb', borderRadius: 6 }}
          labelStyle={{ color: '#020E1C', fontWeight: 600 }}
          itemStyle={{ color: '#020E1C' }}
        />
        <Bar dataKey="value" fill="#6E0114" radius={[4, 4, 0, 0]} maxBarSize={48} />
      </BarChart>
    </ResponsiveContainer>
  );
}

/** Year down the side, month across the top; the darker the cell, the more it holds. */
function YearMonthGrid({ data, metric }: { data: SalesAnalytics; metric: SalesMetric }) {
  const cells = new Map(data.by_year_month.map((c) => [`${c.year}-${c.month}`, c.totals]));
  const years = [...new Set(data.by_year_month.map((c) => c.year))].sort((a, b) => b - a);
  const max = Math.max(0, ...data.by_year_month.map((c) => metricValue(c.totals, metric)));

  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[560px] border-separate border-spacing-1 text-center text-xs tabular-nums">
        <thead>
          <tr>
            <th className="w-12" />
            {MONTHS.map((m) => (
              <th key={m} scope="col" className="font-medium text-gray-500">
                <abbr title={m} className="no-underline">{m.slice(0, 3)}</abbr>
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {years.map((year) => (
            <tr key={year}>
              <th scope="row" className="pr-1 text-right font-medium text-gray-600">{year}</th>
              {MONTHS.map((m, i) => {
                const totals = cells.get(`${year}-${i + 1}`);
                const value = totals ? metricValue(totals, metric) : 0;
                // Losses and empty months stay unshaded; the scale only runs upward.
                const strength = max > 0 && value > 0 ? value / max : 0;
                return (
                  <td
                    key={m}
                    title={totals ? `${m} ${year}: ${formatMetric(value, metric)}` : `${m} ${year}: nothing recorded`}
                    className={`h-9 rounded ${strength > 0.55 ? 'text-white' : 'text-[#020E1C]'}`}
                    style={{
                      backgroundColor: strength > 0 ? `rgba(110, 1, 20, ${0.12 + strength * 0.88})` : '#f3f4f6',
                    }}
                  >
                    {totals ? formatMetric(value, metric) : ''}
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function MoneyTable({ firstColumn, rows, lastColumn }: {
  firstColumn: string;
  rows: { label: string; totals: SalesBucket; last?: string }[];
  lastColumn?: string;
}) {
  const mostSales = Math.max(0, ...rows.map((r) => r.totals.sales));
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[480px] text-sm tabular-nums">
        <thead>
          <tr className="border-b border-gray-200 text-left text-xs font-medium text-gray-500">
            <th scope="col" className="py-2 pr-3 font-medium">{firstColumn}</th>
            <th scope="col" className="w-1/3 py-2 pr-3 font-medium">Sales</th>
            <th scope="col" className="py-2 pr-3 text-right font-medium">Profit</th>
            <th scope="col" className="py-2 pr-3 text-right font-medium">Profit per sale</th>
            {lastColumn && <th scope="col" className="py-2 text-right font-medium">{lastColumn}</th>}
          </tr>
        </thead>
        <tbody className="divide-y divide-gray-200">
          {rows.map((row) => (
            <tr key={row.label} className={row.totals.sales === 0 ? 'text-gray-400' : 'text-[#020E1C]'}>
              <th scope="row" className="py-2 pr-3 text-left font-medium">{row.label}</th>
              <td className="py-2 pr-3">
                <div className="flex items-center gap-2">
                  <span className="w-8 shrink-0 text-right font-semibold">{row.totals.sales.toLocaleString()}</span>
                  <span className="h-2 flex-1 rounded bg-gray-200" aria-hidden>
                    <span
                      className="block h-2 rounded bg-[#6E0114]"
                      style={{ width: `${mostSales > 0 ? (row.totals.sales / mostSales) * 100 : 0}%` }}
                    />
                  </span>
                </div>
              </td>
              <td className="py-2 pr-3 text-right">{row.totals.sales ? formatPrice(row.totals.profit) : '–'}</td>
              <td className="py-2 pr-3 text-right">{row.totals.sales ? formatPrice(row.totals.average_profit) : '–'}</td>
              {lastColumn && <td className="py-2 text-right">{row.totals.sales ? row.last : '–'}</td>}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function SalesSection() {
  const [year, setYear] = useState<number | null>(null);
  const [metric, setMetric] = useState<SalesMetric>('sales');
  const [data, setData] = useCachedState<SalesAnalytics | null>('admin:sales-analytics', null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getSalesAnalytics(year)
      .then((result) => {
        if (cancelled) return;
        setData(result);
        setError(null);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load sales analytics.');
      });
    return () => {
      cancelled = true;
    };
  }, [year, setData]);

  const loading = !error && (data?.year ?? null) !== year;
  const metricLabel = METRICS.find((m) => m.key === metric)!.label;
  const allTime = year === null;
  // "Per year" only means something when more than one year is being averaged.
  const severalYears = allTime && (data?.by_month.some((m) => m.occurrences > 1) ?? false);

  const bestWeekday = data ? best(data.by_weekday, (w) => w.totals.sales) : null;
  const bestMonth = data ? best(data.by_month, (m) => m.sales_per_year) : null;

  return (
    <Section
      title="Sales"
      hint="From your finance transactions, by the date on each one. Trades count as sales."
      actions={
        <div className="flex flex-wrap items-center gap-2">
          <div className="inline-flex rounded-md border border-gray-300 bg-white p-0.5" role="group" aria-label="Measure">
            {METRICS.map((m) => (
              <button
                key={m.key}
                type="button"
                onClick={() => setMetric(m.key)}
                aria-pressed={metric === m.key}
                className={`min-h-9 rounded px-3 text-sm font-medium transition-colors ${
                  metric === m.key ? 'bg-[#020E1C] text-white' : 'text-gray-700 hover:bg-gray-100'
                }`}
              >
                {m.label}
              </button>
            ))}
          </div>
          <select
            aria-label="Year"
            value={year ?? ''}
            onChange={(e) => setYear(e.target.value ? Number(e.target.value) : null)}
            className="min-h-10 rounded-md border border-gray-300 bg-white px-3 text-sm font-medium text-gray-700"
          >
            <option value="">All time</option>
            {[...(data?.years ?? [])].reverse().map((y) => (
              <option key={y} value={y}>{y}</option>
            ))}
          </select>
        </div>
      }
    >
      {error ? (
        <p className="rounded-lg border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</p>
      ) : !data ? (
        <div className="flex justify-center py-16">
          <Loader2 className="h-8 w-8 animate-spin text-[#6E0114]" />
        </div>
      ) : data.totals.sales === 0 ? (
        <p className="rounded-lg border border-gray-200 bg-[#FFFFF3] py-12 text-center text-sm text-gray-500">
          No transactions recorded{allTime ? ' yet' : ` in ${year}`}.
        </p>
      ) : (
        <div className={`space-y-4 transition-opacity ${loading ? 'opacity-60' : ''}`}>
          <div className="grid grid-cols-2 gap-4 lg:grid-cols-5">
            <StatTile label="Sales" value={data.totals.sales} note={`${formatPrice(data.totals.profit)} profit`} />
            <StatTile label="Average sale price" value={formatPrice(data.average_sale_price)} />
            <StatTile label="Profit per sale" value={formatPrice(data.totals.average_profit)} />
            <StatTile
              label="Busiest day"
              value={bestWeekday ? WEEKDAYS[bestWeekday.weekday - 1] : '–'}
              note={
                bestWeekday
                  ? `${Math.round((bestWeekday.totals.sales / data.totals.sales) * 100)}% of sales`
                  : undefined
              }
            />
            <StatTile
              label="Busiest month"
              value={bestMonth ? MONTHS[bestMonth.month - 1] : '–'}
              note={
                bestMonth
                  ? `${bestMonth.sales_per_year.toLocaleString()} sale${bestMonth.sales_per_year === 1 ? '' : 's'}${severalYears ? ' a year' : ''}`
                  : undefined
              }
            />
          </div>

          <div className="grid gap-4 lg:grid-cols-2">
            <Card title="Day of the week" hint={`${metricLabel} by the weekday on the transaction.`}>
              <MetricBars
                everyLabel
                metric={metric}
                seriesName={metricLabel}
                data={data.by_weekday.map((w) => ({
                  label: WEEKDAYS[w.weekday - 1],
                  short: WEEKDAYS[w.weekday - 1].slice(0, 3),
                  value: metricValue(w.totals, metric),
                }))}
              />
            </Card>

            <Card
              title="Time of year"
              hint={
                metric === 'average_profit'
                  ? 'Profit per sale in each month.'
                  : severalYears
                    ? `${metricLabel} in an average year. Each month is divided by how many times you've been through it, so newer months compare fairly.`
                    : `${metricLabel} in each month.`
              }
            >
              <MetricBars
                metric={metric}
                seriesName={severalYears && metric !== 'average_profit' ? `${metricLabel} a year` : metricLabel}
                data={data.by_month.map((m) => ({
                  label: MONTHS[m.month - 1],
                  short: MONTHS[m.month - 1].slice(0, 3),
                  value: monthValue(m, metric),
                }))}
              />
            </Card>
          </div>

          {allTime && (
            <Card title="Every month so far" hint={`${metricLabel} in each month on record. Darker is more.`}>
              <YearMonthGrid data={data} metric={metric} />
            </Card>
          )}

          <div className="grid gap-4 lg:grid-cols-2">
            <Card title="Where they sell" hint="By how each sale was made.">
              <MoneyTable
                firstColumn="Sold via"
                rows={data.by_channel.map((c) => ({ label: c.channel, totals: c.totals }))}
              />
            </Card>

            <Card title="Price range" hint="By sale price. Margin is profit as a share of the sale price.">
              <MoneyTable
                firstColumn="Sale price"
                lastColumn="Margin"
                rows={data.by_price_band.map((b) => ({
                  label: priceBandLabel(b.min, b.max),
                  totals: b.totals,
                  last: `${b.margin.toLocaleString()}%`,
                }))}
              />
            </Card>
          </div>
        </div>
      )}
    </Section>
  );
}
