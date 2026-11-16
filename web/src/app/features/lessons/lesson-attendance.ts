import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AttendanceApi, GroupsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { toLocalInput } from '../../core/local-time';
import { AttendanceSession, Lesson } from '../../core/models';

interface GroupOption {
  id: string;
  name: string;
}

/**
 * The lesson's attendance, sitting by sitting. A sheet is either the lesson's own — everyone who
 * can attend it: its group members and the students who enrolled in it — or one group's sheet
 * for the lesson, which seats that group plus the enrollees. Any number of sheets, any time:
 * a lesson taught in parts gets one per part. Live broadcasts record themselves here.
 */
@Component({
  selector: 'app-lesson-attendance',
  imports: [FormsModule, DatePipe, RouterLink, TPipe],
  template: `
    <div class="card section">
      <h3>🗓️ {{ 'latt.title' | t }}</h3>
      <p class="muted hint">{{ 'latt.hint' | t }}</p>

      @if (lesson().sessions?.length) {
        <div class="chips">
          <span class="muted small">{{ 'latt.scheduled' | t }}:</span>
          @for (s of lesson().sessions!; track s.id) {
            <button type="button" class="chip" (click)="useScheduled(s.groupId, s.sessionDateUtc)">
              {{ s.groupName }}@if (s.sessionDateUtc) { · {{ s.sessionDateUtc | date: 'mediumDate' }} }
            </button>
          }
        </div>
      }

      <div class="row">
        <div class="field">
          <label for="att-who">{{ 'latt.who' | t }}</label>
          <select id="att-who" [(ngModel)]="target">
            <option value="">{{ 'latt.everyone' | t }}</option>
            @for (g of groupOptions(); track g.id) {
              <option [value]="g.id">{{ g.name }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="att-when">{{ 'latt.when' | t }}</label>
          <input id="att-when" type="datetime-local" [(ngModel)]="when" />
        </div>
        <div class="field grow">
          <label for="att-notes">{{ 'attendance.notes' | t }}</label>
          <input id="att-notes" maxlength="1000" [placeholder]="'latt.notesPlaceholder' | t" [(ngModel)]="notes" />
        </div>
        <button class="btn" [disabled]="busy()" (click)="start()">{{ 'latt.start' | t }}</button>
      </div>
      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }

      @for (s of sheets(); track s.id) {
        <a class="sheet" [routerLink]="['/attendance', s.id]">
          <span>
            <strong>{{ s.sessionDateUtc | date: 'medium' }}</strong>
            <span class="badge">{{ s.groupName ?? ('latt.everyone' | t) }}</span>
            @if (!s.endedAtUtc) { <span class="badge badge-warn">{{ 'attendance.openBadge' | t }}</span> }
            @if (s.notes) { <span class="muted"> · {{ s.notes }}</span> }
          </span>
          <span class="muted small">✓ {{ s.presentCount }} / {{ s.totalMarked }} · {{ 'latt.open' | t }} →</span>
        </a>
      } @empty {
        <p class="muted">{{ 'latt.none' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .hint { margin-top: -0.3rem; }
    .chips { display: flex; flex-wrap: wrap; gap: 0.4rem; align-items: center; margin-bottom: 0.7rem; }
    .chip { border: 1px solid var(--line); background: var(--card); border-radius: 999px; padding: 0.2rem 0.7rem; font-size: 0.82rem; cursor: pointer; color: inherit; }
    .chip:hover { border-color: var(--brand); color: var(--brand); }
    .row { display: flex; flex-wrap: wrap; gap: 0.7rem; align-items: flex-end; margin-bottom: 0.8rem; }
    .field { display: grid; gap: 0.25rem; }
    .grow { flex: 1 1 180px; }
    .sheet { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; flex-wrap: wrap; padding: 0.6rem 0; border-top: 1px solid var(--line); color: inherit; }
    .sheet:hover strong { color: var(--brand); }
    .badge { margin-inline-start: 0.4rem; }
    .small { font-size: 0.82rem; }
  `,
})
export class LessonAttendancePanel {
  readonly lesson = input.required<Lesson>();

  private readonly api = inject(AttendanceApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly sheets = signal<AttendanceSession[]>([]);
  private readonly courseGroups = signal<GroupOption[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected target = '';
  protected when = toLocalInput(new Date().toISOString()) ?? '';
  protected notes = '';

  /** The groups the lesson is delivered to: its sittings' groups, its own group, else its course's. */
  protected readonly groupOptions = computed<GroupOption[]>(() => {
    const l = this.lesson();
    const scheduled = new Map<string, string>();
    for (const s of l.sessions ?? []) scheduled.set(s.groupId, s.groupName);
    if (scheduled.size) return [...scheduled].map(([id, name]) => ({ id, name }));
    if (l.groupId) return [{ id: l.groupId, name: l.groupName ?? '' }];
    return this.courseGroups();
  });

  constructor() {
    effect(() => {
      const l = this.lesson();
      this.load(l.id);
      if (!l.groupId && !l.sessions?.length)
        this.groupsApi.list(1, 100, l.courseId).subscribe({
          next: (page) => this.courseGroups.set(page.items.filter((g) => g.isActive).map((g) => ({ id: g.id, name: g.name }))),
          error: () => {},
        });
    });
  }

  private load(lessonId: string): void {
    this.api.sessions(1, 50, undefined, lessonId).subscribe({ next: (page) => this.sheets.set(page.items), error: () => {} });
  }

  protected useScheduled(groupId: string, date: string | null): void {
    this.target = groupId;
    if (date) this.when = toLocalInput(date) ?? this.when;
  }

  protected start(): void {
    this.busy.set(true);
    this.error.set(null);
    const at = this.when ? new Date(this.when).toISOString() : null;
    this.api.createSession(this.target || null, this.notes.trim() || null, this.lesson().id, at).subscribe({
      next: (session) => void this.router.navigate(['/attendance', session.id]),
      error: () => {
        this.busy.set(false);
        this.error.set(this.i18n.t('common.error'));
      },
    });
  }
}
