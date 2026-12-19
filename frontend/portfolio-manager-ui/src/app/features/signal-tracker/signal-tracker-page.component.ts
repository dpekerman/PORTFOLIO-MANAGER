import { DecimalPipe, NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatSnackBar } from '@angular/material/snack-bar';
import * as XLSX from 'xlsx';
import { SIGNALS_EXPORT_HEADERS, signalsExportRows, signalsToCsv } from './signal-tracker-export';
import { MatTableModule } from '@angular/material/table';
import { ROW_SELECTION } from '../../shared/row-selection/row-selection.directive';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subject, debounceTime, distinctUntilChanged } from 'rxjs';
import {
  SignalAuditRow,
  SignalEffectivenessResultRow,
  SignalHorizon,
  SignalMyAction,
  SignalMyActionDisplay,
} from '../../core/models/portfolio.models';
import { ActivatedRoute } from '@angular/router';
import { BreakpointStore } from '../../core/store/breakpoint.store';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { GridColumnStore } from '../../core/store/grid-column.store';
import { SignalsAuditStore } from '../../core/store/signals-audit.store';
import { PortfolioStore } from '../../core/store/portfolio.store';
import { SwingClosePositionService } from '../../core/services/swing-close-position.service';
import { AppRefreshButtonComponent } from '../../shared/app-refresh-button/app-refresh-button.component';
import { GridColumnButtonComponent } from '../../shared/column-config-dialog/grid-column-btn.component';
import { MobileTableControlsComponent } from '../../shared/responsive-table/mobile-table-controls.component';
import { ResponsiveTableDirective } from '../../shared/responsive-table/responsive-table.directive';
import { SignalActionDialogComponent } from './signal-action-dialog.component';
import { AddStockDialogComponent, AddStockDialogData } from '../portfolio/add-stock-dialog/add-stock-dialog.component';
import {
  SIGNAL_KIND_FILTER_OPTIONS,
  SIGNAL_STATUS_FILTER_OPTIONS,
  isTechnicalEvent,
  signalEvidenceWarning,
  signalKindView,
  signalLifecycleMeta,
} from './signal-status';
import { describeReasonCode, stateLabel } from '../../shared/final-action-details-dialog/final-action-labels';
import { SignalDetailsDialogComponent } from './signal-details-dialog.component';
import { buildEffectivenessChart } from './signal-effectiveness-chart';
import { isStarterEntrySignalType, signalTypeHue } from './signal-type-color';

const TICKER_DEBOUNCE_MS = 350;
const PRIORITY_CANDIDATE_KEY = 'PRIORITY_CANDIDATE';
type SignalKpi = 'total' | 'technical' | 'priority' | 'entry' | 'trim' | 'actioned' | 'pending';

@Component({
  selector: 'app-signal-tracker-page',
  templateUrl: './signal-tracker-page.component.html',
  styleUrl: './signal-tracker-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ...ROW_SELECTION,
    DecimalPipe,
    FormsModule,
    NgTemplateOutlet,
    AppRefreshButtonComponent,
    GridColumnButtonComponent,
    MobileTableControlsComponent,
    ResponsiveTableDirective,
    MatButtonModule,
    MatButtonToggleModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatMenuModule,
    MatPaginatorModule,
    MatSelectModule,
    MatCheckboxModule,
    MatDatepickerModule,
    MatSortModule,
    MatTableModule,
    MatTooltipModule,
  ],
})
export class SignalTrackerPageComponent implements OnInit {
  protected readonly store = inject(SignalsAuditStore);
  protected readonly demoMode = inject(DemoModeStore);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly isHandset = inject(BreakpointStore).isHandset;
  private readonly route = inject(ActivatedRoute);
  private readonly closer = inject(SwingClosePositionService);
  private readonly portfolio = inject(PortfolioStore);
  private closeRefreshSeen = this.portfolio.roleChangeVersion();

  /** Close Position is offered only while the exact security has a currently open lot in the portfolio. */
  protected canClose(row: SignalAuditRow): boolean {
    return this.closer.hasEligibleLotForSymbol(row.symbol);
  }

