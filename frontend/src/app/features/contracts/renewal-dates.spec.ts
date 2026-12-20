import { describe, expect, it } from 'vitest';
import { dateAfter, suggestedRenewalEnd } from './renewal-dates';

describe('fechas de renovación', () => {
  it('sugiere un año con fechas de vigencia inclusivas', () => {
    expect(dateAfter('2026-12-31')).toBe('2027-01-01');
    expect(suggestedRenewalEnd('2027-01-01')).toBe('2027-12-31');
  });

  it('ajusta el aniversario cuando el inicio es bisiesto', () => {
    expect(dateAfter('2028-02-28')).toBe('2028-02-29');
    expect(suggestedRenewalEnd('2028-02-29')).toBe('2029-02-27');
  });
});

