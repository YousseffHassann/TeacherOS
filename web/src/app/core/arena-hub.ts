import { Injectable, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import { environment } from '../../environments/environment';
import { ArenaAnswerCount, ArenaFinal, ArenaLiveQuestion, ArenaLobby, ArenaReveal } from './arena.models';
import { TokenStore } from './token-store';

export type ArenaEvent =
  | { kind: 'lobby'; data: ArenaLobby }
  | { kind: 'question'; data: ArenaLiveQuestion }
  | { kind: 'answers'; data: ArenaAnswerCount }
  | { kind: 'reveal'; data: ArenaReveal }
  | { kind: 'finished'; data: ArenaFinal };

/**
 * Live-game pushes over SignalR. The server addresses every event to the players' own user
 * groups and the center's staff group, so a client only has to be connected. Fail-quiet:
 * screens re-fetch `GET /arena/{id}/state` on (re)connect, so a dropped push never strands
 * anyone — the REST state is the source of truth.
 */
@Injectable({ providedIn: 'root' })
export class ArenaHub {
  private readonly tokens = inject(TokenStore);
  private connection: signalR.HubConnection | null = null;
  private connectedUserId: string | null = null;
  private readonly eventsSubject = new Subject<ArenaEvent>();
  private readonly reconnectedSubject = new Subject<void>();

  get events(): Observable<ArenaEvent> {
    return this.eventsSubject.asObservable();
  }

  /** Fires after an automatic reconnect — screens should re-fetch state. */
  get reconnected(): Observable<void> {
    return this.reconnectedSubject.asObservable();
  }

  async start(): Promise<void> {
    const userId = this.tokens.user?.id ?? null;
    if (this.connection && this.connectedUserId === userId) return;
    if (this.connection) await this.stop();

    const hubUrl = environment.apiUrl.replace(/\/api\/v1\/?$/, '') + '/hubs/arena';
    this.connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl, { accessTokenFactory: () => this.tokens.accessToken ?? '' })
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .build();

    this.connection.on('arenaLobby', (data: ArenaLobby) => this.eventsSubject.next({ kind: 'lobby', data }));
    this.connection.on('arenaQuestion', (data: ArenaLiveQuestion) => this.eventsSubject.next({ kind: 'question', data }));
    this.connection.on('arenaAnswers', (data: ArenaAnswerCount) => this.eventsSubject.next({ kind: 'answers', data }));
    this.connection.on('arenaReveal', (data: ArenaReveal) => this.eventsSubject.next({ kind: 'reveal', data }));
    this.connection.on('arenaFinished', (data: ArenaFinal) => this.eventsSubject.next({ kind: 'finished', data }));
    this.connection.onreconnected(() => this.reconnectedSubject.next());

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
