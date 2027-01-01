import { extractBrand } from '../seo';

/** eBay orders as /admin/ebay-orders returns them, and the reader for eBay's own Orders report. */

export type EbayOrderStatus = 'to_ship' | 'shipped' | 'partly_refunded' | 'refunded';

export interface EbayOrder {
  orderNumber: string;
  title: string;
  quantity: number;
  /** A plain day, stored at midnight UTC. */
  soldOn: string;
  price: number | null;
  shipping: number;
  /** How much of price and shipping went back to the buyer, sales tax left out. */
  refunded: number;
  status: EbayOrderStatus;
  buyer: string | null;
  buyerState: string | null;
  itemNumber: string | null;
  shipBy: string | null;
  trackingCarrier: string | null;
  trackingNumber: string | null;
  /** The Gmail link of the sale email. */
  email: string | null;
  transactionId: string | null;
  payout: number | null;
}

/** What one order sends to the site. The buyer's name, address, phone and email stay in the file. */
export interface EbayReportOrder {
  orderNumber: string;
  title: string;
  quantity: number;
  soldOn: string;
  price: number;
  shipping: number;
  refunded: number;
  buyer: string | null;
  buyerState: string | null;
  itemNumber: string | null;
  customLabel: string | null;
  shipBy: string | null;
  shippedOn: string | null;
  carrier: string | null;
  tracking: string | null;
}

export interface EbayReport {
  orders: EbayReportOrder[];
  /** Orders whose title names nothing to do with guitars. */
  leftOut: EbayReportOrder[];
}

export type Cell = string | number | boolean | null | undefined;

export const round = (amount: number) => Math.round(amount * 100) / 100;

/** What the shop kept of an order's price and shipping. */
export const keptOf = (order: { price: number | null; shipping: number; refunded: number }) =>
  round((order.price ?? 0) + order.shipping - order.refunded);

const GEAR =
  /\b(guitars?|bass(es)?|strat(ocaster)?|tele(caster)?|les paul|amps?|amplifiers?|guitar cab(inet)?|pedals?|pedalboards?|pickups?|humbuckers?|gig ?bags?|fret ?boards?|fingerboards?|frets?|pick ?guards?|tremolos?|bigsby|floyd rose|tailpieces?|tuning (pegs?|machines?)|tuners?|truss rods?|capos?|ukuleles?|banjos?|mandolins?|ohsc|hsc|skb|plek)\b/i;

/** Guitars, basses, their cases, amps, pedals and parts. */
export function isGuitarGear(title: string): boolean {
  return GEAR.test(title) || extractBrand(title) !== null;
}

const text = (cell: Cell): string => {
  const value = String(cell ?? '').trim();
  return value === '--' ? '' : value;
};

/** "$1,950.00" or 1950. Null when there is no amount. */
function money(cell: Cell): number | null {
  if (typeof cell === 'number') return round(cell);
  const digits = text(cell).replace(/[$,\s]/g, '');
  return /^\d+(\.\d+)?$/.test(digits) ? round(Number(digits)) : null;
}

const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];

/** eBay's "Dec-31-26", or the day number Excel turns it into, as "2026-12-31". */
function day(cell: Cell): string | null {
  if (typeof cell === 'number') {
    return cell > 30_000 && cell < 80_000 ? new Date((Math.floor(cell) - 25_569) * 86_400_000).toISOString().slice(0, 10) : null;
  }
  const match = /^([a-z]{3})-(\d{1,2})-(\d{2}|\d{4})$/i.exec(text(cell));
  const month = match ? MONTHS.indexOf(match[1].toLowerCase()) + 1 : 0;
  if (!match || month === 0) return null;
  const year = match[3].length === 2 ? `20${match[3]}` : match[3];
  return `${year}-${String(month).padStart(2, '0')}-${match[2].padStart(2, '0')}`;
}

/** Excel rounds a long number, so one it has changed is dropped rather than saved wrong. */
const digits = (cell: Cell) => (typeof cell === 'number' && !Number.isSafeInteger(cell) ? null : text(cell) || null);

function carrierOf(tracking: string | null, service: string): string | null {
  if (!tracking) return null;
  // A label bought elsewhere keeps the service the buyer was shown, so the number knows better.
  if (/^1Z/i.test(tracking)) return 'UPS';
  return /\b(UPS|USPS|FedEx|DHL)\b/i.exec(service)?.[1] ?? null;
}

