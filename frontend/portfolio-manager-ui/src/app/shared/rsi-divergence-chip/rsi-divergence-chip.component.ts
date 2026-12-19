import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  RsiDivergenceEvidence,
  rsiDivergenceLabel,
  rsiDivergenceTone,
  rsiDivergenceTooltip,
} from '../../core/models/rsi-divergence.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';

/**
 * Presentation-only RSI divergence pill (Backlog #6). Label, status and evidence all come from the backend contract; it is
 * technical evidence, never a Buy/Sell label, and has no click action. Hidden for "No Divergence" and "Unavailable" unless
 * `showAll` is set (the Trading Opportunities column and details panel show every state).
 */
@Component({
  selector: 'app-rsi-divergence-chip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatTooltipModule],
  templateUrl: './rsi-divergence-chip.component.html',
  styleUrl: './rsi-divergence-chip.component.scss',
})
export class RsiDivergenceChipComponent {
  private readonly demo = inject(DemoModeStore);

  readonly evidence = input<RsiDivergenceEvidence | null | undefined>(null);
  readonly showAll = input(false);

  protected readonly visible = computed(() => {
    const e = this.evidence();
    if (!e) return false;
    return this.showAll() || (e.status !== 'NoDivergence' && e.status !== 'Unavailable');
  });
  protected readonly label = computed(() => {
    const e = this.evidence();
    return e ? rsiDivergenceLabel(e) : '';
  });
  protected readonly tone = computed(() => {
    const e = this.evidence();
    return e ? rsiDivergenceTone(e) : 'muted';
  });
  protected readonly tooltip = computed(() => {
    const e = this.evidence();
    if (!e) return '';
    return rsiDivergenceTooltip(e, (v) => {
      if (v === null) return 'n/a';
      if (this.demo.isDemoMode() && this.demo.demoStyle() === 'blur') return 'hidden';
      return this.demo.maskValue(v).toFixed(2);
    });
  });
  protected readonly stale = computed(() => this.evidence()?.evidenceHealth === 'Stale');
  /** Computed by the detector from the latest evaluation, not (yet) a recorded Signal Tracker event. */
  protected readonly computedOnly = computed(() => this.evidence()?.source === 'Computed');
}
