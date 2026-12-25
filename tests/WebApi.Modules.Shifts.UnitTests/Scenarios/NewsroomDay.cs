using Ardalis.Specification;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases;
using soft.square.net.WebApi.Modules.Shifts.UseCases;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.CheckIn;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.CheckOut;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.CheckOutMember;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Handover;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Publish;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.Scenarios;

/// <summary>
/// A newsroom desk through one day, for scenario tests: several shifts of the fixture's section (categories politics and
/// economy) in an in-memory store, people who act in turn through the real handlers, the module's clock ticking, and a
/// grant store that keeps what the handlers wrote and answers "who may do X now" the way the host evaluates windows.
/// The day is <see cref="TestClock.Start"/>'s date, in UTC; <see cref="Go"/> moves the clock to a time of it.
/// </summary>
public sealed class NewsroomDay
{
    /// <summary>The tenant's shift admin: plans and publishes, holds <c>shifts.manage</c> tenant-wide.</summary>
    public const string Chief = "chief";

    /// <summary>One of the section's scopes: a grant on it is a right on the politics desk's contents.</summary>
    public const string Politics = "category:politics";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly List<Shift> _shifts = [];
    private readonly List<(string Source, NewGrant Grant)> _grants = [];
    private readonly HashSet<string> _admins = [Chief];
    private string _user = Chief;

    public NewsroomDay()
    {
        F = new ShiftsFixture(Chief);
        F.Access.UserId.Returns(_ => _user);
        F.Access.HasPermissionAsync(ShiftPermissions.Manage, Arg.Any<CancellationToken>()).Returns(_ => _admins.Contains(_user));
        F.Access.HasPermissionAsync(ShiftPermissions.Manage, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => _admins.Contains(_user));

        F.Shifts.FirstOrDefaultAsync(Arg.Any<ISpecification<Shift>>(), Arg.Any<CancellationToken>())
            .Returns(call => _shifts.FirstOrDefault(s => call.Arg<ISpecification<Shift>>().IsSatisfiedBy(s)));
        F.ShiftReader.FirstOrDefaultAsync(Arg.Any<ISpecification<Shift>>(), Arg.Any<CancellationToken>())
            .Returns(call => _shifts.FirstOrDefault(s => call.Arg<ISpecification<Shift>>().IsSatisfiedBy(s)));
        F.Shifts.ListAsync(Arg.Any<ISpecification<Shift>>(), Arg.Any<CancellationToken>())
            .Returns(call => _shifts.Where(s => call.Arg<ISpecification<Shift>>().IsSatisfiedBy(s)).ToList());
        F.Shifts.AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>()).Returns(call => Stored(call.Arg<Shift>()));

