using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Ai;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Knowledge;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Messaging;
using TeacherOS.Domain.Notifications;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.QuestionBank;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Infrastructure.Persistence;

public class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.NameAr).HasMaxLength(200);
        b.Property(x => x.Slug).HasMaxLength(200);
        b.Property(x => x.ApprovalStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.WhatsAppIdInstance).HasMaxLength(50);
        b.Property(x => x.WhatsAppApiToken).HasMaxLength(100);
        b.Property(x => x.WhatsAppGateway).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.NexusWaInstanceId).HasMaxLength(100);
        b.Property(x => x.ParentReportLanguage).HasMaxLength(5).HasDefaultValue("ar");
        b.Property(x => x.LogoStoragePath).HasMaxLength(500);
        b.Property(x => x.LogoContentType).HasMaxLength(50);
        b.Property(x => x.BrandAccentColor).HasMaxLength(9);
        b.Property(x => x.BrandTagline).HasMaxLength(200);
        b.Property(x => x.BrandTaglineAr).HasMaxLength(200);
        b.Property(x => x.PricePerStudentEgp).HasPrecision(12, 2);
        b.HasIndex(x => x.Slug).IsUnique();
        // One NexusWa instance belongs to exactly one center — the send path resolves the
        // owning center from the instance id, so a shared id would misattribute opt-outs.
        b.HasIndex(x => x.NexusWaInstanceId).IsUnique().HasFilter("[NexusWaInstanceId] IS NOT NULL");
    }
}

public class WhatsAppOptOutConfiguration : IEntityTypeConfiguration<WhatsAppOptOut>
{
    public void Configure(EntityTypeBuilder<WhatsAppOptOut> b)
    {
        b.Property(x => x.PhoneDigits).HasMaxLength(20);
        b.Property(x => x.Source).HasMaxLength(20);
        // One row per number per center; a repeated signal collides instead of duplicating.
        b.HasIndex(x => new { x.TenantId, x.PhoneDigits }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class NexusWaWebhookEventConfiguration : IEntityTypeConfiguration<NexusWaWebhookEvent>
{
    public void Configure(EntityTypeBuilder<NexusWaWebhookEvent> b)
    {
        b.Property(x => x.EventId).HasMaxLength(100);
        b.Property(x => x.Event).HasMaxLength(50);
        b.Property(x => x.PayloadHash).HasMaxLength(64);
        // At-least-once delivery: the unique envelope id is the arbiter when two race.
        b.HasIndex(x => x.EventId).IsUnique();
    }
}

public class PlatformPaymentConfiguration : IEntityTypeConfiguration<PlatformPayment>
{
    public void Configure(EntityTypeBuilder<PlatformPayment> b)
    {
        b.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Amount).HasPrecision(12, 2);
        b.Property(x => x.PricePerStudent).HasPrecision(12, 2);
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.SpecialReference).HasMaxLength(64);
        b.Property(x => x.GatewayIntentionId).HasMaxLength(100);
        b.Property(x => x.GatewayOrderId).HasMaxLength(100);
        b.Property(x => x.GatewayTransactionId).HasMaxLength(100);
        b.Property(x => x.FailureReason).HasMaxLength(300);
        b.HasIndex(x => x.TenantId);
        // Correlation + dedupe, mirroring the tenant-payment trust model: the reference locates
        // the row, the unique transaction id makes a retried callback collide instead of
        // crediting months twice.
        b.HasIndex(x => x.SpecialReference).IsUnique().HasFilter("[SpecialReference] IS NOT NULL");
        b.HasIndex(x => x.GatewayTransactionId).IsUnique().HasFilter("[GatewayTransactionId] IS NOT NULL");
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.LastName).HasMaxLength(100);
        b.Property(x => x.FirstNameAr).HasMaxLength(100);
        b.Property(x => x.LastNameAr).HasMaxLength(100);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.PhoneNumber).HasMaxLength(30);
        b.Property(x => x.TelegramLinkCode).HasMaxLength(64);
        b.HasIndex(x => x.Email).IsUnique();
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.TelegramChatId);
        b.HasMany(x => x.UserRoles).WithOne().HasForeignKey(x => x.UserId);
        b.Ignore(x => x.FullName);
        b.Ignore(x => x.FullNameAr);
    }
}

