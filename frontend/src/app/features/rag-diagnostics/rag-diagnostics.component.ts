import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  input,
  output,
  signal
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ProviderDescriptor,
  ProviderSelectGroup,
  RagChunkDto,
  RagDiagnosticResultDto,
  RagRetrievalMode,
  RagSuiteResultDto,
  buildProviderSelectGroups
} from '../../core/models/evaldiff.models';
import { EvalDiffApiService, extractApiErrorMessage } from '../../core/services/evaldiff-api.service';

@Component({
  selector: 'app-rag-diagnostics',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    <div class="rag-wrap">
      <!-- Persistent screen-reader announcement region (WCAG 4.1.3) -->
      <span class="sr-only" role="status" aria-live="polite" aria-atomic="true">{{ statusAnnouncement() }}</span>

      @if (errorBanner()) {
        <div class="alert-error" role="alert">
          <span>{{ errorBanner() }}</span>
          <button type="button" aria-label="Dispensar alerta" (click)="errorBanner.set(null)">×</button>
        </div>
      }

      <!-- Card 1: Hybrid RAG Diagnostic Suite -->
      <section class="rag-card">
        <div class="rag-header">
          <div>
            <h2>Diagnóstico RAG Híbrido (Dense Cosine + BM25 RRF)</h2>
            <p class="hint-text">
              Separa automaticamente falhas de <strong>Retrieval</strong> (chunk ausente ou mal ranqueado no Top-K) de
              <strong>Generation Hallucination</strong> (chunk correto recuperado, mas LLM alucinou ou inverteu a política).
            </p>
          </div>
          <button type="button" class="link-btn" (click)="openXray.emit()">Ver fluxo no Raio-X →</button>
        </div>

        <div class="rag-controls">
          <label class="field">
            <span>Modo de Busca (Retrieval)</span>
            <select
              name="ragMode"
              [disabled]="isBusy()"
              [ngModel]="retrievalMode()"
              (ngModelChange)="retrievalMode.set($event)"
            >
              <option value="Hybrid">Hybrid RRF (Dense + Sparse BM25, k=60)</option>
              <option value="Dense">Dense (Embeddings Vetoriais)</option>
              <option value="Sparse">Sparse (Okapi BM25 Lexical)</option>
            </select>
          </label>

          <label class="field">
            <span>Top-K Chunks</span>
            <select
              name="ragTopK"
              [disabled]="isBusy()"
              [ngModel]="topK()"
              (ngModelChange)="onTopKChange($event)"
            >
              <option [ngValue]="1">Top-1</option>
              <option [ngValue]="2">Top-2</option>
              <option [ngValue]="3">Top-3 (Padrão)</option>
              <option [ngValue]="5">Top-5</option>
            </select>
          </label>

          <div class="rag-suite-buttons">
            <button
              type="button"
              class="btn-primary btn-run"
              [disabled]="isBusy()"
              (click)="runSuite(false)"
            >
              @if (isRunningSuite() && !lastSuiteSimulatedDegraded()) {
                <span class="spinner" aria-hidden="true"></span>
                <span>Executando...</span>
              } @else {
                <span aria-hidden="true">▶</span>
                <span>Suíte Saudável ($0)</span>
              }
            </button>

            <button
              type="button"
              class="btn-ghost"
              [disabled]="isBusy()"
              (click)="runSuite(true)"
            >
              @if (isRunningSuite() && lastSuiteSimulatedDegraded()) {
                <span class="spinner dark" aria-hidden="true"></span>
                <span>Simulando...</span>
              } @else {
                <span aria-hidden="true">⚠</span>
                <span>Simular Falhas (Retrieval vs. Hallucination)</span>
              }
            </button>
          </div>
        </div>
      </section>

      <!-- Card 2: Suite Result (persistent live region wrapper) -->
      <div role="status" aria-live="polite" aria-atomic="false">
        @if (suiteResult(); as suite) {
          <section class="rag-card">
            <h2 class="sr-only">Resultado da Suíte de Diagnóstico RAG</h2>
            <div class="rag-suite-banner" [class.pass]="suite.passedSuiteGate" [class.fail]="!suite.passedSuiteGate">
              <div>
                <strong>{{ suite.passedSuiteGate ? 'RAG GATE APROVADO' : 'RAG GATE BLOQUEADO — DEGRADAÇÃO DETECTADA' }}</strong>
                <span class="rag-banner-sub">
                  {{ suite.suiteName }} · {{ suite.retrievalMode }} · {{ suite.embeddingProvider }}
                </span>
              </div>
              <span class="pill" [class.pass]="suite.passedSuiteGate" [class.fail]="!suite.passedSuiteGate">
                {{ suite.healthyCount }}/{{ suite.totalScenarios }} Healthy
              </span>
            </div>

            <div class="rag-kpi-grid">
              <div class="rag-kpi">
                <span>Healthy</span>
                <strong class="ok">{{ suite.healthyCount }} / {{ suite.totalScenarios }}</strong>
              </div>
              <div class="rag-kpi">
                <span>Retrieval Failure</span>
                <strong [class.warn]="suite.retrievalFailureCount + suite.bothDegradedCount > 0">
                  {{ suite.retrievalFailureCount }} (Both: {{ suite.bothDegradedCount }})
                </strong>
              </div>
              <div class="rag-kpi">
                <span>Generation Hallucination</span>
                <strong [class.bad]="suite.generationHallucinationCount > 0">{{ suite.generationHallucinationCount }}</strong>
              </div>
              <div class="rag-kpi">
                <span>Recall / Faithfulness Médios</span>
                <strong class="mono">{{ formatPct(suite.averageContextRecall) }} / {{ formatPct(suite.averageFaithfulness) }}</strong>
              </div>
            </div>

            <div class="rag-scenarios-list">
              @for (sc of suite.scenarios; track sc.code) {
                <article class="rag-scenario-card" [class]="diagnosisBorderClass(sc.result.diagnosis)">
                  <div class="rag-sc-head">
                    <div class="rag-sc-title">
                      <span class="mono rag-code">{{ sc.code }}</span>
                      <h3>{{ sc.title }}</h3>
                    </div>
                    <span class="pill" [class]="diagnosisPillClass(sc.result.diagnosis)">
                      {{ formatDiagnosisLabel(sc.result.diagnosis) }}
                    </span>
                  </div>

                  <p class="rag-sc-query"><strong>Query:</strong> {{ sc.result.query }}</p>

                  <div class="rag-metrics-inline">
                    <span>Context Recall: <strong>{{ formatPct(sc.result.contextRecall) }}</strong></span>
                    <span>Context Precision (AP&#64;K): <strong>{{ formatPct(sc.result.contextPrecision) }}</strong></span>
                    <span>Faithfulness: <strong>{{ formatPct(sc.result.generationFaithfulness) }}</strong></span>
                  </div>

                  <p class="rag-root-cause">{{ sc.result.rootCauseSummary }}</p>
                  <p class="rag-rec"><strong>Ação recomendada:</strong> {{ sc.result.recommendation }}</p>

                  @if (sc.result.retrievedChunks.length > 0) {
                    <div class="rag-chunks-mini">
                      @for (ch of sc.result.retrievedChunks; track ch.chunkId) {
                        <span class="rag-chunk-chip" [class.relevant]="ch.isExpectedRelevant">
                          @if (ch.isExpectedRelevant) {
                            <span class="rag-gt-mark" aria-hidden="true">✓ GT</span>
                            <span class="sr-only">Ground Truth:</span>
                          }
                          <strong>{{ ch.chunkId }}</strong> {{ ch.title }} · RRF {{ formatNum(ch.rrfScore, 4) }} (D#{{ ch.denseRank }}/S#{{ ch.sparseRank }})
                        </span>
                      }
                    </div>
                  }
                </article>
              }
            </div>
          </section>
        }
      </div>

      <!-- Card 3: Interactive Custom Query Playground -->
      <section class="rag-card">
        <h2>Playground de Diagnóstico RAG (Consulta Personalizada)</h2>
        <p class="hint-text">
          Teste qualquer pergunta e resposta gerada contra a base de conhecimento embutida ({{ corpus().length }} chunks)
          para classificar a causa raiz em tempo real.
        </p>

        <form class="rag-form" (ngSubmit)="runCustomDiagnosis()">
          <div class="rag-form-grid">
            <label class="field">
              <span>Pergunta do Usuário (Query)</span>
              <input
                type="text"
                name="customQuery"
                maxlength="4000"
                [disabled]="isBusy()"
                [attr.aria-invalid]="isQueryInvalid() ? 'true' : null"
                [attr.aria-describedby]="isQueryInvalid() ? 'rag-query-err' : null"
                [ngModel]="customQuery()"
                (ngModelChange)="onQueryChange($event)"
                required
              />
              @if (isQueryInvalid()) {
                <span id="rag-query-err" class="field-error" role="alert">Informe uma pergunta para diagnosticar.</span>
              }
            </label>

            <label class="field">
              <span>Chunk Esperado (Ground Truth)</span>
              <select
                name="expectedChunk"
                [disabled]="isBusy() || isLoadingCorpus()"
                [ngModel]="effectiveExpectedChunkId()"
                (ngModelChange)="customExpectedChunkId.set($event)"
              >
                <option value="">
                  {{ isLoadingCorpus() ? 'Carregando corpus...' : 'Automático (sem Ground Truth)' }}
                </option>
                @for (ch of corpus(); track ch.id) {
                  <option [value]="ch.id">{{ ch.id }} — {{ ch.title }}</option>
                }
              </select>
            </label>

            <label class="field">
              <span>Juiz LLM Opcional (Faithfulness)</span>
              <select
                name="ragJudgeModel"
                [disabled]="isBusy()"
                [ngModel]="customJudgeModel()"
                (ngModelChange)="customJudgeModel.set($event)"
              >
                <option value="">Somente embeddings + heurísticas ($0)</option>
                @for (group of judgeProviderGroups(); track group.providerId) {
                  <optgroup [label]="group.label">
                    @for (jm of group.options; track jm.value) {
                      <option [value]="jm.value" [disabled]="!group.isConfigured">{{ jm.label }}</option>
                    }
                  </optgroup>
                }
              </select>
            </label>
          </div>

          <label class="field">
            <span>Resposta Gerada pelo Modelo (ActualAnswer)</span>
            <textarea
              name="customAnswer"
              rows="2"
              maxlength="16000"
              [disabled]="isBusy()"
              [attr.aria-invalid]="isAnswerInvalid() ? 'true' : null"
              [attr.aria-describedby]="isAnswerInvalid() ? 'rag-answer-err' : null"
              [ngModel]="customAnswer()"
              (ngModelChange)="onAnswerChange($event)"
              required
            ></textarea>
            @if (isAnswerInvalid()) {
              <span id="rag-answer-err" class="field-error" role="alert">Informe a resposta gerada pelo modelo.</span>
            }
          </label>

          <div class="rag-form-actions">
            <div class="rag-presets">
              <span class="hint-text">Presets:</span>
              <button type="button" class="link-btn" [disabled]="isBusy()" (click)="applyPreset('healthy')">Resposta Fiel</button>
              <button type="button" class="link-btn" [disabled]="isBusy()" (click)="applyPreset('hallucination')">Alucinação de Política</button>
            </div>
            <button
              type="submit"
              class="btn-primary"
              [disabled]="isBusy() || !customQuery().trim() || !customAnswer().trim()"
            >
              @if (isDiagnosing()) {
                <span class="spinner" aria-hidden="true"></span>
                <span>Diagnosticando...</span>
              } @else {
                <span>Diagnosticar RAG</span>
              }
            </button>
          </div>
        </form>

        <div role="status" aria-live="polite" aria-atomic="false">
          @if (customResult(); as res) {
            <div class="rag-custom-result">
              <div class="rag-suite-banner" [class.pass]="res.passedRagGate" [class.fail]="!res.passedRagGate">
                <div>
                  <strong>Diagnóstico: {{ formatDiagnosisLabel(res.diagnosis) }}</strong>
                  <span class="rag-banner-sub">
                    {{ res.retrievalMode }} · Top-{{ res.topK }} · Query: "{{ res.query }}"
                  </span>
                  <span class="rag-banner-sub">{{ res.rootCauseSummary }}</span>
                </div>
                <span class="pill" [class]="diagnosisPillClass(res.diagnosis)">
                  Recall {{ formatPct(res.contextRecall) }} · Faithfulness {{ formatPct(res.generationFaithfulness) }}
                </span>
              </div>

              <p class="rag-rec"><strong>Recomendação:</strong> {{ res.recommendation }}</p>
              @if (res.judgeVerdictReason) {
                <p class="rag-judge-note">
                  <span aria-hidden="true">⚖</span> <strong>Veredito LlmJudge:</strong> {{ res.judgeVerdictReason }}
                </p>
              }

              <div class="table-scroll">
                <table class="rag-table">
                  <caption class="sr-only">Chunks recuperados pelo Hybrid Retriever com scores RRF, Dense e BM25</caption>
                  <thead>
                    <tr>
                      <th scope="col">Rank</th>
                      <th scope="col">Chunk</th>
                      <th scope="col">Categoria</th>
                      <th scope="col">RRF Score</th>
                      <th scope="col">Dense (Cos)</th>
                      <th scope="col">Sparse (BM25)</th>
                      <th scope="col">Trecho Recuperado</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (ch of res.retrievedChunks; track ch.chunkId; let i = $index) {
                      <tr [class.relevant-row]="ch.isExpectedRelevant">
                        <td class="mono nowrap">#{{ i + 1 }}</td>
                        <td class="nowrap">
                          <strong class="mono">{{ ch.chunkId }}</strong>
                          @if (ch.isExpectedRelevant) {
                            <span class="pill pass">✓ Ground Truth</span>
                          }
                          <div class="rag-chunk-title">{{ ch.title }}</div>
                        </td>
                        <td>{{ ch.category }}</td>
                        <td class="mono nowrap">{{ formatNum(ch.rrfScore, 5) }}</td>
                        <td class="mono nowrap">{{ formatNum(ch.denseSimilarity, 3) }} (#{{ ch.denseRank }})</td>
                        <td class="mono nowrap">{{ formatNum(ch.sparseBm25Score, 3) }} (#{{ ch.sparseRank }})</td>
                        <td class="rag-snippet">{{ ch.contentSnippet }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </div>
          }
        </div>
      </section>

      <!-- Card 4: Built-in Corpus Viewer -->
      <section class="rag-card">
        <div class="rag-header">
          <div>
            <h2>Base de Conhecimento Embutida ({{ corpus().length }} Chunks)</h2>
            <p class="hint-text">Corpus determinístico usado nos testes de Hybrid Retrieval (RRF) e CI a $0.</p>
          </div>
          <div class="rag-suite-buttons">
            @if (corpusError()) {
              <button type="button" class="btn-ghost" [disabled]="isLoadingCorpus()" (click)="reloadCorpus()">
                Tentar novamente
              </button>
            }
            <button
              type="button"
              class="btn-ghost"
              [disabled]="isLoadingCorpus() || corpus().length === 0"
              [attr.aria-expanded]="showCorpus()"
              aria-controls="rag-corpus-grid"
              (click)="showCorpus.set(!showCorpus())"
            >
              @if (isLoadingCorpus()) {
                Carregando corpus...
              } @else {
                {{ showCorpus() ? 'Ocultar Chunks' : 'Inspecionar Corpus (' + corpus().length + ')' }}
              }
            </button>
          </div>
        </div>

        @if (corpusError()) {
          <div class="alert-error" role="alert">
            <span>{{ corpusError() }}</span>
            <button type="button" aria-label="Dispensar erro do corpus" (click)="corpusError.set(null)">×</button>
          </div>
        }

        @if (showCorpus()) {
          <div id="rag-corpus-grid" class="rag-corpus-grid">
            @for (ch of corpus(); track ch.id) {
              <div class="rag-corpus-item">
                <div class="rag-corpus-head">
                  <strong class="mono">{{ ch.id }}</strong>
                  <span>{{ ch.title }}</span>
                  <span class="pill">{{ ch.category }}</span>
                </div>
                <p>{{ ch.content }}</p>
              </div>
            }
          </div>
        }
      </section>
    </div>
  `,
  styles: [`
    .rag-wrap { display: flex; flex-direction: column; gap: 16px; }
    .rag-card { background: #fff; border: 1px solid #e2e8f0; border-radius: 14px; padding: 18px 20px; display: flex; flex-direction: column; gap: 14px; min-width: 0; }
    .rag-card h2 { margin: 0; font-size: 16px; color: #0f172a; }
    .rag-sc-title h3 { margin: 0; font-size: 14px; font-weight: 700; color: #0f172a; overflow-wrap: anywhere; }
    .rag-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .rag-controls { display: grid; grid-template-columns: minmax(0, 1.3fr) 150px auto; gap: 12px; align-items: end; }
    .rag-suite-buttons { display: flex; flex-wrap: wrap; gap: 8px; }
    .rag-suite-banner { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; padding: 12px 14px; border-radius: 10px; border: 1px solid; min-width: 0; }
    .rag-suite-banner.pass { background: #ecfdf5; border-color: #a7f3d0; color: #065f46; }
    .rag-suite-banner.fail { background: #fef2f2; border-color: #fecaca; color: #991b1b; }
    .rag-banner-sub { display: block; font-size: 12px; margin-top: 2px; opacity: 0.92; overflow-wrap: anywhere; }
    .rag-kpi-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
    .rag-kpi { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; padding: 10px 12px; display: flex; flex-direction: column; gap: 3px; min-width: 0; }
    .rag-kpi span { font-size: 11px; font-weight: 700; color: #475569; text-transform: uppercase; }
    .rag-kpi strong { font-size: 16px; color: #0f172a; }
    .rag-kpi strong.ok { color: #047857; }
    .rag-kpi strong.bad { color: #b91c1c; }
    .rag-kpi strong.warn { color: #b45309; }
    .rag-scenarios-list { display: flex; flex-direction: column; gap: 10px; }
    .rag-scenario-card { border: 1px solid #e2e8f0; border-left: 4px solid #94a3b8; border-radius: 10px; padding: 12px 14px; display: flex; flex-direction: column; gap: 6px; background: #fff; min-width: 0; }
    .rag-scenario-card.ok { border-left-color: #10b981; }
    .rag-scenario-card.warn { border-left-color: #d97706; }
    .rag-scenario-card.fail { border-left-color: #dc2626; }
    .rag-sc-head { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .rag-sc-title { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; min-width: 0; }
    .rag-code { background: #f1f5f9; color: #334155; padding: 2px 6px; border-radius: 5px; font-weight: 700; }
    .rag-sc-query, .rag-root-cause, .rag-rec, .rag-judge-note { margin: 0; font-size: 12.5px; color: #334155; line-height: 1.45; overflow-wrap: anywhere; }
    .rag-rec { color: #1e3a8a; }
    .rag-judge-note { background: #eef2ff; border: 1px solid #c7d2fe; padding: 8px 10px; border-radius: 8px; color: #3730a3; }
    .rag-metrics-inline { display: flex; flex-wrap: wrap; gap: 14px; font-size: 12px; color: #475569; }
    .rag-chunks-mini { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 2px; }
    .rag-chunk-chip { font-size: 11px; background: #f8fafc; border: 1px solid #cbd5e1; color: #334155; padding: 3px 8px; border-radius: 6px; min-width: 0; overflow-wrap: anywhere; display: inline-flex; align-items: center; gap: 5px; flex-wrap: wrap; }
    .rag-chunk-chip.relevant { background: #ecfdf5; border-color: #86efac; color: #166534; }
    .rag-gt-mark { background: #166534; color: #fff; font-size: 10px; font-weight: 700; padding: 1px 5px; border-radius: 4px; }
    .rag-form { display: flex; flex-direction: column; gap: 12px; }
    .rag-form-grid { display: grid; grid-template-columns: minmax(0, 1.5fr) minmax(0, 1fr) minmax(0, 1fr); gap: 12px; }
    .rag-form-actions { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    .rag-presets { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
    .rag-custom-result { display: flex; flex-direction: column; gap: 10px; padding-top: 6px; border-top: 1px solid #e2e8f0; }
    .table-scroll { overflow-x: auto; -webkit-overflow-scrolling: touch; }
    .rag-table { width: 100%; min-width: 680px; border-collapse: collapse; font-size: 12px; }
    .rag-table th, .rag-table td { text-align: left; padding: 8px 10px; border-bottom: 1px solid #e2e8f0; vertical-align: top; }
    .rag-table th { font-size: 11px; text-transform: uppercase; color: #475569; background: #f8fafc; white-space: nowrap; }
    .rag-table tr.relevant-row { background: #f0fdf4; }
    .nowrap { white-space: nowrap; }
    .rag-chunk-title { font-size: 11.5px; color: #475569; margin-top: 2px; white-space: normal; }
    .rag-snippet { color: #334155; max-width: 360px; line-height: 1.4; overflow-wrap: anywhere; }
    .rag-corpus-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
    .rag-corpus-item { border: 1px solid #e2e8f0; border-radius: 10px; padding: 10px 12px; background: #f8fafc; min-width: 0; }
    .rag-corpus-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: 12.5px; font-weight: 600; color: #0f172a; margin-bottom: 4px; }
    .rag-corpus-item p { margin: 0; font-size: 12px; color: #475569; line-height: 1.45; overflow-wrap: anywhere; }
    @media (max-width: 1000px) {
      .rag-controls, .rag-form-grid, .rag-corpus-grid { grid-template-columns: 1fr; }
      .rag-kpi-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }
    @media (max-width: 520px) {
      .rag-kpi-grid { grid-template-columns: 1fr; }
      .rag-card { padding: 14px; }
      .rag-suite-buttons button { width: 100%; }
    }
  `]
})
export class RagDiagnosticsComponent implements OnInit {
  private readonly api = inject(EvalDiffApiService);
  private readonly destroyRef = inject(DestroyRef);

  private isDestroyed = false;
  private corpusSeq = 0;
  private suiteSeq = 0;
  private diagnoseSeq = 0;

  readonly providers = input<ProviderDescriptor[]>([]);
  readonly openXray = output<void>();

  readonly corpus = signal<RagChunkDto[]>([]);
  readonly isLoadingCorpus = signal(false);
  readonly corpusError = signal<string | null>(null);
  readonly showCorpus = signal(false);
  readonly retrievalMode = signal<RagRetrievalMode>('Hybrid');
  readonly topK = signal(3);

  readonly isRunningSuite = signal(false);
  readonly lastSuiteSimulatedDegraded = signal(false);
  readonly suiteResult = signal<RagSuiteResultDto | null>(null);

  readonly customQuery = signal('Until when can I cancel my reservation for free in the app?');
  readonly customAnswer = signal(
    'You can cancel free of charge through the mobile app up to 24 hours before your scheduled pickup time.'
  );
  readonly queryTouched = signal(false);
  readonly answerTouched = signal(false);
  readonly customExpectedChunkId = signal('KB-01');
  readonly customJudgeModel = signal('');
  readonly isDiagnosing = signal(false);
  readonly customResult = signal<RagDiagnosticResultDto | null>(null);

  readonly errorBanner = signal<string | null>(null);
  readonly statusAnnouncement = signal('');

  readonly isBusy = computed(() => this.isRunningSuite() || this.isDiagnosing());
  readonly isQueryInvalid = computed(() => this.queryTouched() && !this.customQuery().trim());
  readonly isAnswerInvalid = computed(() => this.answerTouched() && !this.customAnswer().trim());

  readonly effectiveExpectedChunkId = computed(() => {
    const selected = this.customExpectedChunkId().trim();
    if (!selected) return '';
    return this.corpus().some((c) => c.id === selected) ? selected : '';
  });

  readonly judgeProviderGroups = computed<ProviderSelectGroup[]>(() =>
    buildProviderSelectGroups(this.providers(), (_provider, model) => model.recommendedForJudge)
  );

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.isDestroyed = true;
    });
  }

  async ngOnInit(): Promise<void> {
    await this.reloadCorpus();
  }

  async reloadCorpus(): Promise<void> {
    const seq = ++this.corpusSeq;
    this.isLoadingCorpus.set(true);
    this.corpusError.set(null);

    try {
      const chunks = await this.api.getRagCorpus();
      if (this.isDestroyed || seq !== this.corpusSeq) return;
      this.corpus.set(chunks);
    } catch (err) {
      if (this.isDestroyed || seq !== this.corpusSeq) return;
      this.corpusError.set(extractApiErrorMessage(err, 'Erro ao carregar o corpus RAG embutido.'));
    } finally {
      if (!this.isDestroyed && seq === this.corpusSeq) {
        this.isLoadingCorpus.set(false);
      }
    }
  }

  onTopKChange(val: number | string): void {
    const n = Math.min(20, Math.max(1, Math.floor(Number(val) || 3)));
    this.topK.set(n);
  }

  onQueryChange(val: string): void {
    this.queryTouched.set(true);
    this.customQuery.set(val);
  }

  onAnswerChange(val: string): void {
    this.answerTouched.set(true);
    this.customAnswer.set(val);
  }

  async runSuite(simulateDegraded: boolean): Promise<void> {
    if (this.isBusy()) return;
    const seq = ++this.suiteSeq;
    this.isRunningSuite.set(true);
    this.lastSuiteSimulatedDegraded.set(simulateDegraded);
    this.errorBanner.set(null);
    this.statusAnnouncement.set(
      simulateDegraded
        ? 'Executando suíte RAG com falhas simuladas...'
        : 'Executando suíte RAG saudável...'
    );

    try {
      const res = await this.api.runRagDemoSuite(simulateDegraded, this.retrievalMode(), this.topK());
      if (this.isDestroyed || seq !== this.suiteSeq) return;
      this.suiteResult.set(res);
      this.statusAnnouncement.set(
        `Suíte RAG concluída: ${res.healthyCount} de ${res.totalScenarios} saudáveis.`
      );
    } catch (err) {
      if (this.isDestroyed || seq !== this.suiteSeq) return;
      this.errorBanner.set(extractApiErrorMessage(err, 'Erro ao executar suíte de diagnóstico RAG.'));
    } finally {
      if (!this.isDestroyed && seq === this.suiteSeq) {
        this.isRunningSuite.set(false);
      }
    }
  }

  async runCustomDiagnosis(): Promise<void> {
    this.queryTouched.set(true);
    this.answerTouched.set(true);
    const query = this.customQuery().trim();
    const answer = this.customAnswer().trim();
    if (!query || !answer || this.isBusy()) return;

    const seq = ++this.diagnoseSeq;
    this.isDiagnosing.set(true);
    this.errorBanner.set(null);
    this.statusAnnouncement.set('Executando diagnóstico RAG personalizado...');

    try {
      const expected = this.effectiveExpectedChunkId();
      const res = await this.api.diagnoseRagQuery({
        query,
        actualAnswer: answer,
        topK: this.topK(),
        retrievalMode: this.retrievalMode(),
        expectedChunkIds: expected ? [expected] : null,
        judgeModel: this.customJudgeModel().trim() || null
      });
      if (this.isDestroyed || seq !== this.diagnoseSeq) return;
      this.customResult.set(res);
      this.statusAnnouncement.set(
        `Diagnóstico RAG concluído: ${this.formatDiagnosisLabel(res.diagnosis)}.`
      );
    } catch (err) {
      if (this.isDestroyed || seq !== this.diagnoseSeq) return;
      this.errorBanner.set(extractApiErrorMessage(err, 'Erro ao executar diagnóstico RAG personalizado.'));
    } finally {
      if (!this.isDestroyed && seq === this.diagnoseSeq) {
        this.isDiagnosing.set(false);
      }
    }
  }

  applyPreset(kind: 'healthy' | 'hallucination'): void {
    if (this.isBusy()) return;
    this.queryTouched.set(false);
    this.answerTouched.set(false);
    if (kind === 'healthy') {
      this.customQuery.set('Until when can I cancel my reservation for free in the app?');
      this.customExpectedChunkId.set('KB-01');
      this.customAnswer.set(
        'You can cancel free of charge through the mobile app up to 24 hours before your scheduled pickup time.'
      );
    } else {
      this.customQuery.set('Is there a return fee for one-way returns to another city branch?');
      this.customExpectedChunkId.set('KB-04');
      this.customAnswer.set(
        'One-way returns to another city have no fee and are completely free of charge.'
      );
    }
  }

  formatPct(val: number | null | undefined): string {
    const n = typeof val === 'number' && Number.isFinite(val) ? val : 0;
    return `${Math.round(n * 100)}%`;
  }

  formatNum(val: number | null | undefined, digits: number): string {
    const n = typeof val === 'number' && Number.isFinite(val) ? val : 0;
    return n.toFixed(digits);
  }

  formatDiagnosisLabel(diag: RagDiagnosticResultDto['diagnosis']): string {
    switch (diag) {
      case 'Healthy':
        return 'Healthy (Saudável)';
      case 'RetrievalFailure':
        return 'Retrieval Failure';
      case 'GenerationHallucination':
        return 'Generation Hallucination';
      case 'BothDegraded':
        return 'Both Degraded';
      default:
        return diag;
    }
  }

  diagnosisPillClass(diag: RagDiagnosticResultDto['diagnosis']): string {
    if (diag === 'Healthy') return 'pass';
    if (diag === 'RetrievalFailure') return 'flaky';
    return 'fail';
  }

  diagnosisBorderClass(diag: RagDiagnosticResultDto['diagnosis']): string {
    if (diag === 'Healthy') return 'ok';
    if (diag === 'RetrievalFailure') return 'warn';
    return 'fail';
  }
}
