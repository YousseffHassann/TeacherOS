using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Academics;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Ai.Assistant;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Auth;
using TeacherOS.Application.Billing;
using TeacherOS.Application.Common;
using TeacherOS.Application.Dashboard;
using TeacherOS.Application.Knowledge;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Mastery;
using TeacherOS.Application.Messaging;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.Parents;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Practice;
using TeacherOS.Application.Portal;
using TeacherOS.Application.QuestionBank;
using TeacherOS.Application.Reports;
using TeacherOS.Application.Students;
using TeacherOS.Application.Tenancy;

namespace TeacherOS.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAssistantAccountService, AssistantAccountService>();
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<IStudentRegistrationService, StudentRegistrationService>();
        services.AddScoped<IStudentQrCodeService, StudentQrCodeService>();
        services.AddScoped<IParentService, ParentService>();
        services.AddScoped<ITeacherDashboardService, TeacherDashboardService>();
        services.AddScoped<ITeacherStatisticsService, TeacherStatisticsService>();
        services.AddScoped<ISubjectService, SubjectService>();
        services.AddScoped<ICourseService, CourseService>();
        services.AddScoped<IGroupService, GroupService>();
        services.AddScoped<ILessonService, LessonService>();
        services.AddScoped<ILessonResourceService, LessonResourceService>();
        services.AddScoped<ILessonPosterService, LessonPosterService>();
        services.AddScoped<ISignedImageUrls, SignedImageUrls>();
        services.AddScoped<ILessonGateService, LessonGateService>();
        services.AddScoped<ILessonEntitlements, LessonEntitlements>();
        services.AddScoped<ILessonStoreService, LessonStoreService>();
        services.AddScoped<ILessonSalesService, LessonSalesService>();
        services.AddScoped<ILessonWatchService, LessonWatchService>();
        services.AddScoped<ILessonAccessService, LessonAccessService>();
        services.AddScoped<ILiveSessionService, LiveSessionService>();
        services.AddScoped<ILessonCommentService, LessonCommentService>();
        services.AddScoped<IChatService, ChatService>();
        // Replaced by the SignalR implementation in the API host; no-op elsewhere.
        services.AddScoped<IChatRealtimeNotifier, NullChatRealtimeNotifier>();
        // Replaced by Web Push in the infrastructure layer; no-op elsewhere.
        services.AddScoped<IChatPushNotifier, NullChatPushNotifier>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IAssignmentService, AssignmentService>();
        services.AddScoped<IExamService, ExamService>();
        services.AddScoped<IExamAttemptService, ExamAttemptService>();
        services.AddScoped<IEssayGradingService, EssayGradingService>();
        services.AddScoped<IGradeService, GradeService>();
        services.AddScoped<IStudentPortalService, StudentPortalService>();
        services.AddScoped<IStudentPortalQueries, StudentPortalQueries>();
        services.AddScoped<IParentPortalService, ParentPortalService>();
        services.AddScoped<IParentPortalQueries, ParentPortalQueries>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IPaymobConfigService, PaymobConfigService>();
        services.AddScoped<IKashierConfigService, KashierConfigService>();
        services.AddScoped<IOnlinePaymentOptions, OnlinePaymentOptions>();
        services.AddScoped<IOnlinePaymentService, OnlinePaymentService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IPushSubscriptionService, PushSubscriptionService>();
        services.AddScoped<AppBadgeCounter>();
        services.AddScoped<WhatsAppContactsBuilder>();
        services.AddScoped<IWhatsAppSettingsService, WhatsAppSettingsService>();
        services.AddScoped<INotificationDispatcher, InAppNotificationDispatcher>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ITenantAdminService, TenantAdminService>();
        services.AddScoped<ICenterBrandingService, CenterBrandingService>();
        services.AddScoped<IPlatformBillingService, PlatformBillingService>();
        services.AddScoped<IAiToolsService, AiToolsService>();
        services.AddScoped<IArenaService, ArenaService>();
        services.AddScoped<IXpService, XpService>();
        services.AddScoped<ChallengeService>();
        services.AddScoped<ITopicService, TopicService>();
        services.AddScoped<IMasteryService, MasteryService>();
        services.AddScoped<IParentReportService, ParentReportService>();
        services.AddScoped<IExamForecastService, ExamForecastService>();
        services.AddScoped<IChildProgressService, ChildProgressService>();
        services.AddScoped<ITopicAdminService, TopicAdminService>();
        services.AddScoped<IRematchService, RematchService>();
        // Live-game push seam; the API replaces this with the SignalR implementation.
        services.AddScoped<IArenaRealtimeNotifier, NullArenaRealtimeNotifier>();
        services.AddScoped<IStudentImportService, StudentImportService>();
        services.AddScoped<INameTransliterator, NameTransliterator>();
        services.AddScoped<IKnowledgeBaseService, KnowledgeBaseService>();
        services.AddScoped<IKnowledgeAskService, KnowledgeAskService>();
        services.AddScoped<IAssistantService, AssistantService>();
        // Replaced by the SignalR implementation in the API host; no-op elsewhere.
        services.AddScoped<IAssistantProgressNotifier, NullAssistantProgressNotifier>();
        // Assistant tool catalog — every IAssistantTool here becomes callable from the chat.
        services.AddScoped<IAssistantTool, ListSubjectsTool>();
        services.AddScoped<IAssistantTool, CreateSubjectTool>();
        services.AddScoped<IAssistantTool, ListCoursesTool>();
        services.AddScoped<IAssistantTool, CreateCourseTool>();
        services.AddScoped<IAssistantTool, ListGroupsTool>();
        services.AddScoped<IAssistantTool, CreateGroupTool>();
        services.AddScoped<IAssistantTool, CreateLessonTool>();
        services.AddScoped<IAssistantTool, SearchStudentsTool>();
        services.AddScoped<IAssistantTool, CreateStudentTool>();
        services.AddScoped<IAssistantTool, EnrollStudentsTool>();
        services.AddScoped<IAssistantTool, GetStudentImportTool>();
        services.AddScoped<IAssistantTool, CommitStudentImportTool>();
        services.AddScoped<IAssistantTool, GenerateExamDraftTool>();
        services.AddScoped<IAssistantTool, CreateAssignmentDraftTool>();
        services.AddScoped<IAssistantTool, SendAnnouncementTool>();
        services.AddScoped<IAssistantTool, RecordPaymentTool>();
        services.AddScoped<IAssistantTool, GetStudentPaymentStatusTool>();
        services.AddScoped<IAssistantTool, ListOverduePaymentsTool>();
        services.AddScoped<IAssistantTool, GetDashboardStatisticsTool>();
        // Extraction and classification both use the keyed question-bank completion provider
        // (e.g. Gemini), registered in Infrastructure; it falls back to the shared provider when
        // the dedicated section is absent. Keeping the whole document pipeline on one dedicated
        // provider is what stops a large upload from draining the chat/voice/RAG token budget.
        services.AddScoped<IQuestionExtractionService>(sp =>
            new QuestionExtractionService(
                sp.GetRequiredKeyedService<IAiCompletionProvider>(AiProviderKeys.QuestionBank)));
        services.AddScoped<IQuestionClassificationService>(sp =>
            new QuestionClassificationService(
                sp.GetRequiredKeyedService<IAiCompletionProvider>(AiProviderKeys.QuestionBank)));
        services.AddScoped<IQuestionValidationService, QuestionValidationService>();
        services.AddScoped<IQuestionSemanticService, QuestionSemanticService>();
        services.AddScoped<IQuestionBankService, QuestionBankService>();
        services.AddScoped<QuestionImageFileCleaner>();
        services.AddScoped<AnswerPhotoStore>();
        services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();
        services.AddScoped<IExamGenerationService, ExamGenerationService>();

        return services;
    }
}
