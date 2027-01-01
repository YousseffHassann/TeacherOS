import { HttpClient, HttpEvent, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { QuestionTopicItem } from './mastery';
import {
  AiGradingResult,
  AiHistoryItem,
  AnswerPhoto,
  AssessmentStatus,
  Assignment,
  AssignmentListItem,
  AssistantAccount,
  Attempt,
  AttemptResult,
  AttemptReview,
  AttendanceSession,
  AttendanceStatus,
  Child,
  GeneratedExam,
  GeneratedText,
  Exam,
  ExamQuestion,
  ExamListItem,
  ExamResults,
  GroupReport,
  LessonPoster,
  MyAssignment,
  MyExam,
  MyNotification,
  ParentDashboard,
  PayableContext,
  KashierSettings,
  PayerPaymentOptions,
  PaymentChoice,
  PaymentInitiation,
  SaveKashierSettings,
  LessonAccessMode,
  LessonCode,
  LessonOffer,
  LessonSales,
  RedeemLessonCodeResult,
  PaymentPlan,
  PaymentStatusInfo,
  PaymobEnvironment,
  PaymobSettings,
  PortalBranding,
  SavePaymobSettings,
  PaymentTransactionInfo,
  PortalAccount,
  QuestionType,
  SubmitAnswer,
  StudentDashboard,
  StudentGradeSummary,
  StudentPaymentStatus,
  SubmissionRosterEntry,
  CenterBranding,
  Course,
  EnrollStudentsResult,
  Group,
  GroupStudent,
  Lesson,
  LessonListItem,
  LessonResource,
  LessonWatchReport,
  PagedResult,
  PlatformCheckout,
  TenantSubscription,
  Parent,
  PendingSignup,
  QrCheckinResult,
  QrSessionCheckinResult,
  RegistrationLink,
  RegistrationLinkInfo,
  RelationshipType,
  SignupResult,
  ApproveSignupResult,
  ReminderResult,
  ReportWatchProgress,
  ResourceAccess,
  ResourceWatch,
  SessionDetail,
  Student,
  StudentAttendanceSummary,
  StudentListItem,
  PortalProfile,
  StudentQrCardSheet,
  StudentQrCode,
  StudentWatchReport,
  Subject,
  AskableCourse,
  AskResult,
  AssistantThread,
  StudentImportBatch,
  StudentImportRow,
  ConversationSummary,
  KnowledgeDocumentInfo,
  TeacherDashboard,
  TeacherStatistics,
  UpdateCenterIdentity,
  WhatsAppSettings, WhatsAppGateway,
  DocumentUpload,
  QuestionSummary,
  QuestionDetail,
  QuestionImageInfo,
  QuestionSearchFilters,
  CreateQuestionPayload,
  GenerateExamRequest,
  Conversation,
  ConversationListItem,
  ChatMessage,
  LessonComment,
  LessonCommentThread,
  PayerPayments,
} from './models';

/** Media `url` values from the API (question images etc.) are host-relative tokened paths
 *  ("/api/v1/.../stream?token=..."); prefix the API host so plain <img> tags can load them
 *  (they bypass the auth interceptor — same approach as ProtectedPlayer's grant URLs). */
export function mediaUrl(relative: string): string {
  return environment.apiUrl.replace(/\/api\/v1$/, '') + relative;
}

export interface StudentParentLinkPayload {
  parentId: string | null;
  firstName: string | null;
  lastName: string | null;
  phoneNumber: string | null;
  email: string | null;
  relationshipType: RelationshipType;
  isPrimaryContact: boolean;
}

export interface StudentPayload {
  firstName: string;
  lastName: string;
  firstNameAr: string;
  lastNameAr: string;
  gradeLevel: string | null;
  phoneNumber: string | null;
  dateOfBirth: string | null;
  gender: string | null;
  notes: string | null;
  externalCode: string | null;
  isActive?: boolean;
  isOnlineOnly?: boolean;
  parents?: StudentParentLinkPayload[];
}

/** Response from creating a student: the profile plus the auto-provisioned login. The
 *  temporary password is returned only here so the operator can copy it. */
export interface StudentCreated {
  student: Student;
  loginEmail: string | null;
  temporaryPassword: string | null;
  credentialsSentWhatsApp: boolean;
}

@Injectable({ providedIn: 'root' })
export class StudentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/students`;

  list(page: number, pageSize: number, search?: string): Observable<PagedResult<StudentListItem>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search) params = params.set('search', search);
    return this.http.get<PagedResult<StudentListItem>>(this.base, { params });
  }

  get(id: string): Observable<Student> {
    return this.http.get<Student>(`${this.base}/${id}`);
  }

  create(payload: StudentPayload): Observable<StudentCreated> {
    return this.http.post<StudentCreated>(this.base, payload);
  }

  update(id: string, payload: StudentPayload): Observable<Student> {
    return this.http.put<Student>(`${this.base}/${id}`, payload);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }

  qrCode(id: string): Observable<StudentQrCode> {
    return this.http.get<StudentQrCode>(`${this.base}/${id}/qr-code`);
  }

  /** The student's progress on every published video delivered to them, grouped by lesson. Staff only. */
  watchReport(id: string): Observable<StudentWatchReport> {
    return this.http.get<StudentWatchReport>(`${this.base}/${id}/watch-report`);
  }

  regenerateQrCode(id: string): Observable<StudentQrCode> {
    return this.http.post<StudentQrCode>(`${this.base}/${id}/qr-code/regenerate`, {});
  }

  /** Every printable pass of the month (all center students, or one group) plus the center branding. */
  qrCards(groupId?: string): Observable<StudentQrCardSheet> {
    let params = new HttpParams();
    if (groupId) params = params.set('groupId', groupId);
    return this.http.get<StudentQrCardSheet>(`${this.base}/qr-cards`, { params });
  }

  parents(id: string): Observable<Parent[]> {
    return this.http.get<Parent[]>(`${this.base}/${id}/parents`);
  }

  linkParent(
    id: string,
    parentId: string,
    relationshipType: RelationshipType,
    isPrimaryContact: boolean,
  ): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/parents/${parentId}`, {
      relationshipType,
      isPrimaryContact,
    });
  }

  unlinkParent(id: string, parentId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}/parents/${parentId}`);
  }

  portalAccount(id: string): Observable<PortalAccount> {
    return this.http.get<PortalAccount>(`${this.base}/${id}/portal-account`);
  }

  createPortalAccount(id: string, email: string, password: string): Observable<PortalAccount> {
    return this.http.post<PortalAccount>(`${this.base}/${id}/portal-account`, { email, password });
  }

  /** Resets the password to the student's phone number and messages the login over WhatsApp. */
  sendCredentials(id: string): Observable<StudentCredentials> {
    return this.http.post<StudentCredentials>(`${this.base}/${id}/credentials/send`, {});
  }
}

/** Result of a send-credentials call. The password appears only in this response so the
 *  teacher can share it manually when the WhatsApp send did not land. */
export interface StudentCredentials {
  email: string;
  password: string;
  sentWhatsApp: boolean;
}

export interface RegistrationLinkPayload {
  name: string | null;
  gradeLevel: string | null;
  groupId: string | null;
  expiresAtUtc: string | null;
  maxUses: number | null;
  autoApprove: boolean;
  /** Signups become online-only students; the server then requires groupId + paymentPlanId. */
  isOnlineOnly: boolean;
  /** Preset plan the student is subscribed to on approval. */
  paymentPlanId: string | null;
}

export interface StudentSignupPayload {
  firstName: string;
  lastName: string;
  firstNameAr: string;
  lastNameAr: string;
  gradeLevel: string | null;
  phoneNumber: string;
  parentName: string | null;
  parentPhoneNumber: string | null;
  parentRelationship?: RelationshipType;
  password: string;
}

/** Student self-signup links: teacher-side management plus the anonymous join-page calls
 *  (`linkInfo`/`signup`), where the link token itself is the only credential. */
@Injectable({ providedIn: 'root' })
export class RegistrationApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/registration`;

  links(): Observable<RegistrationLink[]> {
    return this.http.get<RegistrationLink[]>(`${this.base}/links`);
  }

  createLink(payload: RegistrationLinkPayload): Observable<RegistrationLink> {
    return this.http.post<RegistrationLink>(`${this.base}/links`, payload);
  }

  revokeLink(id: string): Observable<RegistrationLink> {
    return this.http.post<RegistrationLink>(`${this.base}/links/${id}/revoke`, {});
  }

  pending(): Observable<PendingSignup[]> {
    return this.http.get<PendingSignup[]>(`${this.base}/pending`);
  }

  approve(studentId: string): Observable<ApproveSignupResult> {
    return this.http.post<ApproveSignupResult>(`${this.base}/pending/${studentId}/approve`, {});
  }

  reject(studentId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/pending/${studentId}/reject`, {});
  }

  linkInfo(token: string): Observable<RegistrationLinkInfo> {
    return this.http.get<RegistrationLinkInfo>(`${this.base}/public/${token}`);
  }

  signup(token: string, payload: StudentSignupPayload): Observable<SignupResult> {
    return this.http.post<SignupResult>(`${this.base}/public/${token}`, payload);
  }
}

export interface ParentPayload {
  firstName: string;
  lastName: string;
  phoneNumber: string | null;
  email: string | null;
  preferredContactMethod: string | null;
  notes: string | null;
}

@Injectable({ providedIn: 'root' })
export class ParentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/parents`;

  list(page: number, pageSize: number, search?: string): Observable<PagedResult<Parent>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search) params = params.set('search', search);
    return this.http.get<PagedResult<Parent>>(this.base, { params });
  }

  get(id: string): Observable<Parent> {
    return this.http.get<Parent>(`${this.base}/${id}`);
  }

  create(payload: ParentPayload): Observable<Parent> {
    return this.http.post<Parent>(this.base, payload);
  }

  update(id: string, payload: ParentPayload): Observable<Parent> {
    return this.http.put<Parent>(`${this.base}/${id}`, payload);
  }

  children(id: string): Observable<Child[]> {
    return this.http.get<Child[]>(`${this.base}/${id}/children`);
  }

  portalAccount(id: string): Observable<PortalAccount> {
    return this.http.get<PortalAccount>(`${this.base}/${id}/portal-account`);
  }

  createPortalAccount(id: string, email: string, password: string): Observable<PortalAccount> {
    return this.http.post<PortalAccount>(`${this.base}/${id}/portal-account`, { email, password });
  }
}

