import { CurrencyPipe, DatePipe, DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { openManageRiskDialog } from '../../shared/manage-risk-dialog/manage-risk-dialog.component';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { ROW_SELECTION } from '../../shared/row-selection/row-selection.directive';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  CashItem,
  OptionAnalysis,
  PortfolioSummary,
  PriceStructureResult,
  RsiScanResult,
  StockQuote,
  TechnicalState,
  ValueScreenerResult,
} from '../../core/models/portfolio.models';
import {
  priceStructureLabel as formatPriceStructureLabel,
  priceStructureTooltip as formatPriceStructureTooltip,
  priceStructureSortRank,
} from '../../core/price-structure-display';
import {
  currencyCodeForAnalysis,
  currencyCodeForTradingSymbol,
  fibonacciDetails, fibonacciRange, listingFibonacci,
} from '../../core/technical-display';
import { AppRefreshStore } from '../../core/store/app-refresh.store';
import { AuthStore } from '../../core/store/auth.store';
import { CashStore } from '../../core/store/cash.store';
import { ConfigStore } from '../../core/store/config.store';
import {
  accountTypeError,
  AccountTypesStore,
} from '../../core/store/account-types.store';
import { GapStatus } from '../../core/services/decision-engine.service';
import { FinalActionStore } from '../../core/store/final-action.store';
import { RsiDivergenceStore } from '../../core/store/rsi-divergence.store';
import { FinalActionDetailsDialogComponent } from '../../shared/final-action-details-dialog/final-action-details-dialog.component';
import { FinalActionBadgeComponent } from '../../shared/final-action-badge/final-action-badge.component';
import { RsiDivergenceChipComponent } from '../../shared/rsi-divergence-chip/rsi-divergence-chip.component';
import { ForwardDividendCellComponent } from '../../shared/forward-dividend-cell/forward-dividend-cell.component';
import { forwardSortValue } from '../../core/forward-dividend.util';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { GridColumnStore } from '../../core/store/grid-column.store';
import { OptionStore } from '../../core/store/option.store';
import { PortfolioApiService } from '../../core/services/portfolio-api.service';
import { PortfolioRsiAnalysisService } from '../../core/services/portfolio-rsi-analysis.service';
import { PortfolioStore } from '../../core/store/portfolio.store';
import { ScannerStore } from '../../core/store/scanner.store';
import { GridColumnButtonComponent } from '../../shared/column-config-dialog/grid-column-btn.component';
import { MobileTableControlsComponent } from '../../shared/responsive-table/mobile-table-controls.component';
import { ResponsiveTableDirective } from '../../shared/responsive-table/responsive-table.directive';
import { ConfirmDialogComponent } from '../../shared/confirm-dialog/confirm-dialog.component';
import { StockCardSkeletonComponent } from '../../shared/skeleton/stock-card-skeleton.component';
import { SecurityAnalysisMappingDialogComponent } from '../watchlist-page/security-analysis-mapping-dialog.component';
import { AddCashDialogComponent } from './add-cash-dialog/add-cash-dialog.component';
import { AddManualDialogComponent } from './add-manual-dialog/add-manual-dialog.component';
import { AddOptionDialogComponent } from './add-option-dialog/add-option-dialog.component';
import { AddStockDialogComponent, AddStockDialogData } from './add-stock-dialog/add-stock-dialog.component';
import { SwingClosePositionService } from '../../core/services/swing-close-position.service';
import {
  AdjustCashBalanceDialogComponent,
  AdjustCashBalanceDialogData,
} from './adjust-cash-balance-dialog/adjust-cash-balance-dialog.component';
import {
  EditCashDialogComponent,
  EditCashDialogData,
} from './edit-cash-dialog/edit-cash-dialog.component';
import {
  EditOptionDialogComponent,
  EditOptionDialogData,
} from './edit-option-dialog/edit-option-dialog.component';
import {
  EditPositionDialogComponent,
  EditPositionDialogData,
  EditPositionDialogResult,
} from './edit-position-dialog/edit-position-dialog.component';
import { ImportStocksDialogComponent } from './import-stocks-dialog/import-stocks-dialog.component';
import { PortfolioSummaryBarComponent } from './portfolio-summary-bar/portfolio-summary-bar.component';
import { StockCardComponent } from './stock-card/stock-card.component';

type SortField =
  | 'default'
  | 'marketValue'
  | 'gainLoss'
  | 'gainLossPct'
  | 'sector'
  | 'industry'
  | 'symbol';
type SortDir = 'asc' | 'desc';
type ViewMode = 'card' | 'grid';

interface AggregatePortfolioRow {
  kind: 'aggregate';
  symbol: string;
  company: string;
  rowCount: number;
  totalShares: number;
  weightedAvgCost: number;
  totalCost: number;
  totalMarketValue: number;
  totalGainLoss: number;
  totalGainLossPct: number;
  totalDayGain: number;
  accountsList: string[];
  sector: string;
  industry: string;
  quote: StockQuote | null;
  holdingRole: string | null;
}

type GridRow = PortfolioSummary | AggregatePortfolioRow;

type GridSortCol =
  | 'symbol'
  | 'company'
  | 'accountType'
  | 'sector'
  | 'industry'
  | 'shares'
  | 'avgCost'
  | 'price'
  | 'marketValue'
  | 'portfolioPct'
  | 'gainLoss'
  | 'gainLossPct'
  | 'rsi'
  | 'changePct'
  | 'dayGain'
  | 'age'
  | 'holdingRole'
  | 'trendSetup'
  | 'momentumShift'
  | 'channel'
  | 'priceStructure'
  | 'finalAction'
  | 'maStatus'
  | 'fibSwing'
  | 'fib38_2'
  | 'fib50'
  | 'fib61_8'
  | 'fib78_6'
  | 'fibZone'
  | 'fibStatus'
  | 'fibDist'
  | 'fwdDivPerShare'
  | 'fwdYieldPct';

type OptionSortCol =
  | 'opt_ticker'
  | 'opt_type'
  | 'opt_expiry'
  | 'opt_strike'
  | 'opt_premium'
  | 'opt_contracts'
  | 'opt_cmp'
  | 'opt_stockPrice'
  | 'opt_dte'
  | 'opt_cost'
  | 'opt_mv'
  | 'opt_gl'
  | 'opt_glp'
  | 'opt_state'
  | 'opt_action'
  | 'opt_age';

type CashSortCol = 'description' | 'amount' | 'addedAt' | 'cashAccountType';


@Component({
  selector: 'app-portfolio-page',
  templateUrl: './portfolio-page.component.html',
  styleUrl: './portfolio-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ...ROW_SELECTION,
    FinalActionBadgeComponent,
    RsiDivergenceChipComponent,
    ForwardDividendCellComponent,
    FormsModule,
    CurrencyPipe,
    DatePipe,
    DecimalPipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
    MatSortModule,
    MatTableModule,
    MatTooltipModule,
    StockCardComponent,
    PortfolioSummaryBarComponent,
    StockCardSkeletonComponent,
    GridColumnButtonComponent,
    MobileTableControlsComponent,
    ResponsiveTableDirective,
  ],
})
export class PortfolioPageComponent {
  private readonly accountTypeSnackBar = inject(MatSnackBar);
  protected readonly portfolio = inject(PortfolioStore);
  protected readonly cashState = inject(CashStore);
  protected readonly optionState = inject(OptionStore);
  protected readonly scanner = inject(ScannerStore);
  protected readonly demoMode = inject(DemoModeStore);
  protected readonly authState = inject(AuthStore);
  protected readonly appRefresh = inject(AppRefreshStore);
  private readonly api = inject(PortfolioApiService);
  private readonly dialog = inject(MatDialog);
  private readonly closer = inject(SwingClosePositionService);
  private readonly configService = inject(ConfigStore);
  private readonly finalActions = inject(FinalActionStore);
  private readonly rsiDivergence = inject(RsiDivergenceStore);
  private readonly rsiAnalysis = inject(PortfolioRsiAnalysisService);

