import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

/** A curriculum topic of a course's subject. */
export interface TopicOption {
  id: string;
  name: string;
}

/** How a question names its topic to the server: a known id, or a name to find or create. */
export interface TopicRefPayload {
  topicId: string | null;
  topicName: string | null;
}

/** Retags one saved question; both fields null clears its topic. */
export interface QuestionTopicItem extends TopicRefPayload {
  questionId: string;
}

export type MasteryLevel = 'Weak' | 'Shaky' | 'Solid' | 'Mastered';

export interface TopicMastery {
  topicId: string;
  topicName: string;
  /** 0–100, recent results counting more. */
  score: number;
  level: MasteryLevel;
  evidenceCount: number;
  /** Points gained or lost over the last 30 days; null without older results. */
  trend: number | null;
  lastEvidenceUtc: string;
}

export interface StudentMastery {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  /** Weakest first. */
  topics: TopicMastery[];
}

export interface GroupTopicSummary {
  topicId: string;
  topicName: string;
  averageScore: number;
  assessedCount: number;
  weakCount: number;
  shakyCount: number;
}

export interface GroupMasteryCell {
  topicId: string;
  score: number;
  level: MasteryLevel;
  evidenceCount: number;
}

export interface GroupMasteryStudent {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  cells: GroupMasteryCell[];
}

export interface GroupMastery {
  groupId: string;
  groupName: string;
  courseId: string;
  courseTitle: string;
  /** Weakest first. */
  topics: GroupTopicSummary[];
  students: GroupMasteryStudent[];
}

/**
 * The payload for a topic input. While the text still reads as the topic the question was
 * loaded with, its id is sent, so a topic from another subject's bank question keeps its
 * identity; any other text is a name the server finds or creates under the course's subject.
 */
export function topicRef(name: string | null | undefined, loaded?: { id: string | null; name: string | null }): TopicRefPayload {
  const trimmed = (name ?? '').trim();
  if (!trimmed) return { topicId: null, topicName: null };
  if (loaded?.id && trimmed === (loaded.name ?? '').trim()) return { topicId: loaded.id, topicName: null };
  return { topicId: null, topicName: trimmed };
}

@Injectable({ providedIn: 'root' })
export class MasteryApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/mastery`;

  /** Suggestions for the topic inputs: the topics of the course's subject. */
  topics(courseId: string): Observable<TopicOption[]> {
    return this.http.get<TopicOption[]>(`${this.base}/courses/${courseId}/topics`);
  }

  student(studentId: string, courseId?: string | null): Observable<StudentMastery> {
    const params = courseId ? new HttpParams().set('courseId', courseId) : undefined;
    return this.http.get<StudentMastery>(`${this.base}/students/${studentId}`, { params });
  }

  group(groupId: string): Observable<GroupMastery> {
    return this.http.get<GroupMastery>(`${this.base}/groups/${groupId}`);
  }
}

// ---- Weekly parent reports ---------------------------------------------------

export type ParentReportStatus = 'Ready' | 'NothingNew' | 'AlreadySent' | 'NoParents';
export type ParentReportLanguage = 'ar' | 'en';

export interface ParentReportPreview {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  status: ParentReportStatus;
  title: string | null;
  message: string | null;
  parentCount: number;
  lastSentAtUtc: string | null;
}

export interface ParentReportSettings {
  weeklyEnabled: boolean;
  language: ParentReportLanguage;
}

export interface GroupParentReports {
  groupId: string;
  groupName: string;
  settings: ParentReportSettings;
  students: ParentReportPreview[];
}

export interface SendParentReportsResult {
  sentCount: number;
  recipientCount: number;
  skippedCount: number;
  /** Tap-to-send links, only when the center has no WhatsApp gateway. */
  whatsAppContacts: { name: string; nameAr: string | null; phone: string; link: string }[];
}

@Injectable({ providedIn: 'root' })
export class ParentReportsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/mastery`;

  preview(groupId: string): Observable<GroupParentReports> {
    return this.http.get<GroupParentReports>(`${this.base}/groups/${groupId}/parent-reports`);
  }

  /** Sends the ready reports (or only the given students'). */
  send(groupId: string, studentIds: string[] | null): Observable<SendParentReportsResult> {
    return this.http.post<SendParentReportsResult>(`${this.base}/groups/${groupId}/parent-reports`, { studentIds });
  }

  updateSettings(settings: ParentReportSettings): Observable<ParentReportSettings> {
    return this.http.put<ParentReportSettings>(`${this.base}/parent-report-settings`, settings);
  }
}

// ---- Family portal: one child's progress ----------------------------------------

export interface ChildPractice {
  rounds: number;
  correct: number;
  questions: number;
  lastRoundAtUtc: string | null;
}

export interface ChildUpcomingExam {
  examId: string;
  examTitle: string;
  courseTitle: string;
  availableFromUtc: string | null;
  passPercent: number;
  predictedPercent: number;
  outlook: 'AtRisk' | 'Borderline' | 'OnTrack';
  confidence: 'Low' | 'Medium' | 'High';
  review: { topicId: string; topicName: string; score: number; pointsAtStake: number }[];
}

export interface ChildProgress {
  studentId: string;
  topicCount: number;
  strong: TopicMastery[];
  /** Trend measured over the last 30 days. */
  improved: TopicMastery[];
  needsPractice: TopicMastery[];
  upcomingExams: ChildUpcomingExam[];
  /** Rematch rounds over the last 7 days. */
  practice: ChildPractice;
  lastReportSentAtUtc: string | null;
}

@Injectable({ providedIn: 'root' })
export class ChildProgressApi {
  private readonly http = inject(HttpClient);

  get(studentId: string): Observable<ChildProgress> {
    return this.http.get<ChildProgress>(`${environment.apiUrl}/mastery/children/${studentId}`);
  }
}

// ---- Manage topics ----------------------------------------------------------------

export interface TopicUsage {
  id: string;
  name: string;
  bankQuestions: number;
  examQuestions: number;
  arenaQuestions: number;
  assignments: number;
  rematchQuestions: number;
  total: number;
  /** Another topic whose name looks like the same topic (the busier one). */
  likelyDuplicateOf: string | null;
}

export interface SubjectTopics {
  subjectId: string;
  subjectName: string;
  topics: TopicUsage[];
}

@Injectable({ providedIn: 'root' })
export class TopicAdminApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/mastery`;

  list(subjectId: string): Observable<SubjectTopics> {
    return this.http.get<SubjectTopics>(`${this.base}/subjects/${subjectId}/topics`);
  }

  rename(topicId: string, name: string): Observable<TopicUsage> {
    return this.http.put<TopicUsage>(`${this.base}/topics/${topicId}`, { name });
  }

  /** Moves everything tagged with the topic onto another topic of the subject, then removes it. */
  merge(topicId: string, intoTopicId: string): Observable<TopicUsage> {
    return this.http.post<TopicUsage>(`${this.base}/topics/${topicId}/merge`, { intoTopicId });
  }

  delete(topicId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/topics/${topicId}`);
  }
}
