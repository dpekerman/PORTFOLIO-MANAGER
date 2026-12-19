import { describe, expect, it } from 'vitest';
import { signalTypeHue } from './signal-type-color';

describe('signalTypeHue', () => {
  const catalog = [
    { key: 'PRIORITY_CANDIDATE' },
    { key: 'FA:STARTER ENTRY' },
    { key: 'FA:CUT LOSS / EXIT' },
    { key: 'TE:RSI_BULLISH_DIVERGENCE' },
  ];

  it('assigns a distinct, stable color to each catalog signal type', () => {
    const hues = catalog.map((type) => signalTypeHue(type.key, catalog));

    expect(new Set(hues).size).toBe(catalog.length);
    expect(catalog.map((type) => signalTypeHue(type.key, catalog))).toEqual(hues);
  });

  it('always colors Starter Entry green, including legacy key formats', () => {
    expect(signalTypeHue('FA:STARTER ENTRY', catalog)).toBe(140);
    expect(signalTypeHue('FINAL_ACTION:STARTER ENTRY', catalog)).toBe(140);
    expect(signalTypeHue('STARTER ENTRY', catalog)).toBe(140);
  });

  it('stably colors historical types that are absent from the current catalog', () => {
    expect(signalTypeHue('LEGACY:SMA_CROSS', catalog)).toBe(
      signalTypeHue('LEGACY:SMA_CROSS', catalog),
    );
    expect(signalTypeHue('LEGACY:SMA_CROSS', catalog)).toBeGreaterThanOrEqual(0);
    expect(signalTypeHue('LEGACY:SMA_CROSS', catalog)).toBeLessThan(360);
  });
});
