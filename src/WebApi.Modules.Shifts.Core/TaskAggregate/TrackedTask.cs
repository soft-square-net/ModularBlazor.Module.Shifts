namespace soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

/// <summary>What a work-item event says of an item: its data after the change, and who has it now (null: nobody).</summary>
public sealed record TaskSnapshot(string Title, string? Titles, string State, string? AssigneeKind, string? AssigneeId, Guid? UnitId,
    DateTimeOffset? DueAt);

/// <summary>
/// A work item of any module (a content, a post's review, a project, a decision) as the reports need it: what it is, and
/// its <see cref="Steps"/>, one per state and assignee it has had, with their times (tables <c>tracked_tasks</c> and
/// <c>tracked_task_steps</c>). Fed by the platform's work-item events; the item itself stays its module's.
/// </summary>
public sealed class TrackedTask : AggregateRoot<int>, ITenantOwned
{
    // The unique key (tenant 64 and these) stays under SQL Server's 900 bytes.
    public const int NameLength = 64;
    public const int ItemIdLength = 200;
    public const int TitleLength = 500;
    /// <summary>The titles by language as JSON; within Oracle's NVARCHAR2 limit.</summary>
    public const int TitlesLength = 2000;

    private readonly List<TaskStep> _steps = [];

    private TrackedTask() { } // EF Core

    public TrackedTask(string module, string type, string itemId)
    {
        Module = module;
        Type = type;
        ItemId = itemId;
    }

    public string TenantId { get; set; } = "";
    public string Module { get; private set; } = "";
    public string Type { get; private set; } = "";
    public string ItemId { get; private set; } = "";
    public string Title { get; private set; } = "";
    /// <summary>The titles by language as JSON, when the module gives them.</summary>
    public string? Titles { get; private set; }
    public Guid? UnitId { get; private set; }
    /// <summary>When the newest applied event happened.</summary>
    public DateTimeOffset ChangedAt { get; private set; }
    /// <summary>The item's version in its module, when its events carry one.</summary>
    public long? Sequence { get; private set; }
    /// <summary>Concurrency token: of two events of one item handled at once, the second fails and is retried.</summary>
    public int Revision { get; private set; }

    public IReadOnlyList<TaskStep> Steps => _steps;

    /// <summary>The steps in the order they happened.</summary>
    public IEnumerable<TaskStep> InOrder => _steps.OrderBy(s => s.From).ThenBy(s => s.Id);

    /// <summary>The item after a change. False when the event is older than what is known (it is then ignored).</summary>
    public bool Apply(TaskSnapshot now, DateTimeOffset at, long? sequence)
    {
        at = Stored(at);
        if (!IsNewer(at, sequence)) return false;
        Title = Cut(now.Title, TitleLength);
        Titles = now.Titles is { Length: <= TitlesLength } titles ? titles : null;
        UnitId = now.UnitId;
        Mark(at, sequence);

        var state = Cut(now.State, TaskStep.StateLength);
        var current = Current;
        if (current is not null && current.State == state && current.AssigneeKind == now.AssigneeKind && current.AssigneeId == now.AssigneeId)
        {
            current.DueAt = now.DueAt;
            return true;
        }
        current?.End(at);
        _steps.Add(new TaskStep($"{Module}:{Type}:{state}", state, now.AssigneeKind, now.AssigneeId, at) { DueAt = now.DueAt });
        return true;
    }

    /// <summary>The item left its module's work (deleted, archived). A newer event brings it back.</summary>
    public bool Remove(DateTimeOffset at, long? sequence)
    {
        at = Stored(at);
        if (!IsNewer(at, sequence)) return false;
        Mark(at, sequence);
        Current?.End(at);
        return true;
    }

    private TaskStep? Current => _steps.SingleOrDefault(s => s.To is null);

    private bool IsNewer(DateTimeOffset at, long? sequence) =>
        Revision == 0 || (sequence is { } next && Sequence is { } known ? next > known : at >= ChangedAt);

    private void Mark(DateTimeOffset at, long? sequence)
    {
        // Ordered by the module's version, a clock may still differ a little: the steps never run backwards.
        ChangedAt = at > ChangedAt ? at : ChangedAt;
        Sequence = sequence ?? Sequence;
        Revision++;
    }

    /// <summary>UTC in whole microseconds, what every engine keeps, so a stored time equals the event's.</summary>
    private static DateTimeOffset Stored(DateTimeOffset at) => new(at.UtcTicks - at.UtcTicks % 10, TimeSpan.Zero);

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}

/// <summary>A time in which an item had one state and one assignee; <see cref="To"/> is null while it lasts.</summary>
public sealed class TaskStep : EntityBase<int>
{
    public const int StateLength = 100;
    public const int StateKeyLength = 2 * TrackedTask.NameLength + StateLength + 2;
    public const int AssigneeKindLength = 16;
    public const int AssigneeIdLength = 200;
    public const string UserKind = "user";

    private TaskStep() { } // EF Core

    internal TaskStep(string stateKey, string state, string? assigneeKind, string? assigneeId, DateTimeOffset from)
    {
        StateKey = stateKey;
        State = state;
        AssigneeKind = assigneeKind;
        AssigneeId = assigneeId;
        From = from;
    }

    /// <summary><c>module:type:state</c>, so a query can leave out the states a module calls closed.</summary>
    public string StateKey { get; private set; } = "";
    public string State { get; private set; } = "";
    /// <summary><c>user</c>, <c>shift</c>, <c>role</c>, <c>unit</c> or <c>approvers</c>; null when nobody had it.</summary>
    public string? AssigneeKind { get; private set; }
    public string? AssigneeId { get; private set; }
    public DateTimeOffset From { get; private set; }
    public DateTimeOffset? To { get; private set; }
    /// <summary>
    /// The deadline during this step. Kept per step: the event that closes an item may no longer carry one, and whether
    /// the person before was late must not change with it.
    /// </summary>
    public DateTimeOffset? DueAt { get; internal set; }

    /// <summary>The person who had the item, when it was one person.</summary>
    public string? UserId => AssigneeKind == UserKind ? AssigneeId : null;

    internal void End(DateTimeOffset at) => To = at > From ? at : From;
}
