import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StudentImportApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { GRADE_STAGES, isKnownGradeLevel } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, StudentImportBatch, StudentImportRow, StudentImportRowStatus } from '../../core/models';

type Tab = 'ready' | 'problems' | 'duplicates';

/**
 * Review-and-commit card for an uploaded roster. Lives in its own file rather than inside
 * AssistantPage both because it is substantial, and because two components sharing a file must
 * not have identical `styles` strings (that deadlocks the @angular/build shutdown).
 *
 * The teacher can edit any row here; every edit round-trips so the server re-validates and
 * re-checks for duplicates rather than the client guessing.
 */
@Component({
  selector: 'app-student-import-card',
  imports: [FormsModule, TPipe],
  template: `
    <div class="import-card">
      <div class="import-head">
        <div>
          <strong>{{ 'import.title' | t }}</strong>
          <div class="muted file">{{ batch().fileName }}</div>
        </div>
        <span class="muted hint">{{ 'import.subtitle' | t }}</span>
      </div>

      @if (batch().alreadyUploaded) {
        <p class="notice">{{ 'import.alreadyUploaded' | t }}</p>
      }

      @if (batch().unmappedHeaders.length) {
        <p class="notice">
          {{ 'import.unmapped' | t }}
          <span class="unmapped">{{ batch().unmappedHeaders.join(', ') }}</span>
        </p>
      }

      @if (done()) {
        <div class="alert alert-ok">
          <div>{{ doneMessage() }}</div>
          <div class="muted small">{{ 'import.noCredentials' | t }}</div>
        </div>
      } @else {
        <div class="tabs" role="tablist">
          @for (t of tabs; track t.key) {
            <button type="button" role="tab" class="tab" [class.active]="tab() === t.key"
                    [attr.aria-selected]="tab() === t.key" (click)="tab.set(t.key)">
              {{ t.label | t }}
              <span class="count">{{ countFor(t.key) }}</span>
            </button>
          }
        </div>

        @if (error(); as e) { <div class="alert alert-danger">{{ e }}</div> }

        <div class="rows" role="table">
          @for (row of visibleRows(); track row.id) {
            <div class="row" role="row" [class.excluded]="isExcluded(row)">
              <div class="row-head">
                @if (row.status === 'Ready') {
                  <label class="include">
                    <input type="checkbox" [checked]="!isExcluded(row)" (change)="toggle(row)" />
                    <span class="visually-hidden">{{ 'import.include' | t }}</span>
                  </label>
                }
                <span class="muted rownum">{{ 'import.row' | t }} {{ row.rowNumber }}</span>
                <span class="status" [class]="row.status.toLowerCase()">{{ statusLabel(row.status) | t }}</span>
              </div>

              <div class="fields">
                <label class="field">
                  <span class="muted">{{ 'import.nameEn' | t }}</span>
                  <span class="pair">
                    <input [ngModel]="row.firstName" (ngModelChange)="edit(row, 'firstName', $event)"
                           [disabled]="saving()" dir="ltr" />
                    <input [ngModel]="row.lastName" (ngModelChange)="edit(row, 'lastName', $event)"
                           [disabled]="saving()" dir="ltr" />
                  </span>
                  @if (row.nameEnTransliterated) {
                    <em class="flag">{{ 'import.generated' | t }}</em>
                  }
                </label>

                <label class="field">
                  <span class="muted">{{ 'import.nameAr' | t }}</span>
                  <span class="pair">
                    <input [ngModel]="row.firstNameAr" (ngModelChange)="edit(row, 'firstNameAr', $event)"
                           [disabled]="saving()" dir="rtl" />
                    <input [ngModel]="row.lastNameAr" (ngModelChange)="edit(row, 'lastNameAr', $event)"
                           [disabled]="saving()" dir="rtl" />
                  </span>
                  @if (row.nameArTransliterated) {
                    <em class="flag">{{ 'import.generated' | t }}</em>
                  }
                </label>

                <label class="field narrow">
                  <span class="muted">{{ 'common.grade' | t }}</span>
                  <select [ngModel]="row.gradeLevel ?? ''" (ngModelChange)="edit(row, 'gradeLevel', $event)"
                          [disabled]="saving()">
                    <option value="">{{ 'students.selectGrade' | t }}</option>
                    <!-- Whatever the sheet actually said, kept selectable so an unrecognized
                         grade is never silently swapped for a ladder option. -->
                    @if (customGrade(row.gradeLevel); as custom) {
                      <option [value]="custom">{{ custom }}</option>
                    }
                    @for (stage of gradeStages; track stage.stage) {
                      <optgroup [label]="stage.key | t">
                        @for (option of stage.options; track option.value) {
                          <option [value]="option.value">{{ option.key | t }}</option>
                        }
                      </optgroup>
                    }
                  </select>
                </label>

                <label class="field narrow">
                  <span class="muted">{{ 'students.gender' | t }}</span>
                  <select [ngModel]="row.gender ?? ''" (ngModelChange)="edit(row, 'gender', $event)"
                          [disabled]="saving()">
                    <option value="">—</option>
                    @if (customGender(row.gender); as custom) {
                      <option [value]="custom">{{ custom }}</option>
                    }
                    <option value="Male">{{ 'students.male' | t }}</option>
                    <option value="Female">{{ 'students.female' | t }}</option>
                  </select>
                </label>

                <label class="field narrow">
                  <span class="muted">{{ 'common.phone' | t }}</span>
                  <input [ngModel]="row.phoneNumber" (ngModelChange)="edit(row, 'phoneNumber', $event)"
                         [disabled]="saving()" dir="ltr" />
                  @if (row.phoneRepaired) {
                    <em class="flag">{{ 'import.phoneFixed' | t }}</em>
                  }
                </label>

                <label class="field narrow">
                  <span class="muted">{{ 'students.externalCode' | t }}</span>
                  <input [ngModel]="row.externalCode" (ngModelChange)="edit(row, 'externalCode', $event)"
                         [disabled]="saving()" dir="ltr" />
                </label>
              </div>

              @if (row.errorMessage) {
                <p class="row-error">{{ row.errorMessage }}</p>
              }
            </div>
          } @empty {
            <p class="muted empty">{{ 'common.none' | t }}</p>
          }
        </div>

        <div class="import-actions">
          <button type="button" class="btn btn-outline" [disabled]="saving()" (click)="discard()">
            {{ 'import.discard' | t }}
          </button>
          <button type="button" class="btn" [disabled]="saving() || selectedCount() === 0" (click)="commit()">
            {{ saving() ? ('import.committing' | t) : commitLabel() }}
          </button>
        </div>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .import-card {
      border: 1px solid var(--brand); border-inline-start-width: 3px;
      border-radius: var(--radius-sm); background: var(--card);
      padding: 0.9rem 1rem; animation: rise-in 0.25s ease both;
    }
    .import-head { display: flex; justify-content: space-between; gap: 1rem; flex-wrap: wrap; align-items: baseline; }
    .file { font-size: 0.85rem; overflow-wrap: anywhere; }
    .hint { font-size: 0.82rem; }
    .notice {
      margin: 0.6rem 0 0; font-size: 0.85rem; color: var(--ink-soft);
      background: var(--raised); border-radius: var(--radius-sm); padding: 0.45rem 0.6rem;
    }
    .unmapped { font-weight: 600; overflow-wrap: anywhere; }
    .small { font-size: 0.85rem; }

    .tabs { display: flex; gap: 0.4rem; margin: 0.8rem 0 0.6rem; flex-wrap: wrap; }
    .tab {
      display: inline-flex; align-items: center; gap: 0.35rem; cursor: pointer; font: inherit;
      font-size: 0.85rem; padding: 0.32rem 0.7rem; border-radius: 999px;
      border: 1px solid var(--line-strong); background: var(--card); color: var(--ink-soft);
    }
    .tab.active { border-color: var(--brand); background: var(--brand-soft); color: var(--ink); }
    .tab .count { font-weight: 700; }

    .rows { display: flex; flex-direction: column; gap: 0.5rem; max-height: 24rem; overflow-y: auto; }
    .row { border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.55rem 0.7rem; }
    .row.excluded { opacity: 0.5; }
    .row-head { display: flex; align-items: center; gap: 0.6rem; margin-bottom: 0.4rem; }
    .rownum { font-size: 0.8rem; }
    .include { display: inline-flex; align-items: center; cursor: pointer; }
    .status { font-size: 0.75rem; font-weight: 700; padding: 0.1rem 0.45rem; border-radius: 999px; }
    .status.ready { background: var(--ok-bg); color: var(--ok); }
    .status.invalid, .status.failed { background: var(--danger-bg); color: var(--danger); }
    .status.duplicate, .status.skipped { background: var(--warn-bg); color: var(--warn); }
    .status.created { background: var(--ok-bg); color: var(--ok); }

    .fields { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.5rem 0.8rem; }
    .field { display: flex; flex-direction: column; gap: 0.2rem; font-size: 0.82rem; min-width: 0; }
    .pair { display: flex; gap: 0.35rem; min-width: 0; }
    .field input, .field select {
      width: 100%; min-width: 0; border: 1px solid var(--line-strong); border-radius: var(--radius-sm);
      padding: 0.32rem 0.45rem; font: inherit; font-size: 0.9rem; background: var(--card); color: var(--ink);
    }
    .field input:focus, .field select:focus { outline: none; border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-ring); }
    .flag { font-size: 0.75rem; color: var(--warn); font-style: normal; }
    .row-error { margin: 0.4rem 0 0; font-size: 0.82rem; color: var(--danger); }
    .empty { padding: 0.8rem; text-align: center; }

    .import-actions { display: flex; justify-content: flex-end; gap: 0.6rem; margin-top: 0.8rem; }

    .visually-hidden {
      position: absolute; width: 1px; height: 1px; overflow: hidden;
      clip: rect(0 0 0 0); white-space: nowrap;
    }

    @media (max-width: 700px) {
      .fields { grid-template-columns: 1fr; }
      .rows { max-height: none; }
    }
  `,
})
export class StudentImportCard {
  private readonly api = inject(StudentImportApi);
  private readonly dialog = inject(DialogService);
  private readonly i18n = inject(I18n);

