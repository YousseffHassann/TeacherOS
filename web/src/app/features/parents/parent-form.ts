import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ParentsApi } from '../../core/api.services';
import { ApiProblem, Child, PortalAccount } from '../../core/models';
import { GradeLevelPipe } from '../../core/grade-levels';
import { TPipe } from '../../core/i18n';
import { PasswordField } from '../../core/password-field';

@Component({
  selector: 'app-parent-form',
  imports: [ResponsiveTable, ReactiveFormsModule, FormsModule, RouterLink, TPipe, PasswordField, GradeLevelPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'parents.edit' : 'parents.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/parents">{{ 'common.back' | t }}</a>
    </div>

    <form class="card form-card" [formGroup]="form" (ngSubmit)="submit()">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <div class="grid">
        <div class="field">
          <label for="firstName">{{ 'students.firstName' | t }}</label>
          <input id="firstName" formControlName="firstName" />
        </div>
        <div class="field">
          <label for="lastName">{{ 'students.lastName' | t }}</label>
          <input id="lastName" formControlName="lastName" />
        </div>
        <div class="field">
          <label for="phoneNumber">{{ 'common.phone' | t }}</label>
          <input id="phoneNumber" formControlName="phoneNumber" />
        </div>
        <div class="field">
          <label for="email">{{ 'common.email' | t }}</label>
          <input id="email" type="email" formControlName="email" />
        </div>
        <div class="field">
          <label for="preferredContactMethod">{{ 'parents.preferredContact' | t }}</label>
          <select id="preferredContactMethod" formControlName="preferredContactMethod">
            <option [ngValue]="null">—</option>
            <option value="Phone">{{ 'common.phone' | t }}</option>
            <option value="WhatsApp">{{ 'parents.whatsapp' | t }}</option>
            <option value="Email">{{ 'common.email' | t }}</option>
          </select>
        </div>
      </div>

      <div class="field">
        <label for="notes">{{ 'common.notes' | t }}</label>
        <textarea id="notes" formControlName="notes" rows="3"></textarea>
      </div>

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'parents.save') | t }}
      </button>
    </form>

    @if (id()) {
      <div class="card form-card children-card">
        <h3>{{ 'parents.children' | t }}</h3>
        @if (children(); as kids) {
          @if (kids.length === 0) {
            <p class="muted">{{ 'parents.noChildren' | t }}</p>
          } @else {
            <table appResponsiveTable class="table">
              <thead>
                <tr><th>{{ 'parents.student' | t }}</th><th>{{ 'common.grade' | t }}</th><th>{{ 'parents.relationship' | t }}</th><th>{{ 'parents.primary' | t }}</th></tr>
              </thead>
              <tbody>
                @for (child of kids; track child.studentId) {
                  <tr>
                    <td><a [routerLink]="['/students', child.studentId, 'edit']">{{ child.fullName }}</a></td>
                    <td>{{ child.gradeLevel | gradeLevel }}</td>
                    <td>{{ 'rel.' + child.relationshipType | t }}</td>
                    <td>{{ child.isPrimaryContact ? ('common.yes' | t) : '' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        }
      </div>

      <div class="card form-card portal-card">
        <h3>{{ 'portal.title' | t }}</h3>
        @if (portal(); as account) {
          @if (account.hasAccount) {
            <p><span class="badge badge-ok">{{ 'common.active' | t }}</span>
              {{ 'portal.exists' | t }} <strong dir="ltr">{{ account.email }}</strong></p>
          } @else {
            <div class="portal-row">
              <input type="email" dir="ltr" [placeholder]="'common.email' | t"
                     [(ngModel)]="portalEmail" [ngModelOptions]="{ standalone: true }" />
              <app-password-field #pw>
                <input [type]="pw.type()" dir="ltr" [placeholder]="'auth.password' | t"
                       [(ngModel)]="portalPassword" [ngModelOptions]="{ standalone: true }" />
              </app-password-field>
              <button class="btn" [disabled]="!portalEmail.trim() || portalPassword.length < 8"
                      (click)="createPortalAccount()">
                {{ 'portal.create' | t }}
              </button>
            </div>
            @if (portalError()) {
              <p class="field-error">{{ portalError() }}</p>
            }
          }
        }
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
    .children-card, .portal-card { margin-top: 1rem; }
    .portal-row { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .portal-row input { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .portal-row app-password-field { flex: 1; min-width: 160px; }
    /* This sheet's own .portal-row input rule out-specifies the global wrapper
       rule once encapsulated, so re-state the reveal button's clearance here. */
    .portal-row app-password-field input { padding-inline-end: 2.5rem; }
    .field-error { color: var(--danger); font-size: 0.85rem; }
  `,
})
export class ParentFormPage {
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(ParentsApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly children = signal<Child[] | null>(null);
  protected readonly portal = signal<PortalAccount | null>(null);
  protected readonly portalError = signal<string | null>(null);
  protected portalEmail = '';
  protected portalPassword = '';

  protected readonly form = this.fb.group({
    firstName: this.fb.nonNullable.control('', Validators.required),
    lastName: this.fb.nonNullable.control('', Validators.required),
    phoneNumber: this.fb.control<string | null>(null),
    email: this.fb.control<string | null>(null, Validators.email),
    preferredContactMethod: this.fb.control<string | null>(null),
    notes: this.fb.control<string | null>(null),
  });

  constructor() {
    effect(() => {
      const parentId = this.id();
      if (!parentId) return;
      this.api.get(parentId).subscribe((parent) => this.form.patchValue(parent));
      this.api.children(parentId).subscribe((kids) => this.children.set(kids));
      this.api.portalAccount(parentId).subscribe((account) => this.portal.set(account));
    });
  }

  createPortalAccount(): void {
    this.portalError.set(null);
    this.api.createPortalAccount(this.id()!, this.portalEmail.trim(), this.portalPassword).subscribe({
      next: (account) => this.portal.set(account),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
        this.portalError.set(fieldError ?? problem?.detail ?? 'Could not create the account.');
      },
    });
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);

    const payload = this.form.getRawValue();
    const request = this.id() ? this.api.update(this.id()!, payload) : this.api.create(payload);

    request.subscribe({
      next: () => void this.router.navigateByUrl('/parents'),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
