import { HttpResponse } from '@angular/common/http';
import { Pipe, PipeTransform } from '@angular/core';

const zone = 'America/Mexico_City';
const mxn = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' });
const localDate = new Intl.DateTimeFormat('es-MX', { timeZone: zone, day: 'numeric', month: 'short', year: 'numeric' });
const localDateTime = new Intl.DateTimeFormat('es-MX', { timeZone: zone, dateStyle: 'medium', timeStyle: 'short' });
const monthName = new Intl.DateTimeFormat('es-MX', { month: 'long', year: 'numeric', timeZone: 'UTC' });

@Pipe({ name: 'mxn' })
export class MxnPipe implements PipeTransform {
  transform(amount: number): string { return mxn.format(amount); }
}
@Pipe({ name: 'localDate' })
export class LocalDatePipe implements PipeTransform {
  transform(value: string | null, withTime = false): string {
    if (!value) return '—';
    return (withTime ? localDateTime : localDate).format(new Date(value.length === 10 ? value + 'T12:00:00Z' : value));
  }
}
@Pipe({ name: 'period' })
export class PeriodPipe implements PipeTransform {
  transform(value: string): string {
    const label = monthName.format(new Date(value + '-01T12:00:00Z'));
    return label.charAt(0).toLocaleUpperCase('es-MX') + label.slice(1);
  }
}

export function mexicoToday(): string {
  return new Intl.DateTimeFormat('sv-SE', { timeZone: zone, dateStyle: 'short' }).format(new Date());
}

export function daysUntil(value: string, from = mexicoToday()): number {
  return Math.round((Date.parse(value) - Date.parse(from)) / 86_400_000);
}

export function download(response: HttpResponse<Blob>, fallback: string): void {
  if (!response.body) return;
  const header = response.headers.get('Content-Disposition') ?? '';
  let name = /filename="?([^";]+)"?/i.exec(header)?.[1] ?? fallback;
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header)?.[1];
  if (encoded) {
    try { name = decodeURIComponent(encoded); } catch { /* Use the plain filename. */ }
  }
  const url = URL.createObjectURL(response.body);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = name.trim().replace(/[\\/\u0000-\u001f\u007f]/g, '_') || fallback;
  document.body.append(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

