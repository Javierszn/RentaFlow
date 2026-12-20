import { PaymentMethod } from '../../core/api.models';

export const paymentMethods: ReadonlyArray<{ value: PaymentMethod; label: string }> = [
  { value: 'Transfer', label: 'Transferencia' },
  { value: 'Cash', label: 'Efectivo' },
  { value: 'Card', label: 'Tarjeta' },
  { value: 'Check', label: 'Cheque' },
];

export function paymentMethodLabel(value: PaymentMethod): string {
  return paymentMethods.find(method => method.value === value)?.label ?? value;
}

export function validPaymentAmount(amount: number | null, balance: number): amount is number {
  return amount !== null && amount > 0 && amount <= balance && Math.round(amount * 100) / 100 === amount;
}

