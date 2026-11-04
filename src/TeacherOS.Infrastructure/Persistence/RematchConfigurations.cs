using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TeacherOS.Domain.Practice;

namespace TeacherOS.Infrastructure.Persistence;

public class RematchSetConfiguration : IEntityTypeConfiguration<RematchSet>
{
    public void Configure(EntityTypeBuilder<RematchSet> b)
    {
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        // Every answer bumps it, so two answers racing on one set cannot both save.
        b.Property(x => x.AnsweredCount).IsConcurrencyToken();
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.StudentId, x.CourseId, x.Status });
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Questions).WithOne(q => q.Set).HasForeignKey(q => q.RematchSetId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class RematchQuestionConfiguration : IEntityTypeConfiguration<RematchQuestion>
{
    public void Configure(EntityTypeBuilder<RematchQuestion> b)
    {
        b.Property(x => x.QuestionType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.QuestionText).HasMaxLength(4000);
        b.Property(x => x.CorrectAnswer).HasMaxLength(2000);
        b.Property(x => x.Explanation).HasMaxLength(4000);
        b.Property(x => x.AnswerText).HasMaxLength(2000);
        b.HasIndex(x => new { x.RematchSetId, x.SortOrder });
        b.HasIndex(x => x.BankQuestionId);
        b.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Options).WithOne().HasForeignKey(o => o.RematchQuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class RematchOptionConfiguration : IEntityTypeConfiguration<RematchOption>
{
    public void Configure(EntityTypeBuilder<RematchOption> b)
    {
        b.Property(x => x.OptionText).HasMaxLength(2000);
        b.HasIndex(x => x.RematchQuestionId);
    }
}

public class ParentReportConfiguration : IEntityTypeConfiguration<TeacherOS.Domain.Parents.ParentReport>
{
    public void Configure(EntityTypeBuilder<TeacherOS.Domain.Parents.ParentReport> b)
    {
        b.Property(x => x.Trigger).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Language).HasMaxLength(5);
        b.Property(x => x.Message).HasMaxLength(2000);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.StudentId, x.SentAtUtc });
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
    }
}
