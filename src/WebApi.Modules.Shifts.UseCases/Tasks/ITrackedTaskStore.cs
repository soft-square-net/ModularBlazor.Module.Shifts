using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

/// <summary>The tracked tasks, in the scope's unit of work. An event handler never saves: the platform does, with the inbox row.</summary>
public interface ITrackedTaskStore
{
    /// <summary>One item with its steps, tracked.</summary>
    Task<TrackedTask?> FindAsync(string module, string type, string itemId, CancellationToken ct);

    void Add(TrackedTask task);

    /// <summary>
    /// The items a person (<paramref name="userId"/>, or anyone) had at some time in [from, to), with all their steps,
    /// read only. A step in one of <paramref name="closedStateKeys"/> does not count as having it.
    /// </summary>
    Task<IReadOnlyList<TrackedTask>> HeldAsync(DateTimeOffset from, DateTimeOffset to, string? userId, IReadOnlyCollection<string> closedStateKeys,
        CancellationToken ct);

    /// <summary>When the first recorded step began: the reports know no task before it. Null while there is none.</summary>
    Task<DateTimeOffset?> RecordedSinceAsync(CancellationToken ct);
}
