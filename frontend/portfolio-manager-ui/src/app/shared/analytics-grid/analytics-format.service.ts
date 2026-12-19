import { Injectable, inject } from '@angular/core';
import { DemoModeStore } from '../../core/store/demo-mode.store';

/** Single place where analytics amounts are formatted and masked (demo mode), shared by grids, cards and charts. */
@Injectable({ providedIn: 'root' })
export class AnalyticsFormatService {
  private readonly demoMode = inject(DemoModeStore);

  /** Blur mode redacts with CSS; fake mode replaces the numbers. */
  isBlurred(): boolean {
    return this.demoMode.isDemoMode() && this.demoMode.demoStyle() === 'blur';
  }

  isDemo(): boolean {
    return this.demoMode.isDemoMode();
  }

  private mask(kind: 'money' | 'pct', value: number): number {
    if (!this.demoMode.isDemoMode() || this.demoMode.demoStyle() !== 'fake') return value;
    return kind === 'money' ? this.demoMode.maskValue(value) : this.demoMode.maskPercent(value);
  }

  money(value: number, currency: string, signed = false): string {
    const masked = this.mask('money', value);
    try {
      return new Intl.NumberFormat('en-CA', {
        style: 'currency',
        currency,
        currencyDisplay: 'narrowSymbol',
        signDisplay: signed ? 'exceptZero' : 'auto',
      }).format(masked);
    } catch {
      return masked.toFixed(2);
    }
  }

  pct(value: number | null, digits = 2, signed = false): string {
    if (value === null) return 'N/A';
    const n = this.mask('pct', value);
    return `${signed && n > 0 ? '+' : ''}${n.toFixed(digits)}%`;
  }
}
