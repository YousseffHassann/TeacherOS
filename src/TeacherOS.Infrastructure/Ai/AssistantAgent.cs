using Anthropic;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Ai;

namespace TeacherOS.Infrastructure.Ai;

/// <summary>
/// Singleton holder for the assistant's Anthropic client, so scoped agents don't create
/// an HTTP client per request. Null client means the feature is off (no key configured) —
/// the agent loop has no stub equivalent, unlike <see cref="StubCompletionProvider"/>.
/// </summary>
public sealed class AssistantRuntime
{
    public AnthropicClient? Client { get; }
    public string Model { get; }

    public AssistantRuntime(IOptions<AiOptions> options)
    {
        var o = options.Value;
        var apiKey = o.ResolveApiKey();
        var enabled = !string.IsNullOrWhiteSpace(apiKey)
            && (o.Provider.Equals("Anthropic", StringComparison.OrdinalIgnoreCase)
                || o.Provider.Equals("Auto", StringComparison.OrdinalIgnoreCase));
        Client = enabled ? new AnthropicClient { ApiKey = apiKey } : null;
        Model = o.Model;
    }
}

/// <summary>
/// Teacher copilot on the Microsoft Agent Framework: the model decides which
/// <see cref="IAssistantTools"/> to call (find a student, fetch their facts) and the
/// framework runs the tool loop. Scoped, because the tools resolve tenant-scoped services.
/// </summary>
public sealed class AnthropicAssistantAgent(AssistantRuntime runtime, IAssistantTools tools) : IAssistantAgent
{
    public bool IsAvailable => runtime.Client is not null;

    public async Task<AssistantReplyDto> AskAsync(string message, CancellationToken ct = default)
    {
        var client = runtime.Client ?? throw new InvalidOperationException(
            "The assistant requires an Anthropic API key (Ai:ApiKey or ANTHROPIC_API_KEY).");

        AIAgent agent = client.AsAIAgent(
            model: runtime.Model,
            name: "TeacherAssistant",
            instructions: """
                You are the TeacherOS copilot for a private teacher. Answer questions about their
                students using the tools — never invent grades, attendance, or payment facts.
                Resolve a student's name to an id with find_students before calling
                get_student_summary; if several students match, ask which one is meant.
                Reply in the teacher's language (Arabic or English). Keep answers short and practical.
                """);

        // Tools are bound per request: they close over tenant-scoped services, so the
        // model can only reach the calling teacher's data.
        var runOptions = new ChatClientAgentRunOptions(new ChatOptions
        {
            MaxOutputTokens = 4000,
            Tools =
            [
                AIFunctionFactory.Create(
                    (string name) => tools.FindStudentsAsync(name, ct),
                    name: "find_students",
                    description: "Search this teacher's students by full or partial name. Returns up to 5 matches with their ids. Call this first to resolve a name to an id."),
                AIFunctionFactory.Create(
                    (string studentId) => tools.GetStudentSummaryAsync(studentId, ct),
                    name: "get_student_summary",
                    description: "Get a student's current facts: attendance, grade average, recent grades, and payment status. Pass the id returned by find_students."),
            ],
        });

        var response = await agent.RunAsync(message, options: runOptions, cancellationToken: ct);
        return new AssistantReplyDto(response.Text, runtime.Model);
    }
}
