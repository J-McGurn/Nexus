using Nexus.Domain.Ownership;

namespace Nexus.Domain.Tasks;

/// <summary>
/// A note a person writes on a task, kept apart from the task's history. It keeps its own edited time, and editing
/// or deleting one is not recorded in the history.
/// </summary>
public sealed class TaskComment : IOwnedByUser
{
    public const int TextMaxLength = 4000;

    private TaskComment()
    {
        Text = null!;
    }

    private TaskComment(Guid ownerId, Guid taskId, string text, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        TaskId = taskId;
        Text = text;
        CreatedUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid TaskId { get; private set; }

    public string Text { get; private set; }

    public DateTimeOffset CreatedUtc { get; private set; }

    /// <summary>When the text was last changed. Null means that it never was.</summary>
    public DateTimeOffset? EditedUtc { get; private set; }

    public static TaskComment Create(Guid ownerId, Guid taskId, string text, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty || taskId == Guid.Empty)
        {
            throw new ArgumentException("A comment needs an owner and a task.");
        }

        Guard(text);
        return new TaskComment(ownerId, taskId, text, now);
    }

    public bool Edit(string text, DateTimeOffset now)
    {
        Guard(text);
        if (text == Text)
        {
            return false;
        }

        Text = text;
        EditedUtc = now;
        return true;
    }

    private static void Guard(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.Length > TextMaxLength)
        {
            throw new ArgumentException($"A comment has at most {TextMaxLength} characters.", nameof(text));
        }
    }
}