@Injectable({ providedIn: 'root' })
export class SubjectsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/subjects`;

  list(): Observable<Subject[]> {
    return this.http.get<Subject[]>(this.base);
  }

  create(name: string, description?: string): Observable<Subject> {
    return this.http.post<Subject>(this.base, { name, description: description ?? null });
  }
}

export interface CoursePayload {
  subjectId: string;
  title: string;
  description: string | null;
  gradeLevel: string | null;
  isActive?: boolean;
}

@Injectable({ providedIn: 'root' })
export class CoursesApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/courses`;

  list(page: number, pageSize: number, search?: string): Observable<PagedResult<Course>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search) params = params.set('search', search);
    return this.http.get<PagedResult<Course>>(this.base, { params });
  }

  get(id: string): Observable<Course> {
    return this.http.get<Course>(`${this.base}/${id}`);
  }

  create(payload: CoursePayload): Observable<Course> {
    return this.http.post<Course>(this.base, payload);
  }

  update(id: string, payload: CoursePayload): Observable<Course> {
    return this.http.put<Course>(`${this.base}/${id}`, payload);
  }
}

export interface GroupPayload {
  courseId?: string;
  name: string;
  capacity: number | null;
  scheduleSummary: string | null;
  isActive?: boolean;
}

@Injectable({ providedIn: 'root' })
export class GroupsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/groups`;

  list(page: number, pageSize: number, courseId?: string): Observable<PagedResult<Group>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (courseId) params = params.set('courseId', courseId);
    return this.http.get<PagedResult<Group>>(this.base, { params });
  }

  get(id: string): Observable<Group> {
    return this.http.get<Group>(`${this.base}/${id}`);
  }

  create(payload: GroupPayload): Observable<Group> {
    return this.http.post<Group>(this.base, payload);
  }

  update(id: string, payload: GroupPayload): Observable<Group> {
    return this.http.put<Group>(`${this.base}/${id}`, payload);
  }

  students(id: string): Observable<GroupStudent[]> {
    return this.http.get<GroupStudent[]>(`${this.base}/${id}/students`);
  }

  enroll(id: string, studentIds: string[]): Observable<EnrollStudentsResult> {
    return this.http.post<EnrollStudentsResult>(`${this.base}/${id}/students`, { studentIds });
  }

  removeStudent(id: string, studentId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}/students/${studentId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class AttendanceApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/attendance`;

  qrCheckin(token: string): Observable<QrCheckinResult> {
    return this.http.post<QrCheckinResult>(`${this.base}/qr-checkin`, { token });
  }

  /** A group sheet (groupId), a group sheet for a lesson (both), or the lesson's own sheet (lessonId only). */
  createSession(
    groupId: string | null,
    notes?: string | null,
    lessonId?: string | null,
    sessionDateUtc?: string | null,
  ): Observable<AttendanceSession> {
    return this.http.post<AttendanceSession>(`${this.base}/sessions`, {
      groupId,
      sessionDateUtc: sessionDateUtc ?? null,
      notes: notes ?? null,
      lessonId: lessonId ?? null,
    });
  }

  sessions(page: number, pageSize: number, groupId?: string, lessonId?: string): Observable<PagedResult<AttendanceSession>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (groupId) params = params.set('groupId', groupId);
    if (lessonId) params = params.set('lessonId', lessonId);
    return this.http.get<PagedResult<AttendanceSession>>(`${this.base}/sessions`, { params });
  }

  session(id: string): Observable<SessionDetail> {
    return this.http.get<SessionDetail>(`${this.base}/sessions/${id}`);
  }

  mark(
    sessionId: string,
    records: { studentId: string; status: AttendanceStatus; note: string | null }[],
  ): Observable<SessionDetail> {
    return this.http.post<SessionDetail>(`${this.base}/sessions/${sessionId}/records`, { records });
  }

  /** Ends the lesson: saves `records`, then everyone still unmarked becomes absent. */
  end(
    sessionId: string,
    records: { studentId: string; status: AttendanceStatus; note: string | null }[],
  ): Observable<SessionDetail> {
    return this.http.post<SessionDetail>(`${this.base}/sessions/${sessionId}/end`, { records });
  }

  qrSessionCheckin(sessionId: string, token: string): Observable<QrSessionCheckinResult> {
    return this.http.post<QrSessionCheckinResult>(`${this.base}/sessions/${sessionId}/qr-checkin`, { token });
  }

  externalCodeCheckin(sessionId: string, externalCode: string): Observable<QrSessionCheckinResult> {
    return this.http.post<QrSessionCheckinResult>(`${this.base}/sessions/${sessionId}/external-code-checkin`, {
      externalCode,
    });
  }

  studentSummary(studentId: string): Observable<StudentAttendanceSummary> {
    return this.http.get<StudentAttendanceSummary>(`${this.base}/student/${studentId}`);
  }
}

