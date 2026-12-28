using System.Globalization;

namespace Booking.Api.UnitTests.Features.Bookings;

public sealed class AvailabilityTests
{
    private static readonly BusinessClock _london = BusinessClock.For("Europe/London");
    private static readonly Guid _maya = Guid.NewGuid();
    private static readonly Guid _tom = Guid.NewGuid();
    private static readonly DateOnly _winterDay = new(2027, 1, 12);

    [Fact]
    public void Free_times_step_from_the_opening_time_and_the_service_ends_by_closing()
    {
        var slots = Slots(_winterDay, duration: 60, staff: Day(_maya, ("09:00", "11:00")));

        Assert.Equal(["09:00", "09:15", "09:30", "09:45", "10:00"], Times(slots));
    }

    [Fact]
    public void A_break_splits_the_day()
    {
        var slots = Slots(_winterDay, duration: 30, step: 30, staff: Day(_maya, ("09:00", "10:00"), ("11:00", "12:00")));

        Assert.Equal(["09:00", "09:30", "11:00", "11:30"], Times(slots));
    }

    [Fact]
    public void A_booking_blocks_its_time_and_its_buffer_and_a_new_booking_needs_room_for_its_own_buffer()
    {
        // Existing 10:00-10:30 plus a 15 minute buffer: busy until 10:45.
        var busy = new Interval(At(_winterDay, "10:00"), At(_winterDay, "10:45"));
        var slots = Slots(_winterDay, duration: 30, buffer: 15, staff: Day(_maya, [busy], ("09:00", "12:00")));

        // 09:15 would run with its buffer to 10:00, which is fine; 09:30 would run into the booking.
        Assert.Contains("09:15", Times(slots));
        Assert.DoesNotContain("09:30", Times(slots));
        Assert.DoesNotContain("10:30", Times(slots));
        Assert.Contains("10:45", Times(slots));
    }

    [Fact]
    public void Nothing_starts_before_the_earliest_time()
    {
        var slots = Slots(_winterDay, duration: 30, earliest: At(_winterDay, "10:20"), staff: Day(_maya, ("09:00", "11:00")));

        Assert.Equal("10:30", Times(slots)[0]);
    }

    [Fact]
    public void A_day_off_has_no_times()
    {
        var off = new StaffDay(_maya, [(new TimeOnly(9, 0), new TimeOnly(17, 0))], IsOff: true, []);

        Assert.Empty(Slots(_winterDay, duration: 30, staff: off));
    }

    [Fact]
    public void Anyone_lists_each_time_once_with_everyone_free_then()
    {
        var slots = Slots(_winterDay, duration: 60, step: 60, staff: [.. Day(_maya, ("09:00", "11:00")), .. Day(_tom, ("10:00", "12:00"))]);

        Assert.Equal(["09:00", "10:00", "11:00"], Times(slots));
        Assert.Equal([_maya, _tom], slots[1].StaffMemberIds);
    }

    [Fact]
    public void Opening_hours_keep_their_wall_clock_time_across_daylight_saving()
    {
        // London: GMT (UTC+0) on 27 March 2027, BST (UTC+1) from 28 March.
        var before = Slots(new DateOnly(2027, 3, 27), duration: 60, step: 60, staff: Day(_maya, ("09:00", "10:00")));
        var after = Slots(new DateOnly(2027, 3, 29), duration: 60, step: 60, staff: Day(_maya, ("09:00", "10:00")));

        Assert.Equal(new DateTimeOffset(2027, 3, 27, 9, 0, 0, TimeSpan.Zero), Assert.Single(before).Start);
        Assert.Equal(new DateTimeOffset(2027, 3, 29, 8, 0, 0, TimeSpan.Zero), Assert.Single(after).Start);
    }

    [Fact]
    public void A_time_skipped_by_the_clocks_going_forward_moves_to_after_the_gap()
    {
        var instant = _london.ToUtc(new DateOnly(2027, 3, 28), new TimeOnly(1, 30));

        Assert.Equal(new TimeOnly(2, 30), TimeOnly.FromDateTime(_london.ToLocal(instant).DateTime));
    }

    [Fact]
    public void A_time_that_happens_twice_when_the_clocks_go_back_is_the_first_one()
    {
        // 01:30 on 31 October 2027 happens at 00:30 UTC (BST) and again at 01:30 UTC (GMT).
        var instant = _london.ToUtc(new DateOnly(2027, 10, 31), new TimeOnly(1, 30));

        Assert.Equal(new DateTimeOffset(2027, 10, 31, 0, 30, 0, TimeSpan.Zero), instant);
    }

    private static IReadOnlyList<Slot> Slots(DateOnly day, int duration, int buffer = 0, int step = 15, DateTimeOffset? earliest = null, params StaffDay[] staff) =>
        Availability.For(_london, day, TimeSpan.FromMinutes(duration), TimeSpan.FromMinutes(buffer), TimeSpan.FromMinutes(step), earliest ?? DateTimeOffset.MinValue, staff);

    private static StaffDay[] Day(Guid staff, params (string Start, string End)[] hours) => Day(staff, [], hours);

    private static StaffDay[] Day(Guid staff, Interval[] busy, params (string Start, string End)[] hours) =>
        [new StaffDay(staff, [.. hours.Select(h => (TimeOnly.Parse(h.Start, CultureInfo.InvariantCulture), TimeOnly.Parse(h.End, CultureInfo.InvariantCulture)))], IsOff: false, busy)];

    private static DateTimeOffset At(DateOnly day, string time) => _london.ToUtc(day, TimeOnly.Parse(time, CultureInfo.InvariantCulture));

    private static string[] Times(IReadOnlyList<Slot> slots) =>
        [.. slots.Select(slot => _london.ToLocal(slot.Start).ToString("HH:mm", CultureInfo.InvariantCulture))];
}
