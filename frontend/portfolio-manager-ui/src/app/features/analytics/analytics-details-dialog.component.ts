import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { AnalyticsFormatService } from '../../shared/analytics-grid/analytics-format.service';

export interface DetailsLine {
  label: string;
  value: string;
  /** Money / percentage values are redacted in demo blur mode. */
  sensitive?: boolean;
  testId?: string;
}

export interface DetailsSection {
  heading: string;
  lines: DetailsLine[];
  note?: string;
}

export interface AnalyticsDetailsDialogData {
  title: string;
  subtitle?: string;
  sections: DetailsSection[];
}

/** Read-only inspection of one transaction: execution, post-close calculation and FINAL ACTION provenance. */
@Component({
  selector: 'app-analytics-details-dialog',
  templateUrl: './analytics-details-dialog.component.html',
  styleUrl: './analytics-details-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatDialogModule],
})
export class AnalyticsDetailsDialogComponent {
  protected readonly data = inject<AnalyticsDetailsDialogData>(MAT_DIALOG_DATA);
  protected readonly fmt = inject(AnalyticsFormatService);
}
