using TeacherOS.Application.Students;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// Mirrors web/src/app/core/grade-levels.spec.ts. The two implementations must agree, or an
/// imported student and a hand-entered one end up filed under different spellings of the same
/// class — so these cases are deliberately the same cases.
/// </summary>
public class GradeLevelsTests
{
    [Fact]
    public void Every_Catalog_Value_Normalizes_To_Itself()
    {
        foreach (var value in GradeLevels.Catalog)
            Assert.Equal(value, GradeLevels.Normalize(value));
    }

    [Theory]
    [InlineData("الصف الأول الثانوي", "Secondary 1")]
    [InlineData("الصف الثالث الثانوي", "Secondary 3")]
    [InlineData("الصف الثاني الإعدادي", "Preparatory 2")]
    [InlineData("الصف السادس الابتدائي", "Primary 6")]
    [InlineData("أولى ثانوي", "Secondary 1")]
    [InlineData("٣ ثانوي", "Secondary 3")]
    [InlineData("الروضة الثانية", "KG 2")]
    public void Matches_Arabic_Spellings(string raw, string expected) =>
        Assert.Equal(expected, GradeLevels.Normalize(raw));

    [Theory]
    [InlineData("secondary 1", "Secondary 1")]
    [InlineData("  Prep 3 ", "Preparatory 3")]
    [InlineData("sec2", "Secondary 2")]
    [InlineData("p4", "Primary 4")]
    [InlineData("KG1", "KG 1")]
    [InlineData("First primary", "Primary 1")]
    public void Matches_English_Shorthand(string raw, string expected) =>
        Assert.Equal(expected, GradeLevels.Normalize(raw));

    [Theory]
    // The ladder is 1..12 across primary/prep/secondary, so "Grade 10" is Secondary 1.
    [InlineData("Grade 1", "Primary 1")]
    [InlineData("grade 8", "Preparatory 2")]
    [InlineData("Grade 10", "Secondary 1")]
    [InlineData("12", "Secondary 3")]
    public void Maps_Bare_Ladder_Years(string raw, string expected) =>
        Assert.Equal(expected, GradeLevels.Normalize(raw));

    [Theory]
    // Not recognized with confidence -> returned trimmed but never rewritten into a wrong grade.
    [InlineData("  Nour Center group B ", "Nour Center group B")]
    [InlineData("Grade 14", "Grade 14")]
    [InlineData("Primary 9", "Primary 9")]
    public void Leaves_Unrecognized_Text_Alone(string raw, string expected) =>
        Assert.Equal(expected, GradeLevels.Normalize(raw));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Treats_Blank_As_No_Grade(string? raw) => Assert.Null(GradeLevels.Normalize(raw));

    [Fact]
    public void Recognises_Only_Exact_Catalog_Forms_As_Known()
    {
        Assert.True(GradeLevels.IsKnown("Secondary 1"));
        Assert.False(GradeLevels.IsKnown("secondary 1")); // canonical casing only
        Assert.False(GradeLevels.IsKnown("Grade 10"));
        Assert.False(GradeLevels.IsKnown(null));
    }

    [Fact]
    public void Survives_A_Number_Too_Large_To_Parse()
    {
        // A national ID landing in the grade column must not throw.
        const string id = "29001011234567890123";
        Assert.Equal(id, GradeLevels.Normalize(id));
    }
}
