import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormField, form } from '@angular/forms/signals';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef, MAT_DIALOG_DATA } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBar } from '@angular/material/snack-bar';
import { debounceTime, distinctUntilChanged, Subject, switchMap } from 'rxjs';
import {
  CreateTradingDecisionPlanRequest,
  SymbolSearchResult,
  TradingDecisionPlan,
  TradingDecisionPlanIntent,
  TradingDecisionPlanRole,
  TradingDecisionLevelDirection,
  TradingDecisionRow,
  UpdateTradingDecisionPlanRequest,
} from '../../core/models/portfolio.models';
import { PortfolioApiService } from '../../core/services/portfolio-api.service';
import { TradingDecisionsStore } from '../../core/store/trading-decisions.store';
import { DemoModeStore } from '../../core/store/demo-mode.store';

export interface ManualPlanDialogData {
  plan?: TradingDecisionPlan;
  row?: TradingDecisionRow;
}

interface ManualPlanTemplate {
  label: string;
  intent: TradingDecisionPlanIntent | null;
  action: string | null;
}

interface ManualPlanFormValue {
  symbol: string;
  companyName: string;
  role: TradingDecisionPlanRole;
  intent: TradingDecisionPlanIntent;
  manualAction: string;
  entryPrice: number | null;
  entryDirection: TradingDecisionLevelDirection | null;
  targetPrice: number | null;
  targetDirection: TradingDecisionLevelDirection | null;
  stopPrice: number | null;
  stopDirection: TradingDecisionLevelDirection | null;
  currency: 'CAD' | 'USD';
  percentage: number | null;
  quantity: number | null;
  nextCondition: string;
  notes: string;
  isIllustrative: boolean;
}

@Component({
  selector: 'app-manual-plan-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormField,
    MatAutocompleteModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
    MatTooltipModule,
  ],
  templateUrl: './manual-plan-dialog.component.html',
  styleUrl: './manual-plan-dialog.component.scss',
})
export class ManualPlanDialogComponent {
  private readonly api = inject(PortfolioApiService);
  private readonly store = inject(TradingDecisionsStore);
  private readonly dialogRef = inject(MatDialogRef<ManualPlanDialogComponent>);
  private readonly data = inject<ManualPlanDialogData | null>(MAT_DIALOG_DATA, { optional: true });
  private readonly snackBar = inject(MatSnackBar);
  private readonly demo = inject(DemoModeStore);
  private readonly searchSubject = new Subject<string>();

  protected readonly searchResults = signal<SymbolSearchResult[]>([]);
  protected readonly searching = signal(false);
  protected readonly editing = !!this.data?.plan;
  protected readonly formModel = signal<ManualPlanFormValue>(this.initialValue());
  protected readonly manualForm = form(this.formModel);
  protected readonly roles: TradingDecisionPlanRole[] = ['Swing', 'Non-Swing'];
  protected readonly intents: TradingDecisionPlanIntent[] = ['BUY', 'ADD', 'SELL', 'TRIM', 'PROTECT', 'WATCH'];
  protected readonly directions: readonly {
    value: TradingDecisionLevelDirection;
    label: string;
  }[] = [
    { value: 'Down', label: 'At or below' },
    { value: 'Up', label: 'At or above' },
  ];
  protected readonly template = signal('');
  protected readonly templates: readonly ManualPlanTemplate[] = [
    { label: 'BUY Starter Position', intent: 'BUY', action: 'BUY Starter Position' },
    { label: 'ADD on Pullback', intent: 'ADD', action: 'ADD on Pullback' },
    { label: 'TRIM Partial / On Strength', intent: 'TRIM', action: 'TRIM Partial / On Strength' },
    { label: 'SELL / EXIT', intent: 'SELL', action: 'SELL / EXIT' },
    { label: 'PROTECT / Hold + Raise Stop', intent: 'PROTECT', action: 'PROTECT / Hold + Raise Stop' },
    { label: 'WATCH for Confirmation', intent: 'WATCH', action: 'WATCH for Confirmation' },
    { label: 'REDUCE / ROTATE', intent: 'SELL', action: 'REDUCE / ROTATE' },
    { label: 'CUSTOM', intent: null, action: null },
  ];
  protected readonly contextRow = this.data?.row ?? null;

  protected readonly valid = computed(() => {
    const value = this.formModel();
    return (
      value.symbol.trim().length > 0 &&
      value.companyName.trim().length > 0 &&
      value.manualAction.trim().length >= 2 &&
      value.manualAction.trim().length <= 120 &&
      this.positiveOrNull(value.entryPrice) &&
      this.positiveOrNull(value.targetPrice) &&
      this.positiveOrNull(value.stopPrice) &&
      this.directionMatchesPrice(value.entryPrice, value.entryDirection) &&
      this.directionMatchesPrice(value.targetPrice, value.targetDirection) &&
      this.directionMatchesPrice(value.stopPrice, value.stopDirection) &&
      this.positiveOrNull(value.quantity) &&
      (value.percentage === null || (value.percentage > 0 && value.percentage <= 100))
      && (value.nextCondition?.length ?? 0) <= 500
      && (value.notes?.length ?? 0) <= 2000
    );
  });

