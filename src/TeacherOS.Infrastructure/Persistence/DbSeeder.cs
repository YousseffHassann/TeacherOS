using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Teachers;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Infrastructure.Persistence;

/// <summary>
/// Applies pending migrations and seeds baseline data: roles, a platform admin,
/// and (in development) a demo tenant with a teacher and sample students.
/// All lookups use IgnoreQueryFilters because seeding runs without a tenant context.
/// </summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, bool seedDemoData)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        await context.Database.MigrateAsync();

        // 1) Roles
        var existingRoles = await context.Roles.Select(r => r.Name).ToListAsync();
        foreach (var roleName in RoleNames.All.Except(existingRoles))
            context.Roles.Add(new Role { Name = roleName });
        await context.SaveChangesAsync();
        var roles = await context.Roles.ToDictionaryAsync(r => r.Name);

        // 2) Platform admin
        var adminEmail = (config["Seed:AdminEmail"] ?? "admin@teacheros.local").ToLowerInvariant();
        // Keyed on the role as well as the seed email: an admin who changed their email in
        // Account settings must not get a second admin, on the seed password, at the next start.
        var adminRoleId = roles[RoleNames.PlatformAdmin].Id;
        if (!await context.UserRoles.AnyAsync(ur => ur.RoleId == adminRoleId)
            && !await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == adminEmail))
        {
            var admin = new User
            {
                FirstName = "Platform",
                LastName = "Admin",
                FirstNameAr = "مدير",
                LastNameAr = "المنصة",
                Email = adminEmail,
                PasswordHash = hasher.Hash(config["Seed:AdminPassword"] ?? "Admin123!")
            };
            context.Users.Add(admin);
            context.UserRoles.Add(new UserRole { UserId = admin.Id, RoleId = roles[RoleNames.PlatformAdmin].Id });
            logger.LogInformation("Seeded platform admin {Email}", adminEmail);
        }

        // 3) Demo tenant with teacher + students (development only)
        if (seedDemoData && !await context.Tenants.AnyAsync(t => t.Slug == "demo-physics-academy"))
        {
            // A year of subscription so local development is never blocked by the billing gate.
            var tenant = new Tenant { Name = "Demo Physics Academy", NameAr = "أكاديمية الفيزياء التجريبية", Slug = "demo-physics-academy", Type = TenantType.SoloTeacher, ApprovalStatus = TenantApprovalStatus.Approved, SubscribedUntilUtc = DateTime.UtcNow.AddYears(1) };
            context.Tenants.Add(tenant);

            var teacher = new User
            {
                TenantId = tenant.Id,
                FirstName = "Youssef",
                LastName = "Hassan",
                FirstNameAr = "يوسف",
                LastNameAr = "حسن",
                Email = "teacher@demo.local",
                PasswordHash = hasher.Hash("Teacher123!")
            };
            context.Users.Add(teacher);
            context.UserRoles.AddRange(
                new UserRole { UserId = teacher.Id, RoleId = roles[RoleNames.Teacher].Id },
                new UserRole { UserId = teacher.Id, RoleId = roles[RoleNames.CenterAdmin].Id });
            context.TeacherProfiles.Add(new TeacherProfile
            {
                TenantId = tenant.Id, UserId = teacher.Id, Specialization = "Physics"
            });

            string[][] sampleStudents =
            [
                ["Ali", "Ahmed", "علي", "أحمد"],
                ["Mona", "Samir", "منى", "سمير"],
                ["Omar", "Khaled", "عمر", "خالد"],
            ];
            foreach (var name in sampleStudents)
            {
                context.Students.Add(new Student
                {
                    TenantId = tenant.Id,
                    FirstName = name[0],
                    LastName = name[1],
                    FirstNameAr = name[2],
                    LastNameAr = name[3],
                    GradeLevel = "Grade 11",
                    EnrollmentDateUtc = DateTime.UtcNow
                });
            }
            logger.LogInformation("Seeded demo tenant with teacher teacher@demo.local");
        }

        // 4) Dr. Hussein Youssef's center (every environment)
        await SeedHusseinCenterAsync(context, roles, logger);

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// The first live center, carried over from the hosted database so a freshly created
    /// database comes up with it: same ids (student rows, QR cards and the NexusWa link all
    /// point at them), same password hash (the owner keeps his password), same branding.
    /// Skipped as soon as the tenant or the owner's email exists, so it never overwrites
    /// anything the owner changed later. The logo file itself lives in private storage and
    /// has to be copied separately.
    /// </summary>
    private static async Task SeedHusseinCenterAsync(
        AppDbContext context, Dictionary<string, Role> roles, ILogger logger)
    {
        var tenantId = Guid.Parse("688493c1-20ef-40ab-933b-5e26bf63af66");
        var userId = Guid.Parse("6e8b3ff4-9b67-449a-b9b6-3cbe4ce17760");
        const string slug = "dr-hussein-youssef";
        const string email = "husseinyoussef007@gmail.com";

        if (await context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == tenantId || t.Slug == slug)
            || await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == userId || u.Email == email))
            return;

        context.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = "Dr.hussein Youssef",
            NameAr = "منصة دكتور حسين يوسف",
            Slug = slug,
            Type = TenantType.SoloTeacher,
            IsActive = true,
            MaxStudents = 10000,
            MaxTeachers = 5,
            ApprovalStatus = TenantApprovalStatus.Approved,
            ApprovedAtUtc = new DateTime(2026, 11, 6, 15, 46, 1, DateTimeKind.Utc),
            SubscribedUntilUtc = new DateTime(2026, 12, 6, 15, 46, 1, DateTimeKind.Utc),
            WhatsAppGateway = TenantWhatsAppGateway.NexusWa,
            NexusWaInstanceId = "01a1b1a1-f1d5-73b8-a4be-12d069e5fcf9",
            LogoStoragePath = @"center-logos\c26d35f1c3b14a6d96a82a58e89ebe73.jpg",
            LogoContentType = "image/jpeg",
            BrandAccentColor = "#2cd093",
            BrandTagline = "سنصبح يوماً  ما نريد",
            BrandTaglineAr = "سنصبح يوماً  ما نريد",
            ProtectedLiveEnabled = true,
            WeeklyParentReportsEnabled = false,
            ParentReportLanguage = "ar"
        });

        context.Users.Add(new User
        {
            Id = userId,
            TenantId = tenantId,
            FirstName = "Hussein",
            LastName = "Youssef",
            FirstNameAr = "حسين",
            LastNameAr = "يوسف",
            Email = email,
            // The hash from the hosted database, not a known password.
            PasswordHash = "AQAAAAIAAYagAAAAEKcMdiQA1oGcjC1W8bGiQqrljfzFkMEh5xyoUJQEr58rGjOaKZhZq6SbUCNawiRv8Q==",
            IsActive = true,
            MustChangePassword = false
        });
        context.UserRoles.AddRange(
            new UserRole { UserId = userId, RoleId = roles[RoleNames.Teacher].Id },
            new UserRole { UserId = userId, RoleId = roles[RoleNames.CenterAdmin].Id });
        context.TeacherProfiles.Add(new TeacherProfile { TenantId = tenantId, UserId = userId });

        logger.LogInformation("Seeded center {Slug} with owner {Email}", slug, email);
    }
}
