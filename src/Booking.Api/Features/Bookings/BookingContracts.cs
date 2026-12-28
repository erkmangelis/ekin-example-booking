using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Booking.Api.Features.Bookings;

// What customers see before they book.

public sealed record BusinessResponse(
    string Name,
    string? Tagline,
    string? Address,
    string? Phone,
    string? ContactEmail,
    string TimeZone,
    string Currency,
    int MaxDaysAhead,
    int CancellationCutoffHours,
    IReadOnlyList<PublicServiceResponse> Services,
    IReadOnlyList<PublicStaffResponse> Staff);

public sealed record PublicServiceResponse(Guid Id, string Name, string? Description, int DurationMinutes, int PriceMinor, IReadOnlyList<Guid> StaffIds);

public sealed record PublicStaffResponse(Guid Id, string Name, string? Title);

public sealed record OpenDaysResponse(IReadOnlyList<DateOnly> Days);

public sealed record SlotsResponse(DateOnly Day, IReadOnlyList<SlotResponse> Slots);

public sealed record SlotResponse(DateTimeOffset Start, IReadOnlyList<Guid> StaffIds);

public sealed record CreateBookingRequest(
    Guid ServiceId,
    Guid? StaffId,
    DateTimeOffset Start,
    [property: Required, StringLength(Limits.Name, MinimumLength = 2)] string Name,
    [property: Required, EmailAddress, StringLength(Limits.Email)] string Email,
    [property: Phone, StringLength(Limits.Phone)] string? Phone,
    [property: StringLength(Limits.Text)] string? Note);

/// <summary>Returned once, when the booking is made: <see cref="ManageToken"/> is the secret in the manage link.</summary>
public sealed record BookingCreatedResponse(string ManageToken, CustomerBookingResponse Booking);

public sealed record CustomerBookingResponse(
    string Reference,
    string ServiceName,
    string StaffName,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Status,
    int PriceMinor,
    string Currency,
    string TimeZone,
    string CustomerName,
    string? CustomerEmail,
    bool CanCancel,
    DateTimeOffset CancelUntil,
    string BusinessName,
    string? BusinessAddress,
    string? BusinessPhone);

// The owner's side.

public sealed record AppointmentResponse(
    Guid Id,
    string Reference,
    Guid ServiceId,
    string ServiceName,
    Guid StaffId,
    string StaffName,
    string StaffColor,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Status,
    string Source,
    int PriceMinor,
    string CustomerName,
    string? CustomerEmail,
    string? CustomerPhone,
    string? CustomerNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt,
    DateTimeOffset? ConfirmationSentAt,
    DateTimeOffset? ReminderSentAt)
{
    internal static AppointmentResponse From(Appointment a) => new(
        a.Id,
        a.Reference,
        a.ServiceId,
        a.ServiceName,
        a.StaffMemberId,
        a.StaffMember?.Name ?? "",
        a.StaffMember?.Color ?? StaffColors.All[0],
        a.StartsAt,
        a.EndsAt,
        a.Status.ToString(),
        a.Source.ToString(),
        a.PriceMinor,
        a.CustomerName,
        a.CustomerEmail,
        a.CustomerPhone,
        a.CustomerNote,
        a.CreatedAt,
        a.CancelledAt,
        a.ConfirmationSentAt,
        a.ReminderSentAt);
}

public sealed record OwnerBookingRequest(
    Guid ServiceId,
    Guid StaffId,
    DateTimeOffset Start,
    [property: Required, StringLength(Limits.Name, MinimumLength = 2)] string Name,
    [property: EmailAddress, StringLength(Limits.Email)] string? Email,
    [property: Phone, StringLength(Limits.Phone)] string? Phone,
    [property: StringLength(Limits.Text)] string? Note);

public sealed record SettingsResponse(
    string Name,
    string? Tagline,
    string? Address,
    string? Phone,
    string? ContactEmail,
    string TimeZone,
    string Currency,
    int SlotStepMinutes,
    int MinNoticeMinutes,
    int MaxDaysAhead,
    int CancellationCutoffHours,
    int ReminderLeadHours)
{
    internal static SettingsResponse From(BusinessSettings s) => new(
        s.Name, s.Tagline, s.Address, s.Phone, s.ContactEmail, s.TimeZone, s.Currency,
        s.SlotStepMinutes, s.MinNoticeMinutes, s.MaxDaysAhead, s.CancellationCutoffHours, s.ReminderLeadHours);
}