export interface LessonPayload {
  courseId?: string;
  groupId: string | null;
  title: string;
  description: string | null;
  summary: string | null;
  topic: string | null;
  lessonDateUtc: string | null;
  isPublished: boolean;
  sessions?: { groupId: string; sessionDateUtc: string | null }[];
}

@Injectable({ providedIn: 'root' })
export class LessonsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/lessons`;

  list(page: number, pageSize: number, courseId?: string): Observable<PagedResult<LessonListItem>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (courseId) params = params.set('courseId', courseId);
    return this.http.get<PagedResult<LessonListItem>>(this.base, { params });
  }

  get(id: string): Observable<Lesson> {
    return this.http.get<Lesson>(`${this.base}/${id}`);
  }

  create(payload: LessonPayload): Observable<Lesson> {
    return this.http.post<Lesson>(this.base, payload);
  }

  update(id: string, payload: LessonPayload): Observable<Lesson> {
    return this.http.put<Lesson>(`${this.base}/${id}`, payload);
  }

  upload(lessonId: string, file: File): Observable<HttpEvent<LessonResource>> {
    // Send the file itself so the server streams to storage without a multipart temp copy.
    return this.http.post<LessonResource>(`${this.base}/${lessonId}/resources/file`, file, {
      params: { fileName: file.name },
      headers: { 'Content-Type': 'application/octet-stream' },
      observe: 'events',
      reportProgress: true,
    });
  }

  addLink(lessonId: string, url: string, title: string): Observable<LessonResource> {
    return this.http.post<LessonResource>(`${this.base}/${lessonId}/resources/link`, { url, title });
  }

  deleteResource(lessonId: string, resourceId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${lessonId}/resources/${resourceId}`);
  }

  /** Requests a short-lived, user-bound playback grant for a protected resource. */
  grantAccess(resourceId: string): Observable<ResourceAccess> {
    return this.http.post<ResourceAccess>(`${this.base}/resources/${resourceId}/access`, {});
  }

  /** Reports the intervals of a video the student actually played. Null for staff (not tracked). */
  reportWatch(resourceId: string, progress: ReportWatchProgress): Observable<ResourceWatch | null> {
    return this.http.post<ResourceWatch | null>(`${this.base}/resources/${resourceId}/watch`, progress);
  }

  /** Who watched (and how much of) each video of the lesson. Staff only. */
  watchReport(lessonId: string): Observable<LessonWatchReport> {
    return this.http.get<LessonWatchReport>(`${this.base}/${lessonId}/watch-report`);
  }

  /** Sets (or clears, with null) the per-student viewing budget of a video. Staff only. */
  setViewLimit(lessonId: string, resourceId: string, maxViews: number | null): Observable<LessonResource> {
    return this.http.put<LessonResource>(`${this.base}/${lessonId}/resources/${resourceId}/view-limit`, { maxViews });
  }

  /** Gives one student their viewing budget back; watch progress is kept. Staff only. */
  resetViews(resourceId: string, studentId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/resources/${resourceId}/watch/${studentId}/reset-views`, {});
  }

  /** Credits one student with having watched a video (teacher override). Staff only. */
  markWatched(resourceId: string, studentId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/resources/${resourceId}/watch/${studentId}/mark-watched`, {});
  }

  /** Replaces the lesson's cover image (PNG/JPG/WebP up to 3 MB). Staff only. */
  uploadPoster(lessonId: string, file: File): Observable<LessonPoster> {
    const form = new FormData();
    form.append('file', file);
    return this.http.put<LessonPoster>(`${this.base}/${lessonId}/poster`, form);
  }

  removePoster(lessonId: string): Observable<LessonPoster> {
    return this.http.delete<LessonPoster>(`${this.base}/${lessonId}/poster`);
  }
}