public class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b)
    {
        b.Property(x => x.Name).HasMaxLength(50);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

public class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> b)
    {
        b.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
        b.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId);
    }
}

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.Property(x => x.TokenHash).HasMaxLength(128);
        b.Property(x => x.ReplacedByTokenHash).HasMaxLength(128);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
        b.Ignore(x => x.IsActive);
    }
}

public class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> b)
    {
        b.Property(x => x.TokenHash).HasMaxLength(128);
        b.Property(x => x.CodeHash).HasMaxLength(128);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

public class TeacherProfileConfiguration : IEntityTypeConfiguration<TeacherProfile>
{
    public void Configure(EntityTypeBuilder<TeacherProfile> b)
    {
        b.Property(x => x.Specialization).HasMaxLength(200);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.UserId);
    }
}

public class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.LastName).HasMaxLength(100);
        b.Property(x => x.FirstNameAr).HasMaxLength(100);
        b.Property(x => x.LastNameAr).HasMaxLength(100);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.Property(x => x.Gender).HasMaxLength(20);
        b.Property(x => x.PhoneNumber).HasMaxLength(30);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.ExternalCode).HasMaxLength(50);
        b.Property(x => x.RegistrationStatus).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.TenantId, x.RegistrationStatus });
        b.Ignore(x => x.FullName);
        b.Ignore(x => x.FullNameAr);
    }
}

public class StudentCodeSequenceConfiguration : IEntityTypeConfiguration<StudentCodeSequence>
{
    public void Configure(EntityTypeBuilder<StudentCodeSequence> b)
    {
        // The key is the tenant id itself; never let the database generate it.
        b.Property(x => x.Id).ValueGeneratedNever();
        // Concurrency token: two concurrent approvals race on LastValue -> LastValue + 1, and
        // the loser gets a conflict, re-reads the counter and takes the next number.
        b.Property(x => x.LastValue).IsConcurrencyToken();
        b.HasIndex(x => x.TenantId).IsUnique();
    }
}

public class ParentConfiguration : IEntityTypeConfiguration<Parent>
{
    public void Configure(EntityTypeBuilder<Parent> b)
    {
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.LastName).HasMaxLength(100);
        b.Property(x => x.PhoneNumber).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.PreferredContactMethod).HasMaxLength(50);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.HasIndex(x => x.TenantId);
        b.Ignore(x => x.FullName);
    }
}

