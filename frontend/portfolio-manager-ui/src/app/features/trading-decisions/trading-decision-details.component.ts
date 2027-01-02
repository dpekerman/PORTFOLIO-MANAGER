import { DatePipe } from '@angular/common';
import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { TradingDecisionRow } from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { PortfolioStore } from '../../core/store/portfolio.store';

@Component({
  selector: 'app-trading-decision-details',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatIconModule, MatTooltipModule],
  templateUrl: './trading-decision-details.component.html',
  styleUrl: './trading-decision-details.component.scss',
})
export class TradingDecisionDetailsComponent {
  private readonly demo = inject(DemoModeStore);
  private readonly portfolio = inject(PortfolioStore);

  readonly row = input.required<TradingDecisionRow>();
  readonly focusPosition = input(false);
  readonly closed = output<void>();

  /** Open lots of this listing, read from the same portfolio data the Portfolio page uses. */
  protected readonly holdings = computed(() => {
    const symbol = this.row().symbol.toUpperCase();
    return this.portfolio
      .summaries()
      .map((summary) => summary.item)
      .filter((item) => item.symbol.toUpperCase() === symbol
        && !item.isManual && item.transactionType !== 'CLOSE' && item.shares > 0);
  });
  private readonly positionSection = viewChild<ElementRef<HTMLElement>>('position');

  constructor() {
    afterRenderEffect(() => {
      const section = this.positionSection()?.nativeElement;
      if (!this.focusPosition() || !section) return;
      section.scrollIntoView({ block: 'nearest' });
      section.focus({ preventScroll: true });
    });
  }

  protected shares(value: number): string {
    return this.demo.maskValue(value).toLocaleString(undefined, { maximumFractionDigits: 4 });
  }

  protected historicalHighLabel(coverage: string): string {
    return coverage === 'FullProviderListingHistory'
      ? 'Highest adjusted daily close (full listing history)'
      : coverage === 'PartialProviderHistory'
        ? 'Highest adjusted daily close (available history)'
        : 'Highest adjusted daily close (unavailable)';
  }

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
    return state === 'Current' ? 'Current completed session evidence'
      : state === 'Provisional' ? 'Provisional / not actionable'
      : state === 'Personal' ? 'User-entered personal levels'
      : state === 'Stale' ? 'Stale evidence'
      : 'No validated level available';
  }

  protected displayLevels(row: TradingDecisionRow): TradingDecisionRow['technicalLevels'] {
    return (row.technicalLevels ?? []).filter(
      (level, index, levels) =>
        levels.findIndex(
          (candidate) =>
            candidate.kind === level.kind &&
            candidate.anchorPrice === level.anchorPrice &&
            candidate.currency === level.currency,
        ) === index,
    );
  }

  protected duplicateSources(
    row: TradingDecisionRow,
    level: NonNullable<TradingDecisionRow['technicalLevels']>[number],
  ): string[] {
    return [
      ...new Set(
        (row.technicalLevels ?? [])
          .filter(
            (candidate) =>
              candidate.kind === level.kind &&
              candidate.anchorPrice === level.anchorPrice &&
              candidate.currency === level.currency,
          )
          .map((candidate) => candidate.source),
      ),
    ];
  }

  protected evidenceType(kind: NonNullable<TradingDecisionRow['technicalLevels']>[number]['kind']): string {
    return ({
      BuyZone: 'Buy zone',
      RetestZone: 'Retest zone',
      Support: 'Support',
      BreakoutReclaim: 'Breakout / reclaim',
      ResistanceTarget: 'Resistance',
      Invalidation: 'Invalidation',
      PersonalEntry: 'My entry',
      PersonalTarget: 'My target',
      PersonalInvalidation: 'My stop',
      CapturedThesis: 'Captured level',
      RiskPlanTarget: 'Saved Risk Plan target',
    } satisfies Record<NonNullable<TradingDecisionRow['technicalLevels']>[number]['kind'], string>)[kind];
  }

  protected classificationLabel(
    value: NonNullable<TradingDecisionRow['technicalLevels']>[number]['classification'],
  ): string {
    return ({
      VerifiedStructural: 'Verified Structural',
      ProvisionalHypothesis: 'Provisional',
      UserEnteredPersonal: 'Personal',
      Unavailable: 'Unavailable',
      CapturedThesis: 'Captured Thesis',
      RiskPlan: 'Saved risk',
    } satisfies Record<
      NonNullable<TradingDecisionRow['technicalLevels']>[number]['classification'],
      string
    >)[value];
  }

  protected identityStatusLabel(value: string): string {
    return value === 'NeedsUserInput' ? 'Needs User Input' : value;
  }

  protected confirmationElapsedMinutes(
    value: NonNullable<TradingDecisionRow['intradayConfirmation']>,
  ): number | null {
    if (!value.firstProviderObservationUtc || !value.latestProviderObservationUtc) return null;
    const elapsed =
      new Date(value.latestProviderObservationUtc).getTime()
      - new Date(value.firstProviderObservationUtc).getTime();
    return Math.max(0, Math.round(elapsed / 60_000));
  }

  protected provenanceLabel(value: string): string {
    return ({
      AppDecision: 'App Decision',
      CandidateAction: 'Candidate Action',
      AppAdvisory: 'App Advisory',
      ManualPlan: 'Manual Plan',
      PortfolioHolding: 'Portfolio FINAL ACTION',
      WatchlistFinalAction: 'Watchlist FINAL ACTION',
    } as Record<string, string>)[value] ?? value;
  }

  protected isProvenance(value: string | null): boolean {
    return value !== null && /evaluated on|evidence as of/i.test(value);
  }
}