export interface AssignmentPayload {
  courseId: string;
  groupId: string | null;
  title: string;
  instructions: string | null;
  dueDateUtc: string | null;
  maxScore: number;
  status: AssessmentStatus;
  /** The mastery-map topic the whole score counts toward (see ExamQuestionPayload). */
  topicId?: string | null;
  topicName?: string | null;
}

@Injectable({ providedIn: 'root' })
export class AssignmentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/assignments`;

  list(page: number, pageSize: number): Observable<PagedResult<AssignmentListItem>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<AssignmentListItem>>(this.base, { params });
  }

  get(id: string): Observable<Assignment> {
    return this.http.get<Assignment>(`${this.base}/${id}`);
  }

  create(payload: AssignmentPayload): Observable<Assignment> {
    return this.http.post<Assignment>(this.base, payload);
  }

  update(id: string, payload: AssignmentPayload): Observable<Assignment> {
    return this.http.put<Assignment>(`${this.base}/${id}`, payload);
  }

  submissions(id: string): Observable<SubmissionRosterEntry[]> {
    return this.http.get<SubmissionRosterEntry[]>(`${this.base}/${id}/submissions`);
  }

  grade(id: string, studentId: string, score: number, feedback: string | null): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/grade/${studentId}`, { score, feedback });
  }
}

export interface ExamQuestionPayload {
  questionType: QuestionType;
  questionText: string;
  points: number;
  correctAnswer: string | null;
  explanation: string | null;
  options: { optionText: string; isCorrect: boolean; pinX?: number | null; pinY?: number | null }[];
  /** Figures to snapshot onto the question: existing exam image ids (echoed on edit) or bank image ids. */
  imageIds?: string[];
  typedLabels?: boolean;
  /** The mastery-map topic: a known id, or a name found or created under the course's subject. */
  topicId?: string | null;
  topicName?: string | null;
}

export interface ExamPayload {
  courseId: string;
  groupId: string | null;
  title: string;
  description: string | null;
  durationMinutes: number;
  availableFromUtc: string | null;
  availableToUtc: string | null;
  status: AssessmentStatus;
  questions: ExamQuestionPayload[];
  lessonId?: string | null;
  passPercent?: number;
  /** Only while extending the closing time: students who already submitted may take it once more. */
  grantRetakes?: boolean;
}

@Injectable({ providedIn: 'root' })
export class ExamsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/exams`;

  list(page: number, pageSize: number): Observable<PagedResult<ExamListItem>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<ExamListItem>>(this.base, { params });
  }

  get(id: string): Observable<Exam> {
    return this.http.get<Exam>(`${this.base}/${id}`);
  }

  create(payload: ExamPayload): Observable<Exam> {
    return this.http.post<Exam>(this.base, payload);
  }

  uploadQuestionImage(
    examId: string,
    questionId: string,
    file: File,
    caption: string | null,
  ): Observable<QuestionImageInfo> {
    const form = new FormData();
    form.append('file', file);
    if (caption) form.append('caption', caption);
    return this.http.post<QuestionImageInfo>(
      `${this.base}/${examId}/questions/${questionId}/images`,
      form,
    );
  }

  generateFromBank(request: GenerateExamRequest): Observable<Exam> {
    return this.http.post<Exam>(`${this.base}/generate`, request);
  }

  update(id: string, payload: ExamPayload): Observable<Exam> {
    return this.http.put<Exam>(`${this.base}/${id}`, payload);
  }

  results(id: string): Observable<ExamResults> {
    return this.http.get<ExamResults>(`${this.base}/${id}/results`);
  }

  attempt(attemptId: string): Observable<AttemptReview> {
    return this.http.get<AttemptReview>(`${this.base}/attempts/${attemptId}`);
  }

  gradeAnswer(attemptId: string, questionId: string, awardedPoints: number, teacherComment: string | null): Observable<AttemptReview> {
    return this.http.post<AttemptReview>(`${this.base}/attempts/${attemptId}/grade/${questionId}`, {
      awardedPoints,
      teacherComment,
    });
  }

  /** Sets or clears an essay question's model answer — allowed even after attempts exist. */
  setModelAnswer(examId: string, questionId: string, modelAnswer: string | null): Observable<ExamQuestion> {
    return this.http.put<ExamQuestion>(
      `${this.base}/${examId}/questions/${questionId}/model-answer`,
      { modelAnswer },
    );
  }

  /** Retags questions with mastery-map topics — allowed even after attempts exist. */
  setQuestionTopics(examId: string, items: QuestionTopicItem[]): Observable<Exam> {
    return this.http.put<Exam>(`${this.base}/${examId}/question-topics`, { items });
  }

  /** AI-grades every pending essay answer of the exam (teacher scores are never touched). */
  aiGradeExam(examId: string, regradeAiGraded: boolean): Observable<AiGradingResult> {
    return this.http.post<AiGradingResult>(`${this.base}/${examId}/ai-grade`, { regradeAiGraded });
  }

  /** AI-grades one attempt's pending essay answers and returns the refreshed review. */
  aiGradeAttempt(attemptId: string, regradeAiGraded: boolean): Observable<AttemptReview> {
    return this.http.post<AttemptReview>(`${this.base}/attempts/${attemptId}/ai-grade`, { regradeAiGraded });
  }

  // --- Student attempt flow ---

  start(examId: string): Observable<Attempt> {
    return this.http.post<Attempt>(`${this.base}/${examId}/start`, {});
  }

  submitAttempt(examId: string, answers: SubmitAnswer[]): Observable<AttemptResult> {
    return this.http.post<AttemptResult>(`${this.base}/${examId}/submit`, { answers });
  }

  reviewMyAttempt(examId: string): Observable<AttemptReview> {
    return this.http.get<AttemptReview>(`${this.base}/${examId}/my-review`);
  }

  /** Attaches a photo to the student's answer to one question of their open attempt. */
  uploadAnswerPhoto(examId: string, questionId: string, file: File): Observable<AnswerPhoto> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<AnswerPhoto>(`${this.base}/${examId}/questions/${questionId}/answer-photos`, form);
  }

  removeAnswerPhoto(examId: string, photoId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${examId}/answer-photos/${photoId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class WhatsAppSettingsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/settings/whatsapp`;

  status(): Observable<WhatsAppSettings> {
    return this.http.get<WhatsAppSettings>(this.base);
  }

  save(idInstance: string, apiToken: string): Observable<WhatsAppSettings> {
    return this.http.put<WhatsAppSettings>(this.base, { idInstance, apiToken });
  }

  /** The teacher's own choice of gateway; the other gateway's link is kept server-side. */
  setGateway(gateway: WhatsAppGateway): Observable<WhatsAppSettings> {
    return this.http.put<WhatsAppSettings>(`${this.base}/gateway`, { gateway });
  }

  clear(): Observable<void> {
    return this.http.delete<void>(this.base);
  }
}