public class StudentParentConfiguration : IEntityTypeConfiguration<StudentParent>
{
    public void Configure(EntityTypeBuilder<StudentParent> b)
    {
        b.HasIndex(x => new { x.StudentId, x.ParentId }).IsUnique();
        b.HasIndex(x => x.TenantId);
        b.HasOne(x => x.Student).WithMany(s => s.Parents).HasForeignKey(x => x.StudentId);
        b.HasOne(x => x.Parent).WithMany(p => p.Children).HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> b)
    {
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

public class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> b)
    {
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.HasIndex(x => x.TenantId);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> b)
    {
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.ScheduleSummary).HasMaxLength(300);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.CourseId);
        b.HasOne(x => x.Course).WithMany(c => c.Groups).HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class GroupStudentConfiguration : IEntityTypeConfiguration<GroupStudent>
{
    public void Configure(EntityTypeBuilder<GroupStudent> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => new { x.GroupId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasOne(x => x.Group).WithMany(g => g.Enrollments).HasForeignKey(x => x.GroupId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class LessonConfiguration : IEntityTypeConfiguration<Lesson>
{
    public void Configure(EntityTypeBuilder<Lesson> b)
    {
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(4000);
        b.Property(x => x.Summary).HasMaxLength(4000);
        b.Property(x => x.Topic).HasMaxLength(200);
        b.Property(x => x.PosterStoragePath).HasMaxLength(500);
        b.Property(x => x.PosterContentType).HasMaxLength(50);
        b.Property(x => x.Price).HasPrecision(12, 2);
        b.Property(x => x.OnlinePrice).HasPrecision(12, 2);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.CourseId);
        b.HasIndex(x => x.GroupId);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Resources).WithOne(r => r.Lesson).HasForeignKey(r => r.LessonId);
        b.HasMany(x => x.Sessions).WithOne(s => s.Lesson).HasForeignKey(s => s.LessonId);
    }
}

public class LessonEnrollmentConfiguration : IEntityTypeConfiguration<LessonEnrollment>
{
    public void Configure(EntityTypeBuilder<LessonEnrollment> b)
    {
        b.Property(x => x.AmountPaid).HasPrecision(12, 2);
        b.HasIndex(x => x.TenantId);
        // One enrollment per student and lesson: a renewal extends it.
        b.HasIndex(x => new { x.LessonId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PaymentTransaction>().WithMany().HasForeignKey(x => x.PaymentTransactionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LessonCode>().WithMany().HasForeignKey(x => x.LessonCodeId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LessonCodeConfiguration : IEntityTypeConfiguration<LessonCode>
{
    public void Configure(EntityTypeBuilder<LessonCode> b)
    {
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Label).HasMaxLength(100);
        // Two students redeeming the same card at once: the second UPDATE finds it taken.
        b.Property(x => x.RedeemedAtUtc).IsConcurrencyToken();
        // Codes are unique within a center; the redeem lookup is by (center, code).
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasIndex(x => x.LessonId);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RedeemedBy).WithMany().HasForeignKey(x => x.RedeemedByStudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LessonSessionConfiguration : IEntityTypeConfiguration<LessonSession>
{
    public void Configure(EntityTypeBuilder<LessonSession> b)
    {
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.LessonId);
        b.HasIndex(x => new { x.LessonId, x.GroupId }).IsUnique();
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LessonResourceConfiguration : IEntityTypeConfiguration<LessonResource>
{
    public void Configure(EntityTypeBuilder<LessonResource> b)
    {
        b.Property(x => x.ResourceType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FileName).HasMaxLength(300);
        b.Property(x => x.StoredPath).HasMaxLength(500);
        b.Property(x => x.PdfStoredPath).HasMaxLength(500);
        b.Property(x => x.ContentType).HasMaxLength(150);
        b.Property(x => x.ExternalUrl).HasMaxLength(1000);
        b.Property(x => x.StreamVideoId).HasMaxLength(64);
        b.Property(x => x.ObjectStorageKey).HasMaxLength(500);
        b.HasIndex(x => x.LessonId);
    }
}

public class LiveSessionConfiguration : IEntityTypeConfiguration<LiveSession>
{
    public void Configure(EntityTypeBuilder<LiveSession> b)
    {
        b.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RecordingStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ExternalUrl).HasMaxLength(1000);
        b.Property(x => x.ProviderInputId).HasMaxLength(64);
        b.HasIndex(x => x.TenantId);
        // One broadcast per lesson at a time — enforced here too, so two "Go live" clicks
        // racing each other cannot both win.
        b.HasIndex(x => x.LessonId).IsUnique().HasFilter("[Status] = 'Live'");
        b.HasIndex(x => new { x.Status, x.RecordingStatus });
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Viewers).WithOne(v => v.Session).HasForeignKey(v => v.LiveSessionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LiveSessionViewerConfiguration : IEntityTypeConfiguration<LiveSessionViewer>
{
    public void Configure(EntityTypeBuilder<LiveSessionViewer> b)
    {
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.LiveSessionId, x.StudentId }).IsUnique();
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LiveChannelConfiguration : IEntityTypeConfiguration<LiveChannel>
{
    public void Configure(EntityTypeBuilder<LiveChannel> b)
    {
        b.Property(x => x.ProviderInputId).HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
    }
}

public class LessonResourceWatchConfiguration : IEntityTypeConfiguration<LessonResourceWatch>
{
    public void Configure(EntityTypeBuilder<LessonResourceWatch> b)
    {
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.LessonResourceId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        // Resources are hard-deleted; their watch records go with them.
        b.HasOne(x => x.Resource).WithMany().HasForeignKey(x => x.LessonResourceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LessonCommentConfiguration : IEntityTypeConfiguration<LessonComment>
{
    public void Configure(EntityTypeBuilder<LessonComment> b)
    {
        b.Property(x => x.Body).HasMaxLength(2000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.LessonId);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        // Self-FK must not cascade (SQL Server rejects it); reply cleanup is handled in the service.
        b.HasOne(x => x.ParentComment).WithMany().HasForeignKey(x => x.ParentCommentId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Reactions).WithOne(r => r.Comment).HasForeignKey(r => r.LessonCommentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LessonCommentReactionConfiguration : IEntityTypeConfiguration<LessonCommentReaction>
{
    public void Configure(EntityTypeBuilder<LessonCommentReaction> b)
    {
        b.Property(x => x.Emoji).HasMaxLength(16);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.LessonCommentId, x.UserId }).IsUnique();
    }
}

public class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> b)
    {
        b.Property(x => x.ParticipantType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.LastMessagePreview).HasMaxLength(200);
        // One thread per portal user per center — StartConversation get-or-creates against this.
        b.HasIndex(x => new { x.TenantId, x.ParticipantUserId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.LastMessageAtUtc });
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Messages).WithOne(m => m.Conversation).HasForeignKey(m => m.ConversationId);
    }
}

public class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> b)
    {
        b.Property(x => x.Body).HasMaxLength(4000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.ConversationId, x.SentAtUtc });
    }
}

public class AttendanceSessionConfiguration : IEntityTypeConfiguration<AttendanceSession>
{
    public void Configure(EntityTypeBuilder<AttendanceSession> b)
    {
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.GroupId, x.SessionDateUtc });
        b.HasIndex(x => new { x.LessonId, x.SessionDateUtc });
        // The auto-end sweep looks only at sheets still open.
        b.HasIndex(x => x.SessionDateUtc).HasFilter("[EndedAtUtc] IS NULL");
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Records).WithOne(r => r.Session).HasForeignKey(r => r.AttendanceSessionId);
    }
}

public class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasIndex(x => new { x.AttendanceSessionId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => x.GroupId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AssignmentConfiguration : IEntityTypeConfiguration<Assignment>
{
    public void Configure(EntityTypeBuilder<Assignment> b)
    {
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Instructions).HasMaxLength(4000);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.MaxScore).HasPrecision(9, 2);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.GroupId);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Submissions).WithOne(s => s.Assignment).HasForeignKey(s => s.AssignmentId);
    }
}

public class AssignmentSubmissionConfiguration : IEntityTypeConfiguration<AssignmentSubmission>
{
    public void Configure(EntityTypeBuilder<AssignmentSubmission> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.TextAnswer).HasMaxLength(8000);
        b.Property(x => x.Feedback).HasMaxLength(2000);
        b.Property(x => x.Score).HasPrecision(9, 2);
        b.HasIndex(x => new { x.AssignmentId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExamConfiguration : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> b)
    {
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(4000);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.GroupId);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.PassPercent).HasPrecision(5, 2);
        // Deleting a lesson only detaches its quiz; the exam and its attempts stay.
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Questions).WithOne(q => q.Exam).HasForeignKey(q => q.ExamId);
        b.HasMany(x => x.Attempts).WithOne(a => a.Exam).HasForeignKey(a => a.ExamId);
    }
}

public class ExamQuestionConfiguration : IEntityTypeConfiguration<ExamQuestion>
{
    public void Configure(EntityTypeBuilder<ExamQuestion> b)
    {
        b.Property(x => x.QuestionType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.QuestionText).HasMaxLength(4000);
        // Essay model answers (AI marking guides) need room; the objective kinds stay short.
        b.Property(x => x.CorrectAnswer).HasMaxLength(4000);
        b.Property(x => x.Explanation).HasMaxLength(2000);
        b.Property(x => x.Points).HasPrecision(9, 2);
        b.HasIndex(x => x.ExamId);
        b.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Options).WithOne().HasForeignKey(o => o.ExamQuestionId);
        b.HasMany(x => x.Images).WithOne(i => i.ExamQuestion).HasForeignKey(i => i.ExamQuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ExamOptionConfiguration : IEntityTypeConfiguration<ExamOption>
{
    public void Configure(EntityTypeBuilder<ExamOption> b)
    {
        b.Property(x => x.OptionText).HasMaxLength(1000);
        // Labeling pins: percentages of the image's width/height (0.00–100.00).
        b.Property(x => x.PinX).HasPrecision(5, 2);
        b.Property(x => x.PinY).HasPrecision(5, 2);
    }
}

public class ExamQuestionImageConfiguration : IEntityTypeConfiguration<ExamQuestionImage>
{
    public void Configure(EntityTypeBuilder<ExamQuestionImage> b)
    {
        b.Property(x => x.StoragePath).HasMaxLength(500);
        b.Property(x => x.Caption).HasMaxLength(500);
        b.HasIndex(x => x.ExamQuestionId);
    }
}

public class ExamAttemptConfiguration : IEntityTypeConfiguration<ExamAttempt>
{
    public void Configure(EntityTypeBuilder<ExamAttempt> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.TotalScore).HasPrecision(9, 2);
        b.HasIndex(x => new { x.ExamId, x.StudentId });
        b.HasIndex(x => x.StudentId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Answers).WithOne().HasForeignKey(a => a.ExamAttemptId);
    }
}

public class ExamAnswerConfiguration : IEntityTypeConfiguration<ExamAnswer>
{
    public void Configure(EntityTypeBuilder<ExamAnswer> b)
    {
        b.Property(x => x.AnswerText).HasMaxLength(8000);
        b.Property(x => x.TeacherComment).HasMaxLength(2000);
        b.Property(x => x.AwardedPoints).HasPrecision(9, 2);
        b.Property(x => x.GradedBy).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.AiSuggestedPoints).HasPrecision(9, 2);
        b.Property(x => x.AiFeedback).HasMaxLength(2000);
        b.Property(x => x.AiModelName).HasMaxLength(100);
        b.HasIndex(x => new { x.ExamAttemptId, x.ExamQuestionId }).IsUnique();
        b.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.ExamQuestionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AnswerPhotoConfiguration : IEntityTypeConfiguration<AnswerPhoto>
{
    public void Configure(EntityTypeBuilder<AnswerPhoto> b)
    {
        b.Property(x => x.StoragePath).HasMaxLength(500);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.ExamAttemptId, x.ExamQuestionId });
        b.HasIndex(x => new { x.AssignmentId, x.StudentId });
        // Rows follow their attempt, like its answers do; the other parents are never hard-deleted
        // while photos exist (and a second cascade path would be rejected by SQL Server anyway).
        b.HasOne<ExamAttempt>().WithMany().HasForeignKey(x => x.ExamAttemptId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ExamQuestion>().WithMany().HasForeignKey(x => x.ExamQuestionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Assignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentPlanConfiguration : IEntityTypeConfiguration<PaymentPlan>
{
    public void Configure(EntityTypeBuilder<PaymentPlan> b)
    {
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.BillingCycle).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Amount).HasPrecision(12, 2);
        b.HasIndex(x => x.TenantId);
    }
}

public class StudentSubscriptionConfiguration : IEntityTypeConfiguration<StudentSubscription>
{
    public void Configure(EntityTypeBuilder<StudentSubscription> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => x.TenantId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PaymentPlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Transactions).WithOne().HasForeignKey(t => t.StudentSubscriptionId);
    }
}

public class PaymentTransactionConfiguration : IEntityTypeConfiguration<PaymentTransaction>
{
    public void Configure(EntityTypeBuilder<PaymentTransaction> b)
    {
        b.Property(x => x.Amount).HasPrecision(12, 2);
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.PaymentMethod).HasMaxLength(50);
        b.Property(x => x.ReferenceNumber).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.GatewayTransactionId).HasMaxLength(100);
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => x.TenantId);
        // Dashboard revenue aggregates range-scan on (TenantId, PaymentDateUtc); covering
        // Amount + PaymentIntentId lets them run without per-row key lookups.
        b.HasIndex(x => new { x.TenantId, x.PaymentDateUtc })
            .IncludeProperties(x => new { x.Amount, x.PaymentIntentId });
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        // At most one credit per gateway transaction / per intent (offline rows keep both NULL and
        // are excluded by the filter). The per-intent guard is scoped to credit rows so a later
        // negative refund row against the same intent is still allowed.
        b.HasIndex(x => x.GatewayTransactionId).IsUnique()
            .HasFilter("[GatewayTransactionId] IS NOT NULL");
        b.HasIndex(x => x.PaymentIntentId).IsUnique()
            .HasFilter("[PaymentIntentId] IS NOT NULL AND [Amount] > 0");
        b.HasOne<PaymentIntent>().WithMany().HasForeignKey(x => x.PaymentIntentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LessonId);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymobAccountConfiguration : IEntityTypeConfiguration<PaymobAccount>
{
    public void Configure(EntityTypeBuilder<PaymobAccount> b)
    {
        b.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Environment).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.PublicKey).HasMaxLength(200);
        // Ciphertext columns are sized generously (Data Protection payloads expand well beyond the
        // plaintext) and are never indexed/searched — always fetched by TenantId.
        b.Property(x => x.SecretKeyEncrypted).HasMaxLength(1024);
        b.Property(x => x.HmacSecretEncrypted).HasMaxLength(1024);
        b.Property(x => x.PreviousHmacSecretEncrypted).HasMaxLength(1024);
        b.Property(x => x.SecretKeyLast4).HasMaxLength(4);
        b.Property(x => x.HmacSecretLast4).HasMaxLength(4);
        b.Property(x => x.LastValidationResult).HasMaxLength(200);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.TenantId, x.Provider, x.Environment }).IsUnique();
        b.HasIndex(x => x.WebhookRouteToken).IsUnique();
    }
}

