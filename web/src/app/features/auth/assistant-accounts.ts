import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { AssistantAccountsApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, AssistantAccount } from '../../core/models';
import { PasswordField } from '../../core/password-field';

const PASSWORD_RULES = [Validators.required, Validators.minLength(8)];

/** Owner-side management of assistant accounts: helper logins for a secretary or
 *  co-worker. An assistant can do everything the owner can except see revenue on the
 *  dashboard and open this page. One form serves both create and edit; the password is
 *  only asked for on create (and through the separate reset row) — the owner types a
 *  temporary one and the assistant must change it on first sign-in. */
@Component({
  selector: 'app-assistant-accounts',
  imports: [ResponsiveTable, ReactiveFormsModule, DatePipe, TPipe, PasswordField],
  template: `
    <div class="page-head">
      <h1>{{ 'staff.title' | t }}</h1>
    </div>
    <p class="muted">{{ 'staff.subtitle' | t }}</p>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">
        {{ message() }}
      </div>
    }

    <div class="card">
      <h2>{{ (editing() ? 'staff.editTitle' : 'staff.createTitle') | t }}</h2>
      <form class="form-grid" [formGroup]="form" (ngSubmit)="submit()">
        <div class="field">
          <label for="firstName">{{ 'auth.firstNameEn' | t }}</label>
          <input id="firstName" formControlName="firstName" dir="ltr" autocomplete="off" />
        </div>
        <div class="field">
          <label for="lastName">{{ 'auth.lastNameEn' | t }}</label>
          <input id="lastName" formControlName="lastName" dir="ltr" autocomplete="off" />
        </div>
        <div class="field">
          <label for="firstNameAr">{{ 'auth.firstNameAr' | t }}</label>
          <input id="firstNameAr" formControlName="firstNameAr" dir="rtl" autocomplete="off" />
          @if (form.controls.firstNameAr.touched && form.controls.firstNameAr.hasError('pattern')) {
            <span class="field-error">{{ 'auth.arabicOnly' | t }}</span>
          }
        </div>
        <div class="field">
          <label for="lastNameAr">{{ 'auth.lastNameAr' | t }}</label>
          <input id="lastNameAr" formControlName="lastNameAr" dir="rtl" autocomplete="off" />
          @if (form.controls.lastNameAr.touched && form.controls.lastNameAr.hasError('pattern')) {
            <span class="field-error">{{ 'auth.arabicOnly' | t }}</span>
          }
        </div>
        <div class="field">
          <label for="email">{{ 'auth.email' | t }}</label>
          <input id="email" type="email" formControlName="email" dir="ltr" autocomplete="off" />
        </div>
        <div class="field">
          <label for="phone">{{ 'common.phone' | t }}</label>
          <input id="phone" formControlName="phoneNumber" dir="ltr" autocomplete="off" />
        </div>
        @if (!editing()) {
          <div class="field span2">
            <label for="password">{{ 'staff.tempPassword' | t }}</label>
            <app-password-field #pw>
              <input
                id="password"
                [type]="pw.type()"
                formControlName="password"
                dir="ltr"
                autocomplete="new-password"
              />
            </app-password-field>
            <small class="muted"
              >{{ 'auth.passwordHint' | t }} {{ 'staff.tempPasswordHint' | t }}</small
            >
          </div>
        }
        <div class="actions span2">
          <button class="btn" type="submit" [disabled]="busy() || form.invalid">
            {{ (busy() ? 'common.saving' : editing() ? 'common.save' : 'staff.create') | t }}
          </button>
          @if (editing()) {
            <button class="btn btn-outline" type="button" (click)="cancelEdit()">
              {{ 'common.cancel' | t }}
            </button>
          }
        </div>
      </form>
    </div>

    <div class="card">
      <h2>{{ 'staff.listTitle' | t }}</h2>
      @if (assistants(); as rows) {
        @if (rows.length === 0) {
          <p class="muted">{{ 'staff.empty' | t }}</p>
        } @else {
          <div class="table-scroll">
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'common.name' | t }}</th>
                  <th>{{ 'common.email' | t }}</th>
                  <th>{{ 'common.phone' | t }}</th>
                  <th>{{ 'common.status' | t }}</th>
                  <th>{{ 'staff.lastLogin' | t }}</th>
                  <th>{{ 'common.actions' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows; track row.id) {
                  <tr [class.inactive]="!row.isActive">
                    <td>{{ i18n.name(row.fullName, row.fullNameAr) }}</td>
                    <td dir="ltr">{{ row.email }}</td>
                    <td dir="ltr">{{ row.phoneNumber ?? '—' }}</td>
                    <td>
                      <span
                        class="badge"
                        [class.badge-ok]="row.isActive"
                        [class.badge-off]="!row.isActive"
                      >
                        {{ (row.isActive ? 'common.active' : 'common.inactive') | t }}
                      </span>
                      @if (row.mustChangePassword) {
                        <span class="badge badge-warn">{{ 'staff.pendingPassword' | t }}</span>
                      }
                    </td>
                    <td>
                      {{
                        row.lastLoginAtUtc
                          ? (row.lastLoginAtUtc | date: 'medium')
                          : ('staff.never' | t)
                      }}
                    </td>
                    <td class="row-actions">
                      <button
                        class="btn btn-sm btn-outline"
                        [disabled]="busy()"
                        (click)="startEdit(row)"
                      >
                        {{ 'common.edit' | t }}
                      </button>
                      <button
                        class="btn btn-sm btn-outline"
                        [disabled]="busy()"
                        (click)="startReset(row)"
                      >
                        {{ 'staff.resetPassword' | t }}
                      </button>
                      <button
                        class="btn btn-sm btn-outline"
                        [disabled]="busy()"
                        (click)="toggleActive(row)"
                      >
                        {{ (row.isActive ? 'staff.deactivate' : 'staff.reactivate') | t }}
                      </button>
                      <button
                        class="btn btn-sm btn-outline-danger"
                        [disabled]="busy()"
                        (click)="remove(row)"
                      >
                        {{ 'common.remove' | t }}
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }

      @if (resetTarget(); as target) {
        <form class="reset-row" [formGroup]="resetForm" (ngSubmit)="resetPassword(target)">
          <label for="resetPassword">
            {{ 'staff.resetFor' | t }}
            <strong>{{ i18n.name(target.fullName, target.fullNameAr) }}</strong>
          </label>
          <div class="reset-controls">
            <div class="field">
              <app-password-field #rpw>
                <input
                  id="resetPassword"
                  [type]="rpw.type()"
                  formControlName="newPassword"
                  dir="ltr"
                  autocomplete="new-password"
                />
              </app-password-field>
            </div>
            <button class="btn btn-sm" type="submit" [disabled]="busy() || resetForm.invalid">
              {{ 'staff.resetPassword' | t }}
            </button>
            <button class="btn btn-sm btn-outline" type="button" (click)="resetTarget.set(null)">
              {{ 'common.cancel' | t }}
            </button>
          </div>
          <small class="muted">{{ 'auth.passwordHint' | t }} {{ 'staff.resetHint' | t }}</small>
        </form>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .card {
      margin-bottom: 1.2rem;
    }
    .card h2 {
      margin-bottom: 0.8rem;
      font-size: 1.05rem;
    }
    .form-grid {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 0.8rem;
      align-items: start;
    }
    .form-grid .field {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
      min-width: 0;
    }
    /* Scoped to .field on purpose (see registration-links): keeps width:100% off any
       non-text input WebKit would otherwise stretch. */
    .form-grid .field input {
      width: 100%;
    }
    .span2 {
      grid-column: 1 / -1;
    }
    .actions {
      display: flex;
      gap: 0.6rem;
      flex-wrap: wrap;
    }
    small {
      display: block;
      margin-top: 0.3rem;
    }
    @media (max-width: 600px) {
      .form-grid {
        grid-template-columns: 1fr;
      }
    }
    .table-scroll {
      overflow-x: auto;
    }
    tr.inactive td {
      opacity: 0.6;
    }
    .row-actions {
      display: flex;
      gap: 0.4rem;
      flex-wrap: wrap;
    }
    .btn-sm {
      padding: 0.3rem 0.8rem;
      font-size: 0.85rem;
    }
    .btn-outline-danger {
      background: none;
      color: var(--danger, #c33);
      border: 1px solid currentColor;
    }
    .badge-warn {
      margin-inline-start: 0.35rem;
    }
    .reset-row {
      margin-top: 1rem;
      padding-top: 1rem;
      border-top: 1px solid var(--line);
    }
    .reset-row label {
      display: block;
      margin-bottom: 0.4rem;
    }
    .reset-controls {
      display: flex;
      gap: 0.6rem;
      flex-wrap: wrap;
      align-items: center;
    }
    .reset-controls .field {
      flex: 1 1 14rem;
      min-width: 0;
    }
    .reset-controls .field input {
      width: 100%;
    }
  `,
})
export class AssistantAccountsPage {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(AssistantAccountsApi);
  private readonly dialog = inject(DialogService);
  protected readonly i18n = inject(I18n);