/** Per-center branding: the logo and name printed on student QR cards. */
export interface AssistantAccountPayload {
  firstName: string;
  lastName: string;
  firstNameAr: string;
  lastNameAr: string;
  phoneNumber: string | null;
}

export interface CreateAssistantAccountPayload extends AssistantAccountPayload {
  email: string;
  password: string;
}

/** Owner-only (the API's CenterOwner policy turns assistants away with 403). */
@Injectable({ providedIn: 'root' })
export class AssistantAccountsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/settings/assistants`;

  list(): Observable<AssistantAccount[]> {
    return this.http.get<AssistantAccount[]>(this.base);
  }

  create(payload: CreateAssistantAccountPayload): Observable<AssistantAccount> {
    return this.http.post<AssistantAccount>(this.base, payload);
  }

  update(id: string, payload: AssistantAccountPayload): Observable<AssistantAccount> {
    return this.http.put<AssistantAccount>(`${this.base}/${id}`, payload);
  }

  setActive(id: string, active: boolean): Observable<AssistantAccount> {
    return this.http.post<AssistantAccount>(`${this.base}/${id}/${active ? 'activate' : 'deactivate'}`, {});
  }

  /** Owner-set temporary password; the assistant must change it on next sign-in. */
  resetPassword(id: string, newPassword: string): Observable<AssistantAccount> {
    return this.http.post<AssistantAccount>(`${this.base}/${id}/reset-password`, { newPassword });
  }

  remove(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }
}

@Injectable({ providedIn: 'root' })
export class BrandingApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/settings/branding`;

  get(): Observable<CenterBranding> {
    return this.http.get<CenterBranding>(this.base);
  }

  uploadLogo(file: File): Observable<CenterBranding> {
    const form = new FormData();
    form.append('file', file);
    return this.http.put<CenterBranding>(`${this.base}/logo`, form);
  }

  removeLogo(): Observable<CenterBranding> {
    return this.http.delete<CenterBranding>(`${this.base}/logo`);
  }

  /** Portal accent colour (blank = default) and bilingual tagline. */
  updateIdentity(request: UpdateCenterIdentity): Observable<CenterBranding> {
    return this.http.put<CenterBranding>(`${this.base}/identity`, request);
  }
}

/** The center identity the portals wear — read by the student and family shells. */
@Injectable({ providedIn: 'root' })
export class PortalBrandingApi {
  private readonly http = inject(HttpClient);

  get(): Observable<PortalBranding> {
    return this.http.get<PortalBranding>(`${environment.apiUrl}/portal/branding`);
  }
}

@Injectable({ providedIn: 'root' })
export class PaymobSettingsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/settings/paymob`;

  status(): Observable<PaymobSettings> {
    return this.http.get<PaymobSettings>(this.base);
  }

  save(request: SavePaymobSettings): Observable<PaymobSettings> {
    return this.http.put<PaymobSettings>(this.base, request);
  }

  clear(env: PaymobEnvironment): Observable<void> {
    return this.http.delete<void>(this.base, { params: new HttpParams().set('environment', env) });
  }
}

@Injectable({ providedIn: 'root' })
export class KashierSettingsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/settings/kashier`;

  status(): Observable<KashierSettings> {
    return this.http.get<KashierSettings>(this.base);
  }

  save(request: SaveKashierSettings): Observable<KashierSettings> {
    return this.http.put<KashierSettings>(this.base, request);
  }

  clear(env: PaymobEnvironment): Observable<void> {
    return this.http.delete<void>(this.base, { params: new HttpParams().set('environment', env) });
  }
}

@Injectable({ providedIn: 'root' })
export class StudentPortalApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/student-portal`;

  me(): Observable<PortalProfile> {
    return this.http.get<PortalProfile>(`${this.base}/me`);
  }

  dashboard(): Observable<StudentDashboard> {
    return this.http.get<StudentDashboard>(`${this.base}/dashboard`);
  }

  myQrCode(): Observable<StudentQrCode> {
    return this.http.get<StudentQrCode>(`${this.base}/qr-code`);
  }

  lessons(): Observable<LessonListItem[]> {
    return this.http.get<LessonListItem[]>(`${this.base}/lessons`);
  }

  lesson(id: string): Observable<Lesson> {
    return this.http.get<Lesson>(`${this.base}/lessons/${id}`);
  }

  assignments(): Observable<MyAssignment[]> {
    return this.http.get<MyAssignment[]>(`${this.base}/assignments`);
  }

  exams(): Observable<MyExam[]> {
    return this.http.get<MyExam[]>(`${this.base}/exams`);
  }

  grades(): Observable<StudentGradeSummary> {
    return this.http.get<StudentGradeSummary>(`${this.base}/grades`);
  }

  /** The text may be null when the answer is the photos attached beforehand. */
  submitAssignment(assignmentId: string, textAnswer: string | null): Observable<void> {
    return this.http.post<void>(`${environment.apiUrl}/assignments/${assignmentId}/submit`, { textAnswer });
  }

  /** Attaches a photo of written homework to the student's answer (before or after submitting). */
  uploadAssignmentPhoto(assignmentId: string, file: File): Observable<AnswerPhoto> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<AnswerPhoto>(`${environment.apiUrl}/assignments/${assignmentId}/answer-photos`, form);
  }

  removeAssignmentPhoto(assignmentId: string, photoId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiUrl}/assignments/${assignmentId}/answer-photos/${photoId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class ParentPortalApi {
  private readonly http = inject(HttpClient);

  dashboard(): Observable<ParentDashboard> {
    return this.http.get<ParentDashboard>(`${environment.apiUrl}/parent-portal/dashboard`);
  }
}

@Injectable({ providedIn: 'root' })
export class PortalPaymentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/portal/payments`;

  /** Student passes no id (resolves self); parent/teacher pass the target student. */
  context(studentId?: string | null): Observable<PayableContext> {
    let params = new HttpParams();
    if (studentId) params = params.set('studentId', studentId);
    return this.http.get<PayableContext>(`${this.base}/context`, { params });
  }

  /** The ways to pay the fees, or one lesson when lessonId is given. */
  options(studentId: string | null, lessonId: string | null): Observable<PayerPaymentOptions> {
    let params = new HttpParams();
    if (studentId) params = params.set('studentId', studentId);
    if (lessonId) params = params.set('lessonId', lessonId);
    return this.http.get<PayerPaymentOptions>(`${this.base}/options`, { params });
  }

  createIntent(studentId: string | null, choice: PaymentChoice): Observable<PaymentInitiation> {
    return this.http.post<PaymentInitiation>(`${this.base}/create-intent`, { studentId, ...choice });
  }

  status(reference: string): Observable<PaymentStatusInfo> {
    return this.http.get<PaymentStatusInfo>(`${this.base}/${reference}/status`);
  }

  /** Status + per-plan breakdown + history. Student passes no id; parent passes the child. */
  history(studentId?: string | null): Observable<PayerPayments> {
    let params = new HttpParams();
    if (studentId) params = params.set('studentId', studentId);
    return this.http.get<PayerPayments>(`${this.base}/history`, { params });
  }
}

