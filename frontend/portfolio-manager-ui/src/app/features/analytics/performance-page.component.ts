import { ChangeDetectionStrategy, Component, OnInit, computed, inject, linkedSignal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import {
  PerformanceQuery,
  PerformanceRole,
  PerformanceRow,
  PerformanceSourceRow,
  PerformanceView,
} from '../../core/models/analytics.models';
import { PerformanceAnalyticsStore } from '../../core/store/performance-analytics.store';
import { AnalyticsFormatService } from '../../shared/analytics-grid/analytics-format.service';
import { AnalyticsGridComponent, GridFooter } from '../../shared/analytics-grid/analytics-grid.component';
import { GridColumn, sumByCurrency } from '../../shared/analytics-grid/analytics-grid-logic';
import { torontoDateString } from '../transactions/transactions-logic';
import { AnalyticsDateFieldComponent } from './analytics-date-field.component';
import { AnalyticsBarChartComponent, ChartSegmentClick } from './analytics-bar-chart.component';
import { buildPerformanceChart } from './analytics-charts';
import { AnalyticsDetailsDialogComponent } from './analytics-details-dialog.component';
import { performanceDetails } from './analytics-details';

interface MetricCard {
  label: string;
  value: string;
  sub: string;
  tone: '' | 'pos' | 'neg';
  testId: string;
}

interface CurrencyCards {
  currency: string;
  cards: MetricCard[];
}

const tone = (n: number): '' | 'pos' | 'neg' => (n > 0 ? 'pos' : n < 0 ? 'neg' : '');

/** Analytics â†’ Performance: what was earned. Every figure is calculated by the backend from existing accounting. */
@Component({
  selector: 'app-performance-page',
  templateUrl: './performance-page.component.html',
  styleUrl: './analytics-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AnalyticsBarChartComponent,
    AnalyticsDateFieldComponent,
    AnalyticsGridComponent,
    MatButtonModule,
    MatButtonToggleModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatSelectModule,
  ],
})
export class PerformancePageComponent implements OnInit {
  protected readonly store = inject(PerformanceAnalyticsStore);
  protected readonly fmt = inject(AnalyticsFormatService);
  private readonly dialog = inject(MatDialog);
  protected readonly today = torontoDateString();
  private readonly sourceGrid = viewChild<AnalyticsGridComponent<PerformanceSourceRow>>('sourceGrid');

  protected readonly view = computed(() => this.store.query().view);
  protected readonly data = this.store.data;

  protected readonly activeFilterCount = computed(() => {
    const q = this.store.query();
    return [q.role !== 'All', q.source, q.ticker, q.account, q.currency, q.from, q.to, q.asOf].filter(Boolean).length;
  });

  ngOnInit(): void {
    this.store.load();
  }

  protected setView(view: PerformanceView): void {
    this.store.change({ view });
  }

  protected setRole(role: PerformanceRole): void {
    this.store.change({ role });
  }

  protected setField(field: keyof PerformanceQuery, value: string | null): void {
    this.store.change({ [field]: value || null } as Partial<PerformanceQuery>);
  }

