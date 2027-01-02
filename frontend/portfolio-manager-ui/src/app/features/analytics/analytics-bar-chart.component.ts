import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ChartRow, ChartSegment } from './analytics-charts';

export interface ChartSegmentClick {
  row: string;
  segment: string;
}

/**
 * Presentation-only horizontal bar chart (CSS tracks, no charting dependency). Rows come from the pure view models in
 * analytics-charts.ts, which are built from the same filtered rows as the neighbouring Material grid.
 */
@Component({
  selector: 'app-analytics-bar-chart',
  templateUrl: './analytics-bar-chart.component.html',
  styleUrl: './analytics-bar-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatTooltipModule],
})
export class AnalyticsBarChartComponent {
  readonly rows = input.required<readonly ChartRow[]>();
  readonly legend = input<readonly { label: string; tone: string }[]>([]);
  readonly label = input.required<string>();
  readonly emptyMessage = input('No data for the current filters.');
  readonly segmentClick = output<ChartSegmentClick>();

  protected pick(row: ChartRow, segment: ChartSegment): void {
    this.segmentClick.emit({ row: row.label, segment: segment.key });
  }
}
