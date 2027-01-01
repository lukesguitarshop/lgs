import { describe, expect, it } from 'vitest';
import { isGuitarGear, keptOf, readEbayReport, readEbayReportFile, type Cell } from './orders';

const HEADER = [
  'Sales Record Number', 'Order Number', 'Buyer Username', 'Buyer Name', 'Ship To Address 1', 'Ship To State', 'Item Number',
  'Item Title', 'Custom Label', 'Quantity', 'Sold For', 'Shipping And Handling', 'eBay Collected Tax', 'Total Price',
  'eBay Collected Tax and Fees Included in Total', 'Sale Date', 'Ship By Date', 'Shipped On Date', 'Shipping Service', 'Tracking Number',
];
const GUITAR = 'PRS SE Standard 24 2019 - Translucent Blue';

const line = (over: Record<string, Cell> = {}): Cell[] => {
  const values: Record<string, Cell> = {
    'Sales Record Number': '131', 'Order Number': '16-00000-00001', 'Buyer Username': 'buyer1', 'Buyer Name': 'Pat Example',
    'Ship To Address 1': '1 Example St', 'Ship To State': 'NY', 'Item Number': '147000000001', 'Item Title': GUITAR,
    'Custom Label': '6af73800ca3db6b2d8da6f22', Quantity: '1', 'Sold For': '$549.00', 'Shipping And Handling': '$0.00',
    'eBay Collected Tax': '$43.92', 'Total Price': '$592.92', 'eBay Collected Tax and Fees Included in Total': 'Yes',
    'Sale Date': 'Dec-12-26', 'Ship By Date': 'Dec-16-26', 'Shipped On Date': 'Dec-14-26', 'Shipping Service': 'USPS Ground Advantage',
    'Tracking Number': '1Z0000000000000001', ...over,
  };
  return HEADER.map((name) => values[name]);
};
// eBay's own file starts with a line of commas, has an empty line under the names, and ends with a count.
const report = (...lines: Cell[][]) => readEbayReport([[], HEADER, HEADER.map(() => ''), ...lines, [], ['1', 'record(s) downloaded']]);

describe('readEbayReport', () => {
  it('reads an order, and takes nothing that says who or where the buyer is', () => {
    const { orders } = report(line());
    expect(orders).toEqual([
      {
        orderNumber: '16-00000-00001', title: GUITAR, quantity: 1, soldOn: '2026-12-12', price: 549, shipping: 0, refunded: 0,
        buyer: 'buyer1', buyerState: 'NY', itemNumber: '147000000001', customLabel: '6af73800ca3db6b2d8da6f22',
        shipBy: '2026-12-16', shippedOn: '2026-12-14', carrier: 'UPS', tracking: '1Z0000000000000001',
      },
    ]);
    expect(JSON.stringify(orders)).not.toMatch(/Pat Example|Example St/);
  });

  it('sees a full refund in a total of zero', () => {
    const [order] = report(line({ 'Total Price': '$0.00' })).orders;
    expect(order.refunded).toBe(549);
    expect(keptOf(order)).toBe(0);
  });

  it('works out what was kept as a restocking fee', () => {
    const [order] = report(line({ 'Sold For': '$1,099.00', 'eBay Collected Tax': '$71.44', 'Total Price': '$175.57' })).orders;
    expect(keptOf(order)).toBe(164.85);
  });

  it('leaves tax out when eBay did not add it to the total', () => {
    const [order] = report(
      line({ 'Total Price': '$549.00', 'eBay Collected Tax and Fees Included in Total': 'No' }),
    ).orders;
    expect(order.refunded).toBe(0);
  });

  it('multiplies the price of several alike', () => {
    const [order] = report(line({ Quantity: '2', 'Sold For': '$100.00', 'eBay Collected Tax': '$0.00', 'Total Price': '$200.00' })).orders;
    expect(order).toMatchObject({ quantity: 2, price: 200, refunded: 0 });
  });

  it('joins an order of several items into one', () => {
    const { orders } = report(
      line({ 'Item Title': '', 'Item Number': '', 'Custom Label': '', Quantity: '2', 'Sold For': '$700.00', 'eBay Collected Tax': '$0.00', 'Total Price': '$700.00' }),
      line({ 'Sold For': '$600.00', 'eBay Collected Tax': '', 'Total Price': '' }),
      line({ 'Item Title': 'Gator Gig Bag', 'Sold For': '$100.00', 'eBay Collected Tax': '', 'Total Price': '' }),
    );
    expect(orders).toHaveLength(1);
    expect(orders[0]).toMatchObject({ title: `${GUITAR} + Gator Gig Bag`, quantity: 2, price: 700, refunded: 0, itemNumber: null });
  });

  it('reads the numbers Excel makes of dates and prices, and drops a tracking number it has rounded', () => {
    const [order] = report(
      line({ 'Sold For': 549, 'eBay Collected Tax': 43.92, 'Total Price': 592.92, 'Sale Date': 46368, 'Item Number': 147000000001, 'Tracking Number': 9.400108106244297e21 }),
    ).orders;
    expect(order).toMatchObject({ price: 549, refunded: 0, soldOn: '2026-12-12', itemNumber: '147000000001', tracking: null });
  });

  it('says so when it is some other file', () => {
    expect(() => readEbayReport([['Guitar', 'Purchase Price'], ['Ibanez', '$130']])).toThrow(/not eBay’s Orders report/);
    expect(() => report()).toThrow(/no orders/);
  });

  it('opens the CSV as eBay writes it', async () => {
    const csv = [HEADER, line({ 'Sold For': '"$1,099.00"', 'eBay Collected Tax': '$0.00', 'Total Price': '"$1,099.00"' })].map((r) => r.join(',')).join('\r\n');
    const { orders } = await readEbayReportFile(new File([csv], 'eBay-OrdersReport.csv'));
    expect(orders[0]).toMatchObject({ price: 1099, soldOn: '2026-12-12', itemNumber: '147000000001' });
  });
});

describe('isGuitarGear', () => {
  it.each([
    GUITAR, 'Jackson American Series Virtuoso Satin Black 2023', 'SKB 1SKB-56 Deluxe Les Paul Guitar Hard Case with TSA Latches',
    'Kiesel Gig Bag/Soft Case for Delos, Kyber, Aries', 'Martin Custom D Classic Mahogany Dreadnought 2009', 'Boss DS-1 Distortion Pedal',
  ])('keeps %s', (title) => expect(isGuitarGear(title)).toBe(true));

  it.each([
    'Mint Condition Canon EF 70-200mm f/2.8L IS III USM Camera Lens with Accessories',
    'Vintage Columbus Blue Jackets Labatt Blue Beer Hockey Poster/Sign 18x12 Rare',
    'MSI GeForce RTX 4070 12Gb Ventus 3X Black OC Graphics Card',
  ])('leaves out %s', (title) => expect(isGuitarGear(title)).toBe(false));
});
