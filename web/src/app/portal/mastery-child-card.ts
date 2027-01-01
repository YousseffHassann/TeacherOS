import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { I18n, TPipe } from '../core/i18n';
import { ChildProgress, ChildProgressApi } from '../core/mastery';

/**
 * A parent's view of one child's learning from the mastery map: strongest topics, what
 * improved this month, what needs practice, forecasts for the exams ahead, and this week's
 * Rematch practice. The weekly WhatsApp report says the same in a few lines; this is the
 * always-current version.
 */
@Component({
  selector: 'app-mastery-child-card',
  imports: [DatePipe, DecimalPipe, TPipe],
  template: `
    @if (progress(); as p) {
      <section class="progress">
        <div class="head">
          <strong>🧭 {{ 'pmastery.title' | t }}</strong>
          @if (p.lastReportSentAtUtc) {
            <span class="muted small">{{ 'pmastery.lastReport' | t }} {{ p.lastReportSentAtUtc | date: 'mediumDate' }}</span>
          }
        </div>

        @if (p.topicCount === 0) {
          <p class="muted small">{{ 'pmastery.empty' | t }}</p>
        } @else {
          <ul class="lines">
            @if (p.strong.length) {
              <li><span class="label">💪 {{ 'pmastery.strong' | t }}</span>
                @for (t of p.strong; track t.topicId) { <span class="chip ok">{{ t.topicName }} {{ t.score | number: '1.0-0' }}%</span> }
              </li>
            }
            @if (p.improved.length) {
              <li><span class="label">📈 {{ 'pmastery.improved' | t }}</span>
                @for (t of p.improved; track t.topicId) {
                  <span class="chip up">{{ t.topicName }} ▲{{ t.trend | number: '1.0-0' }}</span>
                }
              </li>
            }
            <li><span class="label">🎯 {{ 'pmastery.needs' | t }}</span>
              @for (t of p.needsPractice; track t.topicId) {
                <span class="chip warn">{{ t.topicName }} {{ t.score | number: '1.0-0' }}%</span>
              } @empty {
                <span class="muted small">{{ 'pmastery.noWeak' | t }}</span>
              }
            </li>
          </ul>
        }

        @for (e of p.upcomingExams; track e.examId) {
          <div class="exam {{ e.outlook }}">
            🔮 <strong><bdi>{{ e.examTitle }}</bdi></strong>
            @if (e.availableFromUtc) { <span class="muted small date" dir="ltr">({{ e.availableFromUtc | date: 'mediumDate' }})</span> }
            · {{ 'pmastery.expected' | t }} ~{{ e.predictedPercent | number: '1.0-0' }}% · {{ 'pmastery.outlook.' + e.outlook | t }}
            @if (e.review.length) {
              <span class="muted small">· {{ 'pmastery.reviewFirst' | t }}: {{ reviewNames(e.review) }}</span>
            }
          </div>
        }

        <p class="practice small">
          🔁
          @if (p.practice.rounds) {
            {{ practiceText(p) }}
          } @else {
            <span class="muted">{{ (p.needsPractice.length ? 'pmastery.noPracticeTip' : 'pmastery.noPractice') | t }}</span>
          }
        </p>
      </section>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .progress { padding: 0.85rem 1rem; border-radius: var(--radius-sm); border: 1px solid var(--line); background: var(--raised); display: grid; gap: 0.55rem; }
    .head { display: flex; flex-wrap: wrap; gap: 0.6rem; align-items: baseline; justify-content: space-between; }
    .lines { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.4rem; }
    .lines li { display: flex; flex-wrap: wrap; align-items: center; gap: 0.35rem; }
    .label { font-size: 0.85rem; font-weight: 600; margin-inline-end: 0.2rem; }
    .chip { border-radius: 999px; padding: 0.1rem 0.55rem; font-size: 0.8rem; font-weight: 600; background: var(--card); border: 1px solid var(--line); }
    .chip.ok { background: var(--ok-bg); color: var(--ok); border-color: transparent; }
    .chip.up { background: var(--brand-soft); color: var(--brand); border-color: transparent; }
    .chip.warn { background: var(--warn-bg); color: var(--warn); border-color: transparent; }
    .exam { font-size: 0.88rem; padding: 0.45rem 0.65rem; border-radius: 8px; background: var(--card); border-inline-start: 3px solid var(--ok); }
    .exam.Borderline { border-inline-start-color: var(--warn); }
    .exam.AtRisk { border-inline-start-color: var(--danger); }
    .date { display: inline-block; margin: 0 0.3rem; }
    .practice { margin: 0; }
    .small { font-size: 0.82rem; }
  `,
})
export class MasteryChildCard {
  readonly studentId = input.required<string>();
  private readonly api = inject(ChildProgressApi);
  private readonly i18n = inject(I18n);
  protected readonly progress = signal<ChildProgress | null>(null);

  constructor() {
    effect(() => {
      const id = this.studentId();
      this.api.get(id).subscribe({ next: (p) => this.progress.set(p), error: () => this.progress.set(null) });
    });
  }

  protected reviewNames(review: { topicName: string }[]): string {
    return review.map((r) => r.topicName).join(', ');
  }

  protected practiceText(p: ChildProgress): string {
    return this.i18n.t('pmastery.practice')
      .replace('{n}', String(p.practice.rounds))
      .replace('{c}', String(p.practice.correct))
      .replace('{q}', String(p.practice.questions));
  }
}