  /** Same picker, Edit Position dialog and update path as Swing Trading; nothing is saved until the user submits. */
  protected closePosition(row: SignalAuditRow, event: Event): void {
    event.stopPropagation();
    void this.closer.openForSymbol(row.symbol);
  }
  protected readonly displayedColumns = inject(GridColumnStore).getResponsiveColumnKeys('signals-audit');

  /** Collapsed by default on handsets so the signals are visible without scrolling past the filters. */
  protected readonly filtersOpen = signal(false);

  /** Which summary card (if any) matches the current signal type / My Action filters. */
  protected readonly activeKpi = computed<SignalKpi | null>(() => {
    const types = this.store.signalType();
    const action = this.store.myAction();
    const kind = this.store.recordKind();
    if (kind === 'TechnicalEvent') return types.length === 0 && action === 'All' ? 'technical' : null;
    if (kind !== 'All') return null;
    if (types.length === 0) {
      if (action === 'Actioned') return 'actioned';
      if (action === 'Pending') return 'pending';
      // Total Signals counts every status, so it is only "selected" when the table shows every status too.
      return action === 'All' && this.store.status() === 'All' ? 'total' : null;
    }
    if (action !== 'All') return null;
    const same = (keys: string[]) => keys.length === types.length && keys.every((k) => types.includes(k));
    if (same([PRIORITY_CANDIDATE_KEY])) return 'priority';
    if (same(this.keysFor('Entry'))) return 'entry';
    if (same(this.keysFor('TrimExit'))) return 'trim';
    return null;
  });

  /** Card click = filter the table and (server-side, same query) the effectiveness cards. Click again to clear. */
  protected selectKpi(kpi: SignalKpi): void {
    if (kpi === 'total' || this.activeKpi() === kpi) {
      this.store.setFilters({ signalType: [], myAction: 'All', status: 'All', recordKind: 'All' });
      return;
    }
    if (kpi === 'technical') {
      // Technical events are objective market events: no signal type, My Action or recommendation card applies to them.
      this.store.setFilters({ signalType: [], myAction: 'All', status: 'Active', recordKind: 'TechnicalEvent' });
      return;
    }
    const types: Record<SignalKpi, string[]> = {
      total: [],
      technical: [],
      priority: [PRIORITY_CANDIDATE_KEY],
      entry: this.keysFor('Entry'),
      trim: this.keysFor('TrimExit'),
      actioned: [],
      pending: [],
    };
    const myAction = kpi === 'actioned' ? 'Actioned' : kpi === 'pending' ? 'Pending' : 'All';
    // These cards count Active recommendations only, so the table shows the same rows.
    const status = kpi === 'actioned' ? 'All' : 'Active';
    this.store.setFilters({ signalType: types[kpi], myAction, status, recordKind: 'All' });
  }

  private keysFor(category: 'Entry' | 'TrimExit'): string[] {
    return this.store.signalTypes().filter((t) => t.category === category).map((t) => t.key);
  }

  protected readonly roles = ['Core', 'Strategic', 'Strategic-Income', 'Swing', 'Speculative', 'Options'];

  protected readonly effectivenessWindows = [
    { value: '30', label: '30D' },
    { value: '90', label: '90D' },
    { value: '180', label: '180D' },
    { value: 'all', label: 'All history' },
  ] as const;

  protected readonly effHorizons = [
    { key: '5D', tip: 'Average return 5 trading sessions after the signal, over signals that have completed that period.' },
    { key: '20D', tip: 'Average return 20 trading sessions after the signal, over signals that have completed that period.' },
    { key: '1M', tip: 'Average return at the first session on or after one calendar month (about 21–23 sessions) later. Related to 20D, but a distinct measurement.' },
  ] as const;