  protected readonly assistants = signal<AssistantAccount[] | null>(null);
  /** The row loaded into the form, or null while the form creates a new assistant. */
  protected readonly editing = signal<AssistantAccount | null>(null);
  /** The row whose password is being reset (shows the inline reset form). */
  protected readonly resetTarget = signal<AssistantAccount | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);

  protected readonly form = this.fb.nonNullable.group({
    firstName: ['', Validators.required],
    lastName: ['', Validators.required],
    firstNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    lastNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    email: ['', [Validators.required, Validators.email]],
    phoneNumber: [''],
    password: ['', PASSWORD_RULES],
  });

  protected readonly resetForm = this.fb.nonNullable.group({
    newPassword: ['', PASSWORD_RULES],
  });

  constructor() {
    this.reload();
  }

  submit(): void {
    if (this.form.invalid) return;
    const value = this.form.getRawValue();
    const names = {
      firstName: value.firstName.trim(),
      lastName: value.lastName.trim(),
      firstNameAr: value.firstNameAr.trim(),
      lastNameAr: value.lastNameAr.trim(),
      phoneNumber: value.phoneNumber.trim() || null,
    };
    const target = this.editing();
    if (target) {
      this.mutate(this.api.update(target.id, names), () => {
        this.cancelEdit();
        return this.i18n.t('staff.updated');
      });
    } else {
      this.mutate(
        this.api.create({ ...names, email: value.email.trim(), password: value.password }),
        () => {
          this.form.reset();
          return this.i18n.t('staff.created');
        },
      );
    }
  }

  startEdit(row: AssistantAccount): void {
    this.resetTarget.set(null);
    this.editing.set(row);
    this.form.reset({
      firstName: row.firstName,
      lastName: row.lastName,
      firstNameAr: row.firstNameAr ?? '',
      lastNameAr: row.lastNameAr ?? '',
      email: row.email,
      phoneNumber: row.phoneNumber ?? '',
      password: '',
    });
    // The login email is fixed; the password has its own reset flow.
    this.form.controls.email.disable();
    this.form.controls.password.clearValidators();
    this.form.controls.password.updateValueAndValidity();
    this.message.set(null);
  }

  cancelEdit(): void {
    this.editing.set(null);
    this.form.reset();
    this.form.controls.email.enable();
    this.form.controls.password.setValidators(PASSWORD_RULES);
    this.form.controls.password.updateValueAndValidity();
  }

  startReset(row: AssistantAccount): void {
    this.resetForm.reset();
    this.resetTarget.set(row);
    this.message.set(null);
  }

  resetPassword(row: AssistantAccount): void {
    if (this.resetForm.invalid) return;
    this.mutate(this.api.resetPassword(row.id, this.resetForm.getRawValue().newPassword), () => {
      this.resetTarget.set(null);
      return this.i18n.t('staff.resetDone');
    });
  }

  toggleActive(row: AssistantAccount): void {
    this.mutate(this.api.setActive(row.id, !row.isActive), (result) =>
      this.i18n.t(result.isActive ? 'staff.reactivated' : 'staff.deactivated'),
    );
  }

  async remove(row: AssistantAccount): Promise<void> {
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('common.remove'),
      message: this.i18n.t('staff.removeConfirm'),
      danger: true,
    });
    if (!confirmed) return;
    this.mutate(this.api.remove(row.id), () => {
      if (this.editing()?.id === row.id) this.cancelEdit();
      if (this.resetTarget()?.id === row.id) this.resetTarget.set(null);
      return this.i18n.t('staff.removed');
    });
  }

  private mutate<T>(request: Observable<T>, successText: (result: T) => string | null): void {
    this.busy.set(true);
    this.message.set(null);
    request.subscribe({
      next: (result: T) => {
        this.message.set(successText(result));
        this.isError.set(false);
        this.busy.set(false);
        this.reload();
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
        this.message.set(validation ?? problem?.detail ?? this.i18n.t('common.error'));
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  private reload(): void {
    this.api.list().subscribe((rows) => this.assistants.set(rows));
  }
}