  /** Backend-provided RSI divergence evidence for a held symbol (technical evidence only; null when the feature is off). */
  protected divergenceFor(symbol: string) {
    return this.rsiDivergence.evidenceFor(symbol);
  }

  /** Returns masked value when fake mode is on, original value otherwise. */
  protected dv(v: number): number {
    return this.demoMode.isDemoMode() && this.demoMode.demoStyle() === 'fake'
      ? this.demoMode.maskValue(v)
      : v;
  }

  /** Returns masked percent when fake mode is on, original percent otherwise. */
  protected dvp(v: number): number {
    return this.demoMode.isDemoMode() && this.demoMode.demoStyle() === 'fake'
      ? this.demoMode.maskPercent(v)
      : v;
  }
  protected readonly skeletonItems = Array.from({ length: 9 }, (_, i) => i);

  // ── Section collapse state ──────────────────────────────────────────────────
  protected readonly stocksExpanded = signal(true);
  protected readonly cashExpanded = signal(true);
  protected readonly cashTableExpanded = signal(false);
  protected readonly optionsExpanded = signal(true);
  protected readonly filtersExpanded = signal(false);

  protected readonly sortField = signal<SortField>('marketValue');
  protected readonly sortDir = signal<SortDir>('desc');

  protected readonly viewMode = signal<ViewMode>('grid');

  protected readonly filterTicker = signal('');
  protected readonly filterIndustry = signal('');
  protected readonly filterRole = signal('');
  protected readonly filterFinalAction = signal('');
  protected readonly filterGainLoss = signal<'' | 'GAIN' | 'LOSS'>('');
  protected readonly filterMomentumShift = signal('');
  protected readonly filterAccount = signal('');

  protected readonly gridSortCol = signal<GridSortCol>('marketValue');
  protected readonly gridSortDir = signal<SortDir>('desc');

  protected readonly gridDisplayedColumns =
    inject(GridColumnStore).getResponsiveColumnKeys('portfolio-stocks');

  // Track which multi-account groups are collapsed (default: all expanded)
  protected readonly collapsedSymbols = signal<Set<string>>(new Set<string>());

  // Flag to ensure initial collapse only happens once
  private initialCollapseApplied = false;

  // ── Option grid sort ────────────────────────────────────────────────────
  // Default: sort by expiry date ascending (closest expiry first)
  /** Active (non-CLOSE) stock count for display badges. */
  protected readonly activeStockCount = computed(
    () => this.portfolio.summaries().filter((s) => s.item.transactionType !== 'CLOSE').length,
  );

  /** Active option count (individual contracts, not grouped). */
  protected readonly activeOptionCount = computed(
    () => this.optionState.analyses().filter((a) => a.item.transactionType !== 'CLOSE').length,
  );

  /** Total position count: active stocks + active options + 1 if any cash. */
  protected readonly totalPositionCount = computed(
    () =>
      this.activeStockCount() +
      this.activeOptionCount() +
      (this.cashState.items().length > 0 ? 1 : 0),
  );

  protected readonly optionSortCol = signal<OptionSortCol>('opt_expiry');
  protected readonly optionSortDir = signal<SortDir>('asc');

  // Default: most recently added first
  protected readonly cashSortCol = signal<CashSortCol>('addedAt');
  protected readonly cashSortDir = signal<SortDir>('desc');

  protected readonly sortedCashItems = computed(() => {
    const col = this.cashSortCol();
    const dir = this.cashSortDir() === 'asc' ? 1 : -1;
    return [...this.cashState.items()].sort((a, b) => {
      const av = this.cashSortValue(a, col);
      const bv = this.cashSortValue(b, col);
      if (typeof av === 'number' && typeof bv === 'number') return (av - bv) * dir;
      return String(av).localeCompare(String(bv)) * dir;
    });
  });

  private cashSortValue(c: CashItem, col: CashSortCol): number | string {
    switch (col) {
      case 'description':
        return c.description ?? '';
      case 'amount':
        return c.amount;
      case 'addedAt':
        return new Date(c.addedAt).getTime() || 0;
      case 'cashAccountType':
        return c.accountType ?? '';
    }
  }

  onCashSortChange(sort: Sort): void {
    if (!sort.active || sort.direction === '') return;
    this.cashSortCol.set(sort.active as CashSortCol);
    this.cashSortDir.set(sort.direction as SortDir);
  }

  protected readonly optionDisplayedColumns =
    inject(GridColumnStore).getResponsiveColumnKeys('portfolio-options');
  protected readonly cashDisplayedColumns =
    inject(GridColumnStore).getResponsiveColumnKeys('portfolio-cash');

  protected readonly totalDayGain = computed<number>(() =>
    this.portfolio.summaries().reduce((sum, s) => {
      if (s.item.isManual || s.item.transactionType === 'CLOSE') return sum;
      return sum + s.item.shares * (s.quote?.change ?? 0);
    }, 0),
  );

  /** Total portfolio value: stocks + cash + options. Used for % TOTAL calculations. */
  protected readonly portfolioGrandTotal = computed<number>(
    () =>
      this.portfolio.totalValue() +
      this.cashState.totalCash() +
      this.optionState.totalMarketValue(),
  );

  /** Unique account types across all portfolio positions for filtering. */
  protected readonly uniqueAccounts = computed<string[]>(() => {
    const set = new Set<string>();
    for (const s of this.portfolio.summaries()) {
      if (s.item.accountType) set.add(s.item.accountType);
    }
    return [...set].sort();
  });

  /** When account filter is active, show the total market value for filtered positions. */
  protected readonly filteredTotalMktValue = computed<number | null>(() => {
    if (!this.filterAccount()) return null;
    const acct = this.filterAccount();
    return this.portfolio
      .summaries()
      .filter((s) => s.item.transactionType !== 'CLOSE' && (s.item.accountType ?? '') === acct)
      .reduce((sum, s) => {
        const p = s.quote?.currentPrice ?? s.item.averageCostBasis;
        const mv = s.item.isManual
          ? (s.item.manualMarketValue ?? s.item.averageCostBasis)
          : p * s.item.shares;
        return sum + mv;
      }, 0);
  });

  protected readonly sortedOptionAnalyses = computed(() => {
    const col = this.optionSortCol();
    const dir = this.optionSortDir() === 'asc' ? 1 : -1;
    return [...this.optionState.analyses()]
      .filter((a) => a.item.transactionType !== 'CLOSE')
      .sort((a, b) => {
        const av = this.optionSortValue(a, col);
        const bv = this.optionSortValue(b, col);
        if (typeof av === 'number' && typeof bv === 'number') return (av - bv) * dir;
        return String(av).localeCompare(String(bv)) * dir;
      });
  });

  private optionSortValue(a: OptionAnalysis, col: OptionSortCol): number | string {
    switch (col) {
      case 'opt_ticker':
        return a.item.underlyingTicker;
      case 'opt_type':
        return a.item.positionType;
      case 'opt_expiry':
        return a.item.expirationDate;
      case 'opt_strike':
        return a.item.strike;
      case 'opt_premium':
        return a.item.premium;
      case 'opt_contracts':
        return a.item.numberOfContracts;
      case 'opt_cmp':
        return a.item.marketPrice;
      case 'opt_stockPrice':
        return a.stockPrice ?? 0;
      case 'opt_dte':
        return a.dte;
      case 'opt_cost':
        return a.cost;
      case 'opt_mv':
        return a.marketValue;
      case 'opt_gl':
        return a.gainLoss;
      case 'opt_glp':
        return a.gainLossPct;
      case 'opt_state':
        return a.optionState;
      case 'opt_action':
        return a.action;
      case 'opt_age':
        return this.stockAge(a.item.openDate) ?? 0;
      default:
        return 0;
    }
  }

