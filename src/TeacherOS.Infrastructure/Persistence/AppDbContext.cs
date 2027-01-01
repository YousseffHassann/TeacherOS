using System.Reflection;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Ai;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Knowledge;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantProvider tenantProvider)
    : DbContext(options)
{
    private readonly ITenantProvider _tenantProvider = tenantProvider;

    // Referenced from query filter lambdas; EF re-binds them to the current
    // context instance per query, which makes the filters per-request dynamic.
    private Guid CurrentTenantId => _tenantProvider.TenantId ?? Guid.Empty;
    private bool BypassTenantScope => _tenantProvider.BypassTenantScope;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<PlatformPayment> PlatformPayments => Set<PlatformPayment>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<TeacherProfile> TeacherProfiles => Set<TeacherProfile>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Parent> Parents => Set<Parent>();
    public DbSet<StudentParent> StudentParents => Set<StudentParent>();
    public DbSet<ParentReport> ParentReports => Set<ParentReport>();
    public DbSet<StudentQrCode> StudentQrCodes => Set<StudentQrCode>();
    public DbSet<StudentRegistrationLink> StudentRegistrationLinks => Set<StudentRegistrationLink>();
    public DbSet<StudentCodeSequence> StudentCodeSequences => Set<StudentCodeSequence>();
    public DbSet<StudentImportBatch> StudentImportBatches => Set<StudentImportBatch>();
    public DbSet<StudentImportRow> StudentImportRows => Set<StudentImportRow>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupStudent> GroupStudents => Set<GroupStudent>();
    public DbSet<Lesson> Lessons => Set<Lesson>();
    public DbSet<LessonResource> LessonResources => Set<LessonResource>();
    public DbSet<LessonSession> LessonSessions => Set<LessonSession>();
    public DbSet<LessonEnrollment> LessonEnrollments => Set<LessonEnrollment>();
    public DbSet<LessonCode> LessonCodes => Set<LessonCode>();
    public DbSet<LessonResourceWatch> LessonResourceWatches => Set<LessonResourceWatch>();
    public DbSet<LessonComment> LessonComments => Set<LessonComment>();
    public DbSet<LessonCommentReaction> LessonCommentReactions => Set<LessonCommentReaction>();
    public DbSet<LiveSession> LiveSessions => Set<LiveSession>();
    public DbSet<LiveSessionViewer> LiveSessionViewers => Set<LiveSessionViewer>();
    public DbSet<LiveChannel> LiveChannels => Set<LiveChannel>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<AttendanceSession> AttendanceSessions => Set<AttendanceSession>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<AssignmentSubmission> AssignmentSubmissions => Set<AssignmentSubmission>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamQuestion> ExamQuestions => Set<ExamQuestion>();
    public DbSet<ExamOption> ExamOptions => Set<ExamOption>();
    public DbSet<ExamQuestionImage> ExamQuestionImages => Set<ExamQuestionImage>();
    public DbSet<ExamAttempt> ExamAttempts => Set<ExamAttempt>();
    public DbSet<ExamAnswer> ExamAnswers => Set<ExamAnswer>();
    public DbSet<AnswerPhoto> AnswerPhotos => Set<AnswerPhoto>();
    public DbSet<PaymentPlan> PaymentPlans => Set<PaymentPlan>();
    public DbSet<StudentSubscription> StudentSubscriptions => Set<StudentSubscription>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymobAccount> PaymobAccounts => Set<PaymobAccount>();
    public DbSet<KashierAccount> KashierAccounts => Set<KashierAccount>();
    public DbSet<PaymentIntent> PaymentIntents => Set<PaymentIntent>();
    public DbSet<PaymentGatewayEvent> PaymentGatewayEvents => Set<PaymentGatewayEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRecipient> NotificationRecipients => Set<NotificationRecipient>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<WhatsAppOptOut> WhatsAppOptOuts => Set<WhatsAppOptOut>();
    public DbSet<NexusWaWebhookEvent> NexusWaWebhookEvents => Set<NexusWaWebhookEvent>();
    public DbSet<AiGeneration> AiGenerations => Set<AiGeneration>();
    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiMessage> AiMessages => Set<AiMessage>();
    public DbSet<AiToolExecution> AiToolExecutions => Set<AiToolExecution>();
    public DbSet<DocumentUpload> DocumentUploads => Set<DocumentUpload>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();
    public DbSet<KnowledgeChunk> KnowledgeChunks => Set<KnowledgeChunk>();
    public DbSet<KnowledgeQuestion> KnowledgeQuestions => Set<KnowledgeQuestion>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<QuestionChoice> QuestionChoices => Set<QuestionChoice>();
    public DbSet<QuestionImage> QuestionImages => Set<QuestionImage>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<QuestionTag> QuestionTags => Set<QuestionTag>();
    public DbSet<Domain.Arena.Arena> Arenas => Set<Domain.Arena.Arena>();
    public DbSet<ArenaQuestion> ArenaQuestions => Set<ArenaQuestion>();
    public DbSet<ArenaOption> ArenaOptions => Set<ArenaOption>();
    public DbSet<ArenaPlayer> ArenaPlayers => Set<ArenaPlayer>();
    public DbSet<ArenaAnswer> ArenaAnswers => Set<ArenaAnswer>();
    public DbSet<StudentXpEvent> StudentXpEvents => Set<StudentXpEvent>();
    public DbSet<XpChallenge> XpChallenges => Set<XpChallenge>();
    public DbSet<RematchSet> RematchSets => Set<RematchSet>();
    public DbSet<RematchQuestion> RematchQuestions => Set<RematchQuestion>();
    public DbSet<RematchOption> RematchOptions => Set<RematchOption>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<XpChallenge>(b =>
        {
            b.Property(c => c.Title).HasMaxLength(100);
            b.Property(c => c.Reward).HasMaxLength(80);
            b.Property(c => c.ClosedAtUtc).IsConcurrencyToken();
            b.HasIndex(c => new { c.TenantId, c.GroupId, c.StartsAtUtc });
        });
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        ApplyGlobalFilters(modelBuilder);
    }

    /// <summary>
    /// Applies soft-delete and tenant-scoping query filters to every entity that opts in
    /// through <see cref="ISoftDeletable"/> / <see cref="ITenantOwned"/>. Centralizing this
    /// here means no service can forget a TenantId predicate.
    /// </summary>
    private void ApplyGlobalFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            var softDeletable = typeof(ISoftDeletable).IsAssignableFrom(clrType);
            var tenantOwned = typeof(ITenantOwned).IsAssignableFrom(clrType);

            // Users are looked up at login before any tenant context exists,
            // so they are soft-delete filtered only (TenantId is checked in services).
            if (clrType == typeof(User)) tenantOwned = false;

            if (!softDeletable && !tenantOwned) continue;

            var method = typeof(AppDbContext)
                .GetMethod(nameof(SetEntityFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(clrType);
            method.Invoke(this, [modelBuilder, softDeletable, tenantOwned]);
        }
    }

    private void SetEntityFilter<TEntity>(ModelBuilder modelBuilder, bool softDeletable, bool tenantOwned)
        where TEntity : class
    {
        if (softDeletable && tenantOwned)
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
                !EF.Property<bool>(e, nameof(ISoftDeletable.IsDeleted)) &&
                (BypassTenantScope || EF.Property<Guid>(e, nameof(ITenantOwned.TenantId)) == CurrentTenantId));
        }
        else if (softDeletable)
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
                !EF.Property<bool>(e, nameof(ISoftDeletable.IsDeleted)));
        }
        else
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
                BypassTenantScope || EF.Property<Guid>(e, nameof(ITenantOwned.TenantId)) == CurrentTenantId);
        }
    }
}
