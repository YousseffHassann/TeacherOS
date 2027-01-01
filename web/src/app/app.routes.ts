import { Routes } from '@angular/router';
import { authGuard, guestGuard, inboxGuard, roleGuard } from './core/guards';

const TEACHING_STAFF = ['Teacher', 'CenterAdmin', 'PlatformAdmin'];

export const routes: Routes = [
  {
    // Public front page. Signed-in users never see it: the guest guard sends them to
    // their own home (dashboard / portal / family) exactly as it does on /login.
    path: '',
    pathMatch: 'full',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/marketing/landing-page').then((m) => m.LandingPage),
  },
  {
    // The same page, reachable while signed in — for showing it to a colleague or a
    // prospect from your own account without logging out.
    path: 'welcome',
    loadComponent: () => import('./features/marketing/landing-page').then((m) => m.LandingPage),
  },
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login').then((m) => m.LoginPage),
  },
  {
    path: 'register',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/register').then((m) => m.RegisterPage),
  },
  {
    path: 'forgot-password',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/forgot-password').then((m) => m.ForgotPasswordPage),
  },
  {
    path: 'reset-password',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/reset-password').then((m) => m.ResetPasswordPage),
  },
  {
    // Public student signup via a teacher's registration link. Deliberately unguarded:
    // the link token is the only credential, and a signed-in teacher may preview it.
    path: 'join/:token',
    loadComponent: () => import('./features/auth/student-signup').then((m) => m.StudentSignupPage),
  },
  {
    path: 'portal',
    canActivate: [authGuard, roleGuard],
    data: { roles: ['Student'] },
    loadComponent: () => import('./portal/portal-shell').then((m) => m.PortalShell),
    children: [
      { path: '', pathMatch: 'full', loadComponent: () => import('./portal/portal-home').then((m) => m.PortalHomePage) },
      { path: 'lessons', loadComponent: () => import('./portal/portal-lessons').then((m) => m.PortalLessonsPage) },
      { path: 'lessons/:id', loadComponent: () => import('./portal/portal-lessons').then((m) => m.PortalLessonViewPage) },
      { path: 'store', loadComponent: () => import('./portal/portal-store').then((m) => m.PortalStorePage) },
      { path: 'store/:id', loadComponent: () => import('./portal/portal-store').then((m) => m.PortalLessonOfferPage) },
      { path: 'assignments', loadComponent: () => import('./portal/portal-assignments').then((m) => m.PortalAssignmentsPage) },
      { path: 'exams', loadComponent: () => import('./portal/portal-exams').then((m) => m.PortalExamsPage) },
      { path: 'exams/:id/take', loadComponent: () => import('./portal/portal-exams').then((m) => m.PortalExamTakePage) },
      { path: 'exams/:id/review', loadComponent: () => import('./portal/portal-exams').then((m) => m.PortalExamReviewPage) },
      { path: 'grades', loadComponent: () => import('./portal/portal-grades').then((m) => m.PortalGradesPage) },
      { path: 'ask', loadComponent: () => import('./portal/portal-ask').then((m) => m.PortalAskPage) },
      // Muthabr Arena: join a live game, play it, and the XP league.
      { path: 'rematch', loadComponent: () => import('./portal/portal-rematch').then((m) => m.PortalRematchPage) },
      { path: 'rematch/:id', loadComponent: () => import('./portal/portal-rematch').then((m) => m.PortalRematchPlayPage) },
      { path: 'arena', loadComponent: () => import('./portal/portal-arena').then((m) => m.PortalArenaPage) },
      { path: 'arena/league/:groupId', loadComponent: () => import('./portal/portal-arena-league').then((m) => m.PortalArenaLeaguePage) },
      { path: 'arena/:id', loadComponent: () => import('./portal/portal-arena-play').then((m) => m.PortalArenaPlayPage) },
      { path: 'messages', loadComponent: () => import('./portal/portal-chat').then((m) => m.PortalChatPage) },
      { path: 'notifications', loadComponent: () => import('./features/notifications/notifications-page').then((m) => m.NotificationsPage) },
      { path: 'pay', loadComponent: () => import('./portal/pay').then((m) => m.PayPage) },
      { path: 'payments', loadComponent: () => import('./portal/portal-payments').then((m) => m.PortalPaymentsPage) },
      { path: 'my-pass', loadComponent: () => import('./portal/portal-qr').then((m) => m.PortalQrPage) },
      { path: 'settings', loadComponent: () => import('./features/auth/account-settings').then((m) => m.AccountSettingsPage) },
    ],
  },
  {
    path: 'family',
    canActivate: [authGuard, roleGuard],
    data: { roles: ['Parent'] },
    loadComponent: () => import('./portal/family-home').then((m) => m.FamilyShell),
    children: [
      { path: '', pathMatch: 'full', loadComponent: () => import('./portal/family-home').then((m) => m.FamilyHomePage) },
      { path: 'messages', loadComponent: () => import('./portal/portal-chat').then((m) => m.PortalChatPage) },
      { path: 'notifications', loadComponent: () => import('./features/notifications/notifications-page').then((m) => m.NotificationsPage) },
      { path: 'pay/:studentId', loadComponent: () => import('./portal/pay').then((m) => m.PayPage) },
      { path: 'payments/:studentId', loadComponent: () => import('./portal/portal-payments').then((m) => m.PortalPaymentsPage) },
      { path: 'settings', loadComponent: () => import('./features/auth/account-settings').then((m) => m.AccountSettingsPage) },
    ],
  },
  {
    // Where every gateway returns to, and where a kiosk code is shown — any authenticated payer.
    path: 'pay/return',
    canActivate: [authGuard],
    loadComponent: () => import('./portal/pay-return').then((m) => m.PayReturnPage),
  },
  {
    // Push-notification tap target: always redirects (to the role's own inbox), never renders.
    path: 'inbox',
    canActivate: [authGuard, inboxGuard],
    children: [],
  },
  {
    // Students/parents whose center's subscription expired (the API answers 402).
    path: 'blocked',
    canActivate: [authGuard],
    loadComponent: () => import('./features/billing/blocked-page').then((m) => m.BlockedPage),
  },
  {
    path: '',
    canActivate: [authGuard, roleGuard],
    data: { roles: TEACHING_STAFF },
    loadComponent: () => import('./layout/shell').then((m) => m.ShellLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.DashboardPage),
      },
      {
        path: 'students',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/student-list').then((m) => m.StudentListPage),
      },
      {
        path: 'students/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/student-form').then((m) => m.StudentFormPage),
      },
      {
        path: 'students/qr-cards',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/student-qr-cards').then((m) => m.StudentQrCardsPage),
      },
      {
        path: 'students/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/student-form').then((m) => m.StudentFormPage),
      },
      {
        path: 'students/:id/qr',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/students/student-qr').then((m) => m.StudentQrPage),
      },
      {
        path: 'students/:id/videos',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/student-video-progress').then((m) => m.StudentVideoProgressPage),
      },
      {
        path: 'registration',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/students/registration-links').then((m) => m.RegistrationLinksPage),
      },
      {
        path: 'checkin',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () =>
          import('./features/attendance/qr-checkin').then((m) => m.QrCheckinPage),
      },
      {
        path: 'parents',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/parents/parent-list').then((m) => m.ParentListPage),
      },
      {
        path: 'parents/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/parents/parent-form').then((m) => m.ParentFormPage),
      },
      {
        path: 'parents/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/parents/parent-form').then((m) => m.ParentFormPage),
      },
      {
        path: 'courses',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/courses/course-list').then((m) => m.CourseListPage),
      },
      {
        path: 'courses/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/courses/course-form').then((m) => m.CourseFormPage),
      },
      {
        path: 'courses/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/courses/course-form').then((m) => m.CourseFormPage),
      },
      {
        path: 'groups',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/groups/group-list').then((m) => m.GroupListPage),
      },
      {
        path: 'groups/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/groups/group-form').then((m) => m.GroupFormPage),
      },
      {
        path: 'groups/:id',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/groups/group-detail').then((m) => m.GroupDetailPage),
      },
      {
        // Classroom random picker; lives under the group so the roster is the pool.
        path: 'groups/:id/wheel',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/groups/group-wheel').then((m) => m.GroupWheelPage),
      },
      {
        // Group × topic heatmap built from every topic-tagged exam, assignment and Arena answer.
        path: 'groups/:id/mastery',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/mastery/group-mastery').then((m) => m.GroupMasteryPage),
      },
      {
        path: 'groups/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/groups/group-form').then((m) => m.GroupFormPage),
      },
      {
        path: 'lessons',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/lessons/lesson-list').then((m) => m.LessonListPage),
      },
      {
        path: 'lessons/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/lessons/lesson-form').then((m) => m.LessonFormPage),
      },
      {
        path: 'lessons/:id',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/lessons/lesson-detail').then((m) => m.LessonDetailPage),
      },
      {
        path: 'lessons/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/lessons/lesson-form').then((m) => m.LessonFormPage),
      },
      {
        path: 'attendance',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/attendance/session-list').then((m) => m.SessionListPage),
      },
      {
        path: 'attendance/:id',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/attendance/session-take').then((m) => m.SessionTakePage),
      },
      {
        path: 'payments',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/payments/payments-page').then((m) => m.PaymentsPage),
      },
      {
        // Online-payment onboarding — the center connects its OWN Paymob/Kashier account.
        // PlatformAdmin is excluded (it never touches a tenant's payment secrets).
        path: 'settings/payments',
        canActivate: [roleGuard],
        data: { roles: ['Teacher', 'CenterAdmin'] },
        loadComponent: () => import('./features/payments/online-payment-settings').then((m) => m.OnlinePaymentSettingsPage),
      },
      {
        // The center's own Muthabr subscription. PlatformAdmin manages centers in
        // /admin/centers instead; it has no subscription of its own.
        path: 'billing',
        canActivate: [roleGuard],
        data: { roles: ['Teacher', 'CenterAdmin'] },
        loadComponent: () => import('./features/billing/billing-page').then((m) => m.BillingPage),
      },
      {
        path: 'reports',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/reports/reports-page').then((m) => m.ReportsPage),
      },
      {
        path: 'announce',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/notifications/announce-page').then((m) => m.AnnouncePage),
      },
      {
        path: 'messages',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/messages/messages-page').then((m) => m.MessagesPage),
      },
      {
        // Per-user inbox; the shell's role guard is all it needs, like 'settings'.
        path: 'notifications',
        loadComponent: () => import('./features/notifications/notifications-page').then((m) => m.NotificationsPage),
      },
      {
        path: 'settings',
        loadComponent: () => import('./features/auth/account-settings').then((m) => m.AccountSettingsPage),
      },
      {
        // Owner-only: assistants carry the Teacher role, so the allow-list alone would admit
        // them; the API's CenterOwner policy is the real gate, this just avoids a 403 page.
        path: 'settings/assistants',
        canActivate: [roleGuard],
        data: { roles: ['Teacher', 'CenterAdmin'], denyRoles: ['Assistant'] },
        loadComponent: () =>
          import('./features/auth/assistant-accounts').then((m) => m.AssistantAccountsPage),
      },
      {
        path: 'admin/centers',
        canActivate: [roleGuard],
        data: { roles: ['PlatformAdmin'] },
        loadComponent: () => import('./features/admin/center-approvals').then((m) => m.CenterApprovalsPage),
      },
      {
        path: 'ai-tools',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/ai/ai-tools-page').then((m) => m.AiToolsPage),
      },
      {
        path: 'knowledge',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/knowledge/knowledge-page').then((m) => m.KnowledgePage),
      },
      {
        path: 'assistant',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/assistant/assistant-page').then((m) => m.AssistantPage),
      },
      {
        path: 'question-bank',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/question-bank/question-bank-page').then((m) => m.QuestionBankPage),
      },
      {
        // Rename, merge and delete the topics questions are tagged with (the mastery map's columns).
        path: 'topics',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/mastery/topics-page').then((m) => m.TopicsPage),
      },
      // Muthabr Arena: live in-class quiz games (build → host on the projector → results).
      {
        path: 'arena',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/arena/arena-list').then((m) => m.ArenaListPage),
      },
      {
        path: 'arena/challenges',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./gamification/challenges').then(m => m.Challenges),
      },
      {
        path: 'arena/:id',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/arena/arena-builder').then((m) => m.ArenaBuilderPage),
      },
      {
        path: 'arena/:id/host',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/arena/arena-host').then((m) => m.ArenaHostPage),
      },
      {
        path: 'arena/:id/results',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/arena/arena-results').then((m) => m.ArenaResultsPage),
      },
      {
        path: 'question-bank/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/question-bank/question-bank-form').then((m) => m.QuestionBankFormPage),
      },
      {
        path: 'question-bank/upload',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/question-bank/question-bank-upload').then((m) => m.QuestionBankUploadPage),
      },
      {
        path: 'question-bank/generate',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/question-bank/exam-generator').then((m) => m.ExamGeneratorPage),
      },
      {
        path: 'assignments',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/assignments/assignment-list').then((m) => m.AssignmentListPage),
      },
      {
        path: 'assignments/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/assignments/assignment-form').then((m) => m.AssignmentFormPage),
      },
      {
        path: 'assignments/:id',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/assignments/assignment-detail').then((m) => m.AssignmentDetailPage),
      },
      {
        path: 'assignments/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/assignments/assignment-form').then((m) => m.AssignmentFormPage),
      },
      {
        path: 'exams',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/exams/exam-list').then((m) => m.ExamListPage),
      },
      {
        path: 'exams/new',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/exams/exam-form').then((m) => m.ExamFormPage),
      },
      {
        path: 'exams/:id/edit',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/exams/exam-form').then((m) => m.ExamFormPage),
      },
      {
        path: 'exams/:id/results',
        canActivate: [roleGuard],
        data: { roles: TEACHING_STAFF },
        loadComponent: () => import('./features/exams/exam-results').then((m) => m.ExamResultsPage),
      },
    ],
  },
  // guestGuard on /login sends authenticated users to their role home.
  { path: '**', redirectTo: 'login' },
];
