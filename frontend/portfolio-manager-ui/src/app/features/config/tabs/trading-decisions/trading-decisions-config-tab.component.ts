import { ChangeDetectionStrategy, Component, OnInit, effect, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { NotificationApiService } from '../../../../core/services/notification-api.service';
import { AutomationStore } from '../../../../core/store/automation.store';
import { SettingsSectionComponent } from '../../../../shared/ui/settings-section/settings-section.component';

@Component({
  selector: 'app-trading-decisions-config-tab',
  templateUrl: './trading-decisions-config-tab.component.html',
  styleUrl: './trading-decisions-config-tab.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSlideToggleModule,
    MatTooltipModule,
    SettingsSectionComponent,
  ],
})
export class TradingDecisionsConfigTabComponent implements OnInit {
  protected readonly automationState = inject(AutomationStore);
  private readonly notificationApi = inject(NotificationApiService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly sendingTest = signal(false);
  protected readonly form = this.formBuilder.group({
    enabled: [false],
    approachAtrMultiple: [0.5, [Validators.required, Validators.min(0.01), Validators.max(2)]],
    confirmationAtrMultiple: [
      0.1,
      [Validators.required, Validators.min(0.01), Validators.max(1)],
    ],
    rearmAtrMultiple: [0.25, [Validators.required, Validators.min(0.01), Validators.max(2)]],
    personalRearmBufferPercent: [0.5, [Validators.required, Validators.min(0), Validators.max(5)]],
    maxQuoteAgeMinutes: [10, [Validators.required, Validators.min(1), Validators.max(60)]],
    maxDeliveryAttempts: [5, [Validators.required, Validators.min(1), Validators.max(10)]],
    retryDelayMinutes: [5, [Validators.required, Validators.min(1), Validators.max(60)]],
  });

  constructor() {
    effect(() => {
      const settings = this.automationState.tradingDecisionMonitorSettings();
      if (!settings || !this.form.pristine) return;
      this.form.setValue({
        enabled: settings.enabled,
        approachAtrMultiple: settings.approachAtrMultiple,
        confirmationAtrMultiple: settings.confirmationAtrMultiple,
        rearmAtrMultiple: settings.rearmAtrMultiple,
        personalRearmBufferPercent: settings.personalRearmBufferPercent,
        maxQuoteAgeMinutes: settings.maxQuoteAgeMinutes,
        maxDeliveryAttempts: settings.maxDeliveryAttempts,
        retryDelayMinutes: settings.retryDelayMinutes,
      });
    });
  }

  ngOnInit(): void {
    this.automationState.loadTradingDecisionMonitorSettings();
  }

  protected save(): void {
    if (this.form.invalid) return;
    const value = this.form.value;
    this.automationState.saveTradingDecisionMonitorSettings({
      enabled: value.enabled ?? false,
      approachAtrMultiple: value.approachAtrMultiple ?? 0.5,
      confirmationAtrMultiple: value.confirmationAtrMultiple ?? 0.1,
      rearmAtrMultiple: value.rearmAtrMultiple ?? 0.25,
      personalRearmBufferPercent: value.personalRearmBufferPercent ?? 0.5,
      maxQuoteAgeMinutes: value.maxQuoteAgeMinutes ?? 10,
      maxDeliveryAttempts: value.maxDeliveryAttempts ?? 5,
      retryDelayMinutes: value.retryDelayMinutes ?? 5,
    });
    this.form.markAsPristine();
  }

  protected sendTest(): void {
    this.sendingTest.set(true);
    this.notificationApi.sendTradingDecisionAlertTest().subscribe({
      next: (result) => {
        this.sendingTest.set(false);
        this.snackBar.open(
          result.success
            ? `${result.message ?? 'Synthetic Trading Decisions alerts sent.'} Check the registered inboxes.`
            : (result.error ?? 'Trading Decisions alert test failed.'),
          result.success ? 'OK' : 'Dismiss',
          { duration: result.success ? 7000 : 10000 },
        );
      },
      error: (err) => {
        this.sendingTest.set(false);
        this.snackBar.open(
          err?.error?.error ?? err?.message ?? 'Trading Decisions alert test failed.',
          'Dismiss',
          { duration: 10000 },
        );
      },
    });
  }
}
