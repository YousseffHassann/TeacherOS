import { Injectable, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import { environment } from '../../environments/environment';
import { ChatMessage } from './models';
import { TokenStore } from './token-store';

/**
 * Live direct-message pushes over SignalR. Staff connections receive every thread of the
 * center (shared inbox); portal users only their own. Fail-quiet: without a connection the
 * chat still works — REST responses and refetches remain the source of truth.
 */
@Injectable({ providedIn: 'root' })
export class ChatHub {
  private readonly tokens = inject(TokenStore);
  private connection: signalR.HubConnection | null = null;
  /** User the open connection authenticated as — a different login must reconnect. */
  private connectedUserId: string | null = null;
  private readonly messagesSubject = new Subject<ChatMessage>();

  get messages(): Observable<ChatMessage> {
    return this.messagesSubject.asObservable();
  }

  async start(): Promise<void> {
    const userId = this.tokens.user?.id ?? null;
    if (this.connection && this.connectedUserId === userId) return;
    if (this.connection) await this.stop(); // stale identity: rebuild as the current user

    // The hub lives at the API origin, outside the /api/v1 prefix.
    const hubUrl = environment.apiUrl.replace(/\/api\/v1\/?$/, '') + '/hubs/chat';
    this.connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl, { accessTokenFactory: () => this.tokens.accessToken ?? '' })
      .withAutomaticReconnect()
      .build();

    this.connection.on('chatMessage', (message: ChatMessage) =>
      this.messagesSubject.next(message),
    );

    this.connectedUserId = userId;
    try {
      await this.connection.start();
    } catch {
      this.connection = null;
      this.connectedUserId = null;
    }
  }

  async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    this.connectedUserId = null;
    await connection?.stop();
  }
}
