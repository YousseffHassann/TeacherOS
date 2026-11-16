import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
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
        <div class="alert alert-danger notice">{{ message }}</div>
      } @else {
        <p class="muted notice">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* Fills the screen below the portal's top bar, so the composer is always in view. */
    .chat-card { display: flex; flex-direction: column; padding: 0; overflow: hidden; height: calc(100dvh - 12rem); min-height: 22rem; }
    .notice { margin: 1rem; }
    @media (max-width: 900px) {
      :host { display: flex; flex-direction: column; height: 100%; min-height: 0; }
      h1 { font-size: 1.25rem; margin-bottom: 0.6rem; }
      .chat-card { flex: 1; min-height: 0; height: auto; }
    }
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
