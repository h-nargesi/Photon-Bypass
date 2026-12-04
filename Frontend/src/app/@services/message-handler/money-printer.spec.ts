import { printHezarToman, printMoney } from './money-printer';

describe('printMoney', () => {
  const fa = new Intl.NumberFormat('fa-IR');

  it('formats the Toman value 1:1 in Persian digits', () => {
    // amounts are Toman on the wire (Docs/35) — no scaling
    expect(printMoney(2)).toBe(fa.format(2));
    expect(printMoney(230000)).toBe(fa.format(230000));
  });

  it('formats decimals exactly', () => {
    expect(printMoney(1.5)).toBe(fa.format(1.5));
  });

  it('keeps negative balances signed', () => {
    expect(printMoney(-2)).toBe(fa.format(-2));
    expect(printMoney(-300000)).toBe(fa.format(-300000));
  });

  it('renders zero for undefined and NaN instead of throwing', () => {
    expect(printMoney(undefined)).toBe(fa.format(0));
    expect(printMoney(Number.NaN)).toBe(fa.format(0));
  });

  it('renders zero for zero', () => {
    expect(printMoney(0)).toBe(fa.format(0));
  });
});

describe('printHezarToman', () => {
  const fa = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 0 });

  it('divides the Toman value by 1000 for the users-list column (Docs/35)', () => {
    expect(printHezarToman(230000)).toBe(fa.format(230));
    expect(printHezarToman(1000)).toBe(fa.format(1));
  });

  it('rounds to whole thousands', () => {
    expect(printHezarToman(123456)).toBe(fa.format(123));
    expect(printHezarToman(499)).toBe(fa.format(0));
  });

  it('keeps negative balances signed', () => {
    expect(printHezarToman(-3000000)).toBe(fa.format(-3000));
  });

  it('renders zero for undefined and NaN instead of throwing', () => {
    expect(printHezarToman(undefined)).toBe(fa.format(0));
    expect(printHezarToman(Number.NaN)).toBe(fa.format(0));
  });

  it('renders zero for zero', () => {
    expect(printHezarToman(0)).toBe(fa.format(0));
  });
});
