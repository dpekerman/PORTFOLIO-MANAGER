import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MatNativeDateModule } from '@angular/material/core';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatDialogModule, MatDialogRef, MAT_DIALOG_DATA } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { debounceTime, distinctUntilChanged, Subject, switchMap } from 'rxjs';
import { SymbolSearchResult } from '../../../core/models/portfolio.models';
import { ConfigStore } from '../../../core/store/config.store';
import { PortfolioApiService } from '../../../core/services/portfolio-api.service';
import { backendErrorMessage, PortfolioStore } from '../../../core/store/portfolio.store';
import { closeDateValidator, revalidateCloseDateOn, sortDecisionSources, torontoTodayDate } from '../../../core/close-date.util';
import { TradeCashLinkService } from '../../../core/services/trade-cash-link.service';
import { AccountTypeSelectComponent } from '../../../shared/account-type-select/account-type-select.component';
import { normalizePrefillSymbol } from '../../../core/symbol-prefill.util';

/**
 * Optional context from another screen. The ticker (and, from the Portfolio grid, the held account, role and
 * decision source) are prefilled; the user still supplies shares, cost and dates. Saving always creates a new OPEN lot.
 */
export interface AddStockDialogData {
  symbol?: string;
  companyName?: string;
  accountType?: string | null;
  holdingRole?: string | null;
  decisionSource?: string | null;
}

@Component({
  selector: 'app-add-stock-dialog',
  templateUrl: './add-stock-dialog.component.html',
  styleUrl: './add-stock-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AccountTypeSelectComponent,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatAutocompleteModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatDatepickerModule,
    MatNativeDateModule,
    ReactiveFormsModule,
  ],
})
export class AddStockDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(PortfolioApiService);
  private readonly state = inject(PortfolioStore);
  private readonly tradeCashLink = inject(TradeCashLinkService);
  private readonly dialogRef = inject(MatDialogRef<AddStockDialogComponent>);
  private readonly configService = inject(ConfigStore);
  private readonly prefill = inject<AddStockDialogData | null>(MAT_DIALOG_DATA, { optional: true });

  protected readonly searchResults = signal<SymbolSearchResult[]>([]);
  protected readonly searching = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly today = new Date();

  protected readonly roles = [
    'Core',
    'Strategic',
    'Strategic-Income',
    'Swing',
    'Speculative',
    'Options',
  ] as const;

  protected get decisionSources(): string[] {
    return sortDecisionSources(this.configService.config().decisionSources);
  }

  private readonly searchSubject = new Subject<string>();

  readonly form = this.fb.group({
    transactionType: ['OPEN', [Validators.required]],
    symbol: ['', [Validators.required, Validators.maxLength(20)]],
    companyName: ['', [Validators.required, Validators.maxLength(200)]],
    shares: [null as number | null, [Validators.required, Validators.min(0.0001)]],
    averageCostBasis: [null as number | null, [Validators.required, Validators.min(0.01)]],
    openDate: [torontoTodayDate() as Date | null],
    closeDate: [null as Date | null, [closeDateValidator]],
    closingPrice: [null as number | null, [Validators.min(0)]],
    accountType: [null as string | null],
    holdingRole: [null as string | null],
    decisionSource: [null as string | null],
  });

  constructor() {
    this.applyPrefill();
    revalidateCloseDateOn(this.form);
    this.form.controls.transactionType.valueChanges.pipe(takeUntilDestroyed()).subscribe((t) => {
      if (t === 'CLOSE' && !this.form.controls.closeDate.value) {
        this.form.controls.closeDate.setValue(torontoTodayDate());
      }
    });

    this.searchSubject
      .pipe(
        takeUntilDestroyed(),
        debounceTime(350),
        distinctUntilChanged(),
        switchMap((q) => {
          if (!q || q.length < 1) {
            this.searchResults.set([]);
            this.searching.set(false);
            return [];
          }
          this.searching.set(true);
          return this.api.searchSymbols(q);
        }),
      )
      .subscribe({
        next: (results) => {
          this.searchResults.set(results.slice(0, 8));
          this.searching.set(false);
        },
        error: () => this.searching.set(false),
      });
  }

  onSymbolInput(event: Event): void {
    const val = (event.target as HTMLInputElement).value;
    this.searchSubject.next(val);
  }

  selectResult(result: SymbolSearchResult): void {
    this.form.patchValue({
      symbol: result.symbol,
      companyName: result.description,
    });
    this.searchResults.set([]);
  }

  /**
   * Prefills the ticker from the opening screen and resolves the company name through the same symbol search the form
   * already uses. An unresolved name stays empty for the user to complete; nothing is guessed or submitted.
   */
  private applyPrefill(): void {
    const symbol = normalizePrefillSymbol(this.prefill?.symbol);
    if (!symbol) return;
    this.form.patchValue({ symbol, companyName: this.prefill?.companyName ?? '' });
    if (this.prefill?.accountType) this.form.patchValue({ accountType: this.prefill.accountType });
    if (this.prefill?.holdingRole) this.form.patchValue({ holdingRole: this.prefill.holdingRole });
    if (this.prefill?.decisionSource) this.form.patchValue({ decisionSource: this.prefill.decisionSource });
    if (this.prefill?.companyName) return;
    this.api
      .searchSymbols(symbol)
      .pipe(takeUntilDestroyed())
      .subscribe({
        next: (results) => {
          const exact = results.find((r) => r.symbol.toUpperCase() === symbol);
          if (exact && !this.form.controls.companyName.value) {
            this.form.patchValue({ companyName: exact.description });
          }
        },
        error: () => undefined,
      });
  }

  private formatDate(d: Date | null | undefined): string | null {
    if (!d) return null;
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  async submit(): Promise<void> {
    if (this.form.invalid || this.saving()) return;
    this.saving.set(true);
    this.errorMessage.set(null);
    const isClose = this.form.value.transactionType === 'CLOSE';
    try {
      const created = await this.state.addItem({
        symbol: this.form.value.symbol!,
        companyName: this.form.value.companyName!,
        shares: this.form.value.shares!,
        averageCostBasis: this.form.value.averageCostBasis!,
        transactionType: this.form.value.transactionType,
        accountType: this.form.value.accountType,
        openDate: this.formatDate(this.form.value.openDate),
        closeDate: isClose ? this.formatDate(this.form.value.closeDate) : null,
        closingPrice: this.form.value.closingPrice,
        holdingRole: this.form.value.holdingRole,
        decisionSource: this.form.value.decisionSource,
      });
      this.dialogRef.close(true);
      void this.tradeCashLink.offerForStock(null, created);
    } catch (err) {
      // The dialog stays open with every entered value intact.
      this.errorMessage.set(backendErrorMessage(err, 'Failed to add stock'));
    } finally {
      this.saving.set(false);
    }
  }

  cancel(): void {
    this.dialogRef.close(false);
  }
}
