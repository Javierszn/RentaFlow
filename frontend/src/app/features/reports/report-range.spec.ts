import { describe, expect, it } from 'vitest';
import { rangeForPreset } from './report-range';

describe('report ranges', () => {
  it('includes today and the six previous calendar days', () => {
    expect(rangeForPreset('week', '2026-01-03')).toEqual({ from: '2025-12-28', to: '2026-01-03' });
  });
  it('handles February in a leap year', () => {
    expect(rangeForPreset('lastMonth', '2028-03-10')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });
});

