import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ParentsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { PagedResult, Parent } from '../../core/models';

@Component({
  selector: 'app-parent-list',
  imports: [ResponsiveTable, RouterLink, FormsModule, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'parents.title' | t }}</h1>
      <a class="btn" routerLink="/parents/new">{{ 'parents.add' | t }}</a>
    </div>

    <div class="card">
      <input
        class="search"
        type="search"
        [placeholder]="'parents.searchPlaceholder' | t"
        [ngModel]="search()"
        (ngModelChange)="onSearch($event)"
      />

      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'common.name' | t }}</th>
              <th>{{ 'common.phone' | t }}</th>
              <th>{{ 'common.email' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (parent of r.items; track parent.id) {
              <tr>
                <td>{{ parent.fullName }}</td>
                <td>{{ parent.phoneNumber ?? '—' }}</td>
                <td>{{ parent.email ?? '—' }}</td>
                <td><a [routerLink]="['/parents', parent.id, 'edit']">{{ 'common.edit' | t }}</a></td>
              </tr>
            } @empty {
              <tr><td colspan="4" class="muted">{{ 'parents.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
          <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} · {{ r.totalCount }} {{ 'parents.count' | t }}</span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">{{ 'common.next' | t }}</button>
        </div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .search { width: 100%; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; margin-bottom: 0.9rem; font-size: 0.95rem; }
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
  `,
})
export class ParentListPage {
  private readonly api = inject(ParentsApi);

  protected readonly result = signal<PagedResult<Parent> | null>(null);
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

  load(page: number): void {
    this.api.list(page, 20, this.search() || undefined).subscribe((r) => this.result.set(r));
  }
}
