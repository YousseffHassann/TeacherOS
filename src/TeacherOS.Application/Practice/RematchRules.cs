using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Practice;

/// <summary>How a Rematch round is put together, kept pure so it can be tested on its own.</summary>
public static class RematchRules
{
    public const int QuestionsPerRound = 8;
    /// <summary>A round concentrates on the few weakest topics rather than touching everything.</summary>
    public const int MaxFocusTopics = 3;
    /// <summary>A bank question the student got right this recently is not served again.</summary>
    public static readonly TimeSpan RecentlyRightWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// The topics a round works on, weakest first: the Weak and Shaky ones; when there are none,
    /// the Solid ones, to keep them sharp. Mastered topics never need a Rematch.
    /// </summary>
    public static IReadOnlyList<TopicMasteryDto> FocusTopics(IEnumerable<TopicMasteryDto> topics)
    {
        var list = topics.ToList();
        var struggling = list.Where(t => t.Level is MasteryLevel.Weak or MasteryLevel.Shaky).ToList();
        var pool = struggling.Count > 0 ? struggling : list.Where(t => t.Level == MasteryLevel.Solid).ToList();
        return pool.OrderBy(t => t.Score).ThenBy(t => t.TopicName).Take(MaxFocusTopics).ToList();
    }

    /// <summary>
    /// Takes one question from each topic in turn (weakest topic first) until the round is full,
    /// so the weakest topic gets the most questions when the bank is thin elsewhere.
    /// </summary>
    public static List<T> Interleave<T>(IReadOnlyList<IReadOnlyList<T>> perTopic, int max)
    {
        var picked = new List<T>();
        for (var round = 0; picked.Count < max; round++)
        {
            var any = false;
            foreach (var questions in perTopic)
            {
                if (round >= questions.Count) continue;
                any = true;
                picked.Add(questions[round]);
                if (picked.Count == max) break;
            }
            if (!any) break;
        }
        return picked;
    }

    /// <summary>The Rematch format a bank question can be served as, or null when it cannot be
    /// graded on the spot (open questions, or a figure the copy would leave behind).</summary>
    public static RematchQuestionType? FormatOf(Question question)
    {
        if (question.Images.Count > 0) return null;
        return question.QuestionType switch
        {
            BankQuestionType.Mcq when question.Choices.Count >= 2 && question.Choices.Count(c => c.IsCorrect) == 1
                => RematchQuestionType.Mcq,
            BankQuestionType.TrueFalse when question.CorrectAnswer?.Trim().ToLowerInvariant() is "true" or "false"
                => RematchQuestionType.TrueFalse,
            BankQuestionType.FillBlank or BankQuestionType.ShortAnswer or BankQuestionType.Mathematical
                when !string.IsNullOrWhiteSpace(question.CorrectAnswer)
                => RematchQuestionType.ShortAnswer,
            _ => null
        };
    }
}
