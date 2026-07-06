using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Storage;
using Xunit;

namespace TeacherOS.UnitTests;

public class StreamTokenServiceTests
{
    private static readonly JwtOptions Jwt = new()
    {
        Issuer = "t",
        Audience = "t",
        SigningKey = "unit-test-signing-key-0123456789abcdef0123456789abcdef"
    };

    private readonly FakeClock _clock = new();
    private readonly HmacStreamTokenService _service;

    public StreamTokenServiceTests() => _service = new HmacStreamTokenService(Options.Create(Jwt), _clock);

    [Fact]
    public void ValidToken_Passes_AndCarriesUser()
    {
        var resourceId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var token = _service.Issue(resourceId, userId, TimeSpan.FromMinutes(15));
        var result = _service.Validate(token, resourceId);

        Assert.True(result.IsValid);
        Assert.Equal(userId, result.UserId);
    }

    [Fact]
    public void ExpiredToken_IsRejected()
    {
        var resourceId = Guid.NewGuid();
        var token = _service.Issue(resourceId, Guid.NewGuid(), TimeSpan.FromMinutes(15));

        _clock.UtcNow = _clock.UtcNow.AddMinutes(16);
        var result = _service.Validate(token, resourceId);

        Assert.False(result.IsValid);
        Assert.Contains("expired", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Token_BoundToResource_FailsForAnotherResource()
    {
        var token = _service.Issue(Guid.NewGuid(), Guid.NewGuid(), TimeSpan.FromMinutes(15));

        var result = _service.Validate(token, Guid.NewGuid());

        Assert.False(result.IsValid);
        Assert.Contains("different resource", result.FailureReason);
    }

    [Fact]
    public void TamperedToken_FailsSignature()
    {
        var resourceId = Guid.NewGuid();
        var token = _service.Issue(resourceId, Guid.NewGuid(), TimeSpan.FromMinutes(15));

        // Flip a character in the payload half.
        var parts = token.Split('.');
        var tampered = parts[0][..^2] + (parts[0][^2] == 'A' ? 'B' : 'A') + parts[0][^1] + "." + parts[1];

        Assert.False(_service.Validate(tampered, resourceId).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("a.b.c")]
    public void MalformedToken_IsRejected(string token)
    {
        Assert.False(_service.Validate(token, Guid.NewGuid()).IsValid);
    }

    [Fact]
    public void TokensFromDifferentKey_AreRejected()
    {
        var otherService = new HmacStreamTokenService(
            Options.Create(new JwtOptions
            {
                Issuer = "t", Audience = "t",
                SigningKey = "another-key-entirely-0123456789abcdef0123456789abcdef"
            }), _clock);

        var resourceId = Guid.NewGuid();
        var token = otherService.Issue(resourceId, Guid.NewGuid(), TimeSpan.FromMinutes(15));

        Assert.False(_service.Validate(token, resourceId).IsValid);
    }
}
