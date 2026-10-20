using TeacherOS.Application.Common;
using Xunit;

namespace TeacherOS.UnitTests;

public class RegistrationPhoneNumberTests
{
    [Theory]
    [InlineData("01012345678", "201012345678")]
    [InlineData("+20 101 234 5678", "201012345678")]
    [InlineData("00201012345678", "201012345678")]
    [InlineData("٠١٠١٢٣٤٥٦٧٨", "201012345678")]
    [InlineData("۰۱۰۱۲۳۴۵۶۷۸", "201012345678")]
    [InlineData("01512345678", "201512345678")]
    [InlineData("+44 7700 900123", "447700900123")]
    [InlineData("+966 50 123 4567", "966501234567")]
    [InlineData("00966501234567", "966501234567")]
    [InlineData("+٩٦٦٥٠١٢٣٤٥٦٧", "966501234567")]
    [InlineData("+1 (202) 555-0123", "12025550123")]
    [InlineData("+65 8123 4567", "6581234567")]
    [InlineData("1012345678", "201012345678")]         // national number that lost its 0
    [InlineData("201012345678", "201012345678")]       // country code without the plus
    [InlineData("+20 0101 234 5678", "201012345678")]  // trunk zero kept after the code
    [InlineData("+966 050 123 4567", "966501234567")]
    [InlineData("‎+966 50 123 4567", "966501234567")] // bidi mark from RTL text
    [InlineData("⁦010 1234 5678⁩", "201012345678")]
    [InlineData("010 1234 5678", "201012345678")] // non-breaking spaces
    [InlineData("010.1234.5678", "201012345678")]
    public void AcceptsSupportedFormats(string phone, string expected) =>
        Assert.Equal(expected, RegistrationPhoneNumber.TryNormalize(phone));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1234")]
    [InlineData("+0201012345678")]
    [InlineData("01012345678abc")]
    [InlineData("+2010123456789999")]
    [InlineData("0101+2345678")]
    [InlineData("12345678")]           // any 8 digits used to pass
    [InlineData("020 101 234 5678")]   // 0 + country code: the code would be doubled
    [InlineData("0223456789")]         // Cairo landline: no WhatsApp
    [InlineData("01312345678")]        // no Egyptian network on 013
    [InlineData("0101234567")]         // one digit short
    [InlineData("+966 40 123 4567")]   // Saudi landline
    [InlineData("966501234567")]       // foreign number without the plus reads as Egyptian
    public void RejectsInvalidNumbers(string? phone) =>
        Assert.Null(RegistrationPhoneNumber.TryNormalize(phone));

    [Fact]
    public void LocalNumbersUseConfiguredCountryCode() =>
        Assert.Equal("966501234567", RegistrationPhoneNumber.TryNormalize("0501234567", "966"));
}
