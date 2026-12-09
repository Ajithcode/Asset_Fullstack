namespace A360.MovementCustody.Api.Reservations;

/// <summary>Reservation Management settings (section Reservation).</summary>
public sealed class ReservationSettings
{
    public const string SectionName = "Reservation";

    /// <summary>Runs the worker that makes automatic check-outs and check-ins and closes ended reservations.</summary>
    public bool WorkerEnabled { get; set; } = true;

    public int WorkerIntervalSeconds { get; set; } = 60;

    /// <summary>Longest period an asset may be reserved for, unless its category has its own limit.</summary>
    public int DefaultMaxDurationHours { get; set; } = 72;

    /// <summary>Limit per asset category, e.g. { "Vehicles": 24, "IT Equipment": 72 }.</summary>
    public Dictionary<string, int> MaxDurationHoursByCategory { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How far ahead a reservation may start.</summary>
    public int MaxAdvanceDays { get; set; } = 365;

    /// <summary>Most periods a recurring reservation may have.</summary>
    public int MaxOccurrences { get; set; } = 52;

    /// <summary>Categories that can be reserved; every category when empty.</summary>
    public List<string> ReservableCategories { get; set; } = [];

    /// <summary>True: an approved reservation still needs Confirm Booking. False: approval books it.</summary>
    public bool RequireConfirmation { get; set; } = true;

    /// <summary>How long before the start the assets may be checked out.</summary>
    public int EarlyCheckOutMinutes { get; set; } = 60;

    /// <summary>Working hours and days (local time), for time slots and utilization.</summary>
    public int WorkdayStartHour { get; set; } = 9;

    public int WorkdayEndHour { get; set; } = 19;

    public int SlotMinutes { get; set; } = 60;

    /// <summary>Monday to Friday when empty. (Configuration adds to a list, so the default is not put in it.)</summary>
    public List<DayOfWeek> WorkingDays { get; set; } = [];

    public IReadOnlyList<DayOfWeek> Days =>
        WorkingDays.Count > 0
            ? WorkingDays.Distinct().ToList()
            : [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>Offset from UTC used for local days when a request does not give utcOffsetMinutes (e.g. 240 for Dubai).</summary>
    public int DefaultUtcOffsetMinutes { get; set; }

    /// <summary>Approval levels, in order. Department Head, Asset Manager and an optional Operations level when empty.</summary>
    public List<ReservationApprovalLevelSetting> ApprovalLevels { get; set; } = [];

    public IReadOnlyList<ReservationApprovalLevelSetting> Levels =>
        ApprovalLevels.Count > 0
            ? ApprovalLevels.Where(level => !string.IsNullOrWhiteSpace(level.Role)).ToList()
            :
            [
                new() { Role = "Department Head" },
                new() { Role = "Asset Manager" },
                new() { Role = "Operations", Optional = true, RequiredWhenHoursOver = 72, RequiredWhenAssetsOver = 5 }
            ];

    public int MaxDurationFor(string? category) =>
        category is not null && MaxDurationHoursByCategory.TryGetValue(category, out var hours) && hours > 0
            ? hours
            : Math.Max(1, DefaultMaxDurationHours);

    public bool IsReservable(string? category) =>
        ReservableCategories.Count == 0
        || (category is not null && ReservableCategories.Contains(category, StringComparer.OrdinalIgnoreCase));

    public bool IsWorkingDay(DayOfWeek day) => Days.Contains(day);

    public int StartHour => Math.Clamp(WorkdayStartHour, 0, 23);

    public int EndHour => Math.Clamp(WorkdayEndHour, StartHour + 1, 24);
}

/// <summary>One approval level. An optional level is needed only when one of its conditions is met.</summary>
public sealed class ReservationApprovalLevelSetting
{
    public string Role { get; set; } = string.Empty;

    /// <summary>When set, only this user (user name as in the sign-in token) may act on the level.</summary>
    public string? UserName { get; set; }

    public string? Name { get; set; }

    public bool Optional { get; set; }

    /// <summary>Optional level: needed when a period is longer than this many hours.</summary>
    public double? RequiredWhenHoursOver { get; set; }

    /// <summary>Optional level: needed when more than this many assets are reserved.</summary>
    public int? RequiredWhenAssetsOver { get; set; }

    public string? Condition =>
        !Optional
            ? null
            : string.Join(" or ", new[]
            {
                RequiredWhenHoursOver is { } hours ? $"Duration over {hours:0.#} hours" : null,
                RequiredWhenAssetsOver is { } assets ? $"More than {assets} assets" : null
            }.Where(text => text is not null)) is { Length: > 0 } text ? text : "Never (optional)";
}
