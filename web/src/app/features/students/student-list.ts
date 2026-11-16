import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { StudentsApi } from '../../core/api.services';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { PagedResult, StudentListItem } from '../../core/models';

@Component({
  selector: 'app-student-list',
  imports: [RouterLink, FormsModule, TPipe, GradeLevelPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'students.title' | t }}</h1>
      <div class="head-actions">
        <a class="btn btn-outline" routerLink="/students/qr-cards">{{ 'students.printCards' | t }}</a>
        <a class="btn" routerLink="/students/new">{{ 'students.add' | t }}</a>
      </div>
    </div>

    <div class="card">
      <input
        class="search"
        type="search"
        [placeholder]="'students.searchPlaceholder' | t"
        [ngModel]="search()"
        (ngModelChange)="onSearch($event)"
      />

      @if (result(); as r) {
        <ul class="student-cards">
          @for (student of r.items; track student.id) {
            <li>
              <div class="student-card-head">
                <span class="student-avatar" aria-hidden="true">{{ i18n.name(student.fullName, student.fullNameAr).slice(0, 1) }}</span>
                <div class="student-summary">
                  <a class="student-name" [routerLink]="['/students', student.id, 'edit']">{{ i18n.name(student.fullName, student.fullNameAr) }}</a>
                  <span class="muted">{{ student.gradeLevel | gradeLevel }} · {{ student.phoneNumber ?? '—' }}</span>
                </div>
                <span class="badge" [class.badge-ok]="student.isActive" [class.badge-off]="!student.isActive">{{ (student.isActive ? 'common.active' : 'common.inactive') | t }}</span>
              </div>
              <div class="student-links">
                <a [routerLink]="['/students', student.id, 'videos']">{{ 'students.videos' | t }}</a>
                @if (!student.isOnlineOnly) { <a [routerLink]="['/students', student.id, 'qr']">{{ 'students.qrPass' | t }}</a> }
                @if (student.isOnlineOnly) { <span class="badge badge-online">{{ 'students.onlineBadge' | t }}</span> }
                <a [routerLink]="['/students', student.id, 'edit']">{{ 'common.edit' | t }}</a>
              </div>
            </li>
          } @empty { <li class="muted">{{ 'students.empty' | t }}</li> }
        </ul>
        <table class="table">
          <thead>
            <tr>
              <th>{{ 'common.name' | t }}</th>
              <th>{{ 'common.grade' | t }}</th>
              <th>{{ 'common.phone' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (student of r.items; track student.id) {
              <tr>
                <td>{{ i18n.name(student.fullName, student.fullNameAr) }}</td>
                <td>{{ student.gradeLevel | gradeLevel }}</td>
                <td>{{ student.phoneNumber ?? '—' }}</td>
                <td>
                  <span class="badge" [class.badge-ok]="student.isActive" [class.badge-off]="!student.isActive">
                    {{ (student.isActive ? 'common.active' : 'common.inactive') | t }}
                  </span>
                  @if (student.isOnlineOnly) {
                    <span class="badge badge-online">{{ 'students.onlineBadge' | t }}</span>
                  }
                </td>
                <td class="actions">
                  <a [routerLink]="['/students', student.id, 'videos']">{{ 'students.videos' | t }}</a>
                  @if (!student.isOnlineOnly) {
                    <a [routerLink]="['/students', student.id, 'qr']">{{ 'students.qrPass' | t }}</a>
                  }
                  <a [routerLink]="['/students', student.id, 'edit']">{{ 'common.edit' | t }}</a>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ 'students.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="goTo(r.page - 1)">
            {{ 'common.previous' | t }}
          </button>
          <span class="muted">
            {{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} ·
            {{ r.totalCount }} {{ 'students.count' | t }}
          </span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="goTo(r.page + 1)">
            {{ 'common.next' | t }}
          </button>
        </div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .student-cards { display: none; list-style: none; padding: 0; margin: 0; }
    @media (max-width: 600px) {
      .table { display: none; }
      .student-cards { display: grid; gap: 0.8rem; }
      .student-cards li { border: 1px solid var(--line); border-radius: var(--radius-sm); overflow: hidden; }
      .student-card-head { padding: 0.8rem; display: flex; align-items: center; flex-wrap: wrap; gap: 0.6rem; }
      .student-avatar { flex: none; width: 2.5rem; height: 2.5rem; display: grid; place-items: center; border-radius: 12px; background: var(--brand-soft); color: var(--brand); font-weight: 700; }
      .student-summary { flex: 1; min-width: 0; display: grid; font-size: 0.8rem; }
      .student-name { display: flex; align-items: center; min-height: 44px; font-size: 0.95rem; font-weight: 600; color: var(--ink); overflow-wrap: anywhere; }
      .student-links { display: flex; align-items: center; justify-content: space-around; flex-wrap: wrap; gap: 0.25rem; padding: 0.25rem 0.5rem; background: var(--raised); border-top: 1px solid var(--line); }
      .student-links a { min-height: 44px; display: inline-flex; align-items: center; padding-inline: 0.5rem; font-size: 0.8rem; font-weight: 600; }
    }
    .search { width: 100%; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; margin-bottom: 0.9rem; font-size: 0.95rem; }
    .badge-online { background: var(--brand-soft); color: var(--brand); margin-inline-start: 0.35rem; }
    .head-actions { display: flex; gap: 0.6rem; flex-wrap: wrap; }
    .actions { display: flex; gap: 0.9rem; }
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
  `,
})
export class StudentListPage {
  private readonly api = inject(StudentsApi);
  protected readonly i18n = inject(I18n);

  protected readonly result = signal<PagedResult<StudentListItem> | null>(null);
  protected readonly search = signal('');

  private searchDebounce?: ReturnType<typeof setTimeout>;

  constructor() {
    this.load(1);
  }

  onSearch(term: string): void {
    this.search.set(term);
    clearTimeout(this.searchDebounce);
    this.searchDebounce = setTimeout(() => this.load(1), 300);
  }

  goTo(page: number): void {
    this.load(page);
  }

  private load(page: number): void {
    this.api.list(page, 20, this.search() || undefined).subscribe((r) => this.result.set(r));
  }
}
