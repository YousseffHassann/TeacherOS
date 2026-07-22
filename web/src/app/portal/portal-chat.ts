import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { ChatApi } from '../core/api.services';
import { ChatThread } from '../core/chat-thread';
import { ChatUnread } from '../core/chat-unread';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, Conversation } from '../core/models';

/** One thread with the center — used by both the student portal and the parent view. */
@Component({
  selector: 'app-portal-chat',
  imports: [TPipe, ChatThread],
  template: `
    <h1>{{ 'chat.portalTitle' | t }}</h1>
    <div class="card chat-card">
      @if (conversation(); as c) {
        <app-chat-thread [conversationId]="c.id" />
      } @else if (error(); as message) {
        <div class="alert alert-danger">{{ message }}</div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  styles: `
    .chat-card { display: flex; flex-direction: column; min-height: 60dvh; max-height: 72dvh; padding: 0.8rem 1rem; }
  `,
})
export class PortalChatPage {
  private readonly api = inject(ChatApi);
  private readonly chatUnread = inject(ChatUnread);
  private readonly i18n = inject(I18n);

  protected readonly conversation = signal<Conversation | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.chatUnread.init();
    this.api.myConversation().subscribe({
      next: (c) => this.conversation.set(c),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }
}
