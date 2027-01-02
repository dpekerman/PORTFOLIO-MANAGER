import * as XLSX from 'xlsx';
import { TradingDecisionRow } from '../../core/models/portfolio.models';
import { downloadTextFile } from '../swing-trading/swing-trading-logic';
import { statusKind, statusLabel } from './trading-decision-status';

interface ExportOptions {
  format: 'csv' | 'xlsx';
  rows: readonly TradingDecisionRow[];
  filter: string;
  roleFilter: string;
  search: string;
  tradingDate: string;
}

type ExportCell = string | number | null;
type ExportKind = 'text' | 'money' | 'pct';
interface ExportColumn {
  header: string;
  kind: ExportKind;
  value: (row: TradingDecisionRow) => ExportCell;
}

const columns: readonly ExportColumn[] = [
  { header: 'Ticker', kind: 'text', value: (r) => r.symbol },
  { header: 'Company', kind: 'text', value: (r) => r.companyName },
  { header: 'Role', kind: 'text', value: (r) => r.role ?? 'Non-Swing' },
  { header: 'Row Source', kind: 'text', value: (r) => r.source },
  { header: 'App FINAL ACTION', kind: 'text', value: (r) => r.appAction },
  { header: 'Candidate Action', kind: 'text', value: (r) => r.candidateAction },
  { header: 'Manual Action', kind: 'text', value: (r) => r.manualPlans?.map((p) => p.manualAction).join(' | ') ?? '' },
  { header: 'Manual Intent', kind: 'text', value: (r) => r.manualPlans?.map((p) => p.intent).join(' | ') ?? '' },
  { header: 'Plan Provenance', kind: 'text', value: (r) => r.manualPlans?.map(() => 'ManualPlan').join(' | ') ?? r.management?.source ?? '' },
  { header: 'Price', kind: 'money', value: (r) => r.quote.price },
  { header: 'Day Change %', kind: 'pct', value: (r) => r.quote.changePct },
  { header: 'Quote Currency', kind: 'text', value: (r) => r.quote.currency },
  { header: 'Market State', kind: 'text', value: (r) => r.quote.marketState },
  { header: 'Quote Freshness', kind: 'text', value: (r) => r.quote.freshness },
  { header: 'Quote Provider Time', kind: 'text', value: (r) => r.quote.providerPriceAtUtc },
  { header: 'Technical Level', kind: 'money', value: (r) => r.primaryTechnicalLevel?.anchorPrice ?? null },
  { header: 'Technical Level Type', kind: 'text', value: (r) => r.primaryTechnicalLevel?.label ?? r.primaryTechnicalLevel?.kind ?? null },
  { header: 'Structural Support', kind: 'money', value: (r) => secondarySupport(r)?.anchorPrice ?? null },
  { header: 'Resistance', kind: 'money', value: (r) => r.resistanceTechnicalLevel?.anchorPrice ?? null },
  { header: 'My Level', kind: 'money', value: (r) => r.targetTechnicalLevel?.anchorPrice ?? null },
  { header: 'My Level Type', kind: 'text', value: (r) =>
    r.targetTechnicalLevel?.label ?? r.targetTechnicalLevel?.kind ?? null },
  { header: 'My Level Currency', kind: 'text', value: (r) => r.targetTechnicalLevel?.currency ?? null },
  { header: 'My Level Direction', kind: 'text', value: (r) =>
    r.targetTechnicalLevel?.triggerDirection ?? null },
  { header: 'My Level Signed Distance %', kind: 'pct', value: (r) =>
    r.targetTechnicalLevel?.distancePct ?? null },
  { header: 'Personal Status', kind: 'text', value: (r) => r.personalCondition?.state ?? null },
  { header: 'Status', kind: 'text', value: (r) => statusLabel(r) },
  { header: 'Status Source', kind: 'text', value: (r) => statusKind(r) },
  { header: 'Next Condition', kind: 'text', value: (r) =>
    r.shortNextCondition ?? r.technicalWatchNextCondition ?? r.nextCondition ?? null },
  { header: 'Personal Notes', kind: 'text', value: (r) => firstPlan(r)?.notes ?? null },
  { header: 'Personal Monitoring Reason', kind: 'text', value: (r) =>
    r.personalCondition?.reason ?? null },
  { header: 'Saved Personal Entry', kind: 'money', value: (r) => firstPlan(r)?.entryPrice ?? null },
  { header: 'Saved Personal Target', kind: 'money', value: (r) => firstPlan(r)?.targetPrice ?? null },
  { header: 'Saved Personal Stop', kind: 'money', value: (r) => firstPlan(r)?.stopPrice ?? null },
  { header: 'Saved Entry Direction', kind: 'text', value: (r) => firstPlan(r)?.entryDirection ?? null },
  { header: 'Saved Target Direction', kind: 'text', value: (r) => firstPlan(r)?.targetDirection ?? null },
  { header: 'Saved Stop Direction', kind: 'text', value: (r) => firstPlan(r)?.stopDirection ?? null },
  { header: 'Percentage', kind: 'pct', value: (r) => firstPlan(r)?.percentage ?? null },
  { header: 'Quantity', kind: 'text', value: (r) => firstPlan(r)?.quantity ?? null },
  { header: 'Application Next Condition', kind: 'text', value: (r) => r.applicationNextCondition ?? r.nextCondition },
  { header: 'My Plan Next Condition', kind: 'text', value: (r) => r.manualNextCondition ?? firstPlan(r)?.nextCondition ?? null },
  { header: 'Action As Of', kind: 'text', value: (r) => r.actionEvaluatedAtUtc },
  { header: 'Technical Evidence Session', kind: 'text', value: (r) => r.technicalEvidenceSession },
  { header: 'Technical Evidence As Of', kind: 'text', value: (r) => r.technicalEvidenceAtUtc },
  { header: 'Manual Plan Updated', kind: 'text', value: (r) => firstPlan(r)?.updatedAtUtc ?? null },
];

