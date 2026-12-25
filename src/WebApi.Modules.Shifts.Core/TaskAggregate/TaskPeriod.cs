namespace soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

/// <summary>How a person's time with a task ended.</summary>
public enum TaskOutcome
{
    /// <summary>They still have it.</summary>
    Open,
    /// <summary>It reached a state its module calls closed while they had it.</summary>
    Finished,
    /// <summary>It went on to someone else, or to nobody (an editor submits a content to the desk).</summary>
    PassedOn,
    /// <summary>It was deleted or archived.</summary>
    Removed
}

/// <summary>
/// One person's time with one task, from when they got it until it was finished, passed on or removed. State changes on
/// the way do not split it. <see cref="State"/> is the task's state now, or the one it left them in; <see cref="DueAt"/> the
/// last deadline it had while they had it.
/// </summary>
public sealed record TaskPeriod(TrackedTask Task, string UserId, DateTimeOffset From, DateTimeOffset? To, TaskOutcome Outcome, string State,
    DateTimeOffset? DueAt)
{
    public bool Overlaps(DateTimeOffset from, DateTimeOffset to) => From < to && (To is null || To > from);

    /// <summary>Not done by its deadline: ended after it, or still open past it.</summary>
    public bool IsLate(DateTimeOffset now) => DueAt is { } due && Outcome != TaskOutcome.Removed && (To ?? now) > due;

    /// <summary>Every person's periods with <paramref name="task"/>; <paramref name="closed"/> tells its module's closed states.</summary>
    public static IReadOnlyList<TaskPeriod> Of(TrackedTask task, Func<TaskStep, bool> closed)
    {
        var periods = new List<TaskPeriod>();
        TaskPeriod? held = null;
        TaskStep? last = null;
        foreach (var step in task.InOrder)
        {
            var holder = closed(step) ? null : step.UserId;
            if (held is not null)
            {
                var removed = last!.To < step.From; // a gap: it was removed, and came back later
                if (removed || holder != held.UserId)
                {
                    var outcome = removed ? TaskOutcome.Removed : closed(step) ? TaskOutcome.Finished : TaskOutcome.PassedOn;
                    periods.Add(held with { To = last.To, Outcome = outcome, State = removed ? last.State : step.State });
                    held = null;
                }
                else held = held with { State = step.State, DueAt = step.DueAt };
            }
            if (held is null && holder is not null) held = new TaskPeriod(task, holder, step.From, null, TaskOutcome.Open, step.State, step.DueAt);
            last = step;
        }
        if (held is not null) periods.Add(last!.To is { } end ? held with { To = end, Outcome = TaskOutcome.Removed } : held);
        return periods;
    }
}
