namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

/// <summary>What became of a child unit's shift when its parent's was planned, moved or published (<see cref="ChildShiftOutcome.Status"/>).</summary>
public static class ChildShiftStatuses
{
    /// <summary>A Draft was made from the unit's template.</summary>
    public const string Created = "created";
    /// <summary>The unit had a shift at that time already: it was left alone and does not follow the parent's.</summary>
    public const string Existing = "existing";
    /// <summary>No shift was made; the reason says why.</summary>
    public const string Skipped = "skipped";
    /// <summary>It has the parent's new times.</summary>
    public const string Moved = "moved";
    public const string Published = "published";
    /// <summary>It stays a Draft; the reason says why.</summary>
    public const string NotPublished = "not-published";
}

/// <summary>Why a child unit's shift was not made or not published (<see cref="ChildShiftOutcome.Reason"/>).</summary>
public static class ChildShiftReasons
{
    /// <summary>The time crosses another shift of that unit (the detail names it).</summary>
    public const string Overlap = "overlap";
    /// <summary>The caller may not manage that unit's shifts.</summary>
    public const string Forbidden = "forbidden";
    /// <summary>The template's people could not be checked in Organization.</summary>
    public const string Members = "members";
    /// <summary>A published shift needs one lead.</summary>
    public const string NoLead = "no-lead";
}

/// <summary>What one change of a shift did to the shift of a unit below it.</summary>
/// <param name="ShiftId">The child unit's shift; null when none was made.</param>
/// <param name="Status">One of <c>created</c>, <c>existing</c>, <c>skipped</c>, <c>moved</c>, <c>published</c>, <c>not-published</c>.</param>
/// <param name="Reason">For <c>skipped</c> and <c>not-published</c>: <c>overlap</c>, <c>forbidden</c>, <c>members</c> or <c>no-lead</c>.</param>
/// <param name="Detail">The reason in words (English).</param>
/// <param name="Warnings">What a new draft still lacks, as for any clone of a template.</param>
public sealed record ChildShiftOutcome(Guid UnitId, string UnitNameEn, string UnitNameAr, int? ShiftId, string Status, string? Reason, string? Detail,
    IReadOnlyList<string> Warnings);

/// <summary>A shift of a unit below another shift's unit, as that shift's page shows it.</summary>
/// <param name="Follows">It was made with the parent shift: it moves, is published and is deleted with it. False for one
/// planned on its own that merely has the same times, and for one that has ended.</param>
/// <param name="DeletedWithParent">Deleting the parent shift now would delete this one too.</param>
public sealed record ChildShiftDto(ShiftDto Shift, bool Follows, bool DeletedWithParent);
