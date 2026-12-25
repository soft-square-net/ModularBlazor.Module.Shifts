using System.Text.Json;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

/// <summary>What the installed modules declare about their work items: closed states, names and pages.</summary>
public sealed class TaskTypes(IReadOnlyList<ModuleWorkItemTypes> modules)
{
    private readonly Dictionary<(string Module, string Type), WorkItemTypeDefinition> _types = modules
        .SelectMany(m => m.Types.Select(t => (Key: (m.ModuleId, t.Type), Type: t))).GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First().Type);

    /// <summary>The closed states as step keys (<see cref="TaskStep.StateKey"/>).</summary>
    public IReadOnlyCollection<string> ClosedStateKeys { get; } =
        [.. modules.SelectMany(m => m.Types.SelectMany(t => t.ClosedStates.Select(s => $"{m.ModuleId}:{t.Type}:{s}"))).Distinct(StringComparer.Ordinal)];

    public bool IsClosed(TaskStep step) => ClosedStateKeys.Contains(step.StateKey);

    public WorkItemTypeDefinition? Of(TrackedTask task) => _types.GetValueOrDefault((task.Module, task.Type));

    public static IReadOnlyDictionary<string, string>? TitlesOf(TrackedTask task) =>
        task.Titles is { } json ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) : null;
}

/// <summary>People's periods with tasks, read from the recorded steps and the modules' closed states of now.</summary>
public sealed class TaskPeriods(ITrackedTaskStore store, IWorkItemTypeCatalog catalog)
{
    private TaskTypes? _types;

    public async Task<TaskTypes> TypesAsync(CancellationToken ct) => _types ??= new TaskTypes(await catalog.ListAsync(ct));

    /// <summary>Every period that overlaps [from, to), of one person or of everyone, by its start.</summary>
    public async Task<IReadOnlyList<TaskPeriod>> InAsync(DateTimeOffset from, DateTimeOffset to, string? userId, CancellationToken ct)
    {
        var types = await TypesAsync(ct);
        return [.. (await store.HeldAsync(from, to, userId, types.ClosedStateKeys, ct))
            .SelectMany(t => TaskPeriod.Of(t, types.IsClosed))
            .Where(p => p.Overlaps(from, to) && (userId is null || p.UserId == userId))
            .OrderBy(p => p.From).ThenBy(p => p.Task.Id)];
    }

    public Task<DateTimeOffset?> RecordedSinceAsync(CancellationToken ct) => store.RecordedSinceAsync(ct);
}
