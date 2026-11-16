import { ResponsiveTable } from '../../core/responsive-table';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { GroupsApi } from '../../core/api.services';
import { Group, PagedResult } from '../../core/models';
import { TPipe } from '../../core/i18n';

@Component({
  selector: 'app-group-list',
  imports: [ResponsiveTable, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'groups.title' | t }}</h1>
      <a class="btn" routerLink="/groups/new">{{ 'groups.add' | t }}</a>
    </div>

    <div class="card">
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'groups.group' | t }}</th>
              <th>{{ 'nav.courses' | t }}</th>
              <th>{{ 'groups.schedule' | t }}</th>
              <th>{{ 'groups.students' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (group of r.items; track group.id) {
              <tr>
                <td><a [routerLink]="['/groups', group.id]">{{ group.name }}</a></td>
                <td>{{ group.courseTitle }}</td>
                <td>{{ group.scheduleSummary ?? '—' }}</td>
                <td>
                  {{ group.activeStudentCount }}@if (group.capacity) {<span class="muted"> / {{ group.capacity }}</span>}
                </td>
                <td>
                  <span class="badge" [class.badge-ok]="group.isActive" [class.badge-off]="!group.isActive">
                    {{ (group.isActive ? 'common.active' : 'common.archived') | t }}
                  </span>
                </td>
                <td class="row-actions">
                  <a [routerLink]="['/groups', group.id, 'wheel']" [title]="'wheel.title' | t">🎡</a>
                  <a [routerLink]="['/groups', group.id, 'edit']">{{ 'common.edit' | t }}</a>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ 'groups.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
          <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} · {{ r.totalCount }} {{ 'groups.count' | t }}</span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">{{ 'common.next' | t }}</button>
        </div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
    .row-actions { display: flex; gap: 0.75rem; align-items: center; }
    .row-actions a:first-child { text-decoration: none; font-size: 1.1rem; }
  `,
})
export class GroupListPage {
  /** Optional query param to filter by course (bound via withComponentInputBinding). */
  readonly courseId = input<string | undefined>();

  private readonly api = inject(GroupsApi);
  protected readonly result = signal<PagedResult<Group> | null>(null);

  constructor() {
    effect(() => this.loadFiltered(1, this.courseId()));
  }

  load(page: number): void {
    this.loadFiltered(page, this.courseId());
  }

  private loadFiltered(page: number, courseId?: string): void {
    this.api.list(page, 20, courseId).subscribe((r) => this.result.set(r));
  }
}
