import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { GroupsApi, NotificationsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Group, WhatsAppContact } from '../../core/models';
import { WhatsAppShareList } from './whatsapp-share';

@Component({
  selector: 'app-announce-page',
  imports: [FormsModule, TPipe, WhatsAppShareList],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page-head">
      <h1>{{ 'notif.announce' | t }}</h1>
    </div>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
    }

    <div class="card form-card">
      <div class="field">
        <label>{{ 'groups.group' | t }}</label>
        <select [(ngModel)]="groupId">
          <option [ngValue]="null">{{ 'notif.allGroups' | t }}</option>
          @for (group of groups(); track group.id) {
            <option [ngValue]="group.id">{{ group.courseTitle }} — {{ group.name }}</option>
          }
        </select>
      </div>
      <div class="field">
        <label>{{ 'notif.announceTitle' | t }}</label>
        <input [(ngModel)]="title" />
      </div>
      <div class="field">
        <label>{{ 'notif.announceBody' | t }}</label>
        <textarea rows="4" [(ngModel)]="body"></textarea>
      </div>
      <button class="btn" [disabled]="!title.trim() || !body.trim() || busy()" (click)="send()">
        {{ 'notif.announce' | t }}
      </button>
    </div>

    <app-whatsapp-share [contacts]="whatsAppContacts()" />
  `,

})
export class AnnouncePage {
  private readonly api = inject(NotificationsApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly i18n = inject(I18n);

  protected readonly groups = signal<Group[]>([]);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly whatsAppContacts = signal<WhatsAppContact[]>([]);

  protected groupId: string | null = null;
  protected title = '';
  protected body = '';

  constructor() {
    this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items.filter((g) => g.isActive)));
  }

  send(): void {
    this.busy.set(true);
    this.api.announce(this.groupId, this.title.trim(), this.body.trim()).subscribe({
      next: (result) => {
        this.title = '';
        this.body = '';
        this.message.set(`${this.i18n.t('notif.sent')} ${result.notifiedUsers} ${this.i18n.t('notif.recipients')}`);
        this.isError.set(false);
        this.whatsAppContacts.set(result.whatsAppContacts ?? []);
        this.busy.set(false);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.message.set(problem?.detail ?? this.i18n.t('common.error'));
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }
}
