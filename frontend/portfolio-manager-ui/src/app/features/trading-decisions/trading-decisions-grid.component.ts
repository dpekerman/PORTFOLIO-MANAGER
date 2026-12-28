import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  TradingDecisionPlan,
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

type TradingDecisionSortDirection = 'asc' | 'desc';

export const TRADING_DECISIONS_GRID_ID = 'trading-decisions';

@Component({
  selector: 'app-trading-decisions-grid',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ...ROW_SELECTION,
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
  readonly sortChanged = output<{ key: TradingDecisionSortKey; direction: TradingDecisionSortDirection }>();

  protected readonly gridId = TRADING_DECISIONS_GRID_ID;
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

  protected triggerDistance(level: TradingDecisionTechnicalLevel | null | undefined): string {
    if (!level?.isDistanceComparable || level.distancePct === null) return '—';
    return `${this.demo.maskPercent(level.distancePct).toFixed(2)}%`;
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
      RiskPlanTarget: 'Risk Plan',
    } satisfies Record<TradingDecisionTechnicalLevel['kind'], string>)[kind];
  }

  protected provenanceLabel(value: string): string {
    return ({
      AppDecision: 'App Decision',
      CandidateAction: 'Candidate Action',
      ManualPlan: 'Manual Plan',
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
    this.rowSelected.emit(this.selectedRowKey() === row.rowKey ? null : row.rowKey);
  }

  protected rowKeyDown(event: KeyboardEvent, row: TradingDecisionRow): void {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    if ((event.target as HTMLElement).closest('button')) return;
    event.preventDefault();
    this.toggle(row);
  }
}