  onOptionSortChange(sort: Sort): void {
    if (!sort.active || sort.direction === '') return;
    this.optionSortCol.set(sort.active as OptionSortCol);
    this.optionSortDir.set(sort.direction as SortDir);
  }

  /** Full RsiScanResult map for all portfolio symbols (keyed by UPPER symbol).
   * Covers ALL symbols, not just oversold/overbought extremes. Fetched app-wide by
   * PortfolioRsiAnalysisService, not owned here, so it's fresh even before this page is opened.
   */
  protected readonly rsiMap = this.rsiAnalysis.fullMap;

  /** Value Screener results keyed by symbol (upper case). Loaded on init. */
  protected readonly vsMap = signal<Map<string, ValueScreenerResult>>(new Map());

  constructor() {
    const accountTypes = inject(AccountTypesStore);
    effect(() => {
      const symbols = this.portfolio
        .summaries()
        .filter((s) => s.item.transactionType !== 'CLOSE' && !s.item.isManual)
        .map((s) => s.item.symbol);
      untracked(() => this.rsiDivergence.ensure(symbols));
    });
    effect(() => {
      const rename = accountTypes.renamed();
      if (rename && this.filterAccount() === rename.oldName) this.filterAccount.set(rename.newName);
    });
    // On initial data load, collapse all multi-transaction symbol groups
    effect(() => {
      const summaries = this.portfolio.summaries();
      if (summaries.length > 0 && !this.initialCollapseApplied) {
        this.initialCollapseApplied = true;
        const counts = new Map<string, number>();
        for (const s of summaries) {
          if (s.item.transactionType === 'CLOSE') continue;
          counts.set(s.item.symbol, (counts.get(s.item.symbol) ?? 0) + 1);
        }
        const toCollapse = new Set<string>();
        for (const [sym, count] of counts) {
          if (count > 1) toCollapse.add(sym);
        }
        if (toCollapse.size > 0) {
          this.collapsedSymbols.set(toCollapse);
        }
      }
    });

    // Load Value Screener data for Technical column
    this.api.getLatestValueScreener().subscribe({
      next: (dto) => {
        const map = new Map<string, ValueScreenerResult>();
        for (const r of [...(dto.portfolio ?? []), ...(dto.watchlist ?? [])]) {
          map.set(r.symbol.toUpperCase(), r);
        }
        this.vsMap.set(map);
      },
      error: () => {}, // non-critical
    });
  }

  protected rsiForSymbol(symbol: string): number | null {
    return this.rsiMap().get(symbol.toUpperCase())?.rsi ?? null;
  }

  protected maStatusForSymbol(symbol: string): 'STRONG BUY' | null {
    const r = this.rsiMap().get(symbol.toUpperCase());
    if (!r) return null;
    const price = r.currentPrice;
    const ma10 = r.ema10Price;
    const ma20 = r.ema20Price;
    const ma50 = r.sma50Price;
    if (!ma10 || !ma20 || !ma50 || !r.has200Dma || r.dma200Deviation === undefined) return null;
    const ma200 = price / (1 + r.dma200Deviation / 100);
    if (price > ma10 && ma10 > ma20 && ma20 > ma50 && ma50 > ma200) return 'STRONG BUY';
    return null;
  }

  protected fibForSymbol(symbol: string) {
    const scan = this.rsiMap().get(symbol.toUpperCase());
    return scan && !scan.usesUnderlyingSecurity && (!scan.analysisTicker || scan.analysisTicker === scan.symbol) ? scan : null;
  }

  protected listingFib(symbol: string) {
    return listingFibonacci(symbol, this.fibForSymbol(symbol)?.fibonacciSwing);
  }
  protected fibRange(symbol: string): string {
    return fibonacciRange(this.listingFib(symbol), (value) => this.demoMode.maskValue(value));
  }
  protected fibDetails(symbol: string): string {
    return this.demoMode.isDemoMode() && this.demoMode.demoStyle() === 'blur'
      ? '' : fibonacciDetails(this.listingFib(symbol), (value) => this.demoMode.maskValue(value));
  }

  protected holdingCurrency(symbol: string): string {
    return currencyCodeForTradingSymbol(symbol);
  }

  protected analysisCurrencyForSymbol(symbol: string): string {
    const result = this.rsiMap().get(symbol.toUpperCase());
    return currencyCodeForAnalysis(symbol, result?.analysisCurrency);
  }

  protected channelForSymbol(symbol: string): RsiScanResult | null {
    return this.rsiMap().get(symbol.toUpperCase()) ?? null;
  }

  protected channelLabel(symbol: string): string {
    const state = this.channelForSymbol(symbol)?.channelState;
    return state === 'THIRD_TOUCH_APPROACHING'
      ? '3rd Rail Approaching'
      : state === 'THIRD_TOUCH_TEST'
        ? '3rd Rail Test'
        : state === 'LOWER_RAIL_APPROACHING'
          ? 'Lower Rail Approaching'
          : state === 'LOWER_RAIL_RETEST'
            ? 'Lower Rail Retest'
            : state === 'REVERSAL_DEVELOPING'
              ? 'Reversal Developing'
              : state === 'BOUNCE_CONFIRMED'
                ? 'Bounce Confirmed'
                : state === 'CHANNEL_BROKEN'
                  ? 'Channel Broken'
                  : '';
  }

  protected channelTooltip(symbol: string): string {
    const channel = this.channelForSymbol(symbol);
    if (!channel || !this.channelLabel(symbol)) return '';
    const touches = channel.channelTouchDetails
      .map(
        (touch) =>
          `#${touch.touchNumber}  ${touch.touchDate.slice(0, 10)}\nRail: ${touch.railPrice.toFixed(2)}\nLow: ${touch.actualLow.toFixed(2)}\nBounce: +${touch.bounceATR.toFixed(2)} ATR`,
      )
      .join('\n\n');
    const interaction =
      channel.priorConfirmedLowerTouches === 2
        ? '3rd Touch'
        : `${channel.priorConfirmedLowerTouches + 1}th Touch`;
    return `RISING CHANNEL\n\nCURRENT STRUCTURE\nState: ${this.channelLabel(symbol)}\nInteraction: ${interaction}\nQuality: ${channel.channelQuality}/100\nEOD Close: ${channel.currentPrice.toFixed(2)}\nLower Rail: ${channel.lowerRailToday.toFixed(2)}\nDistance: ${channel.distanceToLowerRailPercent.toFixed(2)}%\nDistance ATR: ${channel.distanceToLowerRailATR.toFixed(2)}\n\nTOUCH HISTORY\nConfirmed Touches: ${channel.priorConfirmedLowerTouches}\n${touches}\n\nGAP\nNearest Open Gap Above: ${channel.nearestOpenGapAbove?.toFixed(2) ?? '—'}`;
  }

  protected channelSortValue(symbol: string): number {
    const state = this.channelForSymbol(symbol)?.channelState;
    return (
      {
        NONE: 0,
        CHANNEL_ACTIVE: 0,
        THIRD_TOUCH_APPROACHING: 1,
        THIRD_TOUCH_TEST: 2,
        LOWER_RAIL_APPROACHING: 1,
        LOWER_RAIL_RETEST: 2,
        REVERSAL_DEVELOPING: 3,
        BOUNCE_CONFIRMED: 4,
        CHANNEL_BROKEN: 5,
      }[state ?? 'NONE'] ?? 0
    );
  }

  protected priceStructureForSymbol(
    symbol: string,
    summary?: PortfolioSummary,
  ): PriceStructureResult | null {
    const key = symbol.toUpperCase();
    return (
      summary?.priceStructure ??
      this.portfolio.summaries().find((item) => item.item.symbol.toUpperCase() === key)
        ?.priceStructure ??
      this.rsiMap().get(key)?.priceStructure ??
      null
    );
  }