export function exportTradingDecisions(options: ExportOptions): void {
  const body = options.rows.map((row) => columns.map((column) => column.value(row)));
  const name = `trading-decisions-${options.tradingDate}`;
  if (options.format === 'csv') {
    downloadTextFile(`${name}.csv`, toCsv(body));
    return;
  }
  const sheet = XLSX.utils.aoa_to_sheet([
    columns.map((column) => column.header),
    ...body.map((row) => row.map(safeSpreadsheetText)),
  ]);
  columns.forEach((column, columnIndex) => {
    if (column.kind === 'money' || column.kind === 'pct') {
      for (let rowIndex = 1; rowIndex <= body.length; rowIndex++) {
        const cell = sheet[XLSX.utils.encode_cell({ r: rowIndex, c: columnIndex })] as XLSX.CellObject | undefined;
        if (cell?.v !== null && cell?.v !== undefined) {
          cell.z = column.kind === 'money' ? '#,##0.00;-#,##0.00' : '0.00';
        }
      }
    }
  });
  sheet['!cols'] = columns.map((column) => ({ wch: Math.max(12, column.header.length + 2) }));
  const about = XLSX.utils.aoa_to_sheet([
    ['Trading Decisions export'],
    ['Board date', options.tradingDate],
    ['Filter', options.filter],
    ['Role filter', options.roleFilter],
    ['Search', options.search || '(none)'],
    ['Rows', body.length],
    ['Notice', 'Missing or unverified values remain blank. Manual plans are advisory and are not FINAL ACTION.'],
  ]);
  const workbook = XLSX.utils.book_new();
  XLSX.utils.book_append_sheet(workbook, sheet, 'Trading Decisions');
  XLSX.utils.book_append_sheet(workbook, about, 'About');
  XLSX.writeFile(workbook, `${name}.xlsx`);
}

export function safeSpreadsheetText(value: ExportCell): ExportCell {
  if (typeof value !== 'string') return value;
  return /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
}

export function buildTradingDecisionExport(
  rows: readonly TradingDecisionRow[],
): readonly { header: string; cells: readonly ExportCell[] }[] {
  return columns.map((column) => ({
    header: column.header,
    cells: rows.map((row) => column.value(row)),
  }));
}

function toCsv(rows: readonly ExportCell[][]): string {
  const csvCell = (value: ExportCell): string => {
    const safe = safeSpreadsheetText(value);
    if (safe === null) return '';
    const text = String(safe);
    return /[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
  };
  return [
    columns.map((column) => csvCell(column.header)).join(','),
    ...rows.map((row) => row.map(csvCell).join(',')),
  ].join('\n');
}

function firstPlan(row: TradingDecisionRow) {
  return row.manualPlans?.[0];
}

function secondarySupport(row: TradingDecisionRow) {
  return (row.technicalLevels ?? []).find((level) =>
    level.kind === 'Support'
    && level.levelKey !== row.primaryTechnicalLevel?.levelKey
    && level.isDistanceComparable
  ) ?? null;
}
