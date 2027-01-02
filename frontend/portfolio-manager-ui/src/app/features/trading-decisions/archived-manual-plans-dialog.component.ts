import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, OnInit } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { TradingDecisionPlan } from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { TradingDecisionsStore } from '../../core/store/trading-decisions.store';

@Component({
  selector: 'app-archived-manual-plans-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatDialogModule, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './archived-manual-plans-dialog.component.html',
  styleUrl: './archived-manual-plans-dialog.component.scss',
})
export class ArchivedManualPlansDialogComponent implements OnInit {
  protected readonly store = inject(TradingDecisionsStore);
  private readonly demo = inject(DemoModeStore);
  private readonly dialogRef = inject(MatDialogRef<ArchivedManualPlansDialogComponent>);

  ngOnInit(): void {
    this.store.loadArchived();
  }

  protected async restore(plan: TradingDecisionPlan): Promise<void> {
    await this.store.restoreManual(plan);
  }

  protected price(value: number | null, currency: string): string {
    return value === null
      ? '—'
      : `${currency} ${this.demo.maskValue(value).toLocaleString(undefined, {
          minimumFractionDigits: 2,
          maximumFractionDigits: 2,
        })}`;
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