@Injectable({ providedIn: 'root' })
export class PaymentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/payments`;

  plans(): Observable<PaymentPlan[]> {
    return this.http.get<PaymentPlan[]>(`${this.base}/plans`);
  }

  deletePlan(planId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/plans/${planId}`);
  }

  createPlan(name: string, amount: number, billingCycle: string): Observable<PaymentPlan> {
    return this.http.post<PaymentPlan>(`${this.base}/plans`, {
      name,
      amount,
      currencyCode: 'EGP',
      billingCycle,
    });
  }

  record(studentId: string, amount: number, paymentMethod: string | null, referenceNumber: string | null): Observable<PaymentTransactionInfo> {
    return this.http.post<PaymentTransactionInfo>(`${this.base}/record`, {
      studentId,
      studentSubscriptionId: null,
      amount,
      paymentMethod,
      referenceNumber,
      notes: null,
    });
  }

  transactions(page: number, pageSize: number): Observable<PagedResult<PaymentTransactionInfo>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<PaymentTransactionInfo>>(this.base, { params });
  }

  overdue(): Observable<StudentPaymentStatus[]> {
    return this.http.get<StudentPaymentStatus[]>(`${this.base}/overdue`);
  }

  sendReminders(): Observable<ReminderResult> {
    return this.http.post<ReminderResult>(`${this.base}/send-reminders`, {});
  }

  studentStatus(studentId: string): Observable<StudentPaymentStatus> {
    return this.http.get<StudentPaymentStatus>(`${environment.apiUrl}/students/${studentId}/payment-status`);
  }

  recordBulk(studentIds: string[], amount: number, paymentMethod: string | null, referenceNumber: string | null):
    Observable<{ recordedCount: number; totalAmount: number }> {
    return this.http.post<{ recordedCount: number; totalAmount: number }>(`${this.base}/record-bulk`, {
      studentIds, amount, paymentMethod, referenceNumber, notes: null,
    });
  }

  subscribeAll(planId: string): Observable<{ subscribedCount: number; skippedCount: number }> {
    return this.http.post<{ subscribedCount: number; skippedCount: number }>(
      `${this.base}/plans/${planId}/subscribe-all`, {});
  }

  /** Assigns a plan to one group's active students, or to the listed students. */
  subscribeBulk(
    planId: string,
    target: { groupId: string } | { studentIds: string[] },
  ): Observable<{ subscribedCount: number; skippedCount: number }> {
    return this.http.post<{ subscribedCount: number; skippedCount: number }>(
      `${this.base}/plans/${planId}/subscribe-bulk`,
      { groupId: null, studentIds: null, ...target });
  }

  subscribe(studentId: string, paymentPlanId: string, groupId: string | null = null): Observable<void> {
    return this.http.post<void>(`${environment.apiUrl}/students/${studentId}/subscriptions`, {
      paymentPlanId,
      startDateUtc: null,
      groupId,
    });
  }

  endSubscription(subscriptionId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiUrl}/students/subscriptions/${subscriptionId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class NotificationsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/notifications`;

  my(page = 1, pageSize = 20): Observable<PagedResult<MyNotification>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<MyNotification>>(`${this.base}/my`, { params });
  }

  unreadCount(): Observable<number> {
    return this.http.get<number>(`${this.base}/my/unread-count`);
  }

  markRead(id: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/read`, {});
  }

  markAllRead(): Observable<void> {
    return this.http.post<void>(`${this.base}/read-all`, {});
  }

  announce(groupId: string | null, title: string, body: string): Observable<ReminderResult> {
    return this.http.post<ReminderResult>(`${this.base}/announcements`, { groupId, title, body });
  }

  remindHomework(assignmentId: string): Observable<ReminderResult> {
    return this.http.post<ReminderResult>(
      `${environment.apiUrl}/assignments/${assignmentId}/remind`, {});
  }
}

@Injectable({ providedIn: 'root' })
export class ReportsApi {
  private readonly http = inject(HttpClient);

  groups(): Observable<GroupReport[]> {
    return this.http.get<GroupReport[]>(`${environment.apiUrl}/reports/groups`);
  }
}

