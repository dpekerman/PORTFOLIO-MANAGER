import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  TradingDecisionPlan,
  TradingDecisionPlanIntent,
  TradingDecisionTechnicalLevel,
  TradingDecisionRow,
  TradingDecisionSortKey,
} from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { GridColumnStore } from '../../core/store/grid-column.store';
import { GridColumnButtonComponent } from '../../shared/column-config-dialog/grid-column-btn.component';
import { MobileTableControlsComponent } from '../../shared/responsive-table/mobile-table-controls.component';
import { ResponsiveTableDirective } from '../../shared/responsive-table/responsive-table.directive';
import { ROW_SELECTION } from '../../shared/row-selection/row-selection.directive';
import { TradingDecisionDetailsComponent } from './trading-decision-details.component';
import { SwingClosePositionService } from '../../core/services/swing-close-position.service';
import { statusKind, statusLabel, statusTooltip } from './trading-decision-status';

type TradingDecisionSortDirection = 'asc' | 'desc';

export const TRADING_DECISIONS_GRID_ID = 'trading-decisions';

@Component({
  selector: 'app-trading-decisions-grid',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ...ROW_SELECTION,
    DatePipe,
    MatButtonModule,
    MatIconModule,
    MatSortModule,
    MatTableModule,
    MatTooltipModule,
    GridColumnButtonComponent,
    MobileTableControlsComponent,
    ResponsiveTableDirective,
    TradingDecisionDetailsComponent,
  ],
  templateUrl: './trading-decisions-grid.component.html',
  styleUrl: './trading-decisions-grid.component.scss',
})
export class TradingDecisionsGridComponent {
  private readonly demo = inject(DemoModeStore);
  private readonly gridColumns = inject(GridColumnStore);
  private readonly closePositions = inject(SwingClosePositionService);

  readonly rows = input.required<TradingDecisionRow[]>();
  readonly selectedRowKey = input<string | null>(null);
  readonly sortKey = input<TradingDecisionSortKey>('default');
  readonly sortDirection = input<TradingDecisionSortDirection>('asc');
  readonly emptyMessage = input('No Trading Decisions match the current filters.');
  readonly rowSelected = output<string | null>();
  readonly removeToday = output<string>();
  readonly manualPlanEdit = output<TradingDecisionPlan>();
  readonly manualPlanArchive = output<TradingDecisionPlan>();
  readonly manualPlanSet = output<TradingDecisionRow>();
  readonly openTradeWorkflow = output<TradingDecisionRow>();
  readonly openRiskWorkflow = output<TradingDecisionRow>();
  readonly closePositionWorkflow = output<TradingDecisionRow>();
  readonly sortChanged = output<{ key: TradingDecisionSortKey; direction: TradingDecisionSortDirection }>();