const NEEDED = ['order number', 'item title', 'sold for', 'sale date'];

/** Reads the rows of eBay's Orders report. Throws, in words for the owner, when it is some other file. */
export function readEbayReport(rows: Cell[][]): EbayReport {
  const names = (row: Cell[]) => row.map((cell) => text(cell).toLowerCase());
  const headerAt = rows.findIndex((row) => NEEDED.every((name) => names(row).includes(name)));
  if (headerAt === -1) {
    throw new Error('This is not eBay’s Orders report. On eBay, open Seller Hub, Orders, then Download report.');
  }
  const header = names(rows[headerAt]);
  const column = (row: Cell[], name: string): Cell => row[header.indexOf(name)];

  const byOrder = new Map<string, Cell[][]>();
  for (const row of rows.slice(headerAt + 1)) {
    const number = text(column(row, 'order number'));
    if (/^\d{2}-\d{5}-\d{5}$/.test(number)) byOrder.set(number, [...(byOrder.get(number) ?? []), row]);
  }

  const report: EbayReport = { orders: [], leftOut: [] };
  for (const [orderNumber, lines] of byOrder) {
    const order = readOrder(orderNumber, lines, column);
    if (order) (isGuitarGear(order.title) ? report.orders : report.leftOut).push(order);
  }
  if (report.orders.length + report.leftOut.length === 0) throw new Error('There are no orders in this file.');
  return report;
}

function readOrder(orderNumber: string, lines: Cell[][], column: (row: Cell[], name: string) => Cell): EbayReportOrder | null {
  const items = lines.filter((line) => text(column(line, 'item title')));
  // An order of several items has a first line for the whole order, without a title.
  const whole = lines.find((line) => !text(column(line, 'item title')));
  const first = (name: string) => lines.map((line) => column(line, name)).find((cell) => text(cell) !== '');
  const amount = (name: string) => {
    const ofWhole = whole && money(column(whole, name));
    return ofWhole ?? round(items.reduce((sum, line) => sum + (money(column(line, name)) ?? 0), 0));
  };

  const soldOn = day(first('sale date'));
  if (items.length === 0 || !soldOn) return null;

  const quantity = items.reduce((sum, line) => sum + (Number(text(column(line, 'quantity'))) || 1), 0);
  const shipping = amount('shipping and handling');
  const taxInTotal = /^yes$/i.test(text(first('ebay collected tax and fees included in total')));
  const tax = taxInTotal ? amount('ebay collected tax') : 0;
  const hasTotal = lines.some((line) => money(column(line, 'total price')) !== null);
  const total = amount('total price');

  let price = amount('sold for');
  // "Sold For" is the price of one, which the total gives away.
  const forAll = round(price * quantity);
  if (items.length === 1 && quantity > 1 && hasTotal && total >= round(forAll + shipping + tax)) price = forAll;

  // eBay lowers the total when money goes back, and has no column that says so.
  const paid = round(price + shipping + tax);
  const refunded = hasTotal && paid > 0 && total < paid ? round((price + shipping) * (1 - total / paid)) : 0;

  const tracking = digits(first('tracking number'));
  return {
    orderNumber,
    title: items.map((line) => text(column(line, 'item title'))).join(' + '),
    quantity,
    soldOn,
    price,
    shipping,
    refunded,
    buyer: text(first('buyer username')) || null,
    buyerState: text(first('ship to state')) || null,
    itemNumber: items.length === 1 ? digits(column(items[0], 'item number')) : null,
    customLabel: items.length === 1 ? text(column(items[0], 'custom label')) || null : null,
    shipBy: day(first('ship by date')),
    shippedOn: day(first('shipped on date')),
    carrier: carrierOf(tracking, text(first('shipping service'))),
    tracking,
  };
}

/** Opens the file as eBay made it (CSV) or as Excel saved it. */
export async function readEbayReportFile(file: File): Promise<EbayReport> {
  const XLSX = await import('xlsx');
  const isCsv = /\.(csv|txt)$/i.test(file.name);
  // raw keeps a CSV's dates and numbers as eBay wrote them.
  const book = isCsv ? XLSX.read(await file.text(), { type: 'string', raw: true }) : XLSX.read(await file.arrayBuffer());
  const sheet = book.Sheets[book.SheetNames[0]];
  return readEbayReport(XLSX.utils.sheet_to_json<Cell[]>(sheet, { header: 1, raw: true, defval: '' }));
}
