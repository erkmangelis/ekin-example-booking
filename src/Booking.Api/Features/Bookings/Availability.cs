namespace Booking.Api.Features.Bookings;

/// <summary>Converts between the business's wall clock and UTC, across daylight saving changes.</summary>
internal sealed class BusinessClock(TimeZoneInfo zone)
{
    public TimeZoneInfo Zone { get; } = zone;

    public static BusinessClock For(string timeZoneId) => new(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));

    public static bool IsKnownZone(string timeZoneId) => TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _);

    /// <summary>
    /// The instant a wall-clock time happens. A time skipped when clocks go forward moves forward by
    /// the gap (01:30 becomes 02:30); a time that happens twice when clocks go back takes the first.
    /// </summary>
    public DateTimeOffset ToUtc(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(local))
        {
            var rule = Zone.GetAdjustmentRules().FirstOrDefault(r => r.DateStart <= local && r.DateEnd >= local);
            local = local.Add(rule?.DaylightDelta ?? TimeSpan.FromHours(1));
        }

        var offset = Zone.IsAmbiguousTime(local)
            ? Zone.GetAmbiguousTimeOffsets(local).Max()
            : Zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    public DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(ToLocal(time.GetUtcNow()).DateTime);

    public DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(ToLocal(instant).DateTime);
}

/// <summary>A span of time, start inclusive and end exclusive.</summary>
internal readonly record struct Interval(DateTimeOffset Start, DateTimeOffset End)
{
    public bool Overlaps(Interval other) => Start < other.End && other.Start < End;
}

/// <summary>Everything the free-time calculation needs about one person on one day.</summary>
internal sealed record StaffDay(Guid StaffMemberId, IReadOnlyList<(TimeOnly Start, TimeOnly End)> Hours, bool IsOff, IReadOnlyList<Interval> Busy);

/// <summary>A time a customer can book, and who is free then.</summary>
internal sealed record Slot(DateTimeOffset Start, IReadOnlyList<Guid> StaffMemberIds);

/// <summary>The rules that turn opening hours and bookings into free times. No I/O, so it is easy to test.</summary>
internal static class Availability
{
    /// <param name="clock">The business's time zone.</param>
    /// <param name="day">The local day.</param>
    /// <param name="duration">How long the service takes.</param>
    /// <param name="buffer">Time kept free after it.</param>
    /// <param name="step">Free times start on multiples of this from each opening time.</param>
    /// <param name="earliest">No slot starts before this (now plus the minimum notice).</param>
    /// <param name="staff">The people who offer the service, with their hours and bookings that day.</param>
    public static IReadOnlyList<Slot> For(
        BusinessClock clock,
        DateOnly day,
        TimeSpan duration,
        TimeSpan buffer,
        TimeSpan step,
        DateTimeOffset earliest,
        IEnumerable<StaffDay> staff)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(step, TimeSpan.Zero);
        var free = new SortedDictionary<DateTimeOffset, List<Guid>>();

        foreach (var person in staff)
        {
            if (person.IsOff)
            {
                continue;
            }

            foreach (var (open, close) in person.Hours)
            {
                var openAt = clock.ToUtc(day, open);
                var closeAt = clock.ToUtc(day, close);
                for (var start = openAt; start + duration <= closeAt; start += step)
                {
                    if (start < earliest)
                    {
                        continue;
                    }

                    var needed = new Interval(start, start + duration + buffer);
                    if (person.Busy.Any(busy => busy.Overlaps(needed)))
                    {
                        continue;
                    }

                    if (!free.TryGetValue(start, out var people))
                    {
                        free[start] = people = [];
                    }

                    people.Add(person.StaffMemberId);
                }
            }
        }

        return [.. free.Select(pair => new Slot(pair.Key, pair.Value))];
    }
}