public class KashierAccountConfiguration : IEntityTypeConfiguration<KashierAccount>
{
    public void Configure(EntityTypeBuilder<KashierAccount> b)
    {
        b.Property(x => x.Environment).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.MerchantId).HasMaxLength(100);
        b.Property(x => x.SecretKeyEncrypted).HasMaxLength(1024);
        b.Property(x => x.ApiKeyEncrypted).HasMaxLength(1024);
        b.Property(x => x.SecretKeyLast4).HasMaxLength(4);
        b.Property(x => x.ApiKeyLast4).HasMaxLength(4);
        b.HasIndex(x => new { x.TenantId, x.Environment }).IsUnique();
    }
}

public class PaymentIntentConfiguration : IEntityTypeConfiguration<PaymentIntent>
{
    public void Configure(EntityTypeBuilder<PaymentIntent> b)
    {
        b.Property(x => x.SpecialReference).HasMaxLength(64);
        b.Property(x => x.GatewayIntentionId).HasMaxLength(100);
        b.Property(x => x.GatewayOrderId).HasMaxLength(100);
        b.Property(x => x.Amount).HasPrecision(12, 2);
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Environment).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FailureReason).HasMaxLength(300);
        b.Property(x => x.KioskCode).HasMaxLength(50);
        b.HasIndex(x => x.SpecialReference).IsUnique();
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => x.Status);
        b.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StudentSubscription>().WithMany().HasForeignKey(x => x.StudentSubscriptionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentGatewayEventConfiguration : IEntityTypeConfiguration<PaymentGatewayEvent>
{
    public void Configure(EntityTypeBuilder<PaymentGatewayEvent> b)
    {
        b.Property(x => x.Provider).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.GatewayTransactionId).HasMaxLength(100);
        b.Property(x => x.GatewayOrderId).HasMaxLength(100);
        b.Property(x => x.RawType).HasMaxLength(30);
        b.Property(x => x.PayloadHash).HasMaxLength(128);
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => new { x.Provider, x.GatewayTransactionId }).IsUnique();
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.PaymentIntentId);
        b.HasOne<PaymentIntent>().WithMany().HasForeignKey(x => x.PaymentIntentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Message).HasMaxLength(2000);
        b.Property(x => x.RelatedEntityType).HasMaxLength(50);
        b.HasIndex(x => x.TenantId);
        b.HasMany(x => x.Recipients).WithOne(r => r.Notification).HasForeignKey(r => r.NotificationId);
    }
}