  protected priceStructureLabel(symbol: string, summary?: PortfolioSummary): string {
    const structure = this.priceStructureForSymbol(symbol, summary);
    return formatPriceStructureLabel(this.priceStructureForSymbol(symbol, summary), (value) =>
      this.demoMode.maskValue(value),
    );
  }

  protected priceStructureTooltip(symbol: string, summary?: PortfolioSummary): string {
    return formatPriceStructureTooltip(this.priceStructureForSymbol(symbol, summary), (value) =>
      this.demoMode.maskValue(value),
    );
  }

  protected priceStructureSortValue(symbol: string, summary?: PortfolioSummary): number {
    const structure = this.priceStructureForSymbol(symbol, summary);
    return priceStructureSortRank(this.priceStructureForSymbol(symbol, summary));
  }

  private formatPriceStructureState(state: string): string {
    return state
      .split('_')
      .map((part) => part.charAt(0) + part.slice(1).toLowerCase())
      .join(' ');
  }

  protected fibZoneClass(zone: string): string {
    switch (zone) {
      case 'Value Zone':
        return 'fib-zone-value';
      case 'Key Fib Support':
        return 'fib-zone-key';
      case 'Shallow Pullback':
        return 'fib-zone-shallow';
      case 'Normal Pullback':
        return 'fib-zone-normal';
      case 'Deep Pullback':
        return 'fib-zone-deep';
      case 'Trend Damage':
        return 'fib-zone-damage';
      default:
        return '';
    }
  }

  protected fibStatusClass(status: string): string {
    switch (status) {
      case 'Reclaimed 61.8':
        return 'fib-status-reclaimed';
      case 'Testing 61.8':
        return 'fib-status-testing';
      case 'Above 61.8':
        return 'fib-status-above';
      case 'Below 61.8':
        return 'fib-status-below';
      case 'Below 78.6':
        return 'fib-status-damage';
      default:
        return '';
    }
  }

  protected probClass(prob: string): string {
    if (prob === 'High') return 'prob-high';
    if (prob === 'Medium') return 'prob-medium';
    return 'prob-low';
  }

  protected gapStatusClass(status: GapStatus): string {
    if (status === 'Gap Up - Strong') return 'gap-strong';
    if (status === 'Gap Up - Weak') return 'gap-weak';
    if (status === 'Gap Up - Failed') return 'gap-failed';
    return '';
  }

  protected gapStatusIcon(status: GapStatus): string {
    if (status === 'Gap Up - Strong') return 'trending_up';
    if (status === 'Gap Up - Weak') return 'trending_flat';
    if (status === 'Gap Up - Failed') return 'trending_down';
    return 'remove';
  }

  protected reversalForSymbol(symbol: string): string | null {
    return this.rsiMap().get(symbol.toUpperCase())?.reversalProbability ?? null;
  }

  protected technicalForPortfolio(
    symbol: string,
  ): { label: string; cssClass: string; tooltip: string } | null {
    const vs = this.vsMap().get(symbol.toUpperCase());
    if (!vs) return null;
    const labels: Record<string, string> = {
      DeepValueReversal: 'Deep Value Reversal',
      OverboughtMomentum: 'Overbought Momentum',
      OverboughtPullback: 'Overbought Pullback',
      SidewaysConsolidation: 'Sideways Consolidation',
      MeanReversion: 'Mean Reversion',
      HighVolumeExhaustion: 'High-Volume Exhaustion',
    };
    const classes: Record<string, string> = {
      DeepValueReversal: 'state-reversal',
      OverboughtMomentum: 'state-overbought',
      OverboughtPullback: 'state-pullback',
      SidewaysConsolidation: 'state-sideways',
      MeanReversion: 'state-mean',
      HighVolumeExhaustion: 'state-exhaustion',
    };
    const tooltips: Record<string, string> = {
      DeepValueReversal:
        'Deep Value Reversal: The stock has been beaten down and ignored for a long time, but is finally printing its first technical signs of bottoming out.',
      OverboughtMomentum:
        'Overbought Momentum: The stock is rocketing upward rapidly — technically stretched but buying pressure is overriding standard exhaustion limits.',
      OverboughtPullback:
        'Overbought Pullback: Recently experienced a massive spike. Price started dropping slightly as traders locked in profits, cooling down short-term indicators.',
      SidewaysConsolidation:
        'Sideways Consolidation: Price bouncing inside a tight flat box, resting and gathering energy before the next major directional move.',
      MeanReversion:
        'Mean Reversion: Stretched too far from its mathematical average price and is now snapping back like a rubber band toward its normal baseline.',
      HighVolumeExhaustion:
        'High-Volume Exhaustion: Massive surge on extreme volume but ran out of new buyers at the peak. Price is sliding backward as buying power is spent.',
    };
    const state = vs.technicalState as TechnicalState;
    return {
      label: labels[state] ?? state,
      cssClass: classes[state] ?? 'state-neutral',
      tooltip: tooltips[state] ?? state,
    };
  }

  protected readonly roles = [
    'Core',
    'Strategic',
    'Strategic-Income',
    'Swing',
    'Speculative',
    'Options',
  ] as const;

