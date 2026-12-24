import { describe, expect, test } from 'vitest';
import { addressLines, needsFinanceCheck, reverbStatus, type ReverbOrder } from './reverb-orders';

const address = {
  fullName: 'Some Buyer',
  line1: '140 Main Street',
  line2: null,
  city: 'Chicago',
  state: 'IL',
  postalCode: '62025',
  country: 'US',
  phone: '1234567890',
};

describe('addressLines', () => {
  test('reads like a label, without blank lines or a US country line', () => {
    expect(addressLines(address)).toEqual(['Some Buyer', '140 Main Street', 'Chicago, IL 62025']);
  });

  test('keeps the second line and a foreign country', () => {
    expect(addressLines({ ...address, line2: 'Apt 4', state: '', city: 'Berlin', country: 'DE' })).toEqual([
      'Some Buyer',
      '140 Main Street',
      'Apt 4',
      'Berlin, 62025',
      'DE',
    ]);
  });
});

test('an unknown status is shown rather than hidden', () => {
  expect(reverbStatus('partially_refunded')).toEqual({ label: 'partially refunded', tone: 'waiting' });
});

test('a cancelled order still in Finances asks for a check', () => {
  const order = { status: 'cancelled', transactionId: 't1' } as ReverbOrder;
  expect(needsFinanceCheck(order)).toBe(true);
  expect(needsFinanceCheck({ ...order, transactionId: null })).toBe(false);
  expect(needsFinanceCheck({ ...order, status: 'shipped' })).toBe(false);
});