public class NotificationRecipientConfiguration : IEntityTypeConfiguration<NotificationRecipient>
{
    public void Configure(EntityTypeBuilder<NotificationRecipient> b)
    {
        b.HasIndex(x => new { x.UserId, x.IsRead });
    }
}

public class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public void Configure(EntityTypeBuilder<PushSubscription> b)
    {
        b.Property(x => x.Endpoint).HasMaxLength(2000);
        b.Property(x => x.EndpointHash).HasMaxLength(64);
        b.Property(x => x.P256dh).HasMaxLength(200);
        b.Property(x => x.Auth).HasMaxLength(100);
        // One row per device: the endpoint is too long to index, its hash is the key.
        b.HasIndex(x => x.EndpointHash).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

public class KnowledgeDocumentConfiguration : IEntityTypeConfiguration<KnowledgeDocument>
{
    public void Configure(EntityTypeBuilder<KnowledgeDocument> b)
    {
        b.Property(x => x.FileName).HasMaxLength(255);
        b.Property(x => x.StoragePath).HasMaxLength(500);
        b.Property(x => x.ContentType).HasMaxLength(100);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.StatusDetail).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.CourseId });
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Chunks).WithOne(c => c.Document!)
            .HasForeignKey(c => c.KnowledgeDocumentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class KnowledgeChunkConfiguration : IEntityTypeConfiguration<KnowledgeChunk>
{
    public void Configure(EntityTypeBuilder<KnowledgeChunk> b)
    {
        b.Property(x => x.Text).HasMaxLength(4000);
        b.HasIndex(x => x.CourseId);
    }
}

public class KnowledgeQuestionConfiguration : IEntityTypeConfiguration<KnowledgeQuestion>
{
    public void Configure(EntityTypeBuilder<KnowledgeQuestion> b)
    {
        b.Property(x => x.Question).HasMaxLength(2000);
        b.Property(x => x.ModelName).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.StudentId, x.CreatedAtUtc });
        b.HasIndex(x => new { x.TenantId, x.CourseId });
    }
}