  protected readonly decisionSources = this.configService.config().decisionSources;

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
        return 'role-strategic';
    }
  }

  updateHoldingRole(row: PortfolioSummary, role: string): void {
    this.portfolio.updateHoldingRole(row.item.id, role);
  }

  updateDecisionSource(row: PortfolioSummary, decisionSource: string | null): void {
    this.portfolio.updateItem(row.item.id, {
      companyName: row.item.companyName,
      shares: row.item.shares,
      averageCostBasis: row.item.averageCostBasis,
      // The API overwrites every transaction field, so omitting these would null them out.
      transactionType: row.item.transactionType,
      accountType: row.item.accountType,
      openDate: row.item.openDate,
      closeDate: row.item.closeDate,
      closingPrice: row.item.closingPrice,
      decisionSource,
      decisionSourceClosed: row.item.decisionSourceClosed,
    });
  }

  updateAggHoldingRole(agg: AggregatePortfolioRow, role: string): void {
    // Update all individual positions that belong to this grouped symbol
    const items = this.portfolio
      .summaries()
      .filter((s) => s.item.symbol === agg.symbol && s.item.transactionType !== 'CLOSE');
    for (const item of items) {
      this.portfolio.updateHoldingRole(item.item.id, role);
    }
  }

  protected analystForSymbol(symbol: string): { price: number; upside: number } | null {
    const r = this.rsiMap().get(symbol.toUpperCase());
    if (!r || !r.analystTargetPrice) return null;
    return { price: r.analystTargetPrice, upside: r.analystTargetUpside };
  }

  /** True while the first Final Action evaluation is still running, so a blank cell is not read as "no action". */
  protected readonly finalActionsLoading = this.finalActions.loading;

  /** loading | error | ready — decides what an empty Final Action cell means (never a decision). */
  protected readonly finalActionsUiState = this.finalActions.uiState;

  protected decisionForPortfolio(
    symbol: string,
    _holdingRole: string | null | undefined,
    item?: import('../../core/models/portfolio.models').PortfolioItem,
  ): import('../../core/services/decision-engine.service').PageDecision | null {
    return this.finalActions.decisionForPortfolio(symbol, item?.id);
  }

  /** Opens the read-only Final Action explanation (decision, technical readings, reasons, evidence freshness). */
  protected openFinalActionDetails(
    symbol: string,
    item?: import('../../core/models/portfolio.models').PortfolioItem | null,
  ): void {
    const result = this.finalActions.resultForPortfolio(symbol, item?.id);
    if (!result) return;
    this.dialog.open(FinalActionDetailsDialogComponent, {
      data: { result },
      autoFocus: 'dialog',
      maxWidth: '95vw',
    });
  }

  protected readonly sortedSummaries = computed(() => {
    const list = [...this.portfolio.summaries()].filter((s) => s.item.transactionType !== 'CLOSE');
    const field = this.sortField();
    const dir = this.sortDir() === 'asc' ? 1 : -1;

    return list.sort((a, b) => {
      const av = this.sortValue(a, field);
      const bv = this.sortValue(b, field);
      if (typeof av === 'number' && typeof bv === 'number') return (av - bv) * dir;
      return String(av).localeCompare(String(bv)) * dir;
    });
  });

  // â”€â”€ Unique filter options â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  protected readonly uniqueRoles = computed<string[]>(() => {
    const set = new Set<string>();
    for (const s of this.portfolio.summaries()) {
      if (s.item.transactionType !== 'CLOSE' && s.item.holdingRole) set.add(s.item.holdingRole);
    }
    return [...set].sort();
  });

  protected readonly uniqueFinalActions = computed<string[]>(() => {
    const set = new Set<string>();
    for (const s of this.portfolio.summaries()) {
      if (s.item.transactionType === 'CLOSE') continue;
      const fa = this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.finalAction;
      if (fa) set.add(fa);
    }
    return [...set].sort();
  });

  protected readonly uniqueIndustries = computed<string[]>(() => {
    const set = new Set<string>();
    for (const s of this.portfolio.summaries()) {
      const ind = s.item.industry || s.quote?.industry;
      if (ind) set.add(ind);
    }
    return [...set].sort();
  });

  protected readonly momentumShiftOptions = [
    'Active Buy Trigger',
    'Active Sell Trigger',
    'Warning',
    'Warning — Overbought Run',
    'Bullish Shift',
    'Bearish Shift',
    'Breakdown',
    'Consolidation / Dip-Buy',
    'Uptrend',
    'Neutral',
  ] as const;

  // â”€â”€ Grid filtered + sorted rows â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  // -- Grid filtered + sorted rows ------------------------------------------
  protected readonly gridRows = computed<GridRow[]>(() => {
    const ticker = this.filterTicker().trim().toLowerCase();
    const filterRole = this.filterRole();
    const filterFinalAction = this.filterFinalAction();
    const filterGainLoss = this.filterGainLoss();
    const industry = this.filterIndustry();
    const filterMomentum = this.filterMomentumShift();
    const filterAccount = this.filterAccount();

    const rows = this.portfolio.summaries().filter((s) => {
      if (s.item.transactionType === 'CLOSE') return false;
      if (
        ticker &&
        !s.item.symbol.toLowerCase().includes(ticker) &&
        !s.item.companyName.toLowerCase().includes(ticker)
      )
        return false;
      if (filterRole && (s.item.holdingRole ?? '') !== filterRole) return false;
      if (filterFinalAction) {
        const fa =
          this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.finalAction ?? '';
        if (fa !== filterFinalAction) return false;
      }
      if (filterGainLoss) {
        const gl = this.gridSortValue(s, 'gainLoss') as number;
        if (filterGainLoss === 'GAIN' ? !(gl > 0) : !(gl < 0)) return false;
      }
      if (industry && (s.item.industry || s.quote?.industry || '') !== industry) return false;
      if (filterAccount && (s.item.accountType ?? '') !== filterAccount) return false;
      if (filterMomentum) {
        const ms =
          this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.momentumShift ?? '';
        if (ms !== filterMomentum) return false;
      }
      return true;
    });

    const col = this.gridSortCol();
    const dir = this.gridSortDir() === 'asc' ? 1 : -1;

    // 1. Group by symbol first (before sorting) to enable aggregate-level sorting
    const groups = new Map<string, PortfolioSummary[]>();
    for (const s of rows) {
      const sym = s.item.symbol;
      if (!groups.has(sym)) groups.set(sym, []);
      groups.get(sym)!.push(s);
    }

    // 2. Sort within each multi-position group by individual row sort value
    for (const group of groups.values()) {
      if (group.length > 1) {
        group.sort((a, b) => this.compareSortValues(this.gridSortValue(a, col), this.gridSortValue(b, col), dir));
      }
    }

    // 3. Sort groups by aggregate value so multi-account groups sort correctly
    const sortedSymbols = [...groups.keys()].sort((symA, symB) => {
      const groupA = groups.get(symA)!;
      const groupB = groups.get(symB)!;
      const av =
        groupA.length === 1 ? this.gridSortValue(groupA[0], col) : this.aggSortValue(groupA, col);
      const bv =
        groupB.length === 1 ? this.gridSortValue(groupB[0], col) : this.aggSortValue(groupB, col);
      return this.compareSortValues(av, bv, dir);
    });

    // 4. Build result rows in sorted group order
    const collapsed = this.collapsedSymbols();
    const result: GridRow[] = [];
    for (const sym of sortedSymbols) {
      const group = groups.get(sym)!;
      if (group.length === 1) {
        result.push(group[0]);
      } else {
        const totalShares = group.reduce((sum, s) => sum + s.item.shares, 0);
        const totalCost = group.reduce(
          (sum, s) => sum + s.item.averageCostBasis * s.item.shares,
          0,
        );
        const totalMv = group.reduce((sum, s) => {
          const p = s.quote?.currentPrice ?? s.item.averageCostBasis;
          return (
            sum +
            (s.item.isManual
              ? (s.item.manualMarketValue ?? s.item.averageCostBasis)
              : p * s.item.shares)
          );
        }, 0);
        const totalDayGain = group.reduce(
          (sum, s) => sum + (s.item.isManual ? 0 : s.item.shares * (s.quote?.change ?? 0)),
          0,
        );
        const accountsList = [
          ...new Set(group.map((s) => s.item.accountType).filter((a): a is string => !!a)),
        ];
        result.push({
          kind: 'aggregate',
          symbol: group[0].item.symbol,
          company: group[0].item.companyName,
          rowCount: group.length,
          totalShares,
          weightedAvgCost: totalShares > 0 ? totalCost / totalShares : 0,
          totalCost,
          totalMarketValue: totalMv,
          totalGainLoss: totalMv - totalCost,
          totalGainLossPct: totalCost > 0 ? ((totalMv - totalCost) / totalCost) * 100 : 0,
          totalDayGain,
          accountsList,
          sector: group[0].item.sector || group[0].quote?.sector || '',
          industry: group[0].item.industry || group[0].quote?.industry || '',
          quote: group[0].quote,
          holdingRole: group[0].item.holdingRole ?? null,
        } satisfies AggregatePortfolioRow);
        if (!collapsed.has(sym)) {
          result.push(...group);
        }
      }
    }
    return result;
  });

  protected readonly gridItemCount = computed(
    () => this.gridRows().filter((r) => !('kind' in r)).length,
  );

  protected isItemRow = (_i: number, row: GridRow): row is PortfolioSummary => !('kind' in row);
  protected isAggRow = (_i: number, row: GridRow): row is AggregatePortfolioRow =>
    'kind' in row && (row as AggregatePortfolioRow).kind === 'aggregate';

  // Template cast helpers (Angular doesn't narrow union types in @if blocks)
  protected asItem = (row: GridRow) => row as PortfolioSummary;
  protected asAgg = (row: GridRow) => row as AggregatePortfolioRow;

  // Symbols that have a group header (used to style child rows with indentation)
  protected readonly groupedSymbols = computed<Set<string>>(() => {
    const set = new Set<string>();
    for (const r of this.gridRows()) {
      if ('kind' in r) set.add(r.symbol);
    }
    return set;
  });

  protected toggleGroup(symbol: string, event: Event): void {
    event.stopPropagation();
    this.collapsedSymbols.update((set) => {
      const next = new Set(set);
      if (next.has(symbol)) next.delete(symbol);
      else next.add(symbol);
      return next;
    });
  }

  private gridSortValue(s: PortfolioSummary, col: GridSortCol): number | string | null {
    const price = s.quote?.currentPrice ?? s.item.averageCostBasis;
    const mv = s.item.isManual
      ? (s.item.manualMarketValue ?? s.item.averageCostBasis)
      : price * s.item.shares;
    const cost = s.item.averageCostBasis * s.item.shares;
    const rsi = this.rsiForSymbol(s.item.symbol) ?? 0;
    switch (col) {
      case 'symbol':
        return s.item.symbol;
      case 'company':
        return s.item.companyName;
      case 'accountType':
        return s.item.accountType ?? '';
      case 'sector':
        return s.item.sector || s.quote?.sector || '';
      case 'industry':
        return s.item.industry || s.quote?.industry || '';
      case 'shares':
        return s.item.shares;
      case 'avgCost':
        return s.item.averageCostBasis;
      case 'price':
        return price;
      case 'marketValue':
        return mv;
      case 'portfolioPct': {
        const grandTotal = this.portfolioGrandTotal();
        return grandTotal > 0 ? (mv / grandTotal) * 100 : 0;
      }
      case 'gainLoss':
        return mv - cost;
      case 'gainLossPct':
        return cost > 0 ? ((mv - cost) / cost) * 100 : 0;
      case 'rsi':
        return rsi;
      case 'changePct':
        return s.quote?.changePercent ?? 0;
      case 'dayGain':
        return s.item.isManual ? 0 : s.item.shares * (s.quote?.change ?? 0);
      case 'age':
        return this.stockAge(s.item.openDate) ?? 0;
      case 'holdingRole':
        return s.item.holdingRole ?? 'Strategic';
      case 'trendSetup':
        return (
          this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.trendSetup ?? ''
        );
      case 'momentumShift':
        return (
          this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.momentumShift ?? ''
        );
      case 'channel':
        return this.channelSortValue(s.item.symbol);
      case 'priceStructure':
        return this.priceStructureSortValue(s.item.symbol, s);
      case 'finalAction':
        return (
          this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.finalAction ?? ''
        );
      case 'maStatus':
        return this.maStatusForSymbol(s.item.symbol) === 'STRONG BUY' ? 1 : 0;
      case 'fibSwing':
        return this.listingFib(s.item.symbol)?.swingLow ?? 0;
      case 'fib38_2':
        return this.fibForSymbol(s.item.symbol)?.fib38_2 ?? 0;
      case 'fib50':
        return this.fibForSymbol(s.item.symbol)?.fib50 ?? 0;
      case 'fib61_8':
        return this.fibForSymbol(s.item.symbol)?.fib61_8 ?? 0;
      case 'fib78_6':
        return this.fibForSymbol(s.item.symbol)?.fib78_6 ?? 0;
      case 'fibZone':
        return this.fibForSymbol(s.item.symbol)?.fibZone ?? '';
      case 'fibStatus':
        return this.fibForSymbol(s.item.symbol)?.fibStatus ?? '';
      case 'fibDist':
        return this.fibForSymbol(s.item.symbol)?.distanceToFib61_8Pct ?? 0;
      case 'fwdDivPerShare':
        return s.item.isManual ? null : forwardSortValue(s.quote, 'perShare');
      case 'fwdYieldPct':
        return s.item.isManual ? null : forwardSortValue(s.quote, 'yield');
      default:
        return 0;
    }
  }

  /** Orders sort values; unavailable (null) values go last whichever direction is chosen. */
  private compareSortValues(av: number | string | null, bv: number | string | null, dir: 1 | -1): number {
    if (av === null || bv === null) return av === bv ? 0 : av === null ? 1 : -1;
    if (typeof av === 'number' && typeof bv === 'number') return (av - bv) * dir;
    return String(av).localeCompare(String(bv)) * dir;
  }

  /** Computes a sort value for a multi-account aggregate group. */
  private aggSortValue(group: PortfolioSummary[], col: GridSortCol): number | string | null {
    const grandTotal = this.portfolioGrandTotal();
    const totalMv = group.reduce((sum, s) => {
      const p = s.quote?.currentPrice ?? s.item.averageCostBasis;
      return (
        sum +
        (s.item.isManual
          ? (s.item.manualMarketValue ?? s.item.averageCostBasis)
          : p * s.item.shares)
      );
    }, 0);
    const totalCost = group.reduce((sum, s) => sum + s.item.averageCostBasis * s.item.shares, 0);
    switch (col) {
      case 'symbol':
        return group[0].item.symbol;
      case 'company':
        return group[0].item.companyName;
      case 'sector':
        return group[0].item.sector || group[0].quote?.sector || '';
      case 'industry':
        return group[0].item.industry || group[0].quote?.industry || '';
      case 'shares':
        return group.reduce((sum, s) => sum + s.item.shares, 0);
      case 'price':
        return group[0].quote?.currentPrice ?? group[0].item.averageCostBasis;
      case 'marketValue':
        return totalMv;
      case 'portfolioPct':
        return grandTotal > 0 ? (totalMv / grandTotal) * 100 : 0;
      case 'gainLoss':
        return totalMv - totalCost;
      case 'gainLossPct':
        return totalCost > 0 ? ((totalMv - totalCost) / totalCost) * 100 : 0;
      case 'dayGain':
        return group.reduce(
          (sum, s) => sum + (s.item.isManual ? 0 : s.item.shares * (s.quote?.change ?? 0)),
          0,
        );
      case 'changePct':
        return group[0].quote?.changePercent ?? 0;
      case 'holdingRole':
        return group[0].item.holdingRole ?? 'Strategic';
      default:
        return this.gridSortValue(group[0], col);
    }
  }

  onGridSortChange(sort: Sort): void {
    if (!sort.active || sort.direction === '') return;
    this.gridSortCol.set(sort.active as GridSortCol);
    this.gridSortDir.set(sort.direction as SortDir);
  }

  clearGridFilters(): void {
    this.filterTicker.set('');
    this.filterRole.set('');
    this.filterFinalAction.set('');
    this.filterGainLoss.set('');
    this.filterIndustry.set('');
    this.filterMomentumShift.set('');
    this.filterAccount.set('');
  }

  get hasActiveFilters(): boolean {
    return !!(
      this.filterTicker() ||
      this.filterRole() ||
      this.filterFinalAction() ||
      this.filterGainLoss() ||
      this.filterIndustry() ||
      this.filterMomentumShift() ||
      this.filterAccount()
    );
  }

  /** Returns how many whole days a position has been held (today − open date). */
  protected stockAge(openDate: string | null | undefined): number | null {
    if (!openDate) return null;
    const ms = Date.now() - new Date(openDate).getTime();
    return Math.floor(ms / (1000 * 60 * 60 * 24));
  }

  private sortValue(s: PortfolioSummary, field: SortField): number | string {
    const price = s.quote?.currentPrice ?? s.item.averageCostBasis;
    const marketValue = s.item.isManual
      ? (s.item.manualMarketValue ?? s.item.averageCostBasis)
      : price * s.item.shares;
    const cost = s.item.averageCostBasis * s.item.shares;
    switch (field) {
      case 'marketValue':
        return marketValue;
      case 'gainLoss':
        return marketValue - cost;
      case 'gainLossPct':
        return cost > 0 ? ((marketValue - cost) / cost) * 100 : 0;
      case 'sector':
        return s.item.sector ?? '';
      case 'industry':
        return s.item.industry ?? '';
      case 'symbol':
        return s.item.symbol;
      default:
        return 0;
    }
  }

  toggleSortDir(): void {
    this.sortDir.update((d) => (d === 'asc' ? 'desc' : 'asc'));
  }

  setSortField(field: SortField): void {
    if (this.sortField() === field) {
      this.toggleSortDir();
    } else {
      this.sortField.set(field);
      this.sortDir.set('desc');
    }
  }

  exportCsv(): void {
    const rows: string[][] = [
      [
        'Asset Type',
        'Symbol',
        'Company',
        'Account Type',
        'Sector',
        'Industry',
        'Shares / Contracts',
        'Avg Cost',
        'Current Price',
        'Market Value',
        'Gain/Loss',
        'Gain/Loss %',
        'Day $',
        'Daily Change',
        'Daily Change %',
        'RSI (14)',
        'Role',
        'Technical Trend Setup',
        'Technical Momentum Shift',
        'Price Structure',
        'Final Action (Portfolio Decision)',
        'Actionable',
        'Decision Reason Codes',
        'Decision Status',
        'Last Evaluated (UTC)',
        'Data As Of',
        'Fwd Div/Share',
        'Fwd Yield %',
      ],
    ];

    // ── Stocks ──────────────────────────────────────────────────────────────
    // Export ALL individual open stock records directly from portfolio.summaries()
    // to avoid the collapsed-group issue where gridRows() omits child rows.
    const openSummaries = this.portfolio
      .summaries()
      .filter((s) => s.item.transactionType !== 'CLOSE' && !s.item.isManual);
    for (const s of openSummaries) {
      const price = s.quote?.currentPrice ?? s.item.averageCostBasis;
      const marketValue = price * s.item.shares;
      const cost = s.item.averageCostBasis * s.item.shares;
      const gainLoss = marketValue - cost;
      const gainLossPct = cost > 0 ? ((gainLoss / cost) * 100).toFixed(2) : '0';
      const rsiVal = this.rsiForSymbol(s.item.symbol);
      rows.push([
        'Stock',
        s.item.symbol,
        s.item.companyName,
        s.item.accountType ?? '',
        s.item.sector ?? s.quote?.sector ?? '',
        s.item.industry ?? s.quote?.industry ?? '',
        s.item.shares.toString(),
        s.item.averageCostBasis.toFixed(2),
        price.toFixed(2),
        marketValue.toFixed(2),
        gainLoss.toFixed(2),
        gainLossPct,
        (s.item.shares * (s.quote?.change ?? 0)).toFixed(2),
        (s.quote?.change ?? 0).toFixed(2),
        (s.quote?.changePercent ?? 0).toFixed(2),
        rsiVal !== null ? rsiVal.toFixed(1) : '',
        s.item.holdingRole ?? 'Strategic',
        this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.trendSetup ?? '',
        this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.momentumShift ?? '',
        this.priceStructureLabel(s.item.symbol, s),
        this.decisionForPortfolio(s.item.symbol, s.item.holdingRole, s.item)?.finalAction ?? '',
        this.finalActions.resultForPortfolio(s.item.symbol, s.item.id)?.isActionable ? 'Yes' : 'No',
        (this.finalActions.resultForPortfolio(s.item.symbol, s.item.id)?.reasonCodes ?? []).join('; '),
        this.finalActions.resultForPortfolio(s.item.symbol, s.item.id)?.evaluationState ?? '',
        this.finalActions.resultForPortfolio(s.item.symbol, s.item.id)?.lastSuccessfulEvaluationUtc ?? '',
        this.finalActions.resultForPortfolio(s.item.symbol, s.item.id)?.dataAsOfDate ?? '',
        // Plain numbers in the quote currency; blank when the estimate is unavailable (never 0 for unknown).
        forwardSortValue(s.quote, 'perShare')?.toString() ?? '',
        forwardSortValue(s.quote, 'yield')?.toFixed(2) ?? '',
      ]);
    }

    // ── Cash ────────────────────────────────────────────────────────────────
    const grandTotal =
      this.portfolio.totalValue() +
      this.cashState.totalCash() +
      this.optionState.totalMarketValue();

    for (const c of this.cashState.totalsByAccount()) {
      const pct = grandTotal > 0 ? ((c.total / grandTotal) * 100).toFixed(2) : '0';
      rows.push([
        'Cash',
        'CASH',
        c.accountType,
        c.accountType,
        '',
        '',
        '',
        c.total.toFixed(2),
        '',
        c.total.toFixed(2),
        '0.00',
        pct,
        '0.00',
        '0.00',
        '',
        '',
        '',
        '',
        '',
        '',
        '',
        '',
        '',
      ]);
    }

    // ── Options ─────────────────────────────────────────────────────────────
    for (const a of this.optionState.analyses().filter((a) => a.item.transactionType !== 'CLOSE')) {
      const pct = grandTotal > 0 ? ((a.marketValue / grandTotal) * 100).toFixed(2) : '0';
      const cost = a.item.premium * a.item.numberOfContracts * 100;
      const gainLoss = a.marketValue - cost;
      const gainLossPct = cost > 0 ? ((gainLoss / cost) * 100).toFixed(2) : '0';
      const desc = `${a.item.positionType} $${a.item.strike} exp ${a.item.expirationDate.split('T')[0]}`;
      rows.push([
        'Option',
        a.item.underlyingTicker,
        desc,
        a.item.accountType ?? '',
        '',
        '',
        a.item.numberOfContracts.toString(),
        a.item.premium.toFixed(2),
        a.item.marketPrice.toFixed(2),
        a.marketValue.toFixed(2),
        gainLoss.toFixed(2),
        gainLossPct,
        '0.00',
        '0.00',
        '',
        '',
        'Options',
        '',
        '',
        '',
        '',
        '',
        '',
      ]);
    }

    // Cash and option rows carry no decision columns: pad every row to the header width.
    const width = rows[0].length;
    for (const r of rows) while (r.length < width) r.push('');

    this.downloadCsv(rows, 'portfolio.csv');
  }

  private downloadCsv(rows: string[][], filename: string): void {
    const csv = rows.map((r) => r.map((c) => `"${c.replace(/"/g, '""')}"`).join(',')).join('\r\n');
    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    a.click();
    URL.revokeObjectURL(url);
  }

  /**
   * Opens the shared Manage Risk dialog for this holding. The dialog works per account + symbol, so the figures it
   * shows are summed across that account's open lots of the security, not just the clicked row.
   */
  openManageRisk(s: PortfolioSummary): void {
    const account = s.item.accountType;
    if (!account || s.item.isManual) return;
    openManageRiskDialog(this.dialog, {
      account,
      symbol: s.item.symbol,
      companyName: s.item.companyName,
      role: s.item.holdingRole,
    });
  }

  /** Records an additional purchase of a held security as a new OPEN lot; existing lots and history are untouched. */
  openAddPosition(s: PortfolioSummary): void {
    this.dialog.open(AddStockDialogComponent, {
      data: {
        symbol: s.item.symbol,
        companyName: s.item.companyName,
        accountType: s.item.accountType,
        holdingRole: s.item.holdingRole,
        decisionSource: s.item.decisionSource,
      } satisfies AddStockDialogData,
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  canClosePosition(s: PortfolioSummary): boolean {
    return s.item.transactionType === 'OPEN' && !s.item.isManual && s.item.shares > 0;
  }

  closePosition(s: PortfolioSummary): void {
    void this.closer.openForLot(s.item.id);
  }

  openEditGridRow(s: PortfolioSummary): void {
    this.dialog.open(EditPositionDialogComponent, {
      data: {
        item: s.item,
        submit: (result: EditPositionDialogResult) =>
          new Promise<string | null>((resolve) =>
            this.portfolio.updateItem(
              s.item.id,
              {
                companyName: result.companyName,
                shares: result.shares,
                averageCostBasis: result.averageCostBasis,
                sector: result.sector,
                industry: result.industry,
                overrideSector: result.overrideSector,
                transactionType: result.transactionType,
                accountType: result.accountType,
                openDate: result.openDate,
                closeDate: result.closeDate,
                closingPrice: result.closingPrice,
                decisionSource: result.decisionSource,
                decisionSourceClosed: result.decisionSourceClosed,
                holdingRole: result.holdingRole,
              },
              { success: () => resolve(null), failure: (message) => resolve(message) },
            ),
          ),
      } satisfies EditPositionDialogData,
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  openSecurityAnalysisMapping(s: PortfolioSummary): void {
    this.dialog.open(SecurityAnalysisMappingDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: { tradingTicker: s.item.symbol },
    });
  }

  confirmDeleteGridRow(s: PortfolioSummary): void {
    this.dialog
      .open(ConfirmDialogComponent, {
        data: {
          title: 'Remove Position',
          message: `Remove ${s.item.symbol} (${s.item.companyName}) from your portfolio? This cannot be undone.`,
          confirmLabel: 'Remove',
          danger: true,
        },
        width: '400px',
      })
      .afterClosed()
      .subscribe((confirmed: boolean) => {
        if (confirmed) this.portfolio.deleteItem(s.item.id, s.item.symbol);
      });
  }

  openAddStockDialog(): void {
    this.dialog.open(AddStockDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  openAddManualDialog(): void {
    this.dialog.open(AddManualDialogComponent, { width: '480px', maxWidth: '95vw' });
  }

  openAddCashDialog(): void {
    this.dialog.open(AddCashDialogComponent, { width: '420px', maxWidth: '95vw' });
  }

  openAddOptionDialog(): void {
    this.dialog.open(AddOptionDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  openEditCashDialog(item: CashItem): void {
    this.dialog.open(EditCashDialogComponent, {
      data: { item } satisfies EditCashDialogData,
      width: '420px',
      maxWidth: '95vw',
    });
  }

  openAdjustCashBalanceDialog(accountType: string, currentTotal: number): void {
    this.dialog.open(AdjustCashBalanceDialogComponent, {
      data: { accountType, currentTotal } satisfies AdjustCashBalanceDialogData,
      width: '420px',
      maxWidth: '95vw',
    });
  }

  openEditOptionDialog(analysis: OptionAnalysis): void {
    this.dialog.open(EditOptionDialogComponent, {
      data: { item: analysis.item } satisfies EditOptionDialogData,
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  updateOptionDecisionSource(analysis: OptionAnalysis, decisionSource: string | null): void {
    this.optionState.updateItem(analysis.item.id, {
      underlyingTicker: analysis.item.underlyingTicker,
      positionType: analysis.item.positionType,
      expirationDate: analysis.item.expirationDate,
      strike: analysis.item.strike,
      premium: analysis.item.premium,
      numberOfContracts: analysis.item.numberOfContracts,
      marketPrice: analysis.item.marketPrice,
      transactionType: analysis.item.transactionType,
      accountType: analysis.item.accountType,
      openDate: analysis.item.openDate,
      closeDate: analysis.item.closeDate,
      closingPrice: analysis.item.closingPrice,
      decisionSource,
      decisionSourceClosed: analysis.item.decisionSourceClosed,
    });
  }

  /** Inline update of the option's current market price from the grid cell */
  updateOptionMarketPrice(analysis: OptionAnalysis, rawValue: string): void {
    const price = parseFloat(rawValue);
    if (!isFinite(price) || price < 0) return;
    this.optionState.updateItem(analysis.item.id, {
      underlyingTicker: analysis.item.underlyingTicker,
      positionType: analysis.item.positionType,
      expirationDate: analysis.item.expirationDate,
      strike: analysis.item.strike,
      premium: analysis.item.premium,
      numberOfContracts: analysis.item.numberOfContracts,
      marketPrice: price,
      transactionType: analysis.item.transactionType,
      accountType: analysis.item.accountType,
      openDate: analysis.item.openDate,
      closeDate: analysis.item.closeDate,
      closingPrice: analysis.item.closingPrice,
      decisionSource: analysis.item.decisionSource,
      decisionSourceClosed: analysis.item.decisionSourceClosed,
    });
  }

  confirmDeleteCash(item: CashItem): void {
    this.dialog
      .open(ConfirmDialogComponent, {
        data: {
          title: 'Remove Cash Position',
          message: `Remove "${item.description}" ($${item.amount.toFixed(2)}) from your portfolio?`,
          confirmLabel: 'Remove',
          danger: true,
        },
        width: '400px',
      })
      .afterClosed()
      .subscribe((confirmed: boolean) => {
        if (confirmed) this.cashState.deleteItem(item.id);
      });
  }

  confirmDeleteOption(analysis: OptionAnalysis): void {
    this.dialog
      .open(ConfirmDialogComponent, {
        data: {
          title: 'Remove Option Position',
          message: `Remove ${analysis.item.underlyingTicker} ${analysis.item.positionType} $${analysis.item.strike} exp ${analysis.item.expirationDate.split('T')[0]}?`,
          confirmLabel: 'Remove',
          danger: true,
        },
        width: '400px',
      })
      .afterClosed()
      .subscribe((confirmed: boolean) => {
        if (confirmed) this.optionState.deleteItem(analysis.item.id);
      });
  }

  // ── Option state helpers ──────────────────────────────────────────────────
  optionStateClass(state: string): string {
    switch (state) {
      case 'FREE_TRADE_MILESTONE':
        return 'os-free-trade';
      case 'INTRINSIC_CRACKED':
        return 'os-cut';
      case 'TEMPORARILY_BROKEN':
        return 'os-cut';
      case 'TARGET_ACHIEVED':
        return 'os-target';
      case 'VELOCITY_INVERSION':
        return 'os-momentum';
      case 'TREND_REVERSED':
        return 'os-cut';
      case 'VOLATILITY_EXPANSION':
        return 'os-target';
      case 'MONITOR':
        return 'os-monitor';
      default:
        return 'os-monitor';
    }
  }

  actionClass(action: string): string {
    if (action.startsWith('🟥')) return 'oa-exit';
    if (action.startsWith('🟩')) return 'oa-profit';
    if (action.startsWith('🟨')) return 'oa-caution';
    return 'oa-monitor';
  }

  openImportDialog(): void {
    this.dialog
      .open(ImportStocksDialogComponent, { width: '640px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe((imported) => {
        if (imported) this.scanner.refresh(true);
      });
  }

  confirmBulkDelete(): void {
    const count = this.portfolio.selectedCount();
    this.dialog
      .open(ConfirmDialogComponent, {
        data: {
          title: 'Remove Positions',
          message: `Remove all ${count} selected positions? This cannot be undone.`,
          confirmLabel: `Remove ${count}`,
          danger: true,
        },
        width: '400px',
      })
      .afterClosed()
      .subscribe((confirmed: boolean) => {
        if (confirmed) this.portfolio.deleteSelectedAsync();
      });
  }

  refresh(): void {
    this.appRefresh.refreshAll();
  }

  backupPortfolioData(): void {
    this.api.backupPortfolio().subscribe({
      next: (items) => {
        const backup = {
          exportedAt: new Date().toISOString(),
          type: 'portfolio',
          items,
        };
        const blob = new Blob([JSON.stringify(backup, null, 2)], {
          type: 'application/json;charset=utf-8;',
        });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `portfolio-backup-${new Date().toISOString().slice(0, 10)}.json`;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: () => console.error('[Portfolio] Backup failed'),
    });
  }

  onPortfolioRestoreFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    input.value = '';

    const reader = new FileReader();
    reader.onload = (e) => {
      try {
        const backup = JSON.parse(e.target?.result as string);
        if (backup.type !== 'portfolio') {
          console.error('[Portfolio] Invalid backup type:', backup.type);
          return;
        }
        const confirmed = window.confirm(
          `This will REPLACE all ${this.portfolio.summaries().length} portfolio items with the backup from ${backup.exportedAt?.slice(0, 10) ?? 'unknown date'} (${backup.items?.length ?? 0} items). Continue?`,
        );
        if (!confirmed) return;

        this.api.restorePortfolio({ items: backup.items ?? [] }).subscribe({
          next: () => this.portfolio.refresh(),
          error: (error: unknown) =>
            this.accountTypeSnackBar.open(accountTypeError(error), 'Dismiss', { duration: 7000 }),
        });
      } catch {
        console.error('[Portfolio] Invalid backup file');
      }
    };
    reader.readAsText(file);
  }
}
