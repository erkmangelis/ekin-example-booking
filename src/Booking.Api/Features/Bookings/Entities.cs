namespace Booking.Api.Features.Bookings;

/// <summary>The one business this app books for. There is always exactly one row, with <see cref="SingletonId"/>.</summary>
internal sealed class BusinessSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    public required string Name { get; set; }

    /// <summary>An IANA time zone such as <c>Europe/London</c>. Opening hours and every time a person sees are in it.</summary>
    public required string TimeZone { get; set; }

    public string? Tagline { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public string? ContactEmail { get; set; }

    /// <summary>ISO 4217 code for prices, such as <c>GBP</c>.</summary>
    public string Currency { get; set; } = "EUR";

    /// <summary>Free times start on multiples of this many minutes from the opening time.</summary>
    public int SlotStepMinutes { get; set; } = 15;

    /// <summary>How soon a customer may book: no sooner than this many minutes from now.</summary>
    public int MinNoticeMinutes { get; set; } = 120;

    /// <summary>How far ahead a customer may book, in days from today.</summary>
    public int MaxDaysAhead { get; set; } = 60;

    /// <summary>Customers may cancel online up to this many hours before the start.</summary>
    public int CancellationCutoffHours { get; set; } = 12;

    /// <summary>The reminder email goes this many hours before the start.</summary>
    public int ReminderLeadHours { get; set; } = 24;
}

internal sealed class Service
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public int DurationMinutes { get; set; }

    /// <summary>Time kept free after the service for cleaning up or notes; customers never see it.</summary>
    public int BufferMinutes { get; set; }

    /// <summary>In the currency's minor unit (cents, pence).</summary>
    public int PriceMinor { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }

    public List<StaffMember> Staff { get; } = [];
}

internal sealed class StaffMember
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? Title { get; set; }

    /// <summary>A colour key the calendar uses for this person's appointments: one of <see cref="StaffColors.All"/>.</summary>
    public string Color { get; set; } = StaffColors.All[0];

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }

    public List<Service> Services { get; } = [];

    public List<WorkingHours> Hours { get; } = [];
}

internal static class StaffColors
{
    public static readonly string[] All = ["sage", "plum", "amber", "sky", "rose", "slate"];
}

/// <summary>One stretch of work on a weekday, in the business's local time. Two rows on one day make a break between them.</summary>
internal sealed class WorkingHours
{
    public Guid Id { get; set; }

    public Guid StaffMemberId { get; set; }

    public DayOfWeek Day { get; set; }

    public TimeOnly Start { get; set; }

    public TimeOnly End { get; set; }
}

/// <summary>Whole days nobody can book: for one person, or for the whole business when <see cref="StaffMemberId"/> is null.</summary>
internal sealed class TimeOff
{
    public Guid Id { get; set; }

    public Guid? StaffMemberId { get; set; }

    public DateOnly FirstDay { get; set; }

    public DateOnly LastDay { get; set; }

    public string? Reason { get; set; }
}

internal enum AppointmentStatus
{
    Confirmed,
    Cancelled,
    NoShow,
}

internal enum AppointmentSource
{
    Online,
    Owner,
}

internal sealed class Appointment
{
    public Guid Id { get; set; }

    /// <summary>A short code customers can read out on the phone, such as <c>K7M2QX</c>.</summary>
    public required string Reference { get; set; }

    public Guid ServiceId { get; set; }

    public Service? Service { get; set; }

    public Guid StaffMemberId { get; set; }

    public StaffMember? StaffMember { get; set; }

    /// <summary>The service's name and price when it was booked, so later edits to the service don't rewrite history.</summary>
    public required string ServiceName { get; set; }

    public int PriceMinor { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset EndsAt { get; set; }

    /// <summary><see cref="EndsAt"/> plus the service's buffer: nothing else may start before it.</summary>
    public DateTimeOffset BlockedUntil { get; set; }

    public AppointmentStatus Status { get; set; }

    public AppointmentSource Source { get; set; }

    public required string CustomerName { get; set; }

    /// <summary>Required online; optional when the owner books for a walk-in or a phone call.</summary>
    public string? CustomerEmail { get; set; }

    public string? CustomerPhone { get; set; }

    public string? CustomerNote { get; set; }

    /// <summary>SHA-256 of the secret in the customer's manage link. The secret itself is never stored.</summary>
    public string? ManageTokenHash { get; set; }

    /// <summary>The same secret encrypted with the app's Data Protection keys, so the emails sent later can carry the link.</summary>
    public string? ManageTokenProtected { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public DateTimeOffset? ConfirmationSentAt { get; set; }

    public DateTimeOffset? ReminderSentAt { get; set; }

    public DateTimeOffset? CancellationSentAt { get; set; }

    /// <summary>Changes on every save; a stale copy cannot overwrite a newer one.</summary>
    public Guid Version { get; set; }
}