public class AiGenerationConfiguration : IEntityTypeConfiguration<AiGeneration>
{
    public void Configure(EntityTypeBuilder<AiGeneration> b)
    {
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ModelName).HasMaxLength(100);
        b.Property(x => x.ErrorMessage).HasMaxLength(1000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => x.CreatedAtUtc);
    }
}

public class AiConversationConfiguration : IEntityTypeConfiguration<AiConversation>
{
    public void Configure(EntityTypeBuilder<AiConversation> b)
    {
        b.Property(x => x.Title).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.LastMessageAtUtc });
        b.HasMany(x => x.Messages).WithOne(m => m.Conversation!)
            .HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class AiMessageConfiguration : IEntityTypeConfiguration<AiMessage>
{
    public void Configure(EntityTypeBuilder<AiMessage> b)
    {
        b.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ModelName).HasMaxLength(100);
        // Unique: concurrent writers to one conversation must fail loudly rather than
        // interleave turns into a provider-invalid history.
        b.HasIndex(x => new { x.ConversationId, x.Sequence }).IsUnique();
    }
}

public class AiToolExecutionConfiguration : IEntityTypeConfiguration<AiToolExecution>
{
    public void Configure(EntityTypeBuilder<AiToolExecution> b)
    {
        b.Property(x => x.ToolCallId).HasMaxLength(100);
        b.Property(x => x.ToolName).HasMaxLength(100);
        // Concurrency token: two concurrent approvals of the same pending action race on
        // the Pending -> Executing transition; the loser gets a concurrency conflict.
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsConcurrencyToken();
        b.Property(x => x.ErrorMessage).HasMaxLength(2000);
        b.HasIndex(x => new { x.TenantId, x.ConversationId });
    }
}

