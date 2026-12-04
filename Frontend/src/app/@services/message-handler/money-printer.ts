const money_formatter = new Intl.NumberFormat('fa-IR');

/// The hezar-toman twin (Docs/35): only the admin users-list balance column
/// uses it for readability; every other money surface is 1:1 Toman.
const hezar_formatter = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 0 });

/// Amounts are Toman on the wire (Docs/35): the number is printed 1:1 —
/// never scaled here.
export function printMoney(money?: number) {
  const value = Number.isFinite(money) ? money! : 0;

  return money_formatter.format(value);
}

export function printHezarToman(money?: number) {
  const value = Number.isFinite(money) ? money! : 0;

  return hezar_formatter.format(value / 1000);
}
