export type GridColumnKind = 'text' | 'int' | 'number' | 'money' | 'pct' | 'date';

/**
 * One analytics grid column. `value` is the raw, unformatted value used for sorting, filtering and export-as-number;
 * display text is derived from `kind` by the grid (so demo-mode masking lives in one place).
 */
export interface GridColumn<T> {
  key: string;
  label: string;
  kind: GridColumnKind;
  value: (row: T) => string | number | null;
  /** Currency code for money columns. */
  currency?: (row: T) => string;
  /** Optional text override (for example N/A wording); sorting still uses `value`. */
  text?: (row: T) => string;
  /** Colours positive / negative amounts. */
  signed?: boolean;
  /** For measures where a rise is bad for the user (post-close move after a sale): positive is red, negative green. */
  invertTone?: boolean;
  tooltip?: (row: T) => string;
  /** Decimal places for number / pct / money. */
  digits?: number;
}

export type SortDirection = 'asc' | 'desc' | '';

export function isNumericKind(kind: GridColumnKind): boolean {
  return kind === 'int' || kind === 'number' || kind === 'money' || kind === 'pct';
}

/** Rows with no value always sort last, whichever the direction. */
export function sortRows<T>(rows: readonly T[], column: GridColumn<T> | undefined, direction: SortDirection): T[] {
  if (!column || !direction) return [...rows];
  const sign = direction === 'asc' ? 1 : -1;
  return [...rows].sort((a, b) => {
    const av = column.value(a);
    const bv = column.value(b);
    if (av === null && bv === null) return 0;
    if (av === null) return 1;
    if (bv === null) return -1;
    if (typeof av === 'number' && typeof bv === 'number') return (av - bv) * sign;
    return String(av).localeCompare(String(bv), undefined, { numeric: true, sensitivity: 'base' }) * sign;
  });
}

const COMPARATOR = /^(>=|<=|>|<|=)\s*(-?\d+(?:\.\d+)?)$/;
const RANGE = /^(-?\d+(?:\.\d+)?)\s*\.\.\s*(-?\d+(?:\.\d+)?)$/;

/**
 * A column filter is a case-insensitive "contains" on the displayed text, or for numeric columns a comparison
 * (`>5`, `<=-2`, `=0`) or a range (`1..10`) on the raw value.
 */
export function matchesColumnFilter(filter: string, display: string, raw: string | number | null, numeric: boolean): boolean {
  const f = filter.trim();
  if (!f) return true;
  if (numeric) {
    const range = RANGE.exec(f);
    if (range) return typeof raw === 'number' && raw >= Number(range[1]) && raw <= Number(range[2]);
    const cmp = COMPARATOR.exec(f);
    if (cmp) {
      if (typeof raw !== 'number') return false;
      const n = Number(cmp[2]);
      switch (cmp[1]) {
        case '>=':
          return raw >= n;
        case '<=':
          return raw <= n;
        case '>':
          return raw > n;
        case '<':
          return raw < n;
        default:
          return raw === n;
      }
    }
  }
  return display.toLowerCase().includes(f.toLowerCase());
}

export interface GridFilterInput<T> {
  rows: readonly T[];
  columns: readonly GridColumn<T>[];
  search: string;
  columnFilters: Readonly<Record<string, string>>;
  display: (column: GridColumn<T>, row: T) => string;
}

/** Applies the global search and every column filter to the COMPLETE row set (never to a page). */
export function filterRows<T>(input: GridFilterInput<T>): T[] {
  const { rows, columns, search, columnFilters, display } = input;
  const term = search.trim().toLowerCase();
  const active = columns.filter((c) => (columnFilters[c.key] ?? '').trim().length > 0);
  return rows.filter((row) => {
    if (term && !columns.some((c) => display(c, row).toLowerCase().includes(term))) return false;
    return active.every((c) =>
      matchesColumnFilter(columnFilters[c.key], display(c, row), c.value(row), isNumericKind(c.kind)),
    );
  });
}

export interface CurrencyTotal {
  currency: string;
  amount: number;
  count: number;
}

/**
 * Sums already-computed backend amounts by currency over a row set. Currencies are never added together.
 * Rows without an amount are skipped (for example unpriced open lots).
 */
export function sumByCurrency<T>(
  rows: readonly T[],
  amount: (row: T) => number | null,
  currency: (row: T) => string,
): CurrencyTotal[] {
  const totals = new Map<string, CurrencyTotal>();
  for (const row of rows) {
    const value = amount(row);
    if (value === null) continue;
    const code = currency(row);
    const entry = totals.get(code) ?? { currency: code, amount: 0, count: 0 };
    entry.amount += value;
    entry.count += 1;
    totals.set(code, entry);
  }
  return [...totals.values()].sort((a, b) => a.currency.localeCompare(b.currency));
}

export function csvCell(v: unknown): string {
  const s = v === null || v === undefined ? '' : String(v);
  return /[",\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
}

export function rowsToCsv(headers: readonly string[], rows: readonly (readonly unknown[])[]): string {
  return [headers, ...rows].map((r) => r.map(csvCell).join(',')).join('\r\n');
}
