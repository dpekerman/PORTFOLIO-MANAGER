import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormField, form } from '@angular/forms/signals';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef, MAT_DIALOG_DATA } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import {
  CreateTradingDecisionPlanRequest,
  TradingDecisionPlan,
  TradingDecisionPlanRole,
  TradingDecisionRow,
} from '../../core/models/portfolio.models';
import { TradingDecisionsStore } from '../../core/store/trading-decisions.store';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../shared/confirm-dialog/confirm-dialog.component';
import {
  actionForLegacyPlan,
  levelCount,
  monitoringDescription,
  PERSONAL_PLAN_ACTIONS,
  personalPlanAction,
  PersonalPlanAction,
} from './personal-plan-actions';

export interface ManualPlanDialogData {
  plan?: TradingDecisionPlan;
  row: TradingDecisionRow;
}

interface ManualPlanFormValue {
  action: string;
  price: number | null;
  notes: string;
}

@Component({
  selector: 'app-manual-plan-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormField,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
  ],
  templateUrl: './manual-plan-dialog.component.html',
  styleUrl: './manual-plan-dialog.component.scss',
})
export class ManualPlanDialogComponent {
  private readonly store = inject(TradingDecisionsStore);
  private readonly dialog = inject(MatDialog);
  private readonly dialogRef = inject(MatDialogRef<ManualPlanDialogComponent>);
  protected readonly data = inject<ManualPlanDialogData>(MAT_DIALOG_DATA);
  private readonly snackBar = inject(MatSnackBar);
  private readonly demo = inject(DemoModeStore);

  protected readonly editing = !!this.data.plan;
  protected readonly actions = PERSONAL_PLAN_ACTIONS;
  protected readonly formModel = signal<ManualPlanFormValue>(this.initialValue());
  protected readonly manualForm = form(this.formModel);
  // Saved in the earlier format: editing in place would overwrite levels or the custom action wording.
  protected readonly legacyPlan = computed(
    () => !!this.data.plan
      && (levelCount(this.data.plan) > 1 || !personalPlanAction(this.data.plan.manualAction)),
  );
  protected readonly selectedAction = computed(
    () => personalPlanAction(this.formModel().action),
  );
  protected readonly condition = computed(() =>
    monitoringDescription(
      this.selectedAction(),
      this.formModel().price,
      this.currency(),
    ),
  );
  protected readonly validationMessage = computed(() => {
    const value = this.formModel();
    if (!value.action) return 'Choose an action.';
    if (value.price === null || !Number.isFinite(value.price) || value.price <= 0)
      return 'Enter a finite price greater than zero.';
    if (value.notes.length > 2000) return 'Notes must be 2,000 characters or fewer.';
    return null;
  });
  protected readonly valid = computed(() => this.validationMessage() === null);
  protected readonly saveDisabledReason = computed(() =>
    this.store.manualSaving() ? 'The plan is currently saving.' : this.validationMessage(),
  );

  protected symbol(): string {
    return this.data.plan?.symbol ?? this.data.row.symbol;
  }

  protected companyName(): string {
    return this.data.plan?.companyName ?? this.data.row.companyName;
  }

  protected currency(): 'CAD' | 'USD' {
    return this.data.plan?.currency ?? (this.data.row.quote.currency === 'USD' ? 'USD' : 'CAD');
  }

  protected role(): TradingDecisionPlanRole {
    return this.data.plan?.role ?? (this.data.row.role === 'Swing' ? 'Swing' : 'Non-Swing');
  }

  protected displayPrice(): string {
    const price = this.data.row.quote.price ?? this.data.plan?.lastQuotePrice ?? null;
    if (price === null) return 'Unavailable';
    return `${this.currency() === 'USD' ? 'US$' : 'C$'}${this.demo.maskValue(price).toLocaleString(
      undefined,
      { minimumFractionDigits: 2, maximumFractionDigits: 2 },
    )}`;
  }

  protected validPrice(): boolean {
    const price = this.formModel().price;
    return price !== null && Number.isFinite(price) && price > 0;
  }

  protected async save(): Promise<void> {
    if (!this.valid() || this.store.manualSaving()) return;
    const action = this.selectedAction();
    const price = this.formModel().price;
    if (!action || price === null) return;
    if (this.legacyPlan()) {
      const confirmed = await this.dialog
        .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
          data: {
            title: `Replace the legacy plan for ${this.symbol()}?`,
            message:
              'The existing plan will be archived unchanged, including its wording, all saved prices, notes, percentage, quantity and monitoring history. The new simplified plan will become the single active plan.',
            confirmLabel: 'Archive and replace',
            cancelLabel: 'Keep existing plan',
            danger: true,
          },
        })
        .afterClosed()
        .toPromise();
      if (!confirmed) return;
    }
    const request = this.createRequest(action, price);
    try {
      if (this.data.plan && this.legacyPlan())
        await this.store.replaceManual(
          this.data.plan.id,
          this.data.plan.rowVersion,
          'Replaced after explicit simplified-plan confirmation; original retained in archive.',
          request,
        );
      else if (this.data.plan)
        await this.store.updateManual(
          this.data.plan.id,
          { ...request, rowVersion: this.data.plan.rowVersion },
        );
      else
        await this.store.createManual(request);
      this.dialogRef.close(true);
      this.snackBar.open(
        this.editing ? 'My Plan updated.' : 'My Plan saved.',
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

  private createRequest(
    action: PersonalPlanAction,
    price: number,
  ): CreateTradingDecisionPlanRequest {
    const plan = this.data.plan;
    return {
      symbol: this.symbol(),
      role: this.role(),
      intent: action.intent,
      manualAction: action.label,
      entryPrice: action.level === 'Entry' ? price : null,
      entryDirection: action.level === 'Entry' ? action.direction : null,
      targetPrice: action.level === 'Target' ? price : null,
      targetDirection: action.level === 'Target' ? action.direction : null,
      stopPrice: action.level === 'Stop' ? price : null,
      stopDirection: action.level === 'Stop' ? action.direction : null,
      currency: this.currency(),
      percentage: plan?.percentage ?? null,
      quantity: plan?.quantity ?? null,
      nextCondition: this.condition(),
      notes: this.formModel().notes.trim() || null,
      isIllustrative: plan?.isIllustrative ?? false,
    };
  }

  private initialValue(): ManualPlanFormValue {
    const plan = this.data.plan;
    if (!plan)
      return { action: '', price: null, notes: '' };
    const action = actionForLegacyPlan(plan);
    const price = action?.level === 'Entry'
      ? plan.entryPrice
      : action?.level === 'Target'
        ? plan.targetPrice
        : action?.level === 'Stop'
          ? plan.stopPrice
          : null;
    return {
      action: action?.label ?? '',
      price,
      notes: plan.notes ?? '',
    };
  }
}
