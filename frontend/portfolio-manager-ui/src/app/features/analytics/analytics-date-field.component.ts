import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { MatDatepickerInputEvent, MatDatepickerModule } from '@angular/material/datepicker';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

/** `yyyy-MM-dd` -> local-noon Date (no UTC shift), null when empty or invalid. */
export function isoToDate(iso: string | null | undefined): Date | null {
  if (!iso) return null;
  const d = new Date(`${iso}T12:00:00`);
  return Number.isNaN(d.getTime()) ? null : d;
}

/** Date -> local `yyyy-MM-dd`. */
export function dateToIso(d: Date | null | undefined): string | null {
  if (!d || Number.isNaN(d.getTime())) return null;
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Material date field with a real pop-up calendar for the Analytics filters. The value in and out is a `yyyy-MM-dd`
 * string (what the stores and API use); typing is allowed and an empty field clears the value.
 */
@Component({
  selector: 'app-analytics-date-field',
  templateUrl: './analytics-date-field.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [':host { display: block; flex: 1 1 150px; min-width: 150px; max-width: 220px; } mat-form-field { width: 100%; }'],
  imports: [MatDatepickerModule, MatFormFieldModule, MatInputModule],
})
export class AnalyticsDateFieldComponent {
  readonly label = input.required<string>();
  readonly value = input<string | null>(null);
  readonly min = input<string | null>(null);
  readonly max = input<string | null>(null);
  readonly hint = input<string | null>(null);
  readonly hintIsError = input(false);
  readonly testId = input<string | null>(null);
  readonly valueChange = output<string | null>();

  protected readonly date = computed(() => isoToDate(this.value()));
  protected readonly minDate = computed(() => isoToDate(this.min()));
  protected readonly maxDate = computed(() => isoToDate(this.max()));

  protected onChange(event: MatDatepickerInputEvent<Date>): void {
    this.valueChange.emit(dateToIso(event.value));
  }
}
