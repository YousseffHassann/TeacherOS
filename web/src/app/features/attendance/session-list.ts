import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AttendanceApi, GroupsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { AttendanceSession, Group, PagedResult } from '../../core/models';

@Component({
  selector: 'app-session-list',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'attendance.title' | t }}</h1>
    </div>

    <div class="card start-card">
      <h3>{{ 'attendance.take' | t }}</h3>
      <div class="start-row">
        <select [(ngModel)]="selectedGroupId">
          <option value="" disabled>{{ 'attendance.selectGroup' | t }}</option>
          @for (group of groups(); track group.id) {
            <option [value]="group.id">{{ group.courseTitle }} — {{ group.name }}</option>
          }
        </select>
        <input [placeholder]="'attendance.notes' | t" [(ngModel)]="notes" />
        <button class="btn" [disabled]="!selectedGroupId || busy()" (click)="start()">
          {{ 'attendance.start' | t }}
        </button>
      </div>
    </div>

    <div class="card">
      <h3>{{ 'attendance.sessions' | t }}</h3>
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'attendance.date' | t }}</th>
              <th>{{ 'groups.group' | t }}</th>
              <th>{{ 'attendance.present' | t }}</th>
              <th>{{ 'attendance.marked' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (session of r.items; track session.id) {
              <tr>
                <td>
                  {{ session.sessionDateUtc | date: 'medium' }}
                  @if (!session.endedAtUtc) { <span class="badge badge-warn">{{ 'attendance.openBadge' | t }}</span> }
                </td>
                <td>
                  {{ session.courseTitle }} — {{ session.groupName ?? ('latt.lessonSheet' | t) }}
                  @if (session.lessonTitle) { <div class="muted small">📘 {{ session.lessonTitle }}</div> }
                </td>
                <td>{{ session.presentCount }}</td>
                <td>{{ session.totalMarked }}</td>
                <td><a [routerLink]="['/attendance', session.id]">{{ 'attendance.take' | t }}</a></td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ 'attendance.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">
            {{ 'common.previous' | t }}
          </button>
          <span class="muted">
            {{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} ·
            {{ r.totalCount }} {{ 'attendance.count' | t }}
          </span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">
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
    .start-card { margin-bottom: 1rem; }
    .start-row { display: flex; gap: 0.6rem; margin-top: 0.5rem; flex-wrap: wrap; }
    .start-row select, .start-row input { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .small { font-size: 0.82rem; }
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
  `,
})
export class SessionListPage {
  private readonly api = inject(AttendanceApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly router = inject(Router);

  protected readonly result = signal<PagedResult<AttendanceSession> | null>(null);
  protected readonly groups = signal<Group[]>([]);
  protected readonly busy = signal(false);
  protected selectedGroupId = '';
  protected notes = '';

  constructor() {
    this.load(1);
    this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items.filter((g) => g.isActive)));
  }

  start(): void {
    if (!this.selectedGroupId) return;
    this.busy.set(true);
    this.api.createSession(this.selectedGroupId, this.notes || null).subscribe({
      next: (session) => void this.router.navigate(['/attendance', session.id]),
      error: () => this.busy.set(false),
    });
  }

  load(page: number): void {
    this.api.sessions(page, 20).subscribe((r) => this.result.set(r));
  }
}
