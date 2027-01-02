import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AutomationStore } from '../../../../../core/store/automation.store';
import { RsiDivergenceStore } from '../../../../../core/store/rsi-divergence.store';
import { rsiDivergenceSkipReason } from '../../../../../core/models/rsi-divergence.models';
import { SymbolDataIssuesStore } from '../../../../../core/store/symbol-data-issues.store';
import { automationStatusClass, valueScreenerStatusLabel } from '../automation-status';

/** Step-by-step timeline of the most recent automation run. */
@Component({
  selector: 'app-automation-last-run-card',
  templateUrl: './automation-last-run-card.component.html',
  styleUrl: './automation-last-run-card.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatIconModule, MatTooltipModule],
})
export class AutomationLastRunCardComponent {
  protected readonly automationState = inject(AutomationStore);
  protected readonly issues = inject(SymbolDataIssuesStore);
  protected readonly rsiDivergence = inject(RsiDivergenceStore);
  protected readonly rsiReason = rsiDivergenceSkipReason;

  /** Reads the last RSI divergence pass once when the card appears. */
  private readonly loadRsiStatus = effect(() => untracked(() => this.rsiDivergence.loadStatus()));
  protected readonly statusClass = automationStatusClass;
  protected readonly valueScreenerLabel = valueScreenerStatusLabel;

  /** Awaiting-data symbols the user has not chosen to stop being warned about. */
  protected readonly visibleAwaiting = computed(() => {
    const muted = new Set(this.issues.dismissed().map((i) => i.symbol));
    return (this.automationState.awaitingData()?.symbols ?? []).filter((s) => !muted.has(s));
  });

  /** Loads on init and again whenever a retry finishes, so the issue log shows what the retry just recorded. */
  private readonly reloadIssues = effect(() => {
    if (!this.automationState.retryingAwaitingData()) untracked(() => this.issues.load());
  });
  protected issueId(symbol: string): number | null {
    return this.issues.active().find((i) => i.symbol === symbol)?.id ?? null;
  }

  protected issueReason(symbol: string): string {
    return this.issues.active().find((i) => i.symbol === symbol)?.reason ?? '';
  }

  protected dismiss(symbol: string): void {
    const id = this.issueId(symbol);
    if (id !== null) this.issues.dismiss(id);
  }
}