  constructor() {
    this.searchSubject
      .pipe(
        takeUntilDestroyed(),
        debounceTime(350),
        distinctUntilChanged(),
        switchMap((query) => {
          if (query.trim().length < 1) {
            this.searching.set(false);
            return [];
          }
          this.searching.set(true);
          return this.api.searchSymbols(query);
        }),
      )
      .subscribe({
        next: (results) => {
          this.searchResults.set(results.slice(0, 8));
          this.searching.set(false);
        },
        error: () => this.searching.set(false),
      });
    this.store.clearManualError();
  }

  protected onSymbolInput(event: Event): void {
    this.searchSubject.next((event.target as HTMLInputElement).value);
  }

  protected selectSymbol(result: SymbolSearchResult): void {
    this.formModel.update((value) => ({
      ...value,
      symbol: result.symbol,
      companyName: result.description,
    }));
    this.searchResults.set([]);
  }

  protected async save(): Promise<void> {
    if (!this.valid() || this.store.manualSaving()) return;
    const value = this.formModel();
    const common = {
      role: value.role,
      intent: value.intent,
      manualAction: value.manualAction.trim(),
      entryPrice: value.entryPrice,
      entryDirection: value.entryPrice === null ? null : value.entryDirection,
      targetPrice: value.targetPrice,
      targetDirection: value.targetPrice === null ? null : value.targetDirection,
      stopPrice: value.stopPrice,
      stopDirection: value.stopPrice === null ? null : value.stopDirection,
      currency: value.currency,
      percentage: value.percentage,
      quantity: value.quantity,
      nextCondition: value.nextCondition.trim() || null,
      notes: value.notes.trim() || null,
      isIllustrative: value.isIllustrative,
    };
    try {
      if (this.data?.plan) {
        const request: UpdateTradingDecisionPlanRequest = {
          ...common,
          rowVersion: this.data.plan.rowVersion,
        };
        await this.store.updateManual(this.data.plan.id, request);
      } else {
        const request: CreateTradingDecisionPlanRequest = {
          ...common,
          symbol: value.symbol.trim(),
        };
        await this.store.createManual(request);
      }
      this.dialogRef.close(true);
      this.snackBar.open(
        this.editing ? 'Manual plan updated.' : 'Manual plan saved.',
        'Close',
        { duration: 4000 },
      );
    } catch {
      // The store exposes the backend error; preserve every entered value for correction/retry.
    }
  }

  protected cancel(): void {
    this.dialogRef.close(false);
  }

  protected referencePrice(value: number | null | undefined): string {
    if (value === null || value === undefined) return '—';
    return this.demo.maskValue(value).toLocaleString(undefined, {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
  }

  protected technicalReference(
    row: TradingDecisionRow,
    kind: 'Support' | 'ResistanceTarget' | 'RetestZone' | 'BreakoutReclaim',
  ) {
    return (row.technicalLevels ?? []).find((level) =>
      level.kind === kind
      && level.isDistanceComparable
      && level.classification !== 'ProvisionalHypothesis',
    ) ?? null;
  }

  protected technicalTrigger(row: TradingDecisionRow) {
    const primary = row.primaryTechnicalLevel;
    if (!primary || primary.kind === 'Support') return null;
    return primary;
  }

  protected technicalResistance(row: TradingDecisionRow) {
    return row.resistanceTechnicalLevel
      ?? this.technicalReference(row, 'ResistanceTarget');
  }

  protected applyTemplate(label: string): void {
    this.template.set(label);
    const selected = this.templates.find((item) => item.label === label);
    if (!selected || !selected.intent || !selected.action) return;
    this.formModel.update((value) => ({
      ...value,
      intent: selected.intent!,
      manualAction: selected.action!,
    }));
  }

  private positiveOrNull(value: number | null): boolean {
    return value === null || value > 0;
  }

  private directionMatchesPrice(
    price: number | null,
    direction: TradingDecisionLevelDirection | null,
  ): boolean {
    return price === null ? direction === null : direction === null || direction === 'Up' || direction === 'Down';
  }

  private initialValue(): ManualPlanFormValue {
    const plan = this.data?.plan;
    const row = this.data?.row;
    const rowCurrency = row?.quote.currency === 'USD' ? 'USD' : 'CAD';
    return {
      symbol: plan?.symbol ?? row?.symbol ?? '',
      companyName: plan?.companyName ?? row?.companyName ?? '',
      role: plan?.role ?? (row?.role === 'Swing' ? 'Swing' : 'Non-Swing'),
      intent: plan?.intent ?? (row?.direction === 'Buy' ? 'BUY' : 'WATCH'),
      manualAction: plan?.manualAction ?? '',
      entryPrice: plan?.entryPrice ?? null,
      entryDirection: plan?.entryDirection ?? null,
      targetPrice: plan?.targetPrice ?? null,
      targetDirection: plan?.targetDirection ?? null,
      stopPrice: plan?.stopPrice ?? null,
      stopDirection: plan?.stopDirection ?? null,
      currency: plan?.currency ?? rowCurrency,
      percentage: plan?.percentage ?? null,
      quantity: plan?.quantity ?? null,
      nextCondition: plan?.nextCondition ?? '',
      notes: plan?.notes ?? '',
      isIllustrative: plan?.isIllustrative ?? false,
    };
  }
}
