using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeacherOS.Infrastructure.Persistence;
using Xunit;

namespace TeacherOS.UnitTests;

public sealed class MigrationMetadataTests
{
    [Fact]
    public void EveryMigrationIsDiscoverableForAppDbContext()
    {
        var migrationTypes = typeof(AppDbContext).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(Migration).IsAssignableFrom(type))
            .ToList();

        Assert.NotEmpty(migrationTypes);
        foreach (var migrationType in migrationTypes)
        {
            Assert.NotNull(migrationType.GetCustomAttribute<MigrationAttribute>());
            Assert.Equal(
                typeof(AppDbContext),
                migrationType.GetCustomAttribute<DbContextAttribute>()?.ContextType);
        }
    }

    [Fact]
    public void ModelMatchesLatestMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=MigrationMetadataTests;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        using var context = new AppDbContext(options, new FakeTenantProvider());

        Assert.False(context.Database.HasPendingModelChanges());
    }
}
