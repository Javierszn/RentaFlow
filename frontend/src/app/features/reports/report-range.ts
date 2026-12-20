export type ReportPreset = 'today' | 'yesterday' | 'week' | 'month' | 'lastMonth' | 'custom' | 'all';
export interface ReportRange { from: string; to: string }

export function rangeForPreset(preset: Exclude<ReportPreset, 'custom'>, today: string): ReportRange {
  const date = new Date(today + 'T00:00:00Z');
  const year = date.getUTCFullYear();
  const month = date.getUTCMonth();
  const iso = (day: Date) => day.toISOString().slice(0, 10);
  const priorDay = (days: number) => iso(new Date(Date.UTC(year, month, date.getUTCDate() - days)));
  const monthDay = (offset: number, day: number) => iso(new Date(Date.UTC(year, month + offset, day)));

  switch (preset) {
    case 'today': return { from: today, to: today };
    case 'yesterday': return { from: priorDay(1), to: priorDay(1) };
    case 'week': return { from: priorDay(6), to: today };
    case 'month': return { from: monthDay(0, 1), to: monthDay(1, 0) };
    case 'lastMonth': return { from: monthDay(-1, 1), to: monthDay(0, 0) };
    case 'all': return { from: '', to: '' };
  }
}

