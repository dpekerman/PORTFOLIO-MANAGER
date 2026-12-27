import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import {
  TradingDecisionFilter,
  TradingDecisionSummary,
} from '../../core/models/portfolio.models';

@Component({
  selector: 'app-trading-decision-summary-cards',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatIconModule],
  templateUrl: './trading-decision-summary-cards.component.html',
  styleUrl: './trading-decision-summary-cards.component.scss',
})
export class TradingDecisionSummaryCardsComponent {
  readonly summary = input.required<TradingDecisionSummary>();
  readonly selected = input<TradingDecisionFilter>('All');
  readonly selectedChanged = output<TradingDecisionFilter>();

  protected select(filter: TradingDecisionFilter): void {
    this.selectedChanged.emit(filter);
  }
}