        F.Grants.ReplaceSourceAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<NewGrant>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var source = call.ArgAt<string>(0);
                _grants.RemoveAll(g => g.Source == source);
                _grants.AddRange(call.ArgAt<IReadOnlyCollection<NewGrant>>(1).Select(g => (source, g)));
                return Task.CompletedTask;
            });

        Clock = new ShiftClockRun(F.Shifts, F.SectionReader, F.Thresholds, F.ShiftGrants, F.Notices, F.Caller,
            NullLogger<ShiftClockRun>.Instance);
    }

    public ShiftsFixture F { get; }

    public ShiftClockRun Clock { get; }

    public DateTimeOffset Now => F.Clock.Now;

    /// <summary><paramref name="hour"/>:<paramref name="minute"/> UTC of the scenario's day (24 and later: the next day).</summary>
    public static DateTimeOffset At(int hour, int minute = 0) =>
        new DateTimeOffset(TestClock.Start.Date, TimeSpan.Zero).AddHours(hour).AddMinutes(minute);

    /// <summary>Moves the clock to that time of the day (backwards too).</summary>
    public void Go(int hour, int minute = 0) => GoTo(At(hour, minute));

    public void GoTo(DateTimeOffset at) => F.Clock.Advance(at - F.Clock.Now);

    /// <summary>The next calls are made by <paramref name="userId"/>.</summary>
    public NewsroomDay As(string userId)
    {
        _user = userId;
        return this;
    }

    /// <summary>A shift added to the store, with the next id.</summary>
    public Shift Stored(Shift shift)
    {
        if (shift.Id == 0) shift.WithId(_shifts.Count + 1);
        _shifts.Add(shift);
        F.ShiftRows.Add(shift);
        return shift;
    }

    public Shift Find(int id) => _shifts.Single(s => s.Id == id);

    /// <summary>A Draft shift of the section from <paramref name="from"/> to <paramref name="to"/> (hours of the day).</summary>
    public Shift Plan(int from, int to, params RotaAssignment[] rota) => Stored(Shift.Create(1, At(from), At(to), rota));

    public async Task<ShiftDto> PublishAsync(Shift shift)
    {
        var previous = _user;
        _user = Chief;
        try { return Ok(await new PublishShiftHandler(F.Changes, F.Authority, F.Followers, F.Notices).Handle(new PublishShiftCommand(shift.Id), Ct)); }
        finally { _user = previous; }
    }

    /// <summary>The current user checks in (or, with <paramref name="userId"/>, checks that person in).</summary>
    public async Task<ShiftDto> CheckInAsync(Shift shift, string? userId = null) => Ok(await TryCheckInAsync(shift, userId));

    public async Task<Result<ShiftDto>> TryCheckInAsync(Shift shift, string? userId = null) =>
        await new CheckInHandler(F.Changes, F.Caller, F.Authority, F.Thresholds, F.Notices).Handle(new CheckInCommand(shift.Id, userId), Ct);

    public async Task<ShiftDto> CheckOutMemberAsync(Shift shift, string userId) => Ok(await TryCheckOutMemberAsync(shift, userId));

    public async Task<Result<ShiftDto>> TryCheckOutMemberAsync(Shift shift, string userId) =>
        await new CheckOutMemberHandler(F.Changes, F.Caller, F.Authority, F.Notices).Handle(new CheckOutMemberCommand(shift.Id, userId), Ct);

    public async Task<ShiftDto> HandoverAsync(Shift shift, string note) => Ok(await TryHandoverAsync(shift, note));

    public async Task<Result<ShiftDto>> TryHandoverAsync(Shift shift, string note) =>
        await new WriteHandoverHandler(F.Changes, F.Caller, F.Notices).Handle(new WriteHandoverCommand(shift.Id, note), Ct);

    public async Task<ShiftDto> CheckOutShiftAsync(Shift shift) =>
        Ok(await new CheckOutShiftHandler(F.Changes, F.Caller, F.Authority, F.Notices).Handle(new CheckOutShiftCommand(shift.Id), Ct));

    public Task<ClockTick> TickAsync() => Clock.TickAsync(Ct);

    /// <summary>Whether <paramref name="userId"/> holds <paramref name="permission"/> on <paramref name="scope"/> now.</summary>
    public bool Holds(string userId, string permission, string scope = Politics) => Holders(permission, scope).Contains(userId);

    /// <summary>Everyone who holds <paramref name="permission"/> on <paramref name="scope"/> now, in order.</summary>
    public string[] Holders(string permission, string scope = Politics) =>
        [.. _grants.Select(g => g.Grant).Where(g => g.Permission == permission && g.Scope == scope
                && (g.ValidFrom ?? DateTimeOffset.MinValue) <= Now && Now < (g.ValidTo ?? DateTimeOffset.MaxValue))
            .Select(g => g.UserId).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>The event types published for one shift, in order.</summary>
    public string[] EventsOf(Shift shift) => [.. F.Published.Where(e => e.Subject == $"shift:{shift.Id}").Select(e => e.Type)];

    /// <summary>The data of one shift's events of one type.</summary>
    public T[] EventsOf<T>(Shift shift, string type) =>
        [.. F.Published.Where(e => e.Subject == $"shift:{shift.Id}" && e.Type == type).Select(e => (T)e.Data)];

    /// <summary>A member's status on a shift, as the shift's page shows it now.</summary>
    public static string StatusOf(ShiftDto shift, string userId) => shift.Rota.First(m => m.UserId == userId).Status;

    private static T Ok<T>(Result<T> result)
    {
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        return result.Value;
    }
}