  protected readonly effColumns = ['label', 'eligible', 'avg5D', 'avg20D', 'avg1M', 'favourable', 'actioned'];
  protected readonly effHelpOpen = signal(false);
  // Hidden until enough price history has accumulated for the section to be meaningful.
  protected readonly showEffectiveness = false;
  protected readonly effChart = computed(() => buildEffectivenessChart(this.store.effectiveness()?.rows ?? []));
  protected readonly effLegend = [
    { key: '5D', cls: 'eff-h-5d' },
    { key: '20D', cls: 'eff-h-20d' },
    { key: '1M', cls: 'eff-h-1m' },
  ] as const;

  /** Directional types show the direction-adjusted figure with the raw stock return beside it; neutral types show raw only. */
  protected effCell(r: SignalEffectivenessResultRow, key: '5D' | '20D' | '1M') {
    const n = key === '5D' ? r.observations5D : key === '20D' ? r.observations20D : r.observations1M;
    const raw = (key === '5D' ? r.rawAvg5D : key === '20D' ? r.rawAvg20D : r.rawAvg1M) ?? 0;
    const adjusted = key === '5D' ? r.adjustedAvg5D : key === '20D' ? r.adjustedAvg20D : r.adjustedAvg1M;
    const main = adjusted ?? raw;
    return { n, raw, main, showRaw: adjusted !== null && r.direction === 'Sell' };
  }

  protected signed(value: number): string {
    return `${value > 0 ? '+' : ''}${value.toFixed(2)}%`;
  }

  protected directionTip(r: SignalEffectivenessResultRow): string {
    switch (r.direction) {
      case 'Buy':
        return 'Buy direction: a later price rise is the favourable outcome.';
      case 'Sell':
        return 'Sell direction: a later price fall is the favourable outcome. Raw returns are shown beside the adjusted figure.';
      default:
        return 'No direction is defined for this signal type, so only raw stock returns are shown.';
    }
  }

  /** Filters hold yyyy-mm-dd text; the picker works with local Dates. */
  protected toDate(value: string): Date | null {
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
    return m ? new Date(+m[1], +m[2] - 1, +m[3]) : null;
  }

  protected fromDate(value: Date | null): string {
    if (!value) return '';
    const p = (n: number) => String(n).padStart(2, '0');
    return `${value.getFullYear()}-${p(value.getMonth() + 1)}-${p(value.getDate())}`;
  }
  protected readonly sources = ['All', 'Portfolio', 'Watchlist'] as const;
  /** System lifecycle, separate from the investor's own My Action response. Active is the default. */
  protected readonly statuses = SIGNAL_STATUS_FILTER_OPTIONS;
  /** Category filter: a market event, an investment recommendation, or a record from before the distinction existed. */
  protected readonly kinds = SIGNAL_KIND_FILTER_OPTIONS;
  protected readonly kindView = signalKindView;
  protected readonly isTechnicalEvent = isTechnicalEvent;
  protected readonly myActions: ('All' | SignalMyAction)[] = [
    'All',
    'Actioned',
    'Not Actioned',
    'Partial',
    'Pending',
  ];

  private readonly ticker$ = new Subject<string>();