@Injectable({ providedIn: 'root' })
export class AiApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/ai`;

  generateExam(request: {
    subject: string; gradeLevel: string; topic: string; difficulty: string;
    questionCount: number; questionTypes: string[]; language: string;
  }): Observable<GeneratedExam> {
    return this.http.post<GeneratedExam>(`${this.base}/generate-exam`, request);
  }

  generateHomework(request: {
    subject: string; gradeLevel: string; topic: string; difficulty: string;
    taskCount: number; language: string;
  }): Observable<GeneratedText> {
    return this.http.post<GeneratedText>(`${this.base}/generate-homework`, request);
  }

  generateSummary(request: {
    subject: string; gradeLevel: string; topic: string; lessonText: string; language: string;
  }): Observable<GeneratedText> {
    return this.http.post<GeneratedText>(`${this.base}/generate-summary`, request);
  }

  generateParentMessage(request: {
    studentId: string; messageType: string; tone: string;
    extraContext: string | null; language: string;
  }): Observable<GeneratedText> {
    return this.http.post<GeneratedText>(`${this.base}/generate-parent-message`, request);
  }

  generateInsight(studentId: string, language: string): Observable<GeneratedText> {
    return this.http.post<GeneratedText>(`${this.base}/generate-student-insight`, { studentId, language });
  }

  history(page = 1, pageSize = 20): Observable<PagedResult<AiHistoryItem>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<AiHistoryItem>>(`${this.base}/history`, { params });
  }
}

@Injectable({ providedIn: 'root' })
export class DashboardApi {
  private readonly http = inject(HttpClient);

  teacher(): Observable<TeacherDashboard> {
    return this.http.get<TeacherDashboard>(`${environment.apiUrl}/dashboard/teacher`);
  }

  teacherStatistics(): Observable<TeacherStatistics> {
    return this.http.get<TeacherStatistics>(`${environment.apiUrl}/dashboard/teacher/statistics`);
  }
}

@Injectable({ providedIn: 'root' })
export class AssistantApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/assistant`;

  conversations(page = 1, pageSize = 30): Observable<PagedResult<ConversationSummary>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<ConversationSummary>>(`${this.base}/conversations`, { params });
  }

  thread(conversationId: string): Observable<AssistantThread> {
    return this.http.get<AssistantThread>(`${this.base}/conversations/${conversationId}`);
  }

  send(conversationId: string | null, text: string): Observable<AssistantThread> {
    return this.http.post<AssistantThread>(`${this.base}/messages`, { conversationId, text });
  }

  resolvePending(executionIds: string[], approve: boolean): Observable<AssistantThread> {
    return this.http.post<AssistantThread>(`${this.base}/pending`, { executionIds, approve });
  }

  deleteConversation(conversationId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/conversations/${conversationId}`);
  }
}

/**
 * Roster (.xlsx) import. Deliberately its own endpoint rather than part of the assistant API:
 * the assistant routes are rate-limited to 10/min per user, and uploading, reviewing and
 * committing would spend three of those per attempt.
 */
@Injectable({ providedIn: 'root' })
export class StudentImportApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/students/imports`;

  upload(file: File): Observable<StudentImportBatch> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<StudentImportBatch>(this.base, form);
  }

  get(batchId: string): Observable<StudentImportBatch> {
    return this.http.get<StudentImportBatch>(`${this.base}/${batchId}`);
  }

  updateRow(batchId: string, rowId: string, row: Partial<StudentImportRow>): Observable<StudentImportBatch> {
    return this.http.put<StudentImportBatch>(`${this.base}/${batchId}/rows/${rowId}`, {
      firstName: row.firstName,
      lastName: row.lastName,
      firstNameAr: row.firstNameAr,
      lastNameAr: row.lastNameAr,
      gradeLevel: row.gradeLevel,
      phoneNumber: row.phoneNumber,
      gender: row.gender,
      externalCode: row.externalCode,
    });
  }

  commit(batchId: string, skipRowNumbers: number[] = []): Observable<StudentImportBatch> {
    return this.http.post<StudentImportBatch>(`${this.base}/${batchId}/commit`, { skipRowNumbers });
  }

  discard(batchId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${batchId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class KnowledgeApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/knowledge`;

  upload(file: File, courseId: string): Observable<KnowledgeDocumentInfo> {
    const form = new FormData();
    form.append('file', file);
    form.append('courseId', courseId);
    return this.http.post<KnowledgeDocumentInfo>(`${this.base}/upload`, form);
  }

  list(courseId: string): Observable<KnowledgeDocumentInfo[]> {
    const params = new HttpParams().set('courseId', courseId);
    return this.http.get<KnowledgeDocumentInfo[]>(this.base, { params });
  }

  delete(documentId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${documentId}`);
  }

  importFromLessons(courseId: string): Observable<{ imported: number; skipped: number }> {
    return this.http.post<{ imported: number; skipped: number }>(
      `${this.base}/import-from-lessons`, { courseId });
  }
}

@Injectable({ providedIn: 'root' })
export class PortalKnowledgeApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/portal/knowledge`;

  courses(): Observable<AskableCourse[]> {
    return this.http.get<AskableCourse[]>(`${this.base}/courses`);
  }

  ask(courseId: string, question: string): Observable<AskResult> {
    return this.http.post<AskResult>(`${this.base}/ask`, { courseId, question });
  }

  history(take = 20): Observable<AskResult[]> {
    const params = new HttpParams().set('take', take);
    return this.http.get<AskResult[]>(`${this.base}/history`, { params });
  }
}

/** The center's monthly platform subscription (status + online renewal). */
@Injectable({ providedIn: 'root' })
export class BillingApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/billing`;

  subscription(): Observable<TenantSubscription> {
    return this.http.get<TenantSubscription>(`${this.base}/subscription`);
  }

  checkout(): Observable<PlatformCheckout> {
    return this.http.post<PlatformCheckout>(`${this.base}/checkout`, {});
  }
}

@Injectable({ providedIn: 'root' })
export class QuestionBankApi {
  private readonly http = inject(HttpClient);
  private readonly documents = `${environment.apiUrl}/documents`;
  private readonly questions = `${environment.apiUrl}/questions`;

  upload(file: File, subjectId: string, gradeLevel: string | null): Observable<DocumentUpload> {
    const form = new FormData();
    form.append('file', file);
    form.append('subjectId', subjectId);
    if (gradeLevel) form.append('gradeLevel', gradeLevel);
    return this.http.post<DocumentUpload>(`${this.documents}/upload`, form);
  }

