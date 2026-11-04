using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TeacherOS.Domain.Arena;

namespace TeacherOS.Infrastructure.Persistence;

public class ArenaConfiguration : IEntityTypeConfiguration<Arena>
{
    public void Configure(EntityTypeBuilder<Arena> b)
    {
        b.ToTable("Arenas");
        b.Property(x => x.Title).HasMaxLength(150);
        b.Property(x => x.JoinCode).HasMaxLength(6);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.TenantId);
        // Students join by code: look-ups are per tenant among unfinished games.
        b.HasIndex(x => new { x.TenantId, x.JoinCode });
        b.HasIndex(x => new { x.TenantId, x.Status });
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Questions).WithOne(q => q.Arena).HasForeignKey(q => q.ArenaId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Players).WithOne(p => p.Arena).HasForeignKey(p => p.ArenaId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ArenaQuestionConfiguration : IEntityTypeConfiguration<ArenaQuestion>
{
    public void Configure(EntityTypeBuilder<ArenaQuestion> b)
    {
        b.Property(x => x.QuestionText).HasMaxLength(1000);
        b.Property(x => x.Explanation).HasMaxLength(1000);
        b.Property(x => x.QuestionType).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => new { x.ArenaId, x.SortOrder });
        b.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Options).WithOne(o => o.Question).HasForeignKey(o => o.ArenaQuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ArenaOptionConfiguration : IEntityTypeConfiguration<ArenaOption>
{
    public void Configure(EntityTypeBuilder<ArenaOption> b)
    {
        b.Property(x => x.OptionText).HasMaxLength(300);
        b.HasIndex(x => x.ArenaQuestionId);
    }
}

public class ArenaPlayerConfiguration : IEntityTypeConfiguration<ArenaPlayer>
{
    public void Configure(EntityTypeBuilder<ArenaPlayer> b)
    {
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.NameAr).HasMaxLength(200);
        b.HasIndex(x => x.TenantId);
        // One seat per student per game — a double tap on "Join" must not create two players.
        b.HasIndex(x => new { x.ArenaId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Answers).WithOne(a => a.Player).HasForeignKey(a => a.ArenaPlayerId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ArenaAnswerConfiguration : IEntityTypeConfiguration<ArenaAnswer>
{
    public void Configure(EntityTypeBuilder<ArenaAnswer> b)
    {
        // A player answers each question once; a retry after a slow network collides here.
        b.HasIndex(x => new { x.ArenaPlayerId, x.ArenaQuestionId }).IsUnique();
        b.HasIndex(x => x.ArenaQuestionId);
        // Both FKs cascade from their own parents; the question side must not cascade too
        // (SQL Server rejects multiple cascade paths) — questions are only removed with the arena.
        b.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.ArenaQuestionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class StudentXpEventConfiguration : IEntityTypeConfiguration<StudentXpEvent>
{
    public void Configure(EntityTypeBuilder<StudentXpEvent> b)
    {
        b.Property(x => x.Source).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Label).HasMaxLength(200);
        b.HasIndex(x => x.TenantId);
        b.HasIndex(x => new { x.StudentId, x.CreatedAtUtc });
        b.HasIndex(x => x.ReferenceId);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
    }
}
