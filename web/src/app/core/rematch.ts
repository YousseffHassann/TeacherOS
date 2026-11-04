import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

export type RematchStatus = 'Open' | 'Completed';
export type RematchQuestionType = 'Mcq' | 'TrueFalse' | 'ShortAnswer';

export interface RematchCourse {
  courseId: string;
  courseTitle: string;
  /** What a new round would practise, weakest first; empty = nothing to practise yet. */
  focusTopics: string[];
  openSetId: string | null;
  openAnswered: number;
  openTotal: number;
  /** Whether finishing a round now still earns XP (a few rounds a day do). */
  earnsXp: boolean;
}

export interface RematchHistoryItem {
  setId: string;
  courseId: string;
  courseTitle: string;
  completedAtUtc: string;
  correctCount: number;
  questionCount: number;
  xpAwarded: number;
  topics: string[];
}

export interface MyRematch {
  courses: RematchCourse[];
  recent: RematchHistoryItem[];
}

export interface RematchQuestion {
  id: string;
  sortOrder: number;
  questionType: RematchQuestionType;
  questionText: string;
  topicName: string;
  /** MCQ only; never carries the correct flag. */
  options: { id: string; text: string }[];
  answered: boolean;
  isCorrect: boolean | null;
  selectedOptionId: string | null;
  answerText: string | null;
  /** Filled in once answered. */
  correctOptionId: string | null;
  correctAnswer: string | null;
  explanation: string | null;
}

export interface RematchSet {
  id: string;
  courseId: string;
  courseTitle: string;
  status: RematchStatus;
  questionCount: number;
  answeredCount: number;
  correctCount: number;
  xpAwarded: number;
  createdAtUtc: string;
  completedAtUtc: string | null;
  questions: RematchQuestion[];
}

export interface RematchAnswer {
  questionId: string;
  selectedOptionId: string | null;
  answerText: string | null;
}

/** Rematch — short practice rounds on each student's weakest topics. */
@Injectable({ providedIn: 'root' })
export class RematchApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/rematch`;

  mine(): Observable<MyRematch> {
    return this.http.get<MyRematch>(`${this.base}/me`);
  }

  /** Resumes the course's open round, or builds a new one. */
  start(courseId: string): Observable<RematchSet> {
    return this.http.post<RematchSet>(`${this.base}/me/start`, { courseId });
  }

  get(setId: string): Observable<RematchSet> {
    return this.http.get<RematchSet>(`${this.base}/${setId}`);
  }

  answer(setId: string, answer: RematchAnswer): Observable<RematchSet> {
    return this.http.post<RematchSet>(`${this.base}/${setId}/answer`, answer);
  }

  /** Staff: a student's recent finished rounds. */
  studentHistory(studentId: string, courseId?: string | null): Observable<RematchHistoryItem[]> {
    const params = courseId ? new HttpParams().set('courseId', courseId) : undefined;
    return this.http.get<RematchHistoryItem[]>(`${this.base}/students/${studentId}`, { params });
  }
}

/** The question to show next: the first unanswered one, or null when the round is done. */
export function nextQuestion(set: RematchSet): RematchQuestion | null {
  return [...set.questions].sort((a, b) => a.sortOrder - b.sortOrder).find((q) => !q.answered) ?? null;
}
