export const maxAmount = 9_999_999_999_999.99;

export function isPositiveAmount(amount: number | null): amount is number {
  return amount !== null && amount > 0 && amount <= maxAmount && Math.round(amount * 100) / 100 === amount;
}

