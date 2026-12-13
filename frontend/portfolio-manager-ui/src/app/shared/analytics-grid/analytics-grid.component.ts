import { ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import * as XLSX from 'xlsx';
import { BreakpointStore } from '../../core/store/breakpoint.store';
import { GridColumnStore } from '../../core/store/grid-column.store';
import { AnalyticsFormatService } from './analytics-format.service';
import { CONFIG_COLUMN_KEY } from '../../core/store/grid-registry';
import { GridColumnButtonComponent } from '../column-config-dialog/grid-column-btn.component';
import { MobileTableControlsComponent } from '../responsive-table/mobile-table-controls.component';
import { ResponsiveTableDirective } from '../responsive-table/responsive-table.directive';
import {
  CurrencyTotal,
  GridColumn,
  filterRows,
  isNumericKind,
  rowsToCsv,
  sortRows,
} from './analytics-grid-logic';

/** Footer cell: plain text, or per-currency amounts (rendered one line per currency, never added together). */
export type GridFooterValue = string | CurrencyTotal[];
export type GridFooter<T> = (filteredRows: readonly T[]) => Record<string, GridFooterValue>;

/**
 * Material data grid shared by the Analytics screens: sorting, global + per-column filtering, pagination, column
 * selector (GRID_REGISTRY), CSV / Excel export, totals footer and handset cards.
 *
 * Sorting, filtering, totals and exports always run over the COMPLETE row set; only the visible slice is paginated.
 * The component never computes financial figures: callers pass backend-calculated rows and an optional footer function
 * that receives the full filtered set.
 */
@Component({
  selector: 'app-analytics-grid',
  templateUrl: './analytics-grid.component.html',
  styleUrl: './analytics-grid.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormsModule,
    GridColumnButtonComponent,
    MobileTableControlsComponent,
    ResponsiveTableDirective,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatMenuModule,
    MatPaginatorModule,
    MatSortModule,
    MatTableModule,
    MatTooltipModule,
  ],
})
export class AnalyticsGridComponent<T> {
  private readonly fmt = inject(AnalyticsFormatService);
  private readonly gridColumns = inject(GridColumnStore);
  protected readonly isHandset = inject(BreakpointStore).isHandset;

  readonly gridId = input.required<string>();
  readonly label = input.required<string>();
  readonly rows = input.required<readonly T[]>();
  readonly columns = input.required<readonly GridColumn<T>[]>();
  readonly rowKey = input.required<(row: T) => string | number>();
  readonly footer = input<GridFooter<T> | null>(null);
  readonly exportName = input('analytics');
  readonly pageSizeOptions = input<number[]>([10, 25, 50, 100]);
  readonly emptyMessage = input('No matching records.');
  readonly initialSort = input<{ active: string; direction: 'asc' | 'desc' } | null>(null);
  /** When set, a pinned "Details" column opens a read-only inspection of the row. */
  readonly detailsLabel = input<string | null>(null);
  /** Per-column filter row visibility on first render; the toolbar toggle changes it. */
  readonly showColumnFilters = input(true);
  protected readonly filtersOpen = linkedSignal(() => this.showColumnFilters());
  readonly details = output<T>();

  protected readonly detailsKey = 'details';

  protected readonly configKey = CONFIG_COLUMN_KEY;
  protected readonly search = signal('');
  protected readonly columnFilters = signal<Record<string, string>>({});
  protected readonly pageSize = signal(25);
  private readonly manualSort = signal<Sort | null>(null);
  protected readonly sortState = computed<Sort>(
    () => this.manualSort() ?? this.initialSort() ?? { active: '', direction: '' },
  );

  /** Visible data columns in the user's saved order, plus the pinned gear column. */
  private readonly savedColumns = computed(() => this.gridColumns.getResponsiveColumnKeys(this.gridId())());
  protected readonly dataColumns = computed(() => {
    const byKey = new Map(this.columns().map((c) => [c.key, c]));
    return this.savedColumns()
      .map((k) => byKey.get(k))
      .filter((c): c is GridColumn<T> => !!c);
  });
  /** Only keys this grid actually defines: a caller may offer fewer columns than the registry (for example per view). */
  protected readonly displayedColumns = computed(() => {
    const defined = new Set(this.columns().map((c) => c.key));
    return this.savedColumns().filter(
      (k) => defined.has(k) || k === CONFIG_COLUMN_KEY || (k === this.detailsKey && this.detailsLabel() !== null),
    );
  });
  protected readonly filterRowColumns = computed(() => this.displayedColumns().map((k) => `filter_${k}`));
  protected readonly hasFilters = computed(
    () => this.search().trim().length > 0 || Object.values(this.columnFilters()).some((v) => v.trim().length > 0),
  );

