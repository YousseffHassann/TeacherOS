using System.Reflection;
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
}
