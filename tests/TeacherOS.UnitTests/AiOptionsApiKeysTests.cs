using TeacherOS.Infrastructure.Ai;
using Xunit;

namespace TeacherOS.UnitTests;

public class AiOptionsApiKeysTests
{
    [Fact]
    public void ExpandApiKeys_MultipleKeys_OneSingleKeyCandidatePerKey()
    {
        var options = new AiOptions
        {
            Provider = "Gemini",
            ApiKeys = ["AIza-key1", "AIza-key2", "AIza-key3", "AIza-key4"],
            Model = "gemini-flash-latest",
            BaseUrl = "https://example.test",
            EmbeddingModel = "gemini-embedding-001",
            EmbeddingApiKey = "embed-key",
            Fallbacks = [new AiOptions { Provider = "OpenAI", ApiKey = "gsk_groq" }],
        };

        var expanded = options.ExpandApiKeys();

        Assert.Equal(4, expanded.Count);
        Assert.Equal(["AIza-key1", "AIza-key2", "AIza-key3", "AIza-key4"],
            expanded.Select(e => e.ApiKey));
        Assert.All(expanded, e =>
        {
            Assert.Equal("Gemini", e.Provider);
            Assert.Equal("gemini-flash-latest", e.Model);
            Assert.Equal("https://example.test", e.BaseUrl);
            Assert.Equal("gemini-embedding-001", e.EmbeddingModel);
            Assert.Equal("embed-key", e.EmbeddingApiKey);
            Assert.Null(e.ApiKeys);
            Assert.Null(e.Fallbacks); // the chain is expanded by the caller, never per-candidate
        });
    }

    [Fact]
    public void ExpandApiKeys_ApiKeyAndApiKeys_SingleKeyFirst_DuplicatesAndBlanksDropped()
    {
        var options = new AiOptions
        {
            ApiKey = "AIza-main",
            ApiKeys = ["AIza-extra", "AIza-main", "", "  ", "AIza-extra"],
        };

        var expanded = options.ExpandApiKeys();

        Assert.Equal(["AIza-main", "AIza-extra"], expanded.Select(e => e.ApiKey));
    }

    [Fact]
    public void ExpandApiKeys_NoKeys_ReturnsTheSameInstance()
    {
        // Same instance, not a clone: with no explicit key, ResolveApiKey falls through to the
        // *_API_KEY environment variables, and a clone must not lose that path.
        var options = new AiOptions();

        var expanded = options.ExpandApiKeys();

        Assert.Single(expanded);
        Assert.Same(options, expanded[0]);
    }

    [Fact]
    public void ExpandApiKeys_SingleKey_ReturnsTheSameInstance()
    {
        var options = new AiOptions { ApiKeys = ["AIza-only"] };

        var expanded = options.ExpandApiKeys();

        Assert.Single(expanded);
        Assert.Same(options, expanded[0]);
    }

    [Fact]
    public void ResolveApiKey_FallsBackToFirstNonEmptyApiKeysEntry()
    {
        var options = new AiOptions { ApiKeys = ["", "AIza-first-real", "AIza-second"] };

        Assert.Equal("AIza-first-real", options.ResolveApiKey());
    }

    [Fact]
    public void ResolveApiKey_ExplicitApiKeyWinsOverApiKeys()
    {
        var options = new AiOptions { ApiKey = "AIza-main", ApiKeys = ["AIza-other"] };

        Assert.Equal("AIza-main", options.ResolveApiKey());
    }

    [Fact]
    public void ResolveProvider_NamedWithoutAKey_IsNotConfigured()
    {
        // The shipped appsettings.json names Gemini with an empty key. That must mean "no AI", so
        // the free reader runs, not "send the document to Google and fail".
        var shipped = new AiOptions { Provider = "Gemini", ApiKey = "", ApiKeys = [] };
        if (shipped.ResolveApiKey() is null) // a developer machine may have a key in its environment
            Assert.Equal("stub", shipped.ResolveProvider());

        Assert.Equal("gemini", new AiOptions { Provider = "Gemini", ApiKey = "AIza-key" }.ResolveProvider());
        // A local OpenAI-compatible server needs no key.
        Assert.Equal("openai", new AiOptions { Provider = "OpenAI", BaseUrl = "http://localhost:11434/v1" }.ResolveProvider());
        // An explicit opt-out wins over any key.
        Assert.Equal("stub", new AiOptions { Provider = "Offline", ApiKey = "AIza-key" }.ResolveProvider());
    }

    [Fact]
    public void ResolveProvider_InfersProviderFromApiKeysEntry()
    {
        var gemini = new AiOptions { ApiKeys = ["AIza-something"] };
        var groq = new AiOptions { ApiKeys = ["gsk_something"] };

        Assert.Equal("gemini", gemini.ResolveProvider());
        Assert.Equal("openai", groq.ResolveProvider());
    }
}
