using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

/// <summary>
/// Records every module's work-item events (assigned, state changed, removed) as <see cref="TrackedTask"/>s for the
/// reports. Shifts does not know the modules: a new one that publishes work items is reported on without a change here.
/// Runs in the platform's inbox transaction, so it never saves and a second delivery is dropped.
/// </summary>
public sealed class WorkItemEventsHandler(ITrackedTaskStore tasks, IOptions<ShiftOptions> options, ILogger<WorkItemEventsHandler> log)
    : IIntegrationEventHandler
{
    /// <summary>The subscription patterns of this handler (also in the manifest's Subscriptions).</summary>
    public static IReadOnlyList<string> Patterns { get; } = [WorkItemEvents.AnyAssigned, WorkItemEvents.AnyStateChanged, WorkItemEvents.AnyRemoved];

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        if (WorkItemEvents.IsRemoved(envelope.Type))
        {
            var removed = envelope.DataAs<WorkItemRemoved>();
            if (IsTracked(removed.Ref) && await FindAsync(removed.Ref, ct) is { } known) known.Remove(envelope.OccurredAt, removed.Sequence);
            return;
        }

        var item = WorkItemEvents.IsAssigned(envelope.Type) ? envelope.DataAs<WorkItemAssigned>().Item : envelope.DataAs<WorkItemStateChanged>().Item;
        if (!IsTracked(item.Ref)) return;
        var task = await FindAsync(item.Ref, ct);
        if (task is null) tasks.Add(task = new TrackedTask(item.Ref.Module, item.Ref.Type, item.Ref.Id));

        // An assignee id longer than the column belongs to no user of the platform: the task then has nobody.
        var assignee = item.Assignee is { Id.Length: <= TaskStep.AssigneeIdLength } one ? one : null;
        task.Apply(new TaskSnapshot(item.Title, item.Titles is { Count: > 0 } titles ? JsonSerializer.Serialize(titles, IntegrationEnvelope.JsonOptions) : null,
                item.State, assignee?.Kind.ToString().ToLowerInvariant(), assignee?.Id,
                Guid.TryParse(item.UnitId, out var unit) ? unit : null, item.DueAt?.ToUniversalTime()),
            envelope.OccurredAt, item.Sequence);
    }

    private Task<TrackedTask?> FindAsync(WorkItemRef item, CancellationToken ct) => tasks.FindAsync(item.Module, item.Type, item.Id, ct);

    private bool IsTracked(WorkItemRef item)
    {
        if (options.Value.IsIgnoredTask(item.Module, item.Type)) return false;
        if (item is { Module.Length: <= TrackedTask.NameLength, Type.Length: <= TrackedTask.NameLength, Id.Length: <= TrackedTask.ItemIdLength }) return true;
        log.LogWarning("Work item {Item} is not recorded for the reports: its reference is too long.", item);
        return false;
    }
}
