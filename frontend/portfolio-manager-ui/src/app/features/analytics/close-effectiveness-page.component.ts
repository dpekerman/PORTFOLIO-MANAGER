import { ChangeDetectionStrategy, Component, OnInit, computed, inject, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { CloseDecisionBreakdownRow, CloseDecisionRow } from '../../core/models/portfolio.models';
import { finalActionReasonLabel, unavailableReasonLabel } from '../../core/close-decision-logic';
import { CloseDecisionStore } from '../../core/store/close-decision.store';
import { AnalyticsFormatService } from '../../shared/analytics-grid/analytics-format.service';
import { AnalyticsGridComponent, GridFooter } from '../../shared/analytics-grid/analytics-grid.component';
import { GridColumn, sumByCurrency } from '../../shared/analytics-grid/analytics-grid-logic';
import { torontoDateString } from '../transactions/transactions-logic';
import { AnalyticsDateFieldComponent } from './analytics-date-field.component';
import { AnalyticsBarChartComponent, ChartSegmentClick } from './analytics-bar-chart.component';
import { buildCloseOutcomeChart } from './analytics-charts';
import { AnalyticsDetailsDialogComponent } from './analytics-details-dialog.component';
import { closeDecisionDetails } from './analytics-details';

/**
 * Analytics → Close Decision Effectiveness: was each sale favorable relative to later prices? Price-only and
 * hypothetical, never a realized result. Reuses the #3 effectiveness service and store unchanged.
 */
@Component({
  selector: 'app-close-effectiveness-page',
  templateUrl: './close-effectiveness-page.component.html',
  styleUrl: './analytics-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Own instance so the latest-session default never alters the Transactions -> Analytics view that shares the root store.
  providers: [CloseDecisionStore],
  imports: [
    AnalyticsBarChartComponent,
    AnalyticsDateFieldComponent,
    AnalyticsGridComponent,
    MatButtonModule,
    MatButtonToggleModule,
    MatExpansionModule,
    MatFormFieldModule,
  ],
})
export class CloseEffectivenessPageComponent implements OnInit {
  protected readonly store = inject(CloseDecisionStore);
  protected readonly fmt = inject(AnalyticsFormatService);
  private readonly dialog = inject(MatDialog);
  protected readonly today = torontoDateString();
  private readonly detailGrid = viewChild<AnalyticsGridComponent<CloseDecisionRow>>('detailGrid');

  protected readonly data = this.store.data;

  ngOnInit(): void {
    this.store.useLatestSession(this.today);
    this.store.load();
  }

  // ── Summary-by-group grid ────────────────────────────────────────────────────────────────────────────────────
  protected readonly breakdownColumns = computed<GridColumn<CloseDecisionBreakdownRow>[]>(() => [
    {
      key: 'key',
      label: this.store.query().groupBy === 'Role' ? 'Role' : 'Closing Decision Source',
      kind: 'text',
      value: (r) => r.key,
    },
    { key: 'totalCloses', label: 'Closes', kind: 'int', value: (r) => r.totalCloses },
    { key: 'eligibleCount', label: 'Eligible', kind: 'int', value: (r) => r.eligibleCount },
    { key: 'favorableCount', label: 'Favorable', kind: 'int', value: (r) => r.favorableCount },
    {
      key: 'favorablePct',
      label: 'Favorable %',
      kind: 'pct',
      digits: 1,
      value: (r) => r.favorablePct,
      text: (r) => this.fmt.pct(r.favorablePct, 1),
    },
    {
      key: 'averageAvoidedDeclinePct',
      label: 'Avg Avoided Decline',
      kind: 'pct',
      signed: true,
      value: (r) => r.averageAvoidedDeclinePct,
      text: (r) => this.fmt.pct(r.averageAvoidedDeclinePct, 2, true),
    },
  ]);

  protected readonly breakdownFooter: GridFooter<CloseDecisionBreakdownRow> = (rows) => {
    const eligible = rows.reduce((s, r) => s + r.eligibleCount, 0);
    const favorable = rows.reduce((s, r) => s + r.favorableCount, 0);
    return {
      key: `Total (${rows.length})`,
      totalCloses: String(rows.reduce((s, r) => s + r.totalCloses, 0)),
      eligibleCount: String(eligible),
      favorableCount: String(favorable),
      favorablePct: eligible === 0 ? 'N/A' : this.fmt.pct((favorable * 100) / eligible, 1),
    };
  };
  protected readonly breakdownKey = (r: CloseDecisionBreakdownRow): string => r.key;

  // ── Individual closes grid ───────────────────────────────────────────────────────────────────────────────────
  protected readonly detailColumns: GridColumn<CloseDecisionRow>[] = [
    { key: 'ticker', label: 'Ticker', kind: 'text', value: (r) => r.ticker },
    { key: 'account', label: 'Account', kind: 'text', value: (r) => r.account },
    { key: 'role', label: 'Role', kind: 'text', value: (r) => r.role },
    { key: 'closeDate', label: 'Close Date', kind: 'date', value: (r) => r.closeDate },
    { key: 'ageDays', label: 'Age (days)', kind: 'int', value: (r) => r.ageDays },
    { key: 'sinceCloseDays', label: 'Since Close', kind: 'int', value: (r) => r.sinceCloseDays },
    { key: 'decisionSource', label: 'Closing Source', kind: 'text', value: (r) => r.decisionSource },
    { key: 'entrySource', label: 'Entry Source', kind: 'text', value: (r) => r.entrySource },
    {
      key: 'finalActionAtClose',
      label: 'Final Action at Close',
      kind: 'text',
      value: (r) => this.finalActionText(r),
      tooltip: (r) => this.finalActionTooltip(r),
    },
    { key: 'quantitySold', label: 'Qty Sold', kind: 'number', digits: 4, value: (r) => r.quantitySold },
    { key: 'executionPrice', label: 'Close Price', kind: 'money', value: (r) => r.executionPrice, currency: (r) => r.currency },
    {
      key: 'lastPrice',
      label: 'Last Price',
      kind: 'money',
      value: (r) => r.lastPrice,
      currency: (r) => r.currency,
      text: (r) => (r.lastPrice === null ? 'Unavailable' : this.fmt.money(r.lastPrice, r.currency)),
      tooltip: () => 'Current quote: the same Last Price as the Transactions page',
    },
    {
      key: 'futurePrice',
      label: 'Price at Evaluation',
      kind: 'money',
      value: (r) => r.futurePrice,
      currency: (r) => r.currency,
      tooltip: (r) => (r.evaluationDate ? `Session close on ${r.evaluationDate}; Avoided $ is measured against this price` : ''),
    },
    {
      key: 'postClosePct',
      label: 'Post-close % Move',
      kind: 'pct',
      signed: true,
      invertTone: true,
      value: (r) => r.postClosePct,
      text: (r) => (r.postClosePct === null ? (r.status === 'Pending' ? 'Pending' : '—') : this.fmt.pct(r.postClosePct, 2, true)),
      tooltip: () => 'A rise after the sale (red) means the sale was unfavorable',
    },
    {
      key: 'avoidedValue',
      label: 'Avoided $ Impact',
      kind: 'money',
      signed: true,
      value: (r) => r.avoidedValue,
      currency: (r) => r.currency,
      tooltip: (r) => (r.evaluationDate ? `(Close Price - Price at Evaluation on ${r.evaluationDate}) x Qty Sold` : ''),
    },
    {
      key: 'lastPriceDiff',
      label: 'Diff $ vs Last Price',
      kind: 'money',
      signed: true,
      value: (r) => r.lastPriceDiff,
      currency: (r) => r.currency,
      text: (r) => (r.lastPriceDiff === null ? 'Unavailable' : this.fmt.money(r.lastPriceDiff, r.currency, true)),
      tooltip: () => '(Close Price - Last Price) x Qty Sold: the DIFF $ shown on the Transactions page',
    },
    {
      key: 'status',
      label: 'Outcome',
      kind: 'text',
      value: (r) => r.status,
      tooltip: (r) => (r.status === 'Unavailable' ? unavailableReasonLabel(r.reason) : ''),
    },
  ];

  protected readonly detailFooter: GridFooter<CloseDecisionRow> = (rows) => ({
    ticker: `Total (${rows.length})`,
    status: `${rows.filter((r) => r.postClosePct !== null).length} evaluated`,
    avoidedValue: sumByCurrency(rows, (r) => r.avoidedValue, (r) => r.currency),
    lastPriceDiff: sumByCurrency(rows, (r) => r.lastPriceDiff, (r) => r.currency),
  });
  protected readonly detailKey = (r: CloseDecisionRow): number => r.transactionId;

  private finalActionText(r: CloseDecisionRow): string {
    const fa = r.finalActionAtClose;
    return fa?.status === 'Captured' && fa.label ? fa.label : 'N/A';
  }

  private finalActionTooltip(r: CloseDecisionRow): string {
    const fa = r.finalActionAtClose;
    if (!fa) return finalActionReasonLabel('NotCaptured');
    return fa.status === 'Captured'
      ? `Recommendation from the ${fa.session ?? 'earlier'} session for role ${fa.role ?? 'n/a'}, recorded before this trade. It never changes.`
      : finalActionReasonLabel(fa.reason);
  }

  // ── Chart: Favorable vs Unfavorable closes by Decision Source (rows of the closes grid) ─────────────────────
  protected readonly chartRows = computed(() => buildCloseOutcomeChart(this.detailGrid()?.filteredRows() ?? this.data()?.rows ?? []));
  protected readonly chartLegend = [
    { label: 'Favorable', tone: 'favorable' },
    { label: 'Unfavorable', tone: 'unfavorable' },
    { label: 'Flat', tone: 'flat' },
  ];

  protected drillDown(click: ChartSegmentClick): void {
    const grid = this.detailGrid();
    grid?.setColumnFilter('decisionSource', click.row);
    grid?.setColumnFilter('status', click.segment);
  }

  protected openDetails(row: CloseDecisionRow): void {
    this.dialog.open(AnalyticsDetailsDialogComponent, {
      data: closeDecisionDetails(row, this.fmt),
      width: '560px',
      maxWidth: '95vw',
      maxHeight: '90vh',
    });
  }

  protected onClosedFrom(value: string | null): void {
    this.store.setClosedRange(value, this.store.query().closedTo);
  }

  protected onClosedTo(value: string | null): void {
    this.store.setClosedRange(this.store.query().closedFrom, value);
  }
}
