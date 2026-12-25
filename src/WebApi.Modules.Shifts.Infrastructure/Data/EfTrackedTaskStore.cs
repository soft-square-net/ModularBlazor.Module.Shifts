using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data;

/// <summary><see cref="ITrackedTaskStore"/> over the scope's <see cref="ShiftsDbContext"/>.</summary>
public sealed class EfTrackedTaskStore(ShiftsDbContext db) : ITrackedTaskStore
{
    public Task<TrackedTask?> FindAsync(string module, string type, string itemId, CancellationToken ct) =>
        db.TrackedTasks.Include(t => t.Steps).SingleOrDefaultAsync(t => t.Module == module && t.Type == type && t.ItemId == itemId, ct);

    public void Add(TrackedTask task) => db.TrackedTasks.Add(task);

    public async Task<IReadOnlyList<TrackedTask>> HeldAsync(DateTimeOffset from, DateTimeOffset to, string? userId,
        IReadOnlyCollection<string> closedStateKeys, CancellationToken ct) =>
        await db.TrackedTasks.AsNoTracking().Include(t => t.Steps)
            .Where(t => t.Steps.Any(s => s.AssigneeKind == TaskStep.UserKind && (userId == null || s.AssigneeId == userId)
                                         && s.From < to && (s.To == null || s.To > from) && !closedStateKeys.Contains(s.StateKey)))
            .ToListAsync(ct);

    public async Task<DateTimeOffset?> RecordedSinceAsync(CancellationToken ct) =>
        await db.TrackedTasks.SelectMany(t => t.Steps).OrderBy(s => s.From).Select(s => (DateTimeOffset?)s.From).FirstOrDefaultAsync(ct);
}
