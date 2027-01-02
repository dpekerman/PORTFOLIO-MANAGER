import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { SignalAuditRow, SignalHorizon } from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { SignalsAuditStore } from '../../core/store/signals-audit.store';
import { describeReasonCode, stateLabel } from '../../shared/final-action-details-dialog/final-action-labels';
import { isTechnicalEvent, signalEvidenceSummary, signalEvidenceWarning, signalKindView, signalLifecycleMeta } from './signal-status';

export interface SignalDetailsDialogData {
  id: number;
}

/** Read-only view of a signal exactly as it was captured, plus how it has played out since. */
@Component({
  selector: 'app-signal-details-dialog',
  templateUrl: './signal-details-dialog.component.html',
  styleUrl: './signal-details-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe, MatButtonModule, MatDialogModule, MatIconModule, MatProgressBarModule],
})
export class SignalDetailsDialogComponent {
  private readonly data = inject<SignalDetailsDialogData>(MAT_DIALOG_DATA);
  protected readonly store = inject(SignalsAuditStore);
  protected readonly demoMode = inject(DemoModeStore);

  /** Only show detail that belongs to this dialog; the store holds one detail at a time. */
  protected readonly detail = computed(() => {
    const d = this.store.detail();
    return d && d.row.id === this.data.id ? d : null;
  });

  protected readonly context = computed(() => this.detail()?.context ?? null);

  constructor() {
    this.store.openDetail(this.data.id);
  }

  protected price(value: number): number {
    return this.demoMode.maskValue(value);
  }

  protected pct(h: SignalHorizon): number {
    return this.demoMode.maskPercent(h.pct ?? 0);
  }

  /** Stringifies a captured structure value; anything missing reads "Not Available". */
  protected text(value: unknown): string {
    if (value === null || value === undefined || value === '') return 'Not Available';
    return typeof value === 'object' ? JSON.stringify(value) : String(value);
  }

  /** Price Structure fields exactly as captured (camelCase JSON); absent when not stored. */
  private structure(key: string): unknown {
    const ps = this.context()?.technicalFacts?.priceStructure as Record<string, unknown> | null | undefined;
    return ps?.[key];
  }

  protected priceStructureText(): string {
    return this.text(this.structure('label'));
  }

  protected keyLevelText(): string {
    const price = this.structure('keyLevelPrice');
    if (typeof price !== 'number') return 'Not Available';
    const role = this.structure('keyLevelRole');
    const type = this.structure('keyLevelType');
    const label = [type, role].filter((v) => typeof v === 'string' && v).join(' ');
    return `${label} ${this.price(price).toFixed(2)}`.trim();
  }

  protected channelText(): string {
    const upper = this.structure('upperTrendline');
    const lower = this.structure('lowerTrendline');
    if (typeof upper !== 'number' || typeof lower !== 'number') return 'Not Available';
    return `${this.price(lower).toFixed(2)} – ${this.price(upper).toFixed(2)}`;
  }

  protected fibonacciText(): string {
    const fib = this.context()?.fibonacci as { zone?: string; status?: string; level618?: number } | null | undefined;
    if (!fib) return 'Not Available';
    const label = [fib.zone, fib.status].filter((v) => !!v).join(' · ');
    return label || 'Not Available';
  }

  protected stopText(): string {
    const stop = this.context()?.structuralStop;
    return typeof stop === 'number' && stop > 0 ? this.price(stop).toFixed(2) : 'Not Available';
  }

  protected close(): void {
    this.store.clearDetail();
  }

  protected readonly statusMeta = signalLifecycleMeta;
  protected readonly evidenceSummary = signalEvidenceSummary;
  protected readonly evidenceWarning = signalEvidenceWarning;
  protected readonly stateLabel = stateLabel;
  protected readonly kindView = signalKindView;
  protected readonly isTechnical = isTechnicalEvent;

  /** RSI-DIV-1 divergence events (by their catalog type); other Technical Events keep the status-transition evidence layout. */
  protected readonly isRsiDivergence = computed(() => {
    const type = this.detail()?.row.signalType ?? '';
    return type === 'TE:RSI_BULLISH_DIVERGENCE' || type === 'TE:RSI_BEARISH_DIVERGENCE';
  });

  protected pivotLine(pivot: unknown): string {
    const p = pivot as { date?: string; close?: number; rsi?: number } | null | undefined;
    if (!p?.date) return 'Not Available';
    const hidden = this.demoMode.isDemoMode() && this.demoMode.demoStyle() === 'blur';
    const close = hidden ? 'hidden' : typeof p.close === 'number' ? this.price(p.close).toFixed(2) : 'n/a';
    return `${p.date} · close ${close} · RSI ${typeof p.rsi === 'number' ? p.rsi.toFixed(1) : 'n/a'}`;
  }

  protected differenceLine(): string {
    const c = this.context();
    const price = c?.priceDiffPct;
    const rsi = c?.rsiDiff;
    if (typeof price !== 'number' || typeof rsi !== 'number') return 'Not Available';
    return `price ${price.toFixed(2)}% · RSI ${rsi.toFixed(2)} points`;
  }

  protected captureLine(): string {
    const c = this.context();
    const lag = c?.captureLagSessions;
    if (c?.captureTiming === 'LateCapture' && typeof lag === 'number')
      return `Late capture: ${lag} completed sessions after confirmation (the confirmation date is unchanged)`;
    return c?.captureTiming === 'SameSession' ? 'Captured in the confirmation session' : 'Not Available';
  }

  protected endLine(row: SignalAuditRow, ended: string | null | undefined): string {
    if (row.status === 'Invalidated') return `Invalidated${ended ? ' on ' + ended : ''}: ${row.statusReason ?? 'a close beyond the second pivot'}.`;
    if (row.status === 'Expired') return `Expired${ended ? ' on ' + ended : ''}: 20 completed sessions after confirmation.`;
    return 'Still active: it ends on a close beyond the second pivot, or after 20 completed sessions.';
  }

  protected listText(value: unknown): string {
    return Array.isArray(value) && value.length > 0 ? value.join('; ') : 'None';
  }

  protected reasons(codes: string[] | null | undefined): string {
    return (codes ?? []).map(describeReasonCode).join('; ') || 'None';
  }

  protected utc(value: string | null | undefined): string {
    return value ? `${value.substring(0, 16).replace('T', ' ')} UTC` : 'Not Available';
  }

  protected originLabel(origin: string): string {
    return origin === 'INITIAL_BASELINE' ? 'Initial baseline (already qualifying when auditing first ran)' : origin === 'Backfill' ? 'Backfill (recovered from original point-in-time records)' : 'New signal';
  }

  protected basisLabel(basis: string): string {
    if (basis === 'ListingClose') return 'Trading listing close on the signal date';
    if (basis === 'Unavailable') return 'Unavailable — no comparable listing price evidence';
    return basis === 'Adjusted' ? 'Adjusted (rescaled to split-adjusted history)' : basis === 'Unverified' ? 'Unverified (returns not verified against history)' : 'Verified';
  }
}