public class StudentImportBatchConfiguration : IEntityTypeConfiguration<StudentImportBatch>
{
    public void Configure(EntityTypeBuilder<StudentImportBatch> b)
    {
        b.Property(x => x.FileName).HasMaxLength(260);
        b.Property(x => x.ContentHash).HasMaxLength(64);
        // Concurrency token, mirroring AiToolExecution: two concurrent commits of the same batch
        // race on Draft -> Committing, and the loser gets a conflict instead of creating the
        // whole roster a second time.
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
        b.HasIndex(x => new { x.TenantId, x.UploadedByUserId, x.CreatedAtUtc });
        // Re-uploading a byte-identical file finds the existing batch rather than duplicating it.
        b.HasIndex(x => new { x.TenantId, x.UploadedByUserId, x.ContentHash });
        b.HasMany(x => x.Rows).WithOne(r => r.Batch!)
            .HasForeignKey(r => r.BatchId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class StudentImportRowConfiguration : IEntityTypeConfiguration<StudentImportRow>
{
    public void Configure(EntityTypeBuilder<StudentImportRow> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.LastName).HasMaxLength(100);
        b.Property(x => x.FirstNameAr).HasMaxLength(100);
        b.Property(x => x.LastNameAr).HasMaxLength(100);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.Property(x => x.Gender).HasMaxLength(20);
        b.Property(x => x.PhoneNumber).HasMaxLength(30);
        b.Property(x => x.ExternalCode).HasMaxLength(50);
        b.Property(x => x.ErrorMessage).HasMaxLength(1000);
        b.HasIndex(x => new { x.BatchId, x.RowNumber }).IsUnique();
    }
}

public class StudentQrCodeConfiguration : IEntityTypeConfiguration<StudentQrCode>
{
    public void Configure(EntityTypeBuilder<StudentQrCode> b)
    {
        b.Property(x => x.Token).HasMaxLength(100);
        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => new { x.StudentId, x.PeriodYear, x.PeriodMonth });
        b.HasOne(x => x.Student).WithMany(s => s.QrCodes).HasForeignKey(x => x.StudentId);
    }
}

public class StudentRegistrationLinkConfiguration : IEntityTypeConfiguration<StudentRegistrationLink>
{
    public void Configure(EntityTypeBuilder<StudentRegistrationLink> b)
    {
        b.Property(x => x.Token).HasMaxLength(100);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => x.TenantId);
    }
}

