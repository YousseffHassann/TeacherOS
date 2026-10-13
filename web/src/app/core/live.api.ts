import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  LiveHeartbeat,
  LiveIngest,
  LiveNow,
  LiveOptions,
  LivePlayback,
  LiveProvider,
  LiveSession,
} from './live.models';

/** REST client for live lessons. The video itself never goes through the API — only who may watch it. */
@Injectable({ providedIn: 'root' })
export class LiveApi {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiUrl;

  // ---- Staff ----
  options(): Observable<LiveOptions> {
    return this.http.get<LiveOptions>(`${this.base}/live/options`);
  }

  start(lessonId: string, provider: LiveProvider, youTubeUrl: string | null): Observable<LiveSession> {
    return this.http.post<LiveSession>(`${this.base}/lessons/${lessonId}/live`, { provider, youTubeUrl });
  }

  /** The RTMPS server and stream key for the host's streaming software (protected sessions). */
  ingest(sessionId: string): Observable<LiveIngest> {
    return this.http.get<LiveIngest>(`${this.base}/live/${sessionId}/ingest`);
  }

  end(sessionId: string): Observable<LiveSession> {
    return this.http.post<LiveSession>(`${this.base}/live/${sessionId}/end`, {});
  }

  // ---- Staff and students ----
  /**
   * The lesson's live session, or null when there is none to show. Staff get the most recent
   * one in any state; students only one that is running now.
   */
  forLesson(lessonId: string): Observable<LiveSession | null> {
    return this.http.get<LiveSession | null>(`${this.base}/lessons/${lessonId}/live`);
  }

  /** Admits the caller and returns how to play the broadcast. */
  join(sessionId: string): Observable<LivePlayback> {
    return this.http.post<LivePlayback>(`${this.base}/live/${sessionId}/join`, {});
  }

  /** "Still watching" — the answer also says whether the session is still live. */
  heartbeat(sessionId: string): Observable<LiveHeartbeat> {
    return this.http.post<LiveHeartbeat>(`${this.base}/live/${sessionId}/heartbeat`, {});
  }

  // ---- Students ----
  mine(): Observable<LiveNow[]> {
    return this.http.get<LiveNow[]>(`${this.base}/live/mine`);
  }
}