public sealed record UpdateSettingsRequest(
    [property: Required, StringLength(Limits.Name, MinimumLength = 2)] string Name,
    [property: StringLength(Limits.Text)] string? Tagline,
    [property: StringLength(Limits.Text)] string? Address,
    [property: Phone, StringLength(Limits.Phone)] string? Phone,
    [property: EmailAddress, StringLength(Limits.Email)] string? ContactEmail,
    [property: Required, StringLength(64)] string TimeZone,
    [property: Required, RegularExpression("^[A-Z]{3}$")] string Currency,
    [property: Range(5, 60)] int SlotStepMinutes,
    [property: Range(0, 10080)] int MinNoticeMinutes,
    [property: Range(1, 365)] int MaxDaysAhead,
    [property: Range(0, 168)] int CancellationCutoffHours,
    [property: Range(1, 168)] int ReminderLeadHours);

public sealed record ServiceResponse(
    Guid Id, string Name, string? Description, int DurationMinutes, int BufferMinutes, int PriceMinor, bool IsActive, int SortOrder, IReadOnlyList<Guid> StaffIds)
{
    internal static ServiceResponse From(Service s) => new(
        s.Id, s.Name, s.Description, s.DurationMinutes, s.BufferMinutes, s.PriceMinor, s.IsActive, s.SortOrder, [.. s.Staff.Select(staff => staff.Id)]);
}

public sealed record SaveServiceRequest(
    [property: Required, StringLength(Limits.Name, MinimumLength = 2)] string Name,
    [property: StringLength(Limits.Text)] string? Description,
    [property: Range(5, 480)] int DurationMinutes,
    [property: Range(0, 120)] int BufferMinutes,
    [property: Range(0, 10_000_000)] int PriceMinor,
    bool IsActive,
    [property: Range(0, 1000)] int SortOrder,
    [property: Required, MaxLength(50)] Guid[] StaffIds);

/// <summary>Days travel as names ("Monday"), not numbers, so the JSON reads the same in every language.</summary>
public sealed record HoursResponse([property: JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))] DayOfWeek Day, TimeOnly Start, TimeOnly End);

public sealed record StaffResponse(
    Guid Id, string Name, string? Title, string Color, bool IsActive, int SortOrder, IReadOnlyList<Guid> ServiceIds, IReadOnlyList<HoursResponse> Hours)
{
    internal static StaffResponse From(StaffMember s) => new(
        s.Id,
        s.Name,
        s.Title,
        s.Color,
        s.IsActive,
        s.SortOrder,
        [.. s.Services.Select(service => service.Id)],
        [.. s.Hours.OrderBy(h => (((int)h.Day) + 6) % 7).ThenBy(h => h.Start).Select(h => new HoursResponse(h.Day, h.Start, h.End))]);
}

public sealed record SaveStaffRequest(
    [property: Required, StringLength(Limits.Name, MinimumLength = 2)] string Name,
    [property: StringLength(Limits.Name)] string? Title,
    [property: Required] string Color,
    bool IsActive,
    [property: Range(0, 1000)] int SortOrder,
    [property: Required, MaxLength(100)] Guid[] ServiceIds,
    [property: Required, MaxLength(28)] HoursRequest[] Hours);

public sealed record HoursRequest([property: JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))] DayOfWeek Day, TimeOnly Start, TimeOnly End);

public sealed record TimeOffResponse(Guid Id, Guid? StaffId, DateOnly FirstDay, DateOnly LastDay, string? Reason)
{
    internal static TimeOffResponse From(TimeOff t) => new(t.Id, t.StaffMemberId, t.FirstDay, t.LastDay, t.Reason);
}

public sealed record CreateTimeOffRequest(Guid? StaffId, DateOnly FirstDay, DateOnly LastDay, [property: StringLength(Limits.Name)] string? Reason);

public sealed record CustomerRequest([property: Required, EmailAddress, StringLength(Limits.Email)] string Email);

public sealed record CustomerExport(string Email, DateTimeOffset ExportedAt, IReadOnlyList<CustomerExportAppointment> Appointments);

public sealed record CustomerExportAppointment(
    string Reference, string Service, string StaffMember, DateTimeOffset Start, string Status, string Name, string? Email, string? Phone, string? Note, DateTimeOffset CreatedAt);

public sealed record CustomerErased(int Appointments);
