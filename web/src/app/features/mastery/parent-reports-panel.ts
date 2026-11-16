import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { I18n, TPipe } from '../../core/i18n';
import { GroupParentReports, ParentReportLanguage, ParentReportsApi, SendParentReportsResult } from '../../core/mastery';
import { ApiProblem } from '../../core/models';
import { WhatsAppShareList } from '../notifications/whatsapp-share';

/**
 * The weekly parent report for one group: who gets one and what it says, a send button,
 * and the center-wide switch for the automatic Friday send. Students with nothing new this
 * week, no linked parent, or a report already sent are shown but skipped.
 */
@Component({
  selector: 'app-parent-reports-panel',
  imports: [DatePipe, FormsModule, TPipe, WhatsAppShareList],
  template: `
    <section class="card panel">
      <div class="head">
        <h3>📨 {{ 'preports.title' | t }}</h3>
        <button type="button" class="btn btn-outline btn-small" (click)="closed.emit()">{{ 'mastery.close' | t }}</button>
      </div>
      <p class="muted">{{ 'preports.intro' | t }}</p>

      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }

      @if (data(); as d) {
        <div class="settings">
          <label class="check">
            <input type="checkbox" [ngModel]="d.settings.weeklyEnabled" (ngModelChange)="saveSettings($event, d.settings.language)" [disabled]="busy()" />
            {{ 'preports.weekly' | t }}
          </label>
          <label class="lang">
            {{ 'preports.language' | t }}
            <select [ngModel]="d.settings.language" (ngModelChange)="saveSettings(d.settings.weeklyEnabled, $event)" [disabled]="busy()">
              <option value="ar">العربية</option>
              <option value="en">English</option>
            </select>
          </label>
        </div>
        <p class="muted small">{{ 'preports.reachHint' | t }}</p>

        <ul class="rows">
          @for (s of d.students; track s.studentId) {
            <li [class.off]="s.status !== 'Ready'">
              <div class="row-head">
                <strong>{{ i18n.name(s.studentName, s.studentNameAr) }}</strong>
                <span class="badge" [class.badge-ok]="s.status === 'Ready'" [class.badge-off]="s.status !== 'Ready'">
                  {{ 'preports.status.' + s.status | t }}
                </span>
                @if (s.lastSentAtUtc) { <span class="muted small">{{ 'preports.lastSent' | t }} {{ s.lastSentAtUtc | date: 'mediumDate' }}</span> }
                @if (s.message && s.status !== 'NoParents') {
                  <button type="button" class="link" (click)="toggle(s.studentId)">
                    {{ (open() === s.studentId ? 'preports.hide' : 'preports.preview') | t }}
                  </button>
                }
              </div>
              @if (open() === s.studentId) {
                <pre class="msg" [dir]="d.settings.language === 'ar' ? 'rtl' : 'ltr'">{{ s.title }}

{{ s.message }}</pre>
              }
            </li>
          }
        </ul>

        <div class="actions">
          <button type="button" class="btn" [disabled]="busy() || readyCount() === 0" (click)="send()">
            {{ busy() ? ('common.saving' | t) : ('preports.send' | t) + ' (' + readyCount() + ')' }}
          </button>
        </div>
      } @else if (!error()) {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }

      @if (result(); as r) {
        <div class="alert alert-ok">{{ resultText(r) }}</div>
      }
    </section>
    <app-whatsapp-share [contacts]="result()?.whatsAppContacts ?? []" />
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .panel { margin-top: 1rem; display: grid; gap: 0.7rem; }
    .head { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; }
    .head h3, .panel p { margin: 0; }
    .settings { display: flex; flex-wrap: wrap; gap: 0.6rem 1.4rem; align-items: center; padding: 0.7rem 0.85rem;
      background: var(--raised); border-radius: var(--radius-sm); }
    .check, .lang { display: inline-flex; align-items: center; gap: 0.45rem; font-size: 0.9rem; }
    .check input { width: auto; }
    .lang select { border: 1px solid var(--line-strong); border-radius: 8px; padding: 0.25rem 0.5rem; background: var(--card); color: var(--ink); }
    .rows { list-style: none; margin: 0; padding: 0; display: grid; }
    .rows li { padding: 0.55rem 0; border-bottom: 1px solid var(--line); }
    .rows li.off strong { color: var(--ink-soft); }
    .row-head { display: flex; flex-wrap: wrap; align-items: center; gap: 0.4rem 0.7rem; }
    .link { background: none; border: none; padding: 0; color: var(--brand); cursor: pointer; font: inherit; font-size: 0.85rem; }
    .msg { white-space: pre-wrap; font: inherit; font-size: 0.9rem; margin: 0.5rem 0 0; padding: 0.7rem 0.85rem;
      background: var(--ok-bg); border-radius: var(--radius-sm); }
    .small { font-size: 0.8rem; }
    .actions { display: flex; justify-content: flex-end; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
  `,
})
export class ParentReportsPanel {
  readonly groupId = input.required<string>();
  readonly closed = output<void>();

  private readonly api = inject(ParentReportsApi);
  protected readonly i18n = inject(I18n);

  protected readonly data = signal<GroupParentReports | null>(null);
  protected readonly result = signal<SendParentReportsResult | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal<string | null>(null);
  protected readonly readyCount = computed(() => this.data()?.students.filter((s) => s.status === 'Ready').length ?? 0);

  ngOnInit(): void {
    this.load();
  }

  protected toggle(studentId: string): void {
    this.open.set(this.open() === studentId ? null : studentId);
  }

  protected send(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.send(this.groupId(), null).subscribe({
      next: (r) => {
        this.result.set(r);
        this.busy.set(false);
        this.load();
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  /** The switch and the language are center-wide; the previews are rewritten in the new language. */
  protected saveSettings(weeklyEnabled: boolean, language: ParentReportLanguage): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.updateSettings({ weeklyEnabled, language }).subscribe({
      next: () => {
        this.busy.set(false);
        this.load();
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected resultText(r: SendParentReportsResult): string {
    const key = !r.sentCount ? 'preports.noneSent'
      : !r.whatsAppContacts.length ? 'preports.sent'
      : r.recipientCount ? 'preports.sentPlusTap' : 'preports.sentTapOnly';
    return this.i18n.t(key)
      .replace('{n}', String(r.sentCount))
      .replace('{parents}', String(r.recipientCount));
  }

  private load(): void {
    this.api.preview(this.groupId()).subscribe({
      next: (d) => this.data.set(d),
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? problem?.title ?? this.i18n.t('common.error'));
    this.busy.set(false);
  }
}
