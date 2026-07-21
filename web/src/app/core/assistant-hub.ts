import { Injectable, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import { environment } from '../../environments/environment';
import { AssistantProgressUpdate } from './models';
import { TokenStore } from './token-store';

/**
 * Live agent-loop progress over SignalR. The server pushes to a per-user group, so a
 * connection only receives its own steps. Fail-quiet: without a connection the chat
 * still works — the POST response remains the source of truth.
 */
@Injectable({ providedIn: 'root' })
export class AssistantHub {
  private readonly tokens = inject(TokenStore);
  private connection: signalR.HubConnection | null = null;
  /** User the open connection authenticated as — a different login must reconnect. */
  private connectedUserId: string | null = null;
  private readonly updatesSubject = new Subject<AssistantProgressUpdate>();

  get updates(): Observable<AssistantProgressUpdate> {
    return this.updatesSubject.asObservable();
  }

  async start(): Promise<void> {
    const userId = this.tokens.user?.id ?? null;
    if (this.connection && this.connectedUserId === userId) return;
    if (this.connection) await this.stop(); // stale identity: rebuild as the current user

    // The hub lives at the API origin, outside the /api/v1 prefix.
    const hubUrl = environment.apiUrl.replace(/\/api\/v1\/?$/, '') + '/hubs/assistant';
    this.connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl, { accessTokenFactory: () => this.tokens.accessToken ?? '' })
      .withAutomaticReconnect()
      .build();

    this.connection.on('assistantProgress', (update: AssistantProgressUpdate) =>
      this.updatesSubject.next(update),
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
