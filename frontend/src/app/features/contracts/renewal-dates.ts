function iso(date: Date): string { return date.toISOString().slice(0, 10); }

export function dateAfter(date: string): string {
  const day = new Date(date);
  day.setUTCDate(day.getUTCDate() + 1);
  return iso(day);
}

export function suggestedRenewalEnd(start: string): string {
  const end = new Date(start);
  const day = end.getUTCDate();
  end.setUTCFullYear(end.getUTCFullYear() + 1);
  if (end.getUTCDate() !== day) end.setUTCDate(0);
  end.setUTCDate(end.getUTCDate() - 1);
  return iso(end);
}