  constructor() {
    // A successful close bumps roleChangeVersion; reload so signal rows reflect the new holdings.
    effect(() => {
      const version = this.portfolio.roleChangeVersion();
      if (version === this.closeRefreshSeen) return;
      this.closeRefreshSeen = version;
      untracked(() => this.store.loadInitial());
    });
    this.ticker$
      .pipe(debounceTime(TICKER_DEBOUNCE_MS), distinctUntilChanged(), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((ticker) => this.store.setFilters({ ticker }));
  }

  ngOnInit(): void {
    // Drill-down from the Action Center: show that ticker's recommendations, unaudited ones included.
    const ticker = this.route.snapshot.queryParamMap.get('ticker');
    if (ticker) this.store.setFilters({ ticker, includeUnaudited: true, status: 'All' });
    else this.store.loadInitial();
    // Effectiveness has its own rolling window and does not follow the table's date filters.
    this.store.loadEffectiveness();
  }

  protected onTicker(value: string): void {
    this.ticker$.next(value);
  }

  protected onSort(sort: Sort): void {
    if (!sort.active || sort.direction === '') return;
    this.store.setSort(sort.active, sort.direction);
  }

  protected onPage(event: PageEvent): void {
    this.store.setPage(event.pageIndex + 1, event.pageSize);
  }

  protected dismiss(row: SignalAuditRow, event: Event): void {
    event.stopPropagation();
    void this.store.dismiss(row.id);
  }

  protected openAction(row: SignalAuditRow, event: Event): void {
    event.stopPropagation();
    this.dialog.open(SignalActionDialogComponent, {
      data: { row },
      width: '560px',
      maxWidth: '95vw',
      autoFocus: 'dialog',
    });
  }

  protected openDetails(row: SignalAuditRow): void {
    this.dialog.open(SignalDetailsDialogComponent, {
      data: { id: row.id },
      width: '640px',
      maxWidth: '95vw',
      autoFocus: 'dialog',
    });
  }

  /** Percent value for display, routed through demo-mode masking. */
  protected pct(h: SignalHorizon): number {
    return this.demoMode.maskPercent(h.pct ?? 0);
  }

  protected interimPct(h: SignalHorizon): number {
    return this.demoMode.maskPercent(h.interimPct ?? 0);
  }

  protected price(row: SignalAuditRow): number {
    return this.demoMode.maskValue(row.signalPrice);
  }

  protected currentPrice(row: SignalAuditRow): number {
    return this.demoMode.maskValue(row.currentPrice ?? 0);
  }

  protected currentPriceTooltip(row: SignalAuditRow): string {
    if (row.currentPrice == null) return `No usable cached quote (${row.currentPriceSource ?? 'unavailable'}). The signal price is not used as a substitute.`;
    const asOf = row.currentPriceAsOfUtc ? ` as of ${new Date(row.currentPriceAsOfUtc).toLocaleString()}` : '';
    return `${row.currentPriceStatus}${asOf}. ${row.currentPriceSource ?? ''}`.trim();
  }

  /** Opens the existing Add Stock dialog prefilled with the ticker only; nothing is saved until the user submits it. */
  protected openAddPosition(row: SignalAuditRow, event: Event): void {
    event.stopPropagation();
    this.dialog.open(AddStockDialogComponent, {
      data: { symbol: row.symbol } satisfies AddStockDialogData,
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  /** Current effective state tag (distinct from the lifecycle status). Empty for rows that have none. */
  /** Lifecycle badge: Active rows the latest evaluation did not confirm show as Revalidation Required. */
  protected readonly statusMeta = signalLifecycleMeta;
  protected readonly evidenceWarning = signalEvidenceWarning;
  protected readonly signalTypeHue = signalTypeHue;
  protected readonly isStarterEntrySignalType = isStarterEntrySignalType;
  protected readonly signalTypeCatalog = this.store.signalTypes;

  protected statusTooltip(row: SignalAuditRow): string {
    const meta = signalLifecycleMeta(row);
    const reason = row.statusReason ? ` ${row.statusReason}.` : '';
    return `${meta.label}: ${meta.meaning}${reason}`;
  }

  protected effectiveTag(row: SignalAuditRow): string {
    return row.effectiveState && row.effectiveState !== 'CurrentValid' ? stateLabel(row.effectiveState) : '';
  }

  protected effectiveTooltip(row: SignalAuditRow): string {
    const why = (row.reasonCodes ?? []).map(describeReasonCode).join('; ');
    const asOf = row.dataAsOfDate ? ` Data as of ${row.dataAsOfDate}.` : '';
    return `Lifecycle: ${row.status ?? 'Active'}. Current state: ${stateLabel(row.effectiveState)}${row.isActionable ? ' (actionable)' : ' (not actionable)'}. ${why}${asOf}`.trim();
  }

  protected horizonTip(h: SignalHorizon): string {
    if (h.status === 'Complete') return `Close ${h.evalPrice} on ${h.evalDate}`;
    if (h.status === 'Pending' && h.interimPct != null)
      return `Evaluation period not complete: ${h.sessionsElapsed ?? 0} session(s) since signal, return to date as of ${h.interimDate}`;
    return h.status === 'Pending' ? 'Evaluation period not complete yet' : 'Price history unavailable';
  }

  protected readonly exporting = signal(false);

  /** Shown when a computed sort ranked only the newest rows, so an export would be incomplete. */
  protected partialMessage(): string {
    return `This result is incomplete: only the newest ${this.store.gridEvaluated().toLocaleString()} of ${this.store.total().toLocaleString()} matching signals were ranked. Narrow the filters, or sort by Signal Date, Ticker, Lifecycle Status, Role, Source, Price or My Action for a complete result.`;
  }

  /** CSV has a fixed schema that downstream tools read, so an incomplete result is never written. */
  protected async exportCsv(): Promise<void> {
    if (this.store.gridPartial()) {
      this.snackBar.open(`CSV export blocked. ${this.partialMessage()}`, 'Close', { duration: 10000 });
      return;
    }
    await this.runExport((rows, partial) => {
      if (partial) {
        this.snackBar.open(`CSV export blocked. ${this.partialMessage()}`, 'Close', { duration: 10000 });
        return;
      }
      const csv = signalsToCsv(rows, (v) => this.demoMode.maskValue(v));
      this.download(new Blob([csv], { type: 'text/csv;charset=utf-8;' }), 'csv');
    });
  }

  /** A partial Excel export keeps the normal data sheet and adds a separate Notice sheet; the file name says -partial. */
  protected async exportExcel(): Promise<void> {
    await this.runExport((rows, partial) => {
      const sheet = XLSX.utils.aoa_to_sheet([
        [...SIGNALS_EXPORT_HEADERS],
        ...signalsExportRows(rows, (v) => this.demoMode.maskValue(v)),
      ]);
      const book = XLSX.utils.book_new();
      XLSX.utils.book_append_sheet(book, sheet, 'Signal Tracker');
      if (partial) {
        XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([['Notice'], ['PARTIAL EXPORT'], [this.partialMessage()]]), 'Notice');
        this.snackBar.open('Partial Excel export created. See the Notice sheet.', 'Close', { duration: 8000 });
      }
      XLSX.writeFile(book, this.exportName('xlsx', partial));
    });
  }

  private async runExport(write: (rows: SignalAuditRow[], partial: boolean) => void): Promise<void> {
    this.exporting.set(true);
    try {
      const { rows, partial } = await this.store.fetchAllRows();
      write(rows, partial);
    } catch {
      this.snackBar.open('Export failed', 'Close', { duration: 4000 });
    } finally {
      this.exporting.set(false);
    }
  }

  private exportName(ext: string, partial = false): string {
    return `signals-audit-${new Date().toISOString().slice(0, 10)}${partial ? '-partial' : ''}.${ext}`;
  }

  private download(blob: Blob, ext: string): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = this.exportName(ext);
    a.click();
    URL.revokeObjectURL(url);
  }

  protected roleClass(role: string | null | undefined): string {
    switch (role) {
      case 'Core':
        return 'role-core';
      case 'Strategic':
        return 'role-strategic';
      case 'Strategic-Income':
        return 'role-strategic-income';
      case 'Swing':
        return 'role-swing';
      case 'Speculative':
        return 'role-speculative';
      case 'Options':
        return 'role-options';
      default:
        return '';
    }
  }

  protected actionClass(action: SignalMyActionDisplay): string {
    switch (action) {
      case 'Actioned':
        return 'act-actioned';
      case 'Partial':
        return 'act-partial';
      case 'Not Actioned':
        return 'act-not';
      case 'N/A':
        return 'act-na';
      default:
        return 'act-pending';
    }
  }

  protected linkLabel(row: SignalAuditRow): string {
    switch (row.linkKind) {
      case 'TransactionVerified':
        return 'Linked to a matching transaction';
      case 'ManualConfirmed':
        return 'Confirmed manually (no linked transaction)';
      case 'LinkBroken':
        return 'Linked transaction no longer matches';
      default:
        return '';
    }
  }
}
