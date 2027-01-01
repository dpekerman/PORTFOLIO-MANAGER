import { ChangeDetectionStrategy, Component, computed, effect, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute } from '@angular/router';
import {
  TradingDecisionPlan,
  TradingDecisionFilter,
  TradingDecisionRow,
  TradingDecisionSortKey,
} from '../../core/models/portfolio.models';
import {
  TradingDecisionLimit,
  TradingDecisionRoleFilter,
  TradingDecisionsStore,
} from '../../core/store/trading-decisions.store';
import { TradingDecisionSummaryCardsComponent } from './trading-decision-summary-cards.component';
import { TradingDecisionsGridComponent } from './trading-decisions-grid.component';
import { ManualPlanDialogComponent } from './manual-plan-dialog.component';
import { ArchivedManualPlansDialogComponent } from './archived-manual-plans-dialog.component';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../shared/confirm-dialog/confirm-dialog.component';
import { AddStockDialogComponent, AddStockDialogData } from '../portfolio/add-stock-dialog/add-stock-dialog.component';
import { openManageRiskDialog } from '../../shared/manage-risk-dialog/manage-risk-dialog.component';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { exportTradingDecisions } from './trading-decisions-export';
import { SwingClosePositionService } from '../../core/services/swing-close-position.service';

@Component({
  selector: 'app-trading-decisions-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
    TradingDecisionSummaryCardsComponent,
    TradingDecisionsGridComponent,
  ],
  templateUrl: './trading-decisions-page.component.html',
  styleUrl: './trading-decisions-page.component.scss',
})
export class TradingDecisionsPageComponent {
  protected readonly store = inject(TradingDecisionsStore);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly demo = inject(DemoModeStore);
  private readonly route = inject(ActivatedRoute);
  private readonly closePositions = inject(SwingClosePositionService);
  private deepLinkApplied = false;

  constructor() {
    this.store.beginPageVisit();
    const symbol = this.route.snapshot.queryParamMap.get('symbol')?.trim();
    if (symbol) {
      this.store.setFilter('All');
      this.store.setSearch(symbol);
      effect(() => {
        if (this.deepLinkApplied) return;
        const row = this.store.allRows().find(
          (candidate) => candidate.symbol.toLowerCase() === symbol.toLowerCase(),
        );
        if (!row) return;
        this.deepLinkApplied = true;
        this.store.select(row.rowKey);
      });
    }
  }

  protected readonly filteredCount = computed(() => this.store.rows().length);
  protected readonly matchingCount = computed(() => this.store.matchingRows().length);
  protected readonly visibleLabel = computed(() => {
    const filter = this.store.filter();
    return filter === 'All'
      ? 'All Decisions'
      : filter === 'Watch'
        ? 'Watch Candidates'
        : filter;
  });

  protected refreshQuotes(): void {
    this.store.refreshQuotes();
  }

  protected search(event: Event): void {
    this.store.setSearch((event.target as HTMLInputElement).value);
  }

  protected setRole(role: TradingDecisionRoleFilter): void {
    this.store.setRoleFilter(role);
  }

  protected setFilter(filter: TradingDecisionFilter): void {
    this.store.toggleFilter(filter);
  }

  protected setLimit(limit: TradingDecisionLimit): void {
    this.store.setLimit(limit);
  }

  protected setSort(key: TradingDecisionSortKey, direction: 'asc' | 'desc'): void {
    this.store.setSort(key, direction);
  }

  protected async hideForToday(rowKey: string): Promise<void> {
    const row = this.store.allRows().find((candidate) => candidate.rowKey === rowKey);
    const confirmed = await this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        data: {
          title: `Hide ${row?.symbol ?? 'this decision'} for today?`,
          message:
            'This hides the system decision from today’s board only. It does not close the recommendation, change FINAL ACTION, alter a manual plan, or change monitoring and risk records.',
          confirmLabel: 'Hide for today',
          cancelLabel: 'Keep visible',
        },
      })
      .afterClosed()
      .toPromise();
    if (!confirmed) return;
    await this.store.hide(rowKey);
  }

  protected setManualPlan(row: TradingDecisionRow): void {
    this.dialog.open(ManualPlanDialogComponent, {
      data: { row },
      width: '720px',
      maxWidth: 'calc(100vw - 24px)',
      autoFocus: 'first-tabbable',
    });
  }

  protected editManualPlan(plan: TradingDecisionPlan): void {
    const row = this.store.response()?.rows.find((item) =>
      item.manualPlans?.some((candidate) => candidate.id === plan.id),
    );
    this.dialog.open(ManualPlanDialogComponent, {
      data: { plan, row },
      width: '720px',
      maxWidth: 'calc(100vw - 24px)',
      autoFocus: false,
    });
  }

  protected showArchivedPlans(): void {
    this.dialog.open(ArchivedManualPlansDialogComponent, {
      width: '760px',
      maxWidth: 'calc(100vw - 24px)',
    });
  }

  protected async archiveManualPlan(plan: TradingDecisionPlan): Promise<void> {
    const confirmed = await this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        data: {
          title: `Remove My Plan for ${plan.symbol}?`,
          message:
            'Remove your personal plan for this security? The plan will be archived. Application recommendations, portfolio holdings and Swing Risk Plans remain unchanged.',
          confirmLabel: 'Remove My Plan',
          cancelLabel: 'Keep active',
          danger: true,
        },
      })
      .afterClosed()
      .toPromise();
    if (!confirmed) return;
    try {
      await this.store.archiveManual(plan);
    } catch {
      // The store error remains visible on the board.
    }
  }

  protected openAddPosition(row: TradingDecisionRow): void {
    this.dialog.open(AddStockDialogComponent, {
      data: {
        symbol: row.symbol,
        companyName: row.companyName,
        holdingRole: row.role,
        decisionSource: 'Manual',
      } satisfies AddStockDialogData,
      width: '620px',
      maxWidth: '95vw',
      maxHeight: '95vh',
    });
  }

  protected openManageRisk(row: TradingDecisionRow): void {
    const risk = row.details.savedRisk[0];
    if (!risk) {
      this.snackBar.open('No verified account/risk context is available for this row.', 'Close', {
        duration: 5000,
      });
      return;
    }
    openManageRiskDialog(this.dialog, {
      account: risk.account,
      symbol: row.symbol,
      companyName: row.companyName,
      role: row.role ?? undefined,
    });
  }

  protected closePosition(row: TradingDecisionRow): void {
    void this.closePositions.openForSymbol(row.symbol);
  }

  protected export(format: 'csv' | 'xlsx'): void {
    if (this.demo.isDemoMode()) {
      this.snackBar.open('Export is disabled in demo mode.', 'Close', { duration: 4000 });
      return;
    }
    const response = this.store.response();
    if (!response) return;
    exportTradingDecisions({
      format,
      rows: this.store.matchingRows(),
      filter: this.visibleLabel(),
      roleFilter: this.store.roleFilter(),
      search: this.store.search(),
      tradingDate: response.tradingDate,
    });
  }
}
