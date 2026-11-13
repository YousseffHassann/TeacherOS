import { DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ExamForecast, ForecastApi } from '../../core/forecast';
import { I18n, TPipe } from '../../core/i18n';
import { ResponsiveTable } from '../../core/responsive-table';

/**
 * The exam's score forecast from the mastery map: the class's expected average, who is on
 * track or at risk against the pass mark, and per student the topics worth reviewing. Once
 * students have sat the exam, each forecast (made as their attempt started) sits next to the
 * actual score, with how close the forecasts came.
 */
@Component({
  selector: 'app-exam-forecast',
  imports: [DecimalPipe, RouterLink, TPipe, ResponsiveTable],
  template: `
    @if (forecast(); as f) {
      <section class="card forecast">
        <div class="head">
          <h3>🔮 {{ 'forecast.title' | t }}</h3>
          @if (f.students.length) {
            <button type="button" class="link" (click)="expanded.set(!expanded())">
              {{ (expanded() ? 'forecast.hide' : 'forecast.show') | t }}
            </button>
          }
        </div>

        @if (f.taggedShare === 0) {
          <p class="muted">{{ 'forecast.noTopics' | t }}</p>
          <a class="btn btn-outline btn-small" [routerLink]="['/exams', f.examId, 'edit']">{{ 'forecast.tagNow' | t }}</a>
        } @else {
          <div class="summary">
            <span class="big">{{ f.classAverage === null ? '—' : (f.classAverage | number: '1.0-0') + '%' }}</span>
            <span class="muted">{{ 'forecast.classAverage' | t }} · {{ 'sportal.passMark' | t }} {{ f.passPercent }}%</span>
            <span class="chip OnTrack">{{ f.onTrackCount }} {{ 'forecast.outlook.OnTrack' | t }}</span>
            <span class="chip Borderline">{{ f.borderlineCount }} {{ 'forecast.outlook.Borderline' | t }}</span>
            <span class="chip AtRisk">{{ f.atRiskCount }} {{ 'forecast.outlook.AtRisk' | t }}</span>
            @if (f.unknownCount) { <span class="chip">{{ f.unknownCount }} {{ 'forecast.noData' | t }}</span> }
          </div>
          @if (f.taggedShare < 1) {
            <p class="muted small">{{ coverageText(f) }}</p>
          }
          @if (f.accuracy; as a) {
            <p class="accuracy">🎯 {{ accuracyText(a.meanAbsoluteError, a.withinTenShare, a.studentCount) }}</p>
          }

          @if (expanded()) {
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'parents.student' | t }}</th>
                  <th>{{ 'forecast.expected' | t }}</th>
                  @if (f.accuracy) { <th>{{ 'forecast.actual' | t }}</th> }
                  <th>{{ 'forecast.review' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (s of f.students; track s.studentId) {
                  <tr>
                    <td>{{ i18n.name(s.studentName, s.studentNameAr) }}</td>
                    <td>
                      @if (s.predictedPercent !== null) {
                        <span class="pred">{{ s.predictedPercent | number: '1.0-0' }}%</span>
                        <span class="chip {{ s.outlook }}">{{ 'forecast.outlook.' + s.outlook | t }}</span>
                        @if (s.confidence === 'Low') { <span class="muted small">· {{ 'forecast.lowConfidence' | t }}</span> }
                      } @else {
                        <span class="muted">{{ 'forecast.noData' | t }}</span>
                      }
                    </td>
                    @if (f.accuracy) {
                      <td>{{ s.actualPercent === null ? '—' : (s.actualPercent | number: '1.0-0') + '%' }}</td>
                    }
                    <td>
                      @for (r of s.review; track r.topicId) {
                        <span class="topic">{{ r.topicName }} <span class="muted">+{{ r.pointsAtStake | number: '1.0-1' }}</span></span>
                      } @empty {
                        @if (!s.unpractisedTopics.length) { <span class="muted">—</span> }
                      }
                      @if (s.unpractisedTopics.length) {
                        <span class="muted small">{{ 'forecast.untested' | t }}: {{ s.unpractisedTopics.join(', ') }}</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
            <p class="muted small">{{ 'forecast.reviewHint' | t }}</p>
          }
        }
      </section>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .forecast { display: grid; gap: 0.6rem; margin-bottom: 1rem; }
    .head { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; }
    .head h3, .forecast p { margin: 0; }
    .summary { display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem 0.8rem; }
    .big { font-size: 1.9rem; font-weight: 800; color: var(--brand); }
    .chip { border-radius: 999px; padding: 0.12rem 0.6rem; font-size: 0.8rem; font-weight: 600; background: var(--raised); color: var(--ink-soft); }
    .chip.OnTrack { background: var(--ok-bg); color: var(--ok); }
    .chip.Borderline { background: var(--warn-bg); color: var(--warn); }
    .chip.AtRisk { background: var(--danger-bg); color: var(--danger); }
    .accuracy { font-size: 0.9rem; }
    .pred { font-weight: 700; margin-inline-end: 0.4rem; }
    .topic { display: inline-block; margin-inline-end: 0.7rem; }
    .small { font-size: 0.8rem; }
    .link { background: none; border: none; padding: 0; color: var(--brand); cursor: pointer; font: inherit; }
    .btn-small { justify-self: start; padding: 0.25rem 0.7rem; font-size: 0.82rem; }
  `,
})
export class ExamForecastCard {
  readonly examId = input.required<string>();

  private readonly api = inject(ForecastApi);
  protected readonly i18n = inject(I18n);
  protected readonly forecast = signal<ExamForecast | null>(null);
  protected readonly expanded = signal(true);

  constructor() {
    effect(() => {
      const id = this.examId();
      this.api.exam(id).subscribe({ next: (f) => this.forecast.set(f), error: () => this.forecast.set(null) });
    });
  }

  protected coverageText(f: ExamForecast): string {
    return this.i18n.t('forecast.coverage').replace('{p}', String(Math.round(f.taggedShare * 100)));
  }

  protected accuracyText(error: number, withinTen: number, students: number): string {
    return this.i18n.t('forecast.accuracy')
      .replace('{e}', String(Math.round(error)))
      .replace('{w}', String(Math.round(withinTen * 100)))
      .replace('{n}', String(students));
  }
}
