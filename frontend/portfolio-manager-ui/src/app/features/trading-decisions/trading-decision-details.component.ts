import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { TradingDecisionRow } from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';

@Component({
  selector: 'app-trading-decision-details',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatIconModule, MatTooltipModule],
  templateUrl: './trading-decision-details.component.html',
  styleUrl: './trading-decision-details.component.scss',
})
export class TradingDecisionDetailsComponent {
  private readonly demo = inject(DemoModeStore);

  readonly row = input.required<TradingDecisionRow>();
  readonly closed = output<void>();

  protected money(value: number | null, currency: string | null = null): string {
    if (value === null) return '—';
    const amount = this.demo.maskValue(value).toLocaleString(undefined, {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
    return currency ? `${currency} ${amount}` : amount;
  }

  protected percent(value: number | null): string {
    return value === null ? '—' : `${this.demo.maskPercent(value).toFixed(2)}%`;
  }

  protected technicalLabel(row: TradingDecisionRow): string {
    const state = row.technicalEvidenceState ?? 'Unavailable';
    return state === 'Current' ? 'Current completed-session evidence'
      : state === 'Provisional' ? 'Provisional / not actionable'
      : state === 'Personal' ? 'User-entered personal levels'
      : state === 'Stale' ? 'Stale evidence'
      : 'No validated level available';
  }
}
