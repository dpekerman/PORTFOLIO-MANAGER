import { ChangeDetectionStrategy, Component } from '@angular/core';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { PageHeaderComponent } from '../../shared/ui/page-header/page-header.component';

/** Analytics area: two distinct views (Performance, Close Decision Effectiveness) under the Insights menu. */
@Component({
  selector: 'app-analytics-shell',
  templateUrl: './analytics-shell.component.html',
  styleUrl: './analytics-shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatTabsModule, PageHeaderComponent, RouterLink, RouterLinkActive, RouterOutlet],
})
export class AnalyticsShellComponent {
  protected readonly links = [
    { path: 'performance', label: 'Performance' },
    { path: 'close-effectiveness', label: 'Close Decision Effectiveness' },
  ] as const;
}
