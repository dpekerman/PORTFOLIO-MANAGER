import { GridColumn, filterRows, matchesColumnFilter, rowsToCsv, sortRows, sumByCurrency } from './analytics-grid-logic';

interface Row {
  id: number;
  name: string;
  currency: string;
  pnl: number | null;
}

const rows: Row[] = [
  { id: 1, name: 'AAA', currency: 'CAD', pnl: 100 },
  { id: 2, name: 'BBB', currency: 'USD', pnl: -40 },
  { id: 3, name: 'CCC', currency: 'CAD', pnl: null },
  { id: 4, name: 'DDD', currency: 'CAD', pnl: 25 },
];

const columns: GridColumn<Row>[] = [
  { key: 'name', label: 'Name', kind: 'text', value: (r) => r.name },
  { key: 'pnl', label: 'P/L', kind: 'money', value: (r) => r.pnl, currency: (r) => r.currency },
];
const display = (c: GridColumn<Row>, r: Row): string => String(c.value(r) ?? '—');

describe('analytics grid logic', () => {
  it('sorts numerically, keeping empty values last in both directions', () => {
    const pnl = columns[1];
    expect(sortRows(rows, pnl, 'asc').map((r) => r.id)).toEqual([2, 4, 1, 3]);
    expect(sortRows(rows, pnl, 'desc').map((r) => r.id)).toEqual([1, 4, 2, 3]);
  });

  it('filters the complete data set by search and by numeric column expressions', () => {
    const base = { rows, columns, display, search: '', columnFilters: {} };
    expect(filterRows({ ...base, columnFilters: { pnl: '>0' } }).map((r) => r.id)).toEqual([1, 4]);
    expect(filterRows({ ...base, columnFilters: { pnl: '-50..30' } }).map((r) => r.id)).toEqual([2, 4]);
    expect(filterRows({ ...base, search: 'bb' }).map((r) => r.id)).toEqual([2]);
    expect(filterRows({ ...base, columnFilters: { name: 'c', pnl: '>=0' } })).toEqual([]);
  });

  it('treats comparison text as a plain contains filter for text columns', () => {
    expect(matchesColumnFilter('>5', 'a>5b', null, false)).toBe(true);
    expect(matchesColumnFilter('abc', 'ABCDE', null, false)).toBe(true);
  });

  it('totals every filtered row per currency (not just a page) and never adds currencies together', () => {
    const totals = sumByCurrency(rows, (r) => r.pnl, (r) => r.currency);
    expect(totals).toEqual([
      { currency: 'CAD', amount: 125, count: 2 },
      { currency: 'USD', amount: -40, count: 1 },
    ]);
  });

  it('escapes CSV cells', () => {
    expect(rowsToCsv(['a', 'b'], [['x,y', 'say "hi"']])).toBe('a,b\r\n"x,y","say ""hi"""');
  });
});
