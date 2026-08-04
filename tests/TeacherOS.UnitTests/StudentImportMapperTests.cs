using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class StudentImportMapperTests
{
    [Theory]
    // English, with the punctuation and casing teachers actually type.
    [InlineData("Name", StudentColumn.NameFull)]
    [InlineData("  student name  ", StudentColumn.NameFull)]
    [InlineData("Full Name", StudentColumn.NameFull)]
    [InlineData("First Name", StudentColumn.FirstNameEn)]
    [InlineData("Last_Name", StudentColumn.LastNameEn)]
    [InlineData("Grade Level", StudentColumn.GradeLevel)]
    [InlineData("Phone #", StudentColumn.PhoneNumber)]
    [InlineData("Mobile Number", StudentColumn.PhoneNumber)]
    [InlineData("Student Code", StudentColumn.ExternalCode)]
    [InlineData("Student ID", StudentColumn.ExternalCode)]
    // Arabic.
    [InlineData("الاسم", StudentColumn.NameFull)]
    [InlineData("اسم الطالب", StudentColumn.NameFull)]
    [InlineData("الصف", StudentColumn.GradeLevel)]
    [InlineData("رقم الهاتف", StudentColumn.PhoneNumber)]
    [InlineData("رقم الموبايل", StudentColumn.PhoneNumber)]
    [InlineData("رقم ولي الأمر", StudentColumn.ParentPhoneNumber)]
    [InlineData("رقم هاتف ولي الامر", StudentColumn.ParentPhoneNumber)]
    [InlineData("Gender", StudentColumn.Gender)]
    [InlineData("النوع", StudentColumn.Gender)]
    [InlineData("كود الطالب", StudentColumn.ExternalCode)]
    [InlineData("كود خارجي", StudentColumn.ExternalCode)]
    [InlineData("الكود الخارجي", StudentColumn.ExternalCode)]
    [InlineData("اسم العائلة", StudentColumn.LastNameAr)]
    public void Recognises_Common_Headers(string header, StudentColumn expected)
    {
        var map = StudentImportMapper.MapColumns([header]);

        Assert.Equal(0, map.IndexOf(expected));
    }

    [Theory]
    // Orthographic variation that means nothing to a teacher but everything to string equality.
    [InlineData("الإسم", "الاسم")]
    [InlineData("الصَّف", "الصف")]
    [InlineData("رقـم الهاتف", "رقم الهاتف")]
    public void Folds_Arabic_Header_Variants_Onto_The_Same_Key(string written, string canonical)
    {
        Assert.Equal(
            StudentImportMapper.NormalizeHeader(canonical),
            StudentImportMapper.NormalizeHeader(written));
    }

    [Theory]
    [InlineData("Male", "Male")]
    [InlineData("ذكر", "Male")]
    [InlineData("Female", "Female")]
    [InlineData("أنثى", "Female")]
    [InlineData("بنت", "Female")]
    [InlineData("", null)]
    public void Normalizes_Common_Gender_Values(string value, string? expected)
    {
        Assert.Equal(expected, StudentImportMapper.NormalizeGender(value));
    }

    [Fact]
    public void Reports_Headers_It_Does_Not_Understand()
    {
        var map = StudentImportMapper.MapColumns(["Name", "Grade", "Parent National ID", "Bus Route"]);

        Assert.Equal(["Parent National ID", "Bus Route"], map.UnmappedHeaders);
    }

    [Fact]
    public void Finds_The_Header_Below_A_Merged_Title_Banner()
    {
        // Google Sheets exports and teacher-made files routinely open with a title row.
        var grid = new SheetGrid(
        [
            new SheetRow(1, ["Nour Center — Grade 10 roster 2026", "", ""]),
            new SheetRow(2, ["", "", ""]),
            new SheetRow(3, ["الاسم", "الصف", "رقم الهاتف"]),
            new SheetRow(4, ["أحمد حسن", "الصف العاشر", "01012345678"]),
        ]);

        var located = StudentImportMapper.FindHeader(grid);

        Assert.NotNull(located);
        Assert.Equal(3, located!.Value.Header.RowNumber);
        Assert.Equal(0, located.Value.Map.IndexOf(StudentColumn.NameFull));
        Assert.Equal(2, located.Value.Map.IndexOf(StudentColumn.PhoneNumber));
    }

    [Fact]
    public void Returns_Null_When_No_Row_Looks_Like_A_Header()
    {
        var grid = new SheetGrid(
        [
            new SheetRow(1, ["some notes"]),
            new SheetRow(2, ["more notes"]),
        ]);

        Assert.Null(StudentImportMapper.FindHeader(grid));
    }

    [Theory]
    // The whole point: Excel ate the leading zero because the column was General.
    [InlineData("1012345678", "01012345678", true)]
    [InlineData("1112345678", "01112345678", true)]
    // Already correct, or unambiguous — must be left exactly as typed.
    [InlineData("01012345678", "01012345678", false)]
    [InlineData("+201012345678", "+201012345678", false)]
    [InlineData("0100-123-4567", "0100-123-4567", false)]
    // Not a 10-digit local mobile; nothing to repair.
    [InlineData("201012345678", "201012345678", false)]
    [InlineData("2345678", "2345678", false)]
    public void Repairs_Only_Phones_That_Lost_A_Leading_Zero(string input, string expected, bool repaired)
    {
        var (phone, wasRepaired) = StudentImportMapper.RepairPhone(input);

        Assert.Equal(expected, phone);
        Assert.Equal(repaired, wasRepaired);
    }

    [Fact]
    public void Splits_A_Four_Part_Arabic_Name_Into_First_Plus_Rest()
    {
        var parts = StudentImportMapper.SplitFullName("أحمد محمد حسن علي");

        Assert.NotNull(parts);
        Assert.Equal("أحمد", parts!.Value.First);
        Assert.Equal("محمد حسن علي", parts.Value.Last);
    }

    [Fact]
    public void Refuses_To_Split_A_Single_Token_Name()
    {
        // Better an explicit "add a family name" than inventing one.
        Assert.Null(StudentImportMapper.SplitFullName("أحمد"));
    }

    [Theory]
    [InlineData("أحمد حسن", true, false)]
    [InlineData("Ahmed Hassan", false, true)]
    public void Detects_Script_Of_A_Name_Cell(string value, bool arabic, bool latin)
    {
        Assert.Equal(arabic, StudentImportMapper.IsArabic(value));
        Assert.Equal(latin, StudentImportMapper.IsLatin(value));
    }
}
