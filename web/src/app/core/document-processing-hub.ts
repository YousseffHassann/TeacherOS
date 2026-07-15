import { Injectable, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import { environment } from '../../environments/environment';
import { DocumentProcessingUpdate } from './models';
import { TokenStore } from './token-store';

/**
 * Live extraction-pipeline progress over SignalR. The server pushes updates to a per-tenant
 * group, so a connection only receives its own center's documents. If the connection can't
 * be established the stream simply stays quiet — callers still work via manual refresh.
 */
@Injectable({ providedIn: 'root' })
export class DocumentProcessingHub {
  private readonly tokens = inject(TokenStore);
  private connection: signalR.HubConnection | null = null;
  private readonly updatesSubject = new Subject<DocumentProcessingUpdate>();

  get updates(): Observable<DocumentProcessingUpdate> {
    return this.updatesSubject.asObservable();
  }

  async start(): Promise<void> {
    if (this.connection) return;

    // The hub lives at the API origin, outside the /api/v1 prefix.
    const hubUrl = environment.apiUrl.replace(/\/api\/v1\/?$/, '') + '/hubs/document-processing';
    this.connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl, { accessTokenFactory: () => this.tokens.accessToken ?? '' })
      .withAutomaticReconnect()
      .build();

    this.connection.on('documentProcessing', (update: DocumentProcessingUpdate) =>
      this.updatesSubject.next(update),
    );

    try {
      await this.connection.start();
    } catch {
      this.connection = null;
    }
  }

  async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    await connection?.stop();
  }
}
