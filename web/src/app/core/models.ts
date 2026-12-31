export interface UserSummary {
  id: string;
  fullName: string;
  /** Arabic display name; null/empty when the account has no Arabic name set. */
  fullNameAr?: string | null;
  email: string;
  roles: string[];
  tenantId: string | null;
  mustChangePassword?: boolean;
}

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiresIn: number;
  user: UserSummary;
}

export interface TelegramStatus {
  configured: boolean;
  linked: boolean;
  botUsername: string | null;
}

export interface WhatsAppSettings {
  configured: boolean;
  state: string; // notConfigured | notAuthorized | authorized | blocked | error | ...
  qrBase64: string | null;
  phone: string | null;
  idInstance: string | null;
  provider: string; // wapilot (paste credentials) | nexuswa (scan a QR, no credentials)
  nexusWaAvailable: boolean; // server has the QR gateway configured → offer the choice
}

export type WhatsAppGateway = 'WaPilot' | 'NexusWa';

export interface TelegramLinkCode {
  code: string;
  deepLink: string;
  expiresInMinutes: number;
}

/** Tap-to-send WhatsApp contact returned by announcement/reminder endpoints. */
export interface WhatsAppContact {
  name: string;
  nameAr: string | null;
  phone: string;
  link: string;
}

export interface ReminderResult {
  notifiedUsers: number;
  whatsAppContacts?: WhatsAppContact[] | null;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface StudentListItem {
  id: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  phoneNumber: string | null;
  isActive: boolean;
  isOnlineOnly: boolean;
}

export interface Student {
  id: string;
  firstName: string;
  lastName: string;
  firstNameAr: string | null;
  lastNameAr: string | null;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  phoneNumber: string | null;
  dateOfBirth: string | null;
  gender: string | null;
  notes: string | null;
  externalCode: string | null;
  isActive: boolean;
  enrollmentDateUtc: string;
  isOnlineOnly: boolean;
}

/** A shareable student-signup link a teacher created; `url` is the full join-page address.
 *  `isOnlineOnly` links mint online-only students and always carry a group + payment plan. */
export interface RegistrationLink {
  id: string;
  name: string | null;
  gradeLevel: string | null;
  groupId: string | null;
  groupName: string | null;
  paymentPlanId: string | null;
  planName: string | null;
  url: string;
  expiresAtUtc: string | null;
  maxUses: number | null;
  usesCount: number;
  pendingCount: number;
  autoApprove: boolean;
  isOnlineOnly: boolean;
  isRevoked: boolean;
  isExpired: boolean;
  createdAtUtc: string;
}

/** What the public join page needs to render: the center's name and the link's presets. */
export interface RegistrationLinkInfo {
  defaultPhoneCountryCode?: string;
  centerName: string;
  centerNameAr: string | null;
  gradeLevel: string | null;
  groupName: string | null;
  isOnlineOnly: boolean;
}

export interface PendingSignup {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  phoneNumber: string | null;
  loginEmail: string | null;
  linkName: string | null;
  groupName: string | null;
  submittedAtUtc: string;
  isOnlineOnly: boolean;
  planName: string | null;
}

/** The one thing a signed-up student must save: the auto-generated login email.
 *  `autoApproved` means the account is live and they can sign in right away. */
export interface SignupResult {
  parentCredentialsSentWhatsApp?: boolean;
  loginEmail: string;
  centerName: string;
  centerNameAr: string | null;
  autoApproved: boolean;
}

export interface ApproveSignupResult {
  student: Student;
  enrolledInGroup: boolean;
  subscribedToPlan: boolean;
  /** The signup's parent login, unlocked by this approval. The temporary password appears
   *  only in this response, so the teacher can hand it over when the WhatsApp did not land. */
  parentLoginEmail: string | null;
  parentTemporaryPassword: string | null;
  parentCredentialsSentWhatsApp: boolean;
}

/** Cheap identity facts for the portal chrome — notably whether the student is
 *  online-only (no QR entry pass, lessons unlock by paying online). */
export interface PortalProfile {
  studentName: string;
  studentNameAr: string | null;
  isOnlineOnly: boolean;
}

export interface StudentQrCode {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  token: string;
  periodYear: number;
  periodMonth: number;
  validFromUtc: string;
  validToUtc: string;
  pngBase64: string;
  paymentCurrent: boolean;
}

/** The center's identity as the teacher edits it: bilingual name, logo, portal accent + tagline. */
export interface CenterBranding {
  centerName: string;
  centerNameAr: string | null;
  hasLogo: boolean;
  /** `data:image/...;base64,…` — null when no logo is set. */
  logoDataUrl: string | null;
  /** Portal accent colour as `#rrggbb`; null = the Muthabr default. */
  accentColor: string | null;
  tagline: string | null;
  taglineAr: string | null;
}

export interface UpdateCenterIdentity {
  accentColor: string | null;
  tagline: string | null;
  taglineAr: string | null;
}

/** The center identity the student and parent portals wear. */
export interface PortalBranding {
  centerName: string;
  centerNameAr: string | null;
  tenantType: 'SoloTeacher' | 'Center';
  hasLogo: boolean;
  /** Signed, per-user image URL (API-relative); null when the center has no logo. */
  logoUrl: string | null;
  accentColor: string | null;
  tagline: string | null;
  taglineAr: string | null;
}

/** A lesson's cover state after an upload or removal. */
export interface LessonPoster {
  lessonId: string;
  hasPoster: boolean;
  posterUrl: string | null;
}

/** One student's pass on the bulk print sheet. */
export interface StudentQrCard {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  gradeLevel: string | null;
  token: string;
  pngBase64: string;
}

/** Every printable pass of the current month plus the center branding to print on each card. */
export interface StudentQrCardSheet {
  centerName: string;
  centerNameAr: string | null;
  logoDataUrl: string | null;
  periodYear: number;
  periodMonth: number;
  validFromUtc: string;
  validToUtc: string;
  cards: StudentQrCard[];
}

export interface QrCheckinResult {
  isValid: boolean;
  reason: string | null;
  studentId: string | null;
  studentName: string | null;
  studentNameAr: string | null;
  gradeLevel: string | null;
}

/** Where the center stands with its monthly TeacherOS subscription. */
export interface SubscriptionState {
  state: 'Active' | 'Grace' | 'Expired';
  paidUntilUtc: string | null;
  graceEndsUtc: string | null;
  daysRemaining: number;
}

export interface PlatformPayment {
  id: string;
  method: 'Manual' | 'Paymob';
  status: 'Pending' | 'Paid' | 'Failed';
  amount: number;
  currencyCode: string;
  months: number;
  note: string | null;
  createdAtUtc: string;
  paidAtUtc: string | null;
  paidUntilUtc: string | null;
  /** Billable students and per-student price when the fee was computed (null on old flat-price rows). */
  studentCount: number | null;
  pricePerStudent: number | null;
}

export interface TenantSubscription {
  subscription: SubscriptionState;
  /** billableStudents × pricePerStudent. */
  monthlyPrice: number;
  currencyCode: string;
  canPayOnline: boolean;
  payments: PlatformPayment[];
  pricePerStudent: number;
  /** Active, approved, non-deleted students: the ones the center pays for. */
  billableStudents: number;
}

export interface PlatformCheckout {
  reference: string;
  checkoutUrl: string;
  amount: number;
  currencyCode: string;
}

export interface TeacherDashboard {
  totalStudents: number;
  activeStudents: number;
  overduePaymentsCount: number;
  missingHomeworkCount: number;
  subscription: SubscriptionState | null; // null for platform admins
}

export interface ConversationSummary {
  id: string;
  title: string;
  lastMessageAtUtc: string;
}

export interface AssistantAction {
  toolName: string;
  summary: string;
  entityRoute: string | null;
  status: 'PendingConfirmation' | 'Succeeded' | 'Failed' | 'Rejected';
}

export interface AssistantMessage {
  id: string;
  role: 'User' | 'Assistant';
  text: string;
  actions: AssistantAction[];
  createdAtUtc: string;
}

export interface PendingAction {
  executionIds: string[];
  description: string;
}

export interface KnowledgeDocumentInfo {
  id: string;
  courseId: string;
  fileName: string;
  status: 'Uploaded' | 'Parsing' | 'Chunking' | 'Embedding' | 'Ready' | 'Failed';
  statusDetail: string | null;
  chunkCount: number;
  createdAtUtc: string;
}

export interface AskableCourse {
  courseId: string;
  title: string;
  hasMaterials: boolean;
}

export interface AskResult {
  id: string;
  courseId: string;
  question: string;
  answer: string;
  sources: string[];
  grounded: boolean;
  createdAtUtc: string;
}

export interface AssistantProgressUpdate {
  conversationId: string;
  kind: 'thinking' | 'text_delta' | 'tool_running' | 'tool_done' | 'tool_failed';
  toolName: string | null;
  /** For 'text_delta' this carries the raw reply fragment to append to the live bubble. */
  summary: string | null;
}

export interface AssistantThread {
  conversationId: string;
  messages: AssistantMessage[];
  pending: PendingAction | null;
}

export type StudentImportRowStatus =
  | 'Ready' | 'Invalid' | 'Duplicate' | 'Created' | 'Failed' | 'Skipped';

export interface StudentImportRow {
  id: string;
  /** 1-based row number in the original sheet, so an error points the teacher at Excel. */
  rowNumber: number;
  status: StudentImportRowStatus;
  firstName: string | null;
  lastName: string | null;
  firstNameAr: string | null;
  lastNameAr: string | null;
  gradeLevel: string | null;
  phoneNumber: string | null;
  gender: string | null;
  externalCode: string | null;
  /** The name was generated to fill the missing script — flagged for checking. */
  nameEnTransliterated: boolean;
  nameArTransliterated: boolean;
  /** A leading zero was restored on a phone Excel had stored as a number. */
  phoneRepaired: boolean;
  errorMessage: string | null;
  createdStudentId: string | null;
}

export interface StudentImportCounts {
  total: number;
  ready: number;
  invalid: number;
  duplicate: number;
  created: number;
  failed: number;
  skipped: number;
}

export interface StudentImportBatch {
  id: string;
  fileName: string;
  status: 'Draft' | 'Committing' | 'Committed' | 'Discarded';
  counts: StudentImportCounts;
  /** Columns we did not recognise, so nothing looks silently imported. */
  unmappedHeaders: string[];
  rows: StudentImportRow[];
  createdAtUtc: string;
  committedAtUtc: string | null;
  alreadyUploaded: boolean;
}

export interface RevenuePoint {
  date: string; // yyyy-MM-dd (UTC day)
  cash: number;
  online: number;
}

export interface MonthlyRevenuePoint {
  year: number;
  month: number; // 1-12
  cash: number;
  online: number;
}

export interface CourseEnrollment {
  courseId: string;
  courseTitle: string;
  activeStudents: number;
}

export interface TeacherStatistics {
  revenueToday: number;
  revenueYesterday: number;
  revenueThisMonth: number;
  revenueLastMonth: number;
  attendanceRate30d: number;
  activeGroups: number;
  newStudents30d: number;
  dailyRevenue: RevenuePoint[];
  monthlyRevenue: MonthlyRevenuePoint[];
  studentsPerCourse: CourseEnrollment[];
  /** False for assistant accounts: the revenue figures are zero and both series are empty. */
  revenueVisible: boolean;
}

/** A helper login the center owner created: a Teacher that cannot see revenue or manage assistants. */
export interface AssistantAccount {
  id: string;
  firstName: string;
  lastName: string;
  firstNameAr: string | null;
  lastNameAr: string | null;
  fullName: string;
  fullNameAr: string | null;
  email: string;
  phoneNumber: string | null;
  isActive: boolean;
  /** Still on the owner-set temporary password (never signed in, or password was reset). */
  mustChangePassword: boolean;
  lastLoginAtUtc: string | null;
  createdAtUtc: string;
}

/** RFC 9457 ProblemDetails as returned by the API's global exception handler. */
export interface ApiProblem {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

// --- Phase 2: parents, subjects, courses, groups ---

export interface Parent {
  id: string;
  fullName: string;
  firstName: string;
  lastName: string;
  phoneNumber: string | null;
  email: string | null;
  preferredContactMethod: string | null;
  notes: string | null;
}

export type RelationshipType = 'Father' | 'Mother' | 'Guardian' | 'Other';

export interface Child {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  relationshipType: RelationshipType;
  isPrimaryContact: boolean;
}

export interface Subject {
  id: string;
  name: string;
  description: string | null;
}

export interface Course {
  id: string;
  subjectId: string;
  subjectName: string;
  title: string;
  description: string | null;
  gradeLevel: string | null;
  isActive: boolean;
  groupCount: number;
}

export interface Group {
  id: string;
  courseId: string;
  courseTitle: string;
  name: string;
  capacity: number | null;
  scheduleSummary: string | null;
  isActive: boolean;
  activeStudentCount: number;
}

export type GroupStudentStatus = 'Active' | 'Dropped' | 'Completed';

export interface GroupStudent {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  status: GroupStudentStatus;
  enrolledAtUtc: string;
}

export interface EnrollStudentsResult {
  enrolledCount: number;
  skippedCount: number;
}

// --- Phase 3: lessons (protected content) + attendance ---

export type LessonResourceType = 'Video' | 'Pdf' | 'Document' | 'Image' | 'Link' | 'Other';

export interface LessonResource {
  id: string;
  resourceType: LessonResourceType;
  fileName: string;
  contentType: string | null;
  fileSizeBytes: number | null;
  externalUrl: string | null;
  sortOrder: number;
  /** Office document that was rendered to PDF server-side; view it in the pdf.js viewer. */
  pdfPreview: boolean;
  /** Student portal only: the caller's own watch progress (videos that were started). */
  watch?: ResourceWatch | null;
  /** Videos only: viewing-sitting budget per student. Null = unlimited. */
  maxViews?: number | null;
}

/** One student's accumulated watch state for one video. */
export interface ResourceWatch {
  resourceId: string;
  watchedSeconds: number;
  durationSeconds: number;
  lastPositionSeconds: number;
  completed: boolean;
  viewsUsed: number;
}

/** A played interval of a video, in seconds from its start. */
export interface WatchRange {
  start: number;
  end: number;
}

export interface ReportWatchProgress {
  durationSeconds: number;
  positionSeconds: number;
  ranges: WatchRange[];
}

export interface StudentWatch {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  watchedSeconds: number;
  watchedPercent: number;
  completedAtUtc: string | null;
  lastWatchedAtUtc: string | null;
  viewsUsed: number;
}

export interface ResourceWatchReport {
  resourceId: string;
  fileName: string;
  durationSeconds: number;
  students: StudentWatch[];
  maxViews: number | null;
}

export interface LessonWatchReport {
  lessonId: string;
  resources: ResourceWatchReport[];
}

/** One video of a lesson, as one student has watched it. */
export interface StudentVideoWatch {
  resourceId: string;
  fileName: string;
  durationSeconds: number;
  watchedSeconds: number;
  watchedPercent: number;
  completedAtUtc: string | null;
  lastWatchedAtUtc: string | null;
  viewsUsed: number;
  maxViews: number | null;
}

/** A lesson delivered to the student, with their progress on each of its videos. */
export interface StudentLessonWatch {
  lessonId: string;
  lessonTitle: string;
  courseTitle: string;
  groupName: string | null;
  lessonDateUtc: string | null;
  videos: StudentVideoWatch[];
}

/** One student's progress on every published video delivered to them, newest lesson first. */
export interface StudentWatchReport {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  videoCount: number;
  completedCount: number;
  lessons: StudentLessonWatch[];
}

export interface LessonListItem {
  id: string;
  courseId: string;
  courseTitle: string;
  groupId: string | null;
  groupName: string | null;
  title: string;
  topic: string | null;
  lessonDateUtc: string | null;
  isPublished: boolean;
  resourceCount: number;
  sessions?: LessonSession[];
  /** Student portal only: an earlier lesson's quiz has not been passed yet. */
  isLocked?: boolean;
  lockedByExamTitle?: string | null;
  /** Student portal only: video watch progress for the lesson card. */
  videoCount?: number;
  watchedVideoCount?: number;
  /** Student portal only: why the lesson is locked and which earlier lesson holds the
   *  gate. 'Payment' means paying the fees unlocks it; 'Purchase' means the lesson is sold on
   *  its own and the student enrolls in it (store page). */
  lockKind?: 'Quiz' | 'Videos' | 'Payment' | 'Purchase' | null;
  lockedByLessonId?: string | null;
  lockedByLessonTitle?: string | null;
  /** Cover image: a signed per-user URL (API-relative). Null = draw a generated cover. */
  hasPoster?: boolean;
  posterUrl?: string | null;
  /** Student portal only: created within the last week ("new" ribbon). */
  isNew?: boolean;
  /** Student portal only: enrolled in this lesson on their own, until when (null = for good). */
  isOwned?: boolean;
  accessExpiresAtUtc?: string | null;
  /** Price of enrolling in the lesson alone; null when it is not sold separately. */
  price?: number | null;
}

/** How students get into a lesson: its groups, its groups plus buyers, or buyers only. */
export type LessonAccessMode = 'Groups' | 'GroupsOrPurchase' | 'PurchaseOnly';
export type LessonEnrollmentSource = 'Online' | 'Code' | 'Staff';

export interface LessonBuyer {
  enrollmentId: string;
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  studentCode: string | null;
  source: LessonEnrollmentSource;
  amountPaid: number | null;
  enrolledAtUtc: string;
  expiresAtUtc: string | null;
  revokedAtUtc: string | null;
  isActive: boolean;
  isOnlineOnly: boolean;
}

/** Staff: one lesson sold as a course of its own. */
export interface LessonSales {
  lessonId: string;
  accessMode: LessonAccessMode;
  /** What center students pay. */
  price: number | null;
  /** What online-only students pay instead; null = the same price. */
  onlinePrice: number | null;
  accessDays: number | null;
  currencyCode: string;
  canSellOnline: boolean;
  activeCount: number;
  revenue: number;
  codesTotal: number;
  codesRedeemed: number;
  buyers: LessonBuyer[];
}

/** A printed single-use unlock code ("ABCDE-FGHJK"). */
export interface LessonCode {
  id: string;
  code: string;
  label: string | null;
  createdAtUtc: string;
  redeemedAtUtc: string | null;
  redeemedByName: string | null;
  redeemedByNameAr: string | null;
}

/** Student store: a lesson on sale. */
export interface LessonOffer {
  lessonId: string;
  title: string;
  topic: string | null;
  description: string | null;
  courseTitle: string;
  lessonDateUtc: string | null;
  price: number;
  currencyCode: string;
  accessDays: number | null;
  videoCount: number;
  fileCount: number;
  hasPoster: boolean;
  posterUrl: string | null;
  inMyCourses: boolean;
  isOwned: boolean;
  accessExpiresAtUtc: string | null;
  canPayOnline: boolean;
}

export interface RedeemLessonCodeResult {
  lessonId: string;
  lessonTitle: string;
  accessExpiresAtUtc: string | null;
}

export interface LessonSession {
  id: string;
  groupId: string;
  groupName: string;
  sessionDateUtc: string | null;
}

export interface Lesson extends Omit<LessonListItem, 'resourceCount'> {
  description: string | null;
  summary: string | null;
  resources: LessonResource[];
}

export interface ResourceAccess {
  resourceId: string;
  resourceType: LessonResourceType;
  streamUrl: string;
  expiresInSeconds: number;
  /** A saved live-lesson recording: streamUrl is an absolute, signed HLS manifest URL at the
   *  streaming provider rather than a path on our API. */
  hls?: boolean;
}

export type AttendanceStatus = 'Present' | 'Absent' | 'Late' | 'Excused';
/** 'Online' = followed the lesson's live broadcast long enough to count as present. */
export type CheckinMethod = 'Manual' | 'Qr' | 'ExternalCode' | 'Online';

/** A group sheet (groupId set, optionally for a lesson) or a lesson sheet (no group): the lesson's
 *  own sheet, seating its group members and the students who enrolled in it. */
export interface AttendanceSession {
  id: string;
  groupId: string | null;
  groupName: string | null;
  courseTitle: string;
  sessionDateUtc: string;
  notes: string | null;
  presentCount: number;
  totalMarked: number;
  /** Null while the lesson is running: unmarked students are not absent yet. */
  endedAtUtc?: string | null;
  lessonId?: string | null;
  lessonTitle?: string | null;
}

export interface SessionRosterEntry {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  status: AttendanceStatus | null;
  note: string | null;
  method: CheckinMethod | null;
  /** Why they are on the sheet: their group (null when in none of the lesson's groups) and
   *  whether they enrolled in the lesson on their own. */
  groupName?: string | null;
  enrolledInLesson?: boolean;
}

export interface SessionDetail {
  session: AttendanceSession;
  roster: SessionRosterEntry[];
  whatsAppContacts?: WhatsAppContact[] | null;
}

export interface QrSessionCheckinResult {
  isValid: boolean;
  reason: string | null;
  studentId: string | null;
  studentName: string | null;
  studentNameAr: string | null;
  marked: boolean;
}

export interface StudentAttendanceSummary {
  totalSessions: number;
  present: number;
  absent: number;
  late: number;
  excused: number;
  attendanceRate: number;
}

// --- Phase 4: assignments & exams ---

export type AssessmentStatus = 'Draft' | 'Published' | 'Closed';
/**
 * Ordering: rearrange shuffled items. Labeling: name the numbered pins on the question's first
 * image (map, diagram). Drawing: sketch the answer; the teacher grades it.
 */
export type QuestionType = 'Mcq' | 'TrueFalse' | 'ShortAnswer' | 'Essay' | 'Ordering' | 'Labeling' | 'Drawing';
export type AttemptStatus = 'InProgress' | 'Submitted' | 'Graded';
export type SubmissionStatus = 'Submitted' | 'Late';

export interface AssignmentListItem {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  dueDateUtc: string | null;
  maxScore: number;
  status: AssessmentStatus;
  submittedCount: number;
  gradedCount: number;
}

export interface Assignment {
  id: string;
  courseId: string;
  courseTitle: string;
  groupId: string | null;
  groupName: string | null;
  title: string;
  instructions: string | null;
  dueDateUtc: string | null;
  maxScore: number;
  status: AssessmentStatus;
  /** The mastery-map topic the whole score counts toward. */
  topicId: string | null;
  topicName: string | null;
}

export interface SubmissionRosterEntry {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  submissionId: string | null;
  submittedAtUtc: string | null;
  status: SubmissionStatus | null;
  textAnswer: string | null;
  score: number | null;
  feedback: string | null;
  /** Photos handed in with the answer; empty until the student has submitted. */
  answerPhotos: AnswerPhoto[];
}

export interface ExamOption {
  id: string;
  optionText: string;
  isCorrect: boolean;
  sortOrder: number;
  /** Labeling pins: position on the first image, in percent of its width / height. */
  pinX: number | null;
  pinY: number | null;
}

export interface ExamQuestion {
  id: string;
  questionType: QuestionType;
  questionText: string;
  points: number;
  sortOrder: number;
  correctAnswer: string | null;
  explanation: string | null;
  options: ExamOption[];
  images: QuestionImageInfo[];
  /** Labeling: students type each pin's name instead of picking from the word bank. */
  typedLabels: boolean;
  /** The mastery-map topic this question counts toward. */
  topicId: string | null;
  topicName: string | null;
}

export interface Exam {
  id: string;
  courseId: string;
  courseTitle: string;
  groupId: string | null;
  groupName: string | null;
  title: string;
  description: string | null;
  durationMinutes: number;
  availableFromUtc: string | null;
  availableToUtc: string | null;
  status: AssessmentStatus;
  maxScore: number;
  questions: ExamQuestion[];
  /** Set when this exam is a lesson's quiz: later lessons stay locked until passPercent is reached. */
  lessonId: string | null;
  lessonTitle: string | null;
  passPercent: number;
}

export interface ExamListItem {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  availableFromUtc: string | null;
  availableToUtc: string | null;
  status: AssessmentStatus;
  questionCount: number;
  maxScore: number;
  attemptCount: number;
  lessonTitle: string | null;
}

/** Who produced an answer's current score. */
export type GradeSource = 'Auto' | 'Ai' | 'Teacher';

/** Outcome of an exam-wide AI grading pass. */
export interface AiGradingResult {
  attemptsProcessed: number;
  answersGraded: number;
  answersSkipped: number;
  attemptsFailed: number;
  /** Set when the pass stopped early (spent AI quota); the counts cover what ran. */
  error: string | null;
}

export interface AttemptSummary {
  attemptId: string;
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  startedAtUtc: string;
  submittedAtUtc: string | null;
  status: AttemptStatus;
  totalScore: number | null;
  /** Answers scored by the AI that the teacher has not confirmed or changed yet. */
  aiGradesAwaitingReview: number;
}

export interface QuestionStat {
  questionId: string;
  questionText: string;
  questionType: QuestionType;
  answered: number;
  correct: number;
  /** Essay question carrying a model answer, i.e. one the AI can grade. */
  hasModelAnswer: boolean;
}

export interface ExamResults {
  examId: string;
  title: string;
  maxScore: number;
  attemptCount: number;
  submittedCount: number;
  averageScore: number | null;
  highestScore: number | null;
  attempts: AttemptSummary[];
  questionStats: QuestionStat[];
}

export interface AnswerReview {
  questionId: string;
  questionType: QuestionType;
  questionText: string;
  points: number;
  answerText: string | null;
  selectedOptionId: string | null;
  selectedOptionText: string | null;
  isCorrect: boolean | null;
  awardedPoints: number | null;
  teacherComment: string | null;
  correctAnswer: string | null;
  images: QuestionImageInfo[];
  /** Who produced the score; 'Ai' means it still awaits the teacher's review. */
  gradedBy: GradeSource | null;
  aiSuggestedPoints: number | null;
  aiFeedback: string | null;
  /** Drawing: the sketch scene JSON. (Ordering / Labeling arrive pre-marked in keyOptions.) */
  answerData: string | null;
  keyOptions: ReviewOption[] | null;
  /** Photos the student attached to this answer (handwritten working, a drawing on paper). */
  answerPhotos: AnswerPhoto[] | null;
  /** The student's own review only: a question they left unanswered, listed with its key. */
  unanswered?: boolean;
}

/** One line of an Ordering / Labeling answer key, marked against the student's answer. */
export interface ReviewOption {
  id: string;
  /** Ordering: the item that belongs at this position. Labeling: the pin's name. */
  optionText: string;
  sortOrder: number;
  pinX: number | null;
  pinY: number | null;
  /** What the student put at this position / called this pin. */
  given: string | null;
  givenCorrect: boolean;
}

export interface AttemptReview {
  summary: AttemptSummary;
  answers: AnswerReview[];
}

export interface PortalAccount {
  studentId: string;
  email: string;
  hasAccount: boolean;
}

// --- Phase 5: portals ---

export interface StudentDashboard {
  studentName: string;
  studentNameAr: string | null;
  pendingAssignments: number;
  upcomingExams: number;
  publishedLessons: number;
  averageGradePercent: number | null;
  attendance: StudentAttendanceSummary;
  outstandingBalance: number;
  currencyCode: string;
  canPayOnline: boolean;
  /** The lesson to put front and centre: newest with unwatched videos, else newest open. */
  continueLesson?: LessonListItem | null;
}

export type MyAssignmentStatus = 'Missing' | 'Submitted' | 'Late' | 'Graded';

export interface MyAssignment {
  id: string;
  title: string;
  courseTitle: string;
  instructions: string | null;
  dueDateUtc: string | null;
  maxScore: number;
  myStatus: MyAssignmentStatus;
  score: number | null;
  feedback: string | null;
  myAnswer: string | null;
  /** Photos attached to the answer — including ones uploaded but not submitted yet. */
  myPhotos: AnswerPhoto[];
}

export type MyExamStatus = 'NotStarted' | 'InProgress' | 'TimedOut' | 'Submitted' | 'Graded';

export interface MyExam {
  id: string;
  title: string;
  courseTitle: string;
  durationMinutes: number;
  availableFromUtc: string | null;
  availableToUtc: string | null;
  questionCount: number;
  maxScore: number;
  myStatus: MyExamStatus;
  totalScore: number | null;
  lessonTitle: string | null;
  passPercent: number;
  passed: boolean | null;
  canRetake: boolean;
  canReview: boolean;
  /** Lesson quizzes only: the quiz stays closed until the lesson's videos are watched. */
  lessonId: string | null;
  requiresVideoWatch: boolean;
  /** Set while the exam's still-open window is the only thing holding the answer review back. */
  reviewOpensAtUtc: string | null;
}

export interface TakeOption {
  id: string;
  optionText: string;
}

export interface TakePin {
  id: string;
  number: number;
  x: number;
  y: number;
}

export interface TakeQuestion {
  id: string;
  questionType: QuestionType;
  questionText: string;
  points: number;
  sortOrder: number;
  /** MCQ choices, or an Ordering question's items (already shuffled). */
  options: TakeOption[];
  images: QuestionImageInfo[];
  /** Labeling: numbered spots on the first image, and the shuffled names to pick from. */
  pins: TakePin[] | null;
  wordBank: string[] | null;
  typedLabels: boolean;
  /** Photos already attached to this answer in the attempt (they survive a reload). */
  answerPhotos: AnswerPhoto[] | null;
}

/** One submitted answer; each question type fills the fields it uses. */
export interface SubmitAnswer {
  questionId: string;
  answerText: string | null;
  selectedOptionId: string | null;
  orderedOptionIds?: string[] | null;
  pinLabels?: Record<string, string> | null;
  sketch?: string | null;
}

export interface Attempt {
  attemptId: string;
  examId: string;
  examTitle: string;
  durationMinutes: number;
  startedAtUtc: string;
  deadlineUtc: string;
  questions: TakeQuestion[];
}

export interface AttemptResult {
  attemptId: string;
  status: AttemptStatus;
  totalScore: number | null;
  maxScore: number;
  pendingManualGrading: boolean;
}

export interface GradeEntry {
  sourceType: 'Assignment' | 'Exam';
  sourceId: string;
  title: string;
  dateUtc: string | null;
  score: number | null;
  maxScore: number;
}

export interface StudentGradeSummary {
  studentId: string;
  studentName: string;
  assignmentsGraded: number;
  examsGraded: number;
  averagePercent: number | null;
  entries: GradeEntry[];
}

export interface ChildOverview {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  attendance: StudentAttendanceSummary;
  missingAssignments: number;
  averageGradePercent: number | null;
  latestGrades: GradeEntry[];
  overduePayments: number;
  outstandingBalance: number;
  canPayOnline: boolean;
}

// --- Online payments (payer-facing) ---

export interface PayableContext {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  outstandingBalance: number;
  currencyCode: string;
  canPayOnline: boolean;
}

/** One way to pay: a gateway's hosted page, or a cash code for a kiosk. */
export type PaymentChannel = 'Paymob' | 'Kashier' | 'Kiosk';

export interface PaymentOption {
  channel: PaymentChannel;
  methods: ('Card' | 'Wallet' | 'InstaPay' | 'Meeza' | 'Kiosk')[];
}

/** A kiosk code the family already holds for the same purchase and has not paid yet. */
export interface OpenKioskPayment {
  reference: string;
  code: string;
  amount: number;
  currencyCode: string;
  expiresAtUtc: string;
}

export interface PayerPaymentOptions {
  options: PaymentOption[];
  openKioskPayment: OpenKioskPayment | null;
}

/** What the payer picked. The amount is always computed by the server. */
export interface PaymentChoice {
  consentAcknowledged: boolean;
  channel: PaymentChannel;
  /** Kiosk only: the code is issued against a mobile number. */
  mobileNumber: string | null;
}

export interface PaymentInitiation {
  reference: string;
  /** Null for a kiosk code: the status page shows it. */
  checkoutUrl: string | null;
  amount: number;
  currencyCode: string;
  status: string;
  expiresAtUtc: string | null;
}

export interface PaymentStatusInfo {
  reference: string;
  status: string;
  amount: number;
  currencyCode: string;
  paidAtUtc: string | null;
  /** Set when the payment enrolled the student in one lesson. */
  lessonId?: string | null;
  kioskCode?: string | null;
  kioskCodeExpiresAtUtc?: string | null;
}

/** Payer-facing overview: live status + per-plan breakdown + recorded transactions. */
export interface PayerPayments {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  expectedTotal: number;
  paidTotal: number;
  outstandingBalance: number;
  status: 'Paid' | 'Partial' | 'Unpaid' | 'NoPlan';
  currencyCode: string;
  canPayOnline: boolean;
  subscriptions: SubscriptionStatusInfo[];
  transactions: PaymentTransactionInfo[];
}

// --- Online payments (center onboarding) ---

export type PaymobEnvironment = 'Test' | 'Live';

/** Masked view of one environment's Paymob config — never carries a raw secret (last-4 only). */
export interface PaymobAccountStatus {
  environment: PaymobEnvironment;
  configured: boolean;
  isEnabled: boolean;
  publicKey: string | null;
  secretKeyLast4: string | null;
  hmacSecretLast4: string | null;
  cardIntegrationId: number | null;
  walletIntegrationId: number | null;
  instaPayIntegrationId: number | null;
  meezaIntegrationId: number | null;
  webhookRouteToken: string | null;
  lastValidatedAtUtc: string | null;
  lastValidationResult: string | null;
}

export interface PaymobSettings {
  accounts: PaymobAccountStatus[];
}

/** Save/replace one environment's credentials. Secrets are write-only — never read back. */
export interface SavePaymobSettings {
  environment: PaymobEnvironment;
  publicKey: string;
  secretKey: string;
  hmacSecret: string;
  cardIntegrationId: number | null;
  walletIntegrationId: number | null;
  instaPayIntegrationId: number | null;
  meezaIntegrationId: number | null;
}

/** Masked view of one environment's Kashier config — never carries a raw key. */
export interface KashierAccountStatus {
  environment: PaymobEnvironment;
  configured: boolean;
  isEnabled: boolean;
  merchantId: string | null;
  secretKeyLast4: string | null;
  apiKeyLast4: string | null;
  cardEnabled: boolean;
  walletEnabled: boolean;
  kioskEnabled: boolean;
}

export interface KashierSettings {
  /** False while Kashier is switched off for the whole platform. */
  available: boolean;
  /** The address the center adds to its secret key's allow-list. */
  serverIpAddress: string | null;
  accounts: KashierAccountStatus[];
}

/** Null keys keep the stored ones. */
export interface SaveKashierSettings {
  environment: PaymobEnvironment;
  merchantId: string;
  secretKey: string | null;
  apiKey: string | null;
  cardEnabled: boolean;
  walletEnabled: boolean;
  kioskEnabled: boolean;
}

export interface ParentDashboard {
  parentName: string;
  children: ChildOverview[];
}

// --- Phase 6: payments, notifications, reports ---

export type BillingCycle = 'Monthly' | 'Quarterly' | 'OneTime' | 'PerSession';

export interface PaymentPlan {
  id: string;
  name: string;
  amount: number;
  currencyCode: string;
  billingCycle: BillingCycle;
  isAssigned: boolean;
}

export interface SubscriptionStatusInfo {
  subscriptionId: string;
  planName: string;
  planAmount: number;
  billingCycle: BillingCycle;
  startDateUtc: string;
  periodsElapsed: number;
  expected: number;
  paid: number;
  balance: number;
  status: 'Active' | 'Paused' | 'Ended';
  endDateUtc: string | null;
}

export interface StudentPaymentStatus {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  expectedTotal: number;
  paidTotal: number;
  balance: number;
  status: 'Paid' | 'Partial' | 'Unpaid' | 'NoPlan';
  subscriptions: SubscriptionStatusInfo[];
}

export interface PaymentTransactionInfo {
  id: string;
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  amount: number;
  currencyCode: string;
  paymentDateUtc: string;
  paymentMethod: string | null;
  referenceNumber: string | null;
}

export type NotificationKind =
  | 'Announcement'
  | 'PaymentReminder'
  | 'HomeworkReminder'
  | 'AbsenceAlert'
  | 'GradePosted'
  | 'System'
  | 'PaymentReceipt'
  | 'StudentSignup'
  | 'ArenaResult'
  | 'LiveLesson'
  | 'LessonComment'
  | 'LessonCommentReaction'
  | 'ProgressReport';

export interface MyNotification {
  id: string;
  type: NotificationKind;
  title: string;
  message: string;
  createdAtUtc: string;
  isRead: boolean;
  /** What it points at: the lesson, for a live-lesson or discussion alert. */
  relatedEntityId: string | null;
}

export interface GroupReport {
  groupId: string;
  groupName: string;
  courseTitle: string;
  activeStudents: number;
  sessionCount: number;
  attendanceRate: number;
  homeworkCompletionRate: number;
  examAveragePercent: number | null;
}

// --- Phase 7: AI tools ---

export interface GeneratedExam {
  generationId: string;
  modelName: string;
  questions: {
    questionType: QuestionType;
    questionText: string;
    points: number;
    correctAnswer: string | null;
    explanation: string | null;
    options: { optionText: string; isCorrect: boolean }[];
  }[];
  rawText: string;
}

export interface GeneratedText {
  generationId: string;
  modelName: string;
  text: string;
}

export type AiGenerationKind = 'Exam' | 'Homework' | 'Summary' | 'ParentMessage' | 'Insight';

export interface AiHistoryItem {
  id: string;
  type: AiGenerationKind;
  outputText: string | null;
  modelName: string | null;
  status: 'Completed' | 'Failed';
  createdAtUtc: string;
}

// --- Question bank & document extraction ---

export type DocumentType = 'Pdf' | 'Docx' | 'Image' | 'Text';

export type DocumentProcessingStatus =
  | 'Uploaded' | 'Parsing' | 'Extracting' | 'Classifying' | 'Validating'
  | 'Embedding' | 'Deduplicating' | 'ReadyForReview' | 'Completed' | 'Failed';

export type BankQuestionType =
  | 'Mcq' | 'TrueFalse' | 'FillBlank' | 'ShortAnswer' | 'Essay'
  | 'Matching' | 'Ordering' | 'Programming' | 'Mathematical';

export type QuestionDifficulty = 'Easy' | 'Medium' | 'Hard';
export type BloomLevel = 'Remember' | 'Understand' | 'Apply' | 'Analyze' | 'Evaluate' | 'Create';
export type QuestionReviewStatus = 'PendingReview' | 'Approved' | 'Rejected';
export type QuestionSource = 'Manual' | 'Extracted';

export interface DocumentUpload {
  id: string;
  fileName: string;
  documentType: DocumentType;
  fileSizeBytes: number;
  status: DocumentProcessingStatus;
  statusDetail: string | null;
  extractedQuestionCount: number;
  subjectId: string | null;
  gradeLevel: string | null;
  createdAtUtc: string;
}

export interface DocumentProcessingUpdate {
  documentId: string;
  status: DocumentProcessingStatus;
  detail: string | null;
  extractedQuestionCount: number;
}

export interface QuestionChoiceInfo {
  id: string;
  choiceText: string;
  isCorrect: boolean;
  displayOrder: number;
}

/** A figure attached to a question; `url` is a short-lived tokened path relative to the API host. */
export interface QuestionImageInfo {
  id: string;
  caption: string | null;
  displayOrder: number;
  url: string;
}

/** A photo a student attached to an answer; `url` is a tokened stream path (see mediaUrl). */
export interface AnswerPhoto {
  id: string;
  url: string;
}

export interface QuestionSummary {
  id: string;
  questionText: string;
  questionType: BankQuestionType;
  difficulty: QuestionDifficulty;
  marks: number;
  reviewStatus: QuestionReviewStatus;
  subjectId: string;
  subjectName: string;
  topicName: string | null;
  tags: string[];
  imageCount: number;
}

export interface QuestionDetail {
  id: string;
  questionText: string;
  questionType: BankQuestionType;
  difficulty: QuestionDifficulty;
  marks: number;
  bloomLevel: BloomLevel | null;
  correctAnswer: string | null;
  explanation: string | null;
  estimatedTimeSeconds: number | null;
  reviewStatus: QuestionReviewStatus;
  source: QuestionSource;
  subjectId: string;
  subjectName: string;
  topicId: string | null;
  topicName: string | null;
  gradeLevel: string | null;
  documentUploadId: string | null;
  choices: QuestionChoiceInfo[];
  tags: string[];
  images: QuestionImageInfo[];
}

export interface QuestionSearchFilters {
  page: number;
  pageSize: number;
  subjectId?: string | null;
  questionType?: BankQuestionType | null;
  difficulty?: QuestionDifficulty | null;
  reviewStatus?: QuestionReviewStatus | null;
  search?: string | null;
}

export interface CreateQuestionChoicePayload {
  text: string;
  isCorrect: boolean;
}

export interface CreateQuestionPayload {
  subjectId: string;
  questionText: string;
  questionType: BankQuestionType;
  difficulty: QuestionDifficulty;
  marks: number;
  correctAnswer: string | null;
  explanation: string | null;
  estimatedTimeSeconds: number | null;
  bloomLevel: BloomLevel | null;
  gradeLevel: string | null;
  topicName: string | null;
  tags: string[];
  choices: CreateQuestionChoicePayload[];
}

export interface GenerateExamRequest {
  courseId: string;
  groupId: string | null;
  title: string;
  durationMinutes: number;
  subjectId: string;
  topicIds: string[] | null;
  totalQuestions: number | null;
  easyCount: number | null;
  mediumCount: number | null;
  hardCount: number | null;
}

// --- Chat (teacher ↔ student/parent messaging) ---

export type ConversationParticipantType = 'Student' | 'Parent';

export interface ConversationListItem {
  id: string;
  participantType: ConversationParticipantType;
  participantUserId: string;
  studentId: string | null;
  parentId: string | null;
  participantName: string;
  participantNameAr: string | null;
  lastMessageAtUtc: string;
  lastMessagePreview: string | null;
  unreadCount: number;
}

export interface Conversation {
  id: string;
  participantType: ConversationParticipantType;
  participantUserId: string;
  studentId: string | null;
  parentId: string | null;
  participantName: string;
  participantNameAr: string | null;
  unreadCount: number;
}

export interface ChatMessage {
  id: string;
  conversationId: string;
  senderUserId: string;
  sentByStaff: boolean;
  senderName: string;
  senderNameAr: string | null;
  body: string;
  sentAtUtc: string;
}

// --- Lesson comments ---

export interface LessonCommentReactor {
  userId: string;
  name: string;
  nameAr: string | null;
}

export interface LessonCommentReactionSummary {
  emoji: string;
  count: number;
  reactedByMe: boolean;
  reactedBy: LessonCommentReactor[];
}

export interface LessonComment {
  id: string;
  lessonId: string;
  parentCommentId: string | null;
  authorUserId: string;
  authorName: string;
  authorNameAr: string | null;
  authorIsStaff: boolean;
  body: string;
  createdAtUtc: string;
  reactions: LessonCommentReactionSummary[];
  canDelete: boolean;
}

/** The thread plus its lock state: closed hides the composer for students; canClose marks staff. */
export interface LessonCommentThread {
  isClosed: boolean;
  canClose: boolean;
  comments: LessonComment[];
}
