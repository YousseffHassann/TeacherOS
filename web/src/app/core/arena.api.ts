import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { QuestionTopicItem } from './mastery';
import {
  Arena,
  ArenaAnswerAck,
  ArenaListItem,
  ArenaQuestionPayload,
  ArenaResults,
  ArenaState,
  GroupLeaderboard,
  OpenArena,
  StudentXp,
} from './arena.models';

/** REST client for Muthabr Arena. Realtime pushes come from ArenaHub; these calls decide state. */
@Injectable({ providedIn: 'root' })
export class ArenaApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/arena`;

  // ---- Builder (staff) ----
  list(): Observable<ArenaListItem[]> {
    return this.http.get<ArenaListItem[]>(this.base);
  }

  get(id: string): Observable<Arena> {
    return this.http.get<Arena>(`${this.base}/${id}`);
  }

  create(payload: { courseId: string; groupId: string | null; title: string; defaultTimeLimitSeconds: number }): Observable<Arena> {
    return this.http.post<Arena>(this.base, payload);
  }

  update(id: string, payload: { groupId: string | null; title: string; defaultTimeLimitSeconds: number }): Observable<Arena> {
    return this.http.put<Arena>(`${this.base}/${id}`, payload);
  }

  replaceQuestions(id: string, questions: ArenaQuestionPayload[]): Observable<Arena> {
    return this.http.put<Arena>(`${this.base}/${id}/questions`, { questions });
  }

  importFromExam(id: string, examId: string): Observable<Arena> {
    return this.http.post<Arena>(`${this.base}/${id}/questions/from-exam/${examId}`, {});
  }

  importFromBank(id: string, questionIds: string[]): Observable<Arena> {
    return this.http.post<Arena>(`${this.base}/${id}/questions/from-bank`, { questionIds });
  }

  /** Retags questions with mastery-map topics, in any game state. */
  setQuestionTopics(id: string, items: QuestionTopicItem[]): Observable<Arena> {
    return this.http.put<Arena>(`${this.base}/${id}/question-topics`, { items });
  }

  generate(id: string, payload: { topic: string; questionCount: number; difficulty: string; language: string }): Observable<Arena> {
    return this.http.post<Arena>(`${this.base}/${id}/questions/generate`, payload);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }

  results(id: string): Observable<ArenaResults> {
    return this.http.get<ArenaResults>(`${this.base}/${id}/results`);
  }

  // ---- Host controls ----
  open(id: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/${id}/open`, {});
  }

  next(id: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/${id}/next`, {});
  }

  reveal(id: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/${id}/reveal`, {});
  }

  finish(id: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/${id}/finish`, {});
  }

  // ---- Players ----
  myOpen(): Observable<OpenArena[]> {
    return this.http.get<OpenArena[]>(`${this.base}/open`);
  }

  join(code: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/join`, { code });
  }

  joinById(id: string): Observable<ArenaState> {
    return this.http.post<ArenaState>(`${this.base}/${id}/join`, {});
  }

  answer(id: string, questionId: string, optionId: string): Observable<ArenaAnswerAck> {
    return this.http.post<ArenaAnswerAck>(`${this.base}/${id}/answer`, { questionId, optionId });
  }

  state(id: string): Observable<ArenaState> {
    return this.http.get<ArenaState>(`${this.base}/${id}/state`);
  }

  // ---- XP league ----
  myXp(): Observable<StudentXp> {
    return this.http.get<StudentXp>(`${this.base}/xp/me`);
  }

  studentXp(studentId: string): Observable<StudentXp> {
    return this.http.get<StudentXp>(`${this.base}/xp/students/${studentId}`);
  }

  groupLeaderboard(groupId: string): Observable<GroupLeaderboard> {
    return this.http.get<GroupLeaderboard>(`${this.base}/xp/groups/${groupId}`);
  }
}