  // â”€â”€ Summary cards (backend totals) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  protected readonly cards = computed<CurrencyCards[]>(() => {
    const d = this.data();
    if (!d) return [];
    const view = this.view();
    return d.totals.map((t) => {
      const realized: MetricCard = {
        label: 'Realized P/L',
        value: this.fmt.money(t.realized, t.currency, true),
        sub: `${t.closedCount} closing transactions`,
        tone: tone(t.realized),
        testId: 'perf-realized',
      };
      const unrealized: MetricCard = {
        label: 'Unrealized P/L',
        value: this.fmt.money(t.unrealized, t.currency, true),
        sub: t.unpricedOpenCount > 0 ? `${t.openCount} open lots Â· ${t.unpricedOpenCount} without a live price` : `${t.openCount} open lots`,
        tone: tone(t.unrealized),
        testId: 'perf-unrealized',
      };
      const winRate: MetricCard = {
        label: 'Realized win rate',
        value: this.fmt.pct(t.winRatePct, 1),
        sub: `${t.winCount} of ${t.closedCount} closing transactions`,
        tone: '',
        testId: 'perf-winrate',
      };
      const profitable: MetricCard = {
        label: 'Currently profitable',
        value: this.fmt.pct(t.profitableOpenPct, 1),
        sub: 'Open lots in profit (not a win rate)',
        tone: '',
        testId: 'perf-profitable',
      };
      const combined: MetricCard = {
        label: 'Combined P/L',
        value: this.fmt.money(t.combined, t.currency, true),
        sub: 'Realized + unrealized',
        tone: tone(t.combined),
        testId: 'perf-combined',
      };
      const cards = view === 'Closed' ? [realized, winRate] : view === 'Open' ? [unrealized, profitable] : [realized, unrealized, combined];
      return { currency: t.currency, cards };
    });
  });

  // â”€â”€ Grids â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  protected readonly sourceColumns = computed<GridColumn<PerformanceSourceRow>[]>(() => {
    const view = this.view();
    const closedCols: GridColumn<PerformanceSourceRow>[] = [
      { key: 'closedCount', label: 'Closed', kind: 'int', value: (r) => r.closedCount },
      { key: 'winCount', label: 'Wins', kind: 'int', value: (r) => r.winCount },
      { key: 'winRatePct', label: 'Win Rate', kind: 'pct', digits: 1, value: (r) => r.winRatePct },
      { key: 'averageReturnPct', label: 'Avg Return', kind: 'pct', signed: true, value: (r) => r.averageReturnPct },
      { key: 'averageHoldingDays', label: 'Avg Days', kind: 'int', value: (r) => r.averageHoldingDays },
      { key: 'realized', label: 'Realized P/L', kind: 'money', signed: true, value: (r) => r.realized, currency: (r) => r.currency },
    ];
    const openCols: GridColumn<PerformanceSourceRow>[] = [
      { key: 'openCount', label: 'Open', kind: 'int', value: (r) => r.openCount },
      { key: 'unrealized', label: 'Unrealized P/L', kind: 'money', signed: true, value: (r) => r.unrealized, currency: (r) => r.currency },
    ];
    return [
      { key: 'source', label: view === 'Combined' ? 'Decision Source (closing / entry)' : 'Decision Source', kind: 'text', value: (r) => r.source },
      { key: 'currency', label: 'Currency', kind: 'text', value: (r) => r.currency },
      ...(view === 'Open' ? [] : closedCols),
      ...(view === 'Closed' ? [] : openCols),
    ];
  });

  protected readonly sourceFooter: GridFooter<PerformanceSourceRow> = (rows) => ({
    source: `Total (${rows.length})`,
    closedCount: String(rows.reduce((s, r) => s + r.closedCount, 0)),
    winCount: String(rows.reduce((s, r) => s + r.winCount, 0)),
    openCount: String(rows.reduce((s, r) => s + r.openCount, 0)),
    realized: sumByCurrency(rows, (r) => r.realized, (r) => r.currency),
    unrealized: sumByCurrency(rows, (r) => r.unrealized, (r) => r.currency),
  });

  protected readonly detailColumns: GridColumn<PerformanceRow>[] = [
    { key: 'ticker', label: 'Ticker', kind: 'text', value: (r) => r.ticker },
    {
      key: 'transactionDate',
      label: 'Transaction Date',
      kind: 'date',
      value: (r) => (r.status === 'Closed' ? r.closeDate : r.openDate),
      tooltip: (r) => (r.status === 'Closed' ? 'Close date' : 'Open date'),
    },
    { key: 'account', label: 'Account', kind: 'text', value: (r) => r.account },
    { key: 'role', label: 'Role', kind: 'text', value: (r) => r.role },
    { key: 'status', label: 'Status', kind: 'text', value: (r) => r.status },
    { key: 'currency', label: 'Currency', kind: 'text', value: (r) => r.currency },
    { key: 'entrySource', label: 'Entry Source', kind: 'text', value: (r) => r.entrySource },
    { key: 'closingSource', label: 'Closing Source', kind: 'text', value: (r) => r.closingSource },
    { key: 'openDate', label: 'Open Date', kind: 'date', value: (r) => r.openDate },
    { key: 'closeDate', label: 'Close Date', kind: 'date', value: (r) => r.closeDate },
    { key: 'ageDays', label: 'Age (days)', kind: 'int', value: (r) => r.ageDays },
    { key: 'sinceCloseDays', label: 'Since Close', kind: 'int', value: (r) => r.sinceCloseDays },
    { key: 'quantity', label: 'Quantity', kind: 'number', digits: 4, value: (r) => r.quantity },
    { key: 'averageCost', label: 'Avg Cost', kind: 'money', value: (r) => r.averageCost, currency: (r) => r.currency },
    {
      key: 'exitOrCurrentPrice',
      label: 'Exit / Current Price',
      kind: 'money',
      value: (r) => r.exitOrCurrentPrice,
      currency: (r) => r.currency,
      text: (r) => (r.exitOrCurrentPrice === null ? 'Price unavailable' : this.fmt.money(r.exitOrCurrentPrice, r.currency)),
    },
    {
      key: 'profitLoss',
      label: 'Realized / Unrealized P/L',
      kind: 'money',
      signed: true,
      value: (r) => r.profitLoss,
      currency: (r) => r.currency,
      tooltip: (r) => (r.valuation === 'Realized' ? 'Realized at the closing price' : r.valuation === 'Live' ? 'Valued at the live price' : r.valuation === 'Manual' ? 'Manual valuation' : 'No live price; excluded from totals'),
    },
    { key: 'profitLossPct', label: 'P/L %', kind: 'pct', signed: true, value: (r) => r.profitLossPct },
  ];

  protected readonly detailFooter: GridFooter<PerformanceRow> = (rows) => ({
    ticker: `Total (${rows.length})`,
    profitLoss: sumByCurrency(rows, (r) => r.profitLoss, (r) => r.currency),
  });

  protected readonly sourceKey = (r: PerformanceSourceRow): string => `${r.source}|${r.currency}`;
  protected readonly rowKey = (r: PerformanceRow): number => r.transactionId;

  // â”€â”€ Chart: Realized vs Unrealized by Decision Source (rows of the by-source grid) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  protected readonly currencies = computed(() => [...new Set((this.data()?.sources ?? []).map((s) => s.currency))]);
  protected readonly chartCurrency = linkedSignal<string[], string>({
    source: this.currencies,
    computation: (list, previous) => (previous && list.includes(previous.value) ? previous.value : (list[0] ?? '')),
  });

  protected readonly chartRows = computed(() => {
    const rows = this.sourceGrid()?.filteredRows() ?? this.data()?.sources ?? [];
    return buildPerformanceChart(rows, this.chartCurrency(), this.view(), (amount, currency) => this.fmt.money(amount, currency, true));
  });

  protected readonly chartLegend = computed(() => {
    const v = this.view();
    return [
      ...(v !== 'Open' ? [{ label: 'Realized (closing source)', tone: 'realized' }] : []),
      ...(v !== 'Closed' ? [{ label: 'Unrealized (entry source)', tone: 'unrealized' }] : []),
    ];
  });

  protected drillDown(click: ChartSegmentClick): void {
    this.sourceGrid()?.setColumnFilter('source', click.row);
  }

  protected openDetails(row: PerformanceRow): void {
    this.dialog.open(AnalyticsDetailsDialogComponent, {
      data: performanceDetails(row, this.fmt),
      width: '560px',
      maxWidth: '95vw',
      maxHeight: '90vh',
    });
  }
}
