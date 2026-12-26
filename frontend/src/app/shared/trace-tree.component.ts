import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { EvalTraceStep } from '../core/models/evaldiff.models';

@Component({
  selector: 'app-trace-tree',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (steps().length > 0) {
      <div class="trace-box">
        <div class="trace-header">
          <strong>Trace Inspector ({{ steps().length }} etapas)</strong>
          <span class="mono trace-total">Total: {{ totalDurationMs() }}ms</span>
        </div>

        <ol class="trace-list" role="list">
          @for (step of steps(); track $index + '-' + step.stepOrder + '-' + step.name; let last = $last) {
            <li class="trace-node" [attr.data-status]="normalizeStatus(step.status)">
              <div class="trace-rail" aria-hidden="true">
                <span class="trace-dot">{{ step.stepOrder }}</span>
                @if (!last) {
                  <span class="trace-line"></span>
                }
              </div>

              <div class="trace-card">
                <div class="trace-head">
                  <span class="type-badge" [attr.data-type]="step.stepType">{{ step.stepType }}</span>
                  <strong class="step-name">{{ step.name }}</strong>
                  <span class="status-mini" [attr.data-status]="normalizeStatus(step.status)">{{ step.status }}</span>
                  <span class="mono step-ms">{{ step.durationMs }}ms</span>
                </div>

                @if (totalDurationMs() > 0 && step.durationMs > 0) {
                  <div class="bar-track" aria-hidden="true">
                    <div class="bar-fill" [style.width.%]="barPercent(step.durationMs)"></div>
                  </div>
                }

                @if (step.inputSummary) {
                  <p class="step-in"><strong>Input:</strong> {{ step.inputSummary }}</p>
                }

                @if (step.outputSummary) {
                  <p class="step-out"><strong>Saída:</strong> {{ step.outputSummary }}</p>
                }

                @if (step.inputTokens + step.outputTokens > 0 || step.costUsd > 0) {
                  <div class="step-finops mono">
                    {{ step.inputTokens }} in / {{ step.outputTokens }} out tokens · {{ '$' + step.costUsd.toFixed(6) }}
                  </div>
                }
              </div>
            </li>
          }
        </ol>
      </div>
    }
  `,
  styles: [`
    .trace-box {
      background: #f8fafc;
      border: 1px solid #cbd5e1;
      border-radius: 10px;
      padding: 12px 14px;
    }
    .trace-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 10px;
      font-size: 12px;
      color: #0f172a;
    }
    .trace-total { color: #475569; }
    .trace-list {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
    }
    .trace-node { display: flex; gap: 10px; }
    .trace-rail {
      display: flex;
      flex-direction: column;
      align-items: center;
      width: 22px;
      flex-shrink: 0;
    }
    .trace-dot {
      width: 22px;
      height: 22px;
      border-radius: 50%;
      background: #475569;
      color: #fff;
      font-size: 11px;
      font-weight: 700;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .trace-node[data-status="succeeded"] .trace-dot { background: #047857; }
    .trace-node[data-status="failed"] .trace-dot { background: #dc2626; }
    .trace-node[data-status="blocked"] .trace-dot { background: #7c3aed; }
    .trace-node[data-status="skipped"] .trace-dot { background: #b45309; }
    .trace-line {
      width: 2px;
      flex: 1;
      min-height: 14px;
      background: #cbd5e1;
      margin: 3px 0;
    }
    .trace-card {
      flex: 1;
      min-width: 0;
      background: #fff;
      border: 1px solid #e2e8f0;
      border-radius: 8px;
      padding: 8px 10px;
      margin-bottom: 8px;
    }
    .trace-head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      font-size: 12px;
    }
    .type-badge {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      font-weight: 700;
      padding: 2px 6px;
      border-radius: 5px;
      background: #e2e8f0;
      color: #334155;
    }
    .type-badge[data-type="LlmGeneration"] { background: #dbeafe; color: #1d4ed8; }
    .type-badge[data-type="Evaluator"] { background: #ede9fe; color: #5b21b6; }
    .step-name { color: #0f172a; flex: 1; min-width: 120px; overflow-wrap: anywhere; }
    .status-mini { font-size: 11px; font-weight: 700; padding: 1px 6px; border-radius: 4px; background: #f1f5f9; color: #334155; }
    .status-mini[data-status="succeeded"] { background: #dcfce7; color: #166534; }
    .status-mini[data-status="failed"] { background: #fee2e2; color: #991b1b; }
    .status-mini[data-status="blocked"] { background: #ede9fe; color: #5b21b6; }
    .status-mini[data-status="skipped"] { background: #fef3c7; color: #92400e; }
    .step-ms { color: #475569; font-size: 11px; }
    .bar-track { height: 4px; background: #f1f5f9; border-radius: 999px; margin-top: 6px; overflow: hidden; }
    .bar-fill { height: 100%; background: #2563eb; border-radius: 999px; min-width: 4%; }
    .trace-node[data-status="failed"] .bar-fill { background: #dc2626; }
    .step-in, .step-out { margin: 5px 0 0; font-size: 12px; color: #334155; line-height: 1.4; overflow-wrap: anywhere; }
    .step-in { color: #475569; }
    .step-finops { margin-top: 5px; font-size: 11px; color: #475569; }
  `]
})
export class TraceTreeComponent {
  readonly steps = input.required<EvalTraceStep[]>();

  readonly totalDurationMs = computed(() =>
    this.steps().reduce((sum, s) => sum + Math.max(0, s.durationMs), 0)
  );

  normalizeStatus(status: string): 'succeeded' | 'failed' | 'blocked' | 'skipped' | 'unknown' {
    const s = status.trim().toLowerCase();
    if (s === 'succeeded' || s === 'passed' || s === 'ok') return 'succeeded';
    if (s === 'failed' || s === 'error' || s === 'timedout') return 'failed';
    if (s === 'blocked') return 'blocked';
    if (s === 'skipped' || s === 'warning') return 'skipped';
    return 'unknown';
  }

  barPercent(durationMs: number): number {
    const total = this.totalDurationMs();
    if (total <= 0) return 0;
    return Math.min(100, Math.max(4, Math.round((durationMs / total) * 100)));
  }
}