// --- Question bank & document extraction ---

public class DocumentUploadConfiguration : IEntityTypeConfiguration<DocumentUpload>
{
    public void Configure(EntityTypeBuilder<DocumentUpload> b)
    {
        b.Property(x => x.FileName).HasMaxLength(400);
        b.Property(x => x.StoragePath).HasMaxLength(500);
        b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.StatusDetail).HasMaxLength(2000);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.TenantId, x.Status });
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Questions).WithOne(q => q.DocumentUpload).HasForeignKey(q => q.DocumentUploadId).OnDelete(DeleteBehavior.SetNull);
    }
}

public class QuestionConfiguration : IEntityTypeConfiguration<Question>
{
    public void Configure(EntityTypeBuilder<Question> b)
    {
        b.Property(x => x.QuestionText).HasMaxLength(4000);
        b.Property(x => x.QuestionType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Difficulty).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.BloomLevel).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ReviewStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Marks).HasPrecision(9, 2);
        b.Property(x => x.CorrectAnswer).HasMaxLength(2000);
        b.Property(x => x.Explanation).HasMaxLength(4000);
        b.Property(x => x.GradeLevel).HasMaxLength(50);
        b.Property(x => x.EmbeddingModel).HasMaxLength(100);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.TenantId, x.SubjectId, x.ReviewStatus });
        b.HasIndex(x => x.DocumentUploadId);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Choices).WithOne(c => c.Question).HasForeignKey(c => c.QuestionId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Images).WithOne(i => i.Question).HasForeignKey(i => i.QuestionId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Tags).WithOne(t => t.Question).HasForeignKey(t => t.QuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class QuestionChoiceConfiguration : IEntityTypeConfiguration<QuestionChoice>
{
    public void Configure(EntityTypeBuilder<QuestionChoice> b)
    {
        b.Property(x => x.ChoiceText).HasMaxLength(2000);
        b.HasIndex(x => x.QuestionId);
    }
}

public class QuestionImageConfiguration : IEntityTypeConfiguration<QuestionImage>
{
    public void Configure(EntityTypeBuilder<QuestionImage> b)
    {
        b.Property(x => x.StoragePath).HasMaxLength(500);
        b.Property(x => x.Caption).HasMaxLength(500);
        b.HasIndex(x => x.QuestionId);
    }
}

public class TopicConfiguration : IEntityTypeConfiguration<Topic>
{
    public void Configure(EntityTypeBuilder<Topic> b)
    {
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => x.TenantId);
        // Unique per (tenant, subject) so concurrent find-or-create can't create duplicate
        // topics; the losing writer fails and its (idempotent) job retry finds the winner.
        b.HasIndex(x => new { x.TenantId, x.SubjectId, x.Name }).IsUnique();
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

public class QuestionTagConfiguration : IEntityTypeConfiguration<QuestionTag>
{
    public void Configure(EntityTypeBuilder<QuestionTag> b)
    {
        b.HasIndex(x => new { x.QuestionId, x.TagId }).IsUnique();
        b.HasIndex(x => x.TagId);
        b.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
    }
}
