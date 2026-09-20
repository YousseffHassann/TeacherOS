using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Identity;

public class User : AuditableEntity, ISoftDeletable
{
    /// <summary>Null for platform administrators, who are not bound to a tenant.</summary>
    public Guid? TenantId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    /// <summary>Arabic names, for display when the UI language is Arabic. Nullable so
    /// pre-bilingual rows (and accounts without an Arabic source) still load.</summary>
    public string? FirstNameAr { get; set; }
    public string? LastNameAr { get; set; }
    public required string Email { get; set; }
    public string? PhoneNumber { get; set; }
    public required string PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Set when the account is provisioned with a temporary password (e.g. a student
    /// login auto-created at enrolment); cleared on the first successful password change/reset.</summary>
    public bool MustChangePassword { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }

    /// <summary>Telegram chat linked via the bot's /start flow; null = channel not linked.</summary>
    public long? TelegramChatId { get; set; }
    /// <summary>One-time code the user sends to the bot to claim this account.</summary>
    public string? TelegramLinkCode { get; set; }
    public DateTime? TelegramLinkCodeExpiresAtUtc { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();

    public string FullName => $"{FirstName} {LastName}";
    /// <summary>Empty when no Arabic name is set — callers fall back to <see cref="FullName"/>.</summary>
    public string FullNameAr => $"{FirstNameAr} {LastNameAr}".Trim();
}

public class Role : BaseEntity
{
    public required string Name { get; set; }
}

public class UserRole : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

/// <summary>Well-known role names. Seeded at startup.</summary>
public static class RoleNames
{
    public const string PlatformAdmin = "PlatformAdmin";
    public const string CenterAdmin = "CenterAdmin";
    public const string Teacher = "Teacher";
    /// <summary>
    /// A helper login the center owner creates for a secretary or co-worker. Always paired
    /// with <see cref="Teacher"/>: the assistant passes every Teacher authorization check
    /// unchanged, and the few things it may NOT do (see revenue on the dashboard, manage
    /// assistant accounts) are explicit denials keyed on this role — never a separate allow-list.
    /// </summary>
    public const string Assistant = "Assistant";
    public const string Student = "Student";
    public const string Parent = "Parent";

    public static readonly string[] All = [PlatformAdmin, CenterAdmin, Teacher, Assistant, Student, Parent];
}