  /** Every row that matches the search and column filters, regardless of page. */
  readonly filtered = computed(() =>
    filterRows({
      rows: this.rows(),
      columns: this.columns(),
      search: this.search(),
      columnFilters: this.columnFilters(),
      display: (c, r) => this.cellText(c, r),
    }),
  );
  protected readonly sorted = computed(() => {
    const { active, direction } = this.sortState();
    return sortRows(this.filtered(), this.columns().find((c) => c.key === active), direction);
  });
  protected readonly pageIndex = linkedSignal<number, number>({ source: () => this.filtered().length, computation: () => 0 });
  protected readonly pageRows = computed(() => {
    const start = this.pageIndex() * this.pageSize();
    return this.sorted().slice(start, start + this.pageSize());
  });
  protected readonly footerCells = computed(() => {
    const fn = this.footer();
    return fn ? fn(this.filtered()) : null;
  });

  /**
   * The filtered set published for sibling views (charts). Null until the grid has read its inputs; reading
   * `filtered` directly from a parent before then would throw because the required inputs are not set yet.
   */
  readonly filteredRows = signal<readonly T[] | null>(null);

  constructor() {
    effect(() => this.filteredRows.set(this.filtered()));
  }

  protected readonly trackRow = (_index: number, row: T): string | number => this.rowKey()(row);

  /** Accessible name of a row for its Details button: the first text column. */
  protected rowLabel(row: T): string {
    const first = this.columns()[0];
    return first ? this.cellText(first, row) : '';
  }

  protected isMasked(): boolean {
    return this.fmt.isDemo();
  }

  protected isBlurred(column: GridColumn<T>): boolean {
    return this.fmt.isBlurred() && (column.kind === 'money' || column.kind === 'pct');
  }

  protected align(column: GridColumn<T>): string {
    return isNumericKind(column.kind) ? 'ag-num' : '';
  }

  protected tone(column: GridColumn<T>, row: T): string {
    if (!column.signed) return '';
    const v = column.value(row);
    if (typeof v !== 'number' || v === 0) return '';
    const positive = column.invertTone ? v < 0 : v > 0;
    return positive ? 'pos' : 'neg';
  }

  formatMoney(value: number, currency: string, signed: boolean): string {
    return this.fmt.money(value, currency, signed);
  }

  /** Text shown (and filtered / exported) for a cell. */
  cellText(column: GridColumn<T>, row: T): string {
    if (column.text) return column.text(row);
    const v = column.value(row);
    if (v === null || v === '') return '—';
    switch (column.kind) {
      case 'money':
        return this.fmt.money(v as number, column.currency?.(row) ?? 'CAD', !!column.signed);
      case 'pct':
        return this.fmt.pct(v as number, column.digits ?? 2, !!column.signed);
      case 'int':
        return String(Math.round(v as number));
      case 'number':
        return (v as number).toLocaleString('en-CA', { maximumFractionDigits: column.digits ?? 2 });
      default:
        return String(v);
    }
  }

  protected footerText(key: string): string | null {
    const cell = this.footerCells()?.[key];
    return typeof cell === 'string' ? cell : null;
  }

  protected footerAmounts(key: string): { text: string; tone: string }[] {
    const cell = this.footerCells()?.[key];
    if (!cell || typeof cell === 'string') return [];
    return cell.map((t) => ({
      text: this.formatMoney(t.amount, t.currency, true),
      tone: t.amount > 0 ? 'pos' : t.amount < 0 ? 'neg' : '',
    }));
  }

  protected onSort(sort: Sort): void {
    this.manualSort.set(sort);
  }

  protected onPage(event: PageEvent): void {
    this.pageSize.set(event.pageSize);
    this.pageIndex.set(event.pageIndex);
  }

  /** Public so a chart can drill down by filtering the grid it is bound to. */
  setColumnFilter(key: string, value: string): void {
    this.columnFilters.update((f) => ({ ...f, [key]: value }));
  }

  protected clearFilters(): void {
    this.search.set('');
    this.columnFilters.set({});
  }

  private exportMatrix(): { headers: string[]; body: (string | number)[][] } {
    const cols = this.dataColumns();
    return {
      headers: cols.map((c) => c.label),
      body: this.sorted().map((row) => cols.map((c) => this.cellText(c, row))),
    };
  }

  /** Exports every matching row (not just the visible page) in the current sort order. */
  protected exportCsv(): void {
    const { headers, body } = this.exportMatrix();
    const blob = new Blob(['\ufeff' + rowsToCsv(headers, body)], { type: 'text/csv;charset=utf-8' });
    this.download(blob, `${this.exportName()}.csv`);
  }

  protected exportXlsx(): void {
    const { headers, body } = this.exportMatrix();
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.aoa_to_sheet([headers, ...body]), 'Data');
    XLSX.writeFile(book, `${this.exportName()}.xlsx`);
  }

  private download(blob: Blob, name: string): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = name;
    a.click();
    URL.revokeObjectURL(url);
  }
}
