import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { SubjectsApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { SubjectTopics, TopicAdminApi, TopicUsage } from '../../core/mastery';
import { ApiProblem, Subject } from '../../core/models';
import { ResponsiveTable } from '../../core/responsive-table';

/**
 * Manage topics: a subject's topics with how much each is used. Rename one, merge a duplicate
 * into another (its tagged questions and students' results move across), or delete one that
 * nothing uses. Likely duplicates ("Ratio" / "Ratios") are flagged with a one-click merge.
 */
@Component({
  selector: 'app-topics-page',
  imports: [FormsModule, TPipe, ResponsiveTable],
  template: `
    <div class="page-head">
      <div>
        <h1>{{ 'topics.title' | t }}</h1>
        <p class="muted">{{ 'topics.intro' | t }}</p>
      </div>
      @if (subjects().length > 1) {
        <label class="subject">
          {{ 'topics.subject' | t }}
          <select [ngModel]="subjectId()" (ngModelChange)="pickSubject($event)">
            @for (s of subjects(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
          </select>
        </label>
      }
    </div>

    @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }
    @if (notice()) { <div class="alert alert-ok">{{ notice() }}</div> }

    @if (data(); as d) {
      @if (duplicates().length) {
        <section class="card dupes">
          <h3>🔁 {{ 'topics.duplicatesTitle' | t }}</h3>
          @for (pair of duplicates(); track pair.from.id) {
            <div class="dupe">
              <!-- Each name is isolated, so the arrow follows the page direction whatever language a topic is in. -->
              <span><strong><bdi>{{ pair.from.name }}</bdi></strong> ({{ pair.from.total }}) {{ 'topics.arrow' | t }} <strong><bdi>{{ pair.into.name }}</bdi></strong> ({{ pair.into.total }})</span>
              <button type="button" class="btn btn-small" [disabled]="busy()" (click)="merge(pair.from, pair.into.id)">{{ 'topics.merge' | t }}</button>
            </div>
          }
        </section>
      }

      <section class="card">
        @if (d.topics.length === 0) {
          <p class="muted">{{ 'topics.empty' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'topics.name' | t }}</th>
                <th>{{ 'topics.usedBy' | t }}</th>
                <th>{{ 'topics.mergeInto' | t }}</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (t of d.topics; track t.id) {
                <tr>
                  <td>
                    @if (editing() === t.id) {
                      <form class="rename" (ngSubmit)="saveName(t)">
                        <input name="name" [(ngModel)]="draftName" maxlength="200" dir="auto" [attr.aria-label]="'topics.name' | t" />
                        <button class="btn btn-small" type="submit" [disabled]="busy() || !draftName.trim()">{{ 'common.save' | t }}</button>
                        <button class="btn btn-outline btn-small" type="button" (click)="editing.set(null)">{{ 'common.cancel' | t }}</button>
                      </form>
                    } @else {
                      <strong>{{ t.name }}</strong>
                      <button type="button" class="link" (click)="startRename(t)">{{ 'topics.rename' | t }}</button>
                    }
                  </td>
                  <td class="usage">
                    @if (t.total === 0) {
                      <span class="muted">{{ 'topics.unused' | t }}</span>
                    } @else {
                      {{ usageText(t) }}
                    }
                  </td>
                  <td>
                    <select [ngModel]="''" (ngModelChange)="$event && merge(t, $event)" [disabled]="busy() || d.topics.length < 2"
                            [attr.aria-label]="('topics.mergeInto' | t) + ' ' + t.name">
                      <option value="">—</option>
                      @for (o of d.topics; track o.id) {
                        @if (o.id !== t.id) { <option [value]="o.id">{{ o.name }}</option> }
                      }
                    </select>
                  </td>
                  <td>
                    @if (t.total === 0) {
                      <button type="button" class="btn btn-outline btn-small danger" [disabled]="busy()" (click)="remove(t)">{{ 'topics.delete' | t }}</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </section>
    } @else if (!error()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .subject { display: inline-flex; align-items: center; gap: 0.5rem; }
    select { border: 1px solid var(--line-strong); border-radius: 8px; padding: 0.3rem 0.5rem; background: var(--card); color: var(--ink); font: inherit; }
    .dupes { margin-bottom: 1rem; display: grid; gap: 0.5rem; background: var(--warn-bg); border-color: transparent; }
    .dupes h3 { margin: 0; }
    .dupe { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; }
    .usage { color: var(--ink-soft); font-size: 0.88rem; }
    .rename { display: flex; gap: 0.4rem; flex-wrap: wrap; }
    .rename input { border: 1px solid var(--line-strong); border-radius: 8px; padding: 0.3rem 0.5rem; min-width: 10rem; }
    .link { background: none; border: none; padding: 0; margin-inline-start: 0.5rem; color: var(--brand); cursor: pointer; font: inherit; font-size: 0.85rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .danger { color: var(--danger); border-color: var(--danger); }
  `,
})
export class TopicsPage {
  private readonly api = inject(TopicAdminApi);
  private readonly subjectsApi = inject(SubjectsApi);
  private readonly dialog = inject(DialogService);
  private readonly i18n = inject(I18n);

  protected readonly subjects = signal<Subject[]>([]);
  protected readonly subjectId = signal<string | null>(null);
  protected readonly data = signal<SubjectTopics | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editing = signal<string | null>(null);
  protected draftName = '';

  /** Each flagged topic with the busier twin it should merge into. */
  protected readonly duplicates = computed(() => {
    const topics = this.data()?.topics ?? [];
    return topics
      .filter((t) => t.likelyDuplicateOf)
      .map((t) => ({ from: t, into: topics.find((o) => o.id === t.likelyDuplicateOf)! }))
      .filter((p) => p.into);
  });

  constructor() {
    this.subjectsApi.list().subscribe({
      next: (list) => {
        this.subjects.set(list);
        if (list.length) this.pickSubject(list[0].id);
        else this.error.set(this.i18n.t('topics.noSubjects'));
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected pickSubject(id: string): void {
    this.subjectId.set(id);
    this.editing.set(null);
    this.load();
  }

  protected usageText(t: TopicUsage): string {
    const parts: [number, string][] = [
      [t.bankQuestions, 'topics.use.bank'], [t.examQuestions, 'topics.use.exam'], [t.arenaQuestions, 'topics.use.arena'],
      [t.assignments, 'topics.use.assignment'], [t.rematchQuestions, 'topics.use.rematch'],
    ];
    return parts.filter(([n]) => n > 0).map(([n, key]) => `${n} ${this.i18n.t(key)}`).join(' · ');
  }

  protected startRename(t: TopicUsage): void {
    this.draftName = t.name;
    this.editing.set(t.id);
  }

  protected saveName(t: TopicUsage): void {
    this.run(this.api.rename(t.id, this.draftName.trim()), this.i18n.t('topics.renamed'));
  }

  protected async merge(t: TopicUsage, intoId: string): Promise<void> {
    const into = this.data()?.topics.find((o) => o.id === intoId);
    if (!into) return;
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('topics.mergeTitle'),
      message: this.i18n.t('topics.mergeConfirm').replaceAll('{from}', t.name).replaceAll('{into}', into.name),
      confirmText: this.i18n.t('topics.merge'),
    });
    if (!confirmed) {
      this.load(); // puts the "merge into" picker back to "—"
      return;
    }
    this.run(this.api.merge(t.id, intoId), this.i18n.t('topics.merged').replaceAll('{from}', t.name).replaceAll('{into}', into.name));
  }

  protected async remove(t: TopicUsage): Promise<void> {
    const confirmed = await this.dialog.confirm({
      message: this.i18n.t('topics.deleteConfirm').replace('{name}', t.name),
      confirmText: this.i18n.t('topics.delete'),
      danger: true,
    });
    if (confirmed) this.run(this.api.delete(t.id), this.i18n.t('topics.deleted'));
  }

  private run(request: Observable<unknown>, success: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.editing.set(null);
        this.notice.set(success);
        this.load();
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  private load(): void {
    const id = this.subjectId();
    if (!id) return;
    this.api.list(id).subscribe({ next: (d) => this.data.set(d), error: (e: HttpErrorResponse) => this.fail(e) });
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? problem?.title ?? this.i18n.t('common.error'));
    this.busy.set(false);
  }
}