  protected readonly gridId = TRADING_DECISIONS_GRID_ID;
  protected readonly positionRowKey = signal<string | null>(null);
  protected readonly columns = computed(() =>
    this.gridColumns.getResponsiveColumnKeys(TRADING_DECISIONS_GRID_ID)(),
  );
  protected money(value: number | null): string {
    if (value === null) return '—';
    return this.demo.maskValue(value).toLocaleString(undefined, {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
  }

  protected percent(value: number | null): string {
    if (value === null) return '—';
    return `${this.demo.maskPercent(value).toFixed(2)}%`;
  }

  protected levelValue(level: TradingDecisionTechnicalLevel | null | undefined): string {
    if (!level) return '—';
    const lower = level.lowerPrice;
    const upper = level.upperPrice;
    if (lower !== null && upper !== null && lower !== upper)
      return `${this.money(lower)}–${this.money(upper)}`;
    return this.money(level.anchorPrice);
  }

  protected triggerDistance(
    row: TradingDecisionRow,
    level: TradingDecisionTechnicalLevel | null | undefined,
  ): string {
    if (!this.canDisplayDistance(row, level)) return '—';
    const rounded = Math.abs(this.demo.maskPercent(level.distancePct)) < 0.005
      ? 0
      : this.demo.maskPercent(level.distancePct);
    return `${rounded > 0 ? '+' : ''}${rounded.toFixed(2)}%`;
  }

  protected distanceTone(
    row: TradingDecisionRow,
    level: TradingDecisionTechnicalLevel | null | undefined,
  ): 'positive' | 'negative' | 'neutral' {
    if (!this.canDisplayDistance(row, level)) return 'neutral';
    const value = this.demo.maskPercent(level.distancePct);
    if (Math.abs(value) < 0.005) return 'neutral';
    return value > 0 ? 'positive' : 'negative';
  }

  private canDisplayDistance(
    row: TradingDecisionRow,
    level: TradingDecisionTechnicalLevel | null | undefined,
  ): level is TradingDecisionTechnicalLevel & { distancePct: number } {
    return !!level?.isDistanceComparable
      && level.distancePct !== null
      && row.quote.freshness !== 'Stale'
      && row.quote.freshness !== 'Unavailable';
  }

  protected secondarySupport(row: TradingDecisionRow): TradingDecisionTechnicalLevel | null {
    const primary = row.primaryTechnicalLevel;
    if (!primary || primary.kind === 'Support') return null;
    return (row.technicalLevels ?? []).find((level) =>
      level.kind === 'Support'
      && level.isDistanceComparable
      && level.classification !== 'ProvisionalHypothesis'
      && level.levelKey !== primary.levelKey,
    ) ?? null;
  }

  protected myLevelLabel(
    row: TradingDecisionRow,
    level: TradingDecisionTechnicalLevel,
  ): string {
    if (level.kind === 'RiskPlanTarget') return 'Risk Plan target';
    if (level.kind === 'PersonalTarget') return 'Saved personal target';
    if (level.kind !== 'PersonalEntry') return this.evidenceType(level.kind);
    const intent = row.manualPlans?.[0]?.intent;
    return ({
      BUY: 'My buy price',
      ADD: 'My add price',
      SELL: 'My sell price',
      TRIM: 'My trim price',
      WATCH: 'My watch price',
      PROTECT: 'My execution level',
    } as Record<TradingDecisionPlanIntent, string>)[intent ?? 'WATCH'];
  }

  protected hasReviewAction(row: TradingDecisionRow): boolean {
    return row.actionProvenance !== 'ManualPlan'
      || row.owned
      || !!row.primaryTechnicalLevel
      || row.details.savedRisk.length > 0;
  }

  protected canHide(row: TradingDecisionRow): boolean {
    return row.source !== 'ManualPlan' && row.appAction !== 'No app recommendation';
  }

  /** Position Details and Close Position follow actual open lots, whatever the recommendation is. */
  protected hasPosition(row: TradingDecisionRow): boolean {
    return this.closePositions.hasEligibleLotForSymbol(row.symbol);
  }

  protected showPosition(row: TradingDecisionRow): void {
    this.positionRowKey.set(row.rowKey);
    if (this.selectedRowKey() !== row.rowKey) this.rowSelected.emit(row.rowKey);
  }

  protected conditionTooltip(row: TradingDecisionRow): string {
    const technical = row.technicalWatchNextCondition;
    return row.manualPlans?.length && technical && technical !== row.shortNextCondition
      ? `Technical: ${technical}`
      : '';
  }

  protected readonly statusLabel = statusLabel;
  protected readonly statusKind = statusKind;
  protected readonly statusTooltip = statusTooltip;

  protected isTrimOrProtect(action: string): boolean {
    return /TRIM|PROTECT/i.test(action);
  }

  protected evidenceType(kind: TradingDecisionTechnicalLevel['kind']): string {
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
      RiskPlanTarget: 'Risk Plan target',
    } satisfies Record<TradingDecisionTechnicalLevel['kind'], string>)[kind];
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

  protected levelDistance(level: TradingDecisionTechnicalLevel | null | undefined): string {
    if (!level || !level.isDistanceComparable) return level?.distanceUnavailableReason ?? '';
    const pct = level.distancePct === null ? '' : `${this.demo.maskPercent(level.distancePct).toFixed(1)}%`;
    const atr = level.distanceAtr === null ? '' : ` · ${level.distanceAtr.toFixed(2)} ATR`;
    return `${pct}${atr}`.trim();
  }

  protected onSort(sort: Sort): void {
    const key = sort.active as TradingDecisionSortKey;
    this.sortChanged.emit({ key, direction: sort.direction === 'desc' ? 'desc' : 'asc' });
  }

  protected toggle(row: TradingDecisionRow): void {
    this.positionRowKey.set(null);
    this.rowSelected.emit(this.selectedRowKey() === row.rowKey ? null : row.rowKey);
  }

  protected rowKeyDown(event: KeyboardEvent, row: TradingDecisionRow): void {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    if ((event.target as HTMLElement).closest('button')) return;
    event.preventDefault();
    this.toggle(row);
  }
}