  readonly batch = input.required<StudentImportBatch>();
  /** Emits the finished batch so the chat can report the outcome. */
  readonly committed = output<StudentImportBatch>();
  readonly discarded = output<void>();

  protected readonly gradeStages = GRADE_STAGES;

  protected readonly tab = signal<Tab>('ready');
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Row numbers the teacher unticked. */
  private readonly excluded = signal<ReadonlySet<number>>(new Set());
  /** Local copy so edits render immediately; replaced by the server's answer on every save. */
  protected readonly current = signal<StudentImportBatch | null>(null);

  protected readonly tabs: { key: Tab; label: string }[] = [
    { key: 'ready', label: 'import.ready' },
    { key: 'problems', label: 'import.problems' },
    { key: 'duplicates', label: 'import.duplicates' },
  ];

  private readonly view = computed(() => this.current() ?? this.batch());

  protected readonly done = computed(() => this.view().status === 'Committed');

  protected readonly doneMessage = computed(() => {
    const batch = this.view();
    return this.i18n
      .t('import.done')
      .replace('{n}', String(batch.counts.created))
      .replace('{file}', batch.fileName);
  });

  protected readonly selectedCount = computed(() =>
    this.view().rows.filter((r) => r.status === 'Ready' && !this.isExcluded(r)).length);

