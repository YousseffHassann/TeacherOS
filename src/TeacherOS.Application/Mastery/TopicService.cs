using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Mastery;

/// <summary>
/// A question's topic as a client sends it: an existing topic's id, or a name to find (or
/// create) under the course's subject. The id wins when both are given, so a topic that came
/// from a bank question of another subject keeps its identity when the form is saved again.
/// Both empty means "no topic".
/// </summary>
public sealed record TopicRef(Guid? TopicId, string? TopicName)
{
    public bool IsEmpty => TopicId is null && string.IsNullOrWhiteSpace(TopicName);
}

public sealed record TopicDto(Guid Id, string Name);

/// <summary>Retags one saved question; an empty id and name clears its topic.</summary>
public sealed record QuestionTopicItem(Guid QuestionId, Guid? TopicId, string? TopicName);

/// <summary>Questions left out keep their topic.</summary>
public sealed record SetQuestionTopicsRequest(IReadOnlyList<QuestionTopicItem> Items);

public interface ITopicService
{
    /// <summary>The topics of the course's subject, for the topic pickers.</summary>
    Task<IReadOnlyList<TopicDto>> ListForCourseAsync(Guid courseId, CancellationToken ct = default);

    /// <summary>
    /// Turns topic refs into topic ids, aligned with <paramref name="refs"/> (null where a ref is
    /// empty). Names match the course subject's topics case-insensitively; a new name adds a
    /// topic to the unit of work, which the caller's save commits. An unknown id is rejected.
    /// </summary>
    Task<IReadOnlyList<Guid?>> ResolveAsync(Guid courseId, IReadOnlyList<TopicRef?> refs, CancellationToken ct = default);
}

public sealed class TopicService(IRepository<Topic> topics, IRepository<Course> courses) : ITopicService
{
    public const int MaxNameLength = 200;

    public async Task<IReadOnlyList<TopicDto>> ListForCourseAsync(Guid courseId, CancellationToken ct = default)
    {
        var course = await RequireCourseAsync(courseId, ct);
        return await topics.Query()
            .Where(t => t.SubjectId == course.SubjectId)
            .OrderBy(t => t.Name)
            .Select(t => new TopicDto(t.Id, t.Name))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid?>> ResolveAsync(
        Guid courseId, IReadOnlyList<TopicRef?> refs, CancellationToken ct = default)
    {
        var result = new Guid?[refs.Count];
        if (refs.All(r => r is null || r.IsEmpty)) return result;

        // Topics are tenant-owned, so the filtered query is the authorization for an id.
        var ids = refs.Where(r => r?.TopicId is not null).Select(r => r!.TopicId!.Value).Distinct().ToList();
        if (ids.Count > 0)
        {
            var known = await topics.Query().Where(t => ids.Contains(t.Id)).CountAsync(ct);
            if (known != ids.Count)
                throw new ConflictException(ValidationMessages.L(
                    "A selected topic was not found.", "لم يتم العثور على أحد الموضوعات المختارة."));
        }

        Course? course = null;
        Dictionary<string, Topic>? byName = null;
        for (var i = 0; i < refs.Count; i++)
        {
            var r = refs[i];
            if (r is null || r.IsEmpty) continue;
            if (r.TopicId is { } id)
            {
                result[i] = id;
                continue;
            }

            if (byName is null)
            {
                course = await RequireCourseAsync(courseId, ct);
                var subjectId = course.SubjectId;
                byName = (await topics.Query().Where(t => t.SubjectId == subjectId).ToListAsync(ct))
                    .GroupBy(t => Key(t.Name))
                    .ToDictionary(g => g.Key, g => g.First());
            }

            var name = Clean(r.TopicName!);
            if (!byName.TryGetValue(Key(name), out var topic))
            {
                topic = new Topic { TenantId = course!.TenantId, SubjectId = course.SubjectId, Name = name };
                await topics.AddAsync(topic, ct);
                byName[Key(name)] = topic;
            }
            result[i] = topic.Id;
        }
        return result;
    }

    private async Task<Course> RequireCourseAsync(Guid courseId, CancellationToken ct) =>
        await courses.GetByIdAsync(courseId, ct) ?? throw new NotFoundException(nameof(Course), courseId);

    private static string Clean(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length <= MaxNameLength ? trimmed : trimmed[..MaxNameLength].TrimEnd();
    }

    private static string Key(string name) => name.Trim().ToLowerInvariant();
}