  listDocuments(page: number, pageSize: number): Observable<PagedResult<DocumentUpload>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<DocumentUpload>>(this.documents, { params });
  }

  getDocument(id: string): Observable<DocumentUpload> {
    return this.http.get<DocumentUpload>(`${this.documents}/${id}`);
  }

  search(filters: QuestionSearchFilters): Observable<PagedResult<QuestionSummary>> {
    let params = new HttpParams().set('page', filters.page).set('pageSize', filters.pageSize);
    if (filters.subjectId) params = params.set('subjectId', filters.subjectId);
    if (filters.questionType) params = params.set('questionType', filters.questionType);
    if (filters.difficulty) params = params.set('difficulty', filters.difficulty);
    if (filters.reviewStatus) params = params.set('reviewStatus', filters.reviewStatus);
    if (filters.search) params = params.set('search', filters.search);
    return this.http.get<PagedResult<QuestionSummary>>(this.questions, { params });
  }

  get(id: string): Observable<QuestionDetail> {
    return this.http.get<QuestionDetail>(`${this.questions}/${id}`);
  }

  createManual(payload: CreateQuestionPayload): Observable<QuestionDetail> {
    return this.http.post<QuestionDetail>(this.questions, payload);
  }

  semanticSearch(query: string, subjectId: string | null, topK = 20): Observable<PagedResult<QuestionSummary>> {
    let params = new HttpParams().set('q', query).set('topK', topK);
    if (subjectId) params = params.set('subjectId', subjectId);
    return this.http.get<PagedResult<QuestionSummary>>(`${this.questions}/semantic-search`, { params });
  }

  review(id: string, approve: boolean): Observable<void> {
    return this.http.post<void>(`${this.questions}/${id}/review`, { approve });
  }

  setAnswer(id: string, answer: { choiceIds?: string[]; correctAnswer?: string }): Observable<QuestionDetail> {
    return this.http.put<QuestionDetail>(`${this.questions}/${id}/answer`, answer);
  }

  uploadImage(questionId: string, file: File, caption: string | null): Observable<QuestionImageInfo> {
    const form = new FormData();
    form.append('file', file);
    if (caption) form.append('caption', caption);
    return this.http.post<QuestionImageInfo>(`${this.questions}/${questionId}/images`, form);
  }

  deleteImage(questionId: string, imageId: string): Observable<void> {
    return this.http.delete<void>(`${this.questions}/${questionId}/images/${imageId}`);
  }
}

@Injectable({ providedIn: 'root' })
export class ChatApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/chat`;

  conversations(page = 1, pageSize = 50): Observable<PagedResult<ConversationListItem>> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PagedResult<ConversationListItem>>(`${this.base}/conversations`, { params });
  }

  startConversation(studentId: string | null, parentId: string | null): Observable<Conversation> {
    return this.http.post<Conversation>(`${this.base}/conversations`, { studentId, parentId });
  }

  myConversation(): Observable<Conversation> {
    return this.http.get<Conversation>(`${this.base}/my-conversation`);
  }

  messages(conversationId: string, beforeUtc?: string, take = 50): Observable<ChatMessage[]> {
    let params = new HttpParams().set('take', take);
    if (beforeUtc) params = params.set('beforeUtc', beforeUtc);
    return this.http.get<ChatMessage[]>(`${this.base}/conversations/${conversationId}/messages`, { params });
  }

  send(conversationId: string, body: string): Observable<ChatMessage> {
    return this.http.post<ChatMessage>(`${this.base}/conversations/${conversationId}/messages`, { body });
  }

  markRead(conversationId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/conversations/${conversationId}/read`, {});
  }

  unreadCount(): Observable<number> {
    return this.http.get<number>(`${this.base}/unread-count`);
  }
}

@Injectable({ providedIn: 'root' })
export class LessonCommentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/lessons`;

  list(lessonId: string): Observable<LessonCommentThread> {
    return this.http.get<LessonCommentThread>(`${this.base}/${lessonId}/comments`);
  }

  add(lessonId: string, body: string, parentCommentId: string | null): Observable<LessonComment> {
    return this.http.post<LessonComment>(`${this.base}/${lessonId}/comments`, { body, parentCommentId });
  }

  /** Staff: closes or reopens the discussion; students can still read a closed thread. */
  setClosed(lessonId: string, closed: boolean): Observable<LessonCommentThread> {
    return this.http.put<LessonCommentThread>(`${this.base}/${lessonId}/comments/closed`, { closed });
  }

  delete(lessonId: string, commentId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${lessonId}/comments/${commentId}`);
  }

  react(lessonId: string, commentId: string, emoji: string): Observable<LessonComment> {
    return this.http.put<LessonComment>(`${this.base}/${lessonId}/comments/${commentId}/reaction`, { emoji });
  }

  unreact(lessonId: string, commentId: string): Observable<LessonComment> {
    return this.http.delete<LessonComment>(`${this.base}/${lessonId}/comments/${commentId}/reaction`);
  }
}

/** Staff: selling one lesson as a course of its own — price, buyers, unlock codes. */
@Injectable({ providedIn: 'root' })
export class LessonSalesApi {
  private readonly http = inject(HttpClient);
  private url(lessonId: string): string {
    return `${environment.apiUrl}/lessons/${lessonId}/sales`;
  }

  get(lessonId: string): Observable<LessonSales> {
    return this.http.get<LessonSales>(this.url(lessonId));
  }

  update(
    lessonId: string,
    accessMode: LessonAccessMode,
    price: number | null,
    accessDays: number | null,
    onlinePrice: number | null,
  ): Observable<LessonSales> {
    return this.http.put<LessonSales>(this.url(lessonId), { accessMode, price, accessDays, onlinePrice });
  }

  enroll(lessonId: string, studentId: string, amountPaid: number | null, paymentMethod: string | null): Observable<LessonSales> {
    return this.http.post<LessonSales>(`${this.url(lessonId)}/enrollments`, { studentId, amountPaid, paymentMethod });
  }

  revoke(lessonId: string, enrollmentId: string): Observable<LessonSales> {
    return this.http.delete<LessonSales>(`${this.url(lessonId)}/enrollments/${enrollmentId}`);
  }

  codes(lessonId: string): Observable<LessonCode[]> {
    return this.http.get<LessonCode[]>(`${this.url(lessonId)}/codes`);
  }

  generateCodes(lessonId: string, count: number, label: string | null): Observable<LessonCode[]> {
    return this.http.post<LessonCode[]>(`${this.url(lessonId)}/codes`, { count, label });
  }

  deleteCode(lessonId: string, codeId: string): Observable<void> {
    return this.http.delete<void>(`${this.url(lessonId)}/codes/${codeId}`);
  }
}

/** Student: the lessons on sale, enrolling online, and redeeming unlock codes. */
@Injectable({ providedIn: 'root' })
export class LessonStoreApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/student-portal/store`;

  offers(): Observable<LessonOffer[]> {
    return this.http.get<LessonOffer[]>(this.base);
  }

  offer(lessonId: string): Observable<LessonOffer> {
    return this.http.get<LessonOffer>(`${this.base}/${lessonId}`);
  }

  /** Starts a payment of the lesson's own price on the chosen channel. */
  checkout(lessonId: string, choice: PaymentChoice): Observable<PaymentInitiation> {
    return this.http.post<PaymentInitiation>(`${this.base}/${lessonId}/checkout`, choice);
  }

  redeem(code: string): Observable<RedeemLessonCodeResult> {
    return this.http.post<RedeemLessonCodeResult>(`${this.base}/redeem`, { code });
  }
}