  protected readonly commitLabel = computed(() =>
    this.i18n.t('import.commit').replace('{n}', String(this.selectedCount())));

  protected readonly visibleRows = computed(() => {
    const rows = this.view().rows;
    switch (this.tab()) {
      case 'ready':
        // Created/Skipped land here after a commit so the outcome stays visible in place.
        return rows.filter((r) => r.status === 'Ready' || r.status === 'Created' || r.status === 'Skipped');
      case 'problems':
        return rows.filter((r) => r.status === 'Invalid' || r.status === 'Failed');
      case 'duplicates':
        return rows.filter((r) => r.status === 'Duplicate');
    }
  });

  protected countFor(tab: Tab): number {
    const counts = this.view().counts;
    switch (tab) {
      case 'ready': return counts.ready + counts.created;
      case 'problems': return counts.invalid + counts.failed;
      case 'duplicates': return counts.duplicate;
    }
  }

  protected statusLabel(status: StudentImportRowStatus): string {
    switch (status) {
      case 'Ready': return 'import.ready';
      case 'Invalid': return 'import.problems';
      case 'Duplicate': return 'import.duplicates';
      case 'Created': return 'import.created';
      case 'Failed': return 'import.failed';
      case 'Skipped': return 'import.skipped';
    }
  }

  /** The row's own grade text when it is not on the ladder — rendered as an extra option. */
  protected customGrade(value: string | null): string | null {
    const trimmed = value?.trim();
    return trimmed && !isKnownGradeLevel(trimmed) ? trimmed : null;
  }

  protected customGender(value: string | null): string | null {
    const trimmed = value?.trim();
    return trimmed && trimmed !== 'Male' && trimmed !== 'Female' ? trimmed : null;
  }

  protected isExcluded(row: StudentImportRow): boolean {
    return this.excluded().has(row.rowNumber);
  }

  protected toggle(row: StudentImportRow): void {
    this.excluded.update((set) => {
      const next = new Set(set);
      if (!next.delete(row.rowNumber)) next.add(row.rowNumber);
      return next;
    });
  }

  /**
   * Edits round-trip immediately: the server owns validation and duplicate detection, so a row
   * only leaves "needs attention" once it has actually passed the same validator the create
   * endpoint uses.
   */
  protected edit(row: StudentImportRow, field: keyof StudentImportRow, value: string): void {
    if (this.saving()) return;
    const patch = { ...row, [field]: value };
    this.saving.set(true);
    this.error.set(null);
    this.api.updateRow(this.view().id, row.id, patch).subscribe({
      next: (batch) => {
        this.current.set(batch);
        this.saving.set(false);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  protected commit(): void {
    if (this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    this.api.commit(this.view().id, [...this.excluded()]).subscribe({
      next: (batch) => {
        this.current.set(batch);
        this.saving.set(false);
        this.committed.emit(batch);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  protected async discard(): Promise<void> {
    const ok = await this.dialog.confirm({
      title: this.i18n.t('import.discard'),
      message: this.i18n.t('import.discardConfirm'),
      danger: true,
      confirmText: this.i18n.t('import.discard'),
    });
    if (!ok) return;

    this.saving.set(true);
    this.api.discard(this.view().id).subscribe({
      next: () => {
        this.saving.set(false);
        this.discarded.emit();
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private fail(response: HttpErrorResponse): void {
    this.saving.set(false);
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? this.i18n.t('common.error'));
  }
}
