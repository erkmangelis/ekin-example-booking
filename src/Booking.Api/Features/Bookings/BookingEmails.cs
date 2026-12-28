using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Booking.Api.Features.Bookings;

/// <summary>Settings for the customer-facing side, bound from <c>Booking</c>.</summary>
internal sealed class BookingOptions
{
    public const string SectionName = "Booking";

    /// <summary>Where customers open the app, such as <c>https://book.example.com</c>. Email links start with it.</summary>
    [Required]
    [Url]
    public string PublicUrl { get; set; } = "http://localhost:8080";

    /// <summary>Online bookings one address may make per minute.</summary>
    [Range(1, 1000)]
    public int BookingsPerMinute { get; set; } = 5;
}

/// <summary>Builds the customer's manage link, and keeps its secret encrypted so a later email can include it.</summary>
internal sealed class ManageLinks(IDataProtectionProvider dataProtection, IOptions<BookingOptions> options)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("Booking.ManageLink.v1");

    public string Protect(string token) => _protector.Protect(token);

    public string? UrlFor(Appointment appointment) => appointment.ManageTokenProtected is { } protectedToken
        ? $"{options.Value.PublicUrl.TrimEnd('/')}/b/{_protector.Unprotect(protectedToken)}"
        : null;
}

/// <summary>Asks for the pending booking emails to go out now rather than at the next scheduled sweep.</summary>
internal interface IBookingEmailQueue
{
    Task NotifyAsync(CancellationToken cancellationToken);
}

internal sealed class JobBookingEmailQueue(IJobQueue jobs) : IBookingEmailQueue
{
    public Task NotifyAsync(CancellationToken cancellationToken) =>
        jobs.EnqueueAsync<SendBookingEmailsJob, SendBookingEmails>(new SendBookingEmails(), cancellationToken);
}

internal sealed record SendBookingEmails;

/// <summary>Queued after each booking or cancellation, so the email goes out within seconds.</summary>
internal sealed class SendBookingEmailsJob(BookingEmailSweep sweep) : IJob<SendBookingEmails>, IRecurringJob
{
    public const string Name = "send-booking-emails";

    /// <summary>Every minute: sends reminders as they come due, and anything a queued job missed (the in-process queue loses jobs on restart).</summary>
    public const string Cron = "* * * * *";

    public Task RunAsync(SendBookingEmails args, CancellationToken cancellationToken) => sweep.RunAsync(cancellationToken);

    public Task RunAsync(CancellationToken cancellationToken) => sweep.RunAsync(cancellationToken);
}

/// <summary>
/// Sends every confirmation, reminder and cancellation email that is due, and records each one as
/// sent. The appointment row is the outbox: an email that failed is simply tried again next time.
/// </summary>
internal sealed partial class BookingEmailSweep(
    AppDbContext db,
    IEmailTransport transport,
    BookingEmailTemplates templates,
    IDistributedLock locks,
    TimeProvider time,
    ILogger<BookingEmailSweep> logger)
{
    private const int BatchSize = 50;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var held = await locks.TryAcquireAsync("booking-emails", cancellationToken);
        if (held is null)
        {
            return; // Another run is sending them.
        }

        var settings = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        var now = time.GetUtcNow();

        var confirmations = await db.Appointments.Include(a => a.StaffMember)
            .Where(a => a.Status == AppointmentStatus.Confirmed && a.ConfirmationSentAt == null && a.CustomerEmail != null && a.StartsAt > now)
            .OrderBy(a => a.CreatedAt).Take(BatchSize)
            .ToListAsync(cancellationToken);
        foreach (var appointment in confirmations)
        {
            await SendAsync(appointment, templates.Confirmation(settings, appointment), a => a.ConfirmationSentAt = now, cancellationToken);
        }

        var remindBefore = now.AddHours(settings.ReminderLeadHours);
        var reminders = (await db.Appointments.Include(a => a.StaffMember)
            .Where(a => a.Status == AppointmentStatus.Confirmed && a.ReminderSentAt == null && a.CustomerEmail != null
                && a.StartsAt > now && a.StartsAt <= remindBefore)
            .OrderBy(a => a.StartsAt).Take(BatchSize)
            .ToListAsync(cancellationToken))
            // Booked inside the reminder window: the confirmation was the reminder.
            .Where(a => a.CreatedAt < a.StartsAt.AddHours(-settings.ReminderLeadHours));
        foreach (var appointment in reminders)
        {
            await SendAsync(appointment, templates.Reminder(settings, appointment), a => a.ReminderSentAt = now, cancellationToken);
        }

        var cancellations = await db.Appointments.Include(a => a.StaffMember)
            .Where(a => a.Status == AppointmentStatus.Cancelled && a.CancellationSentAt == null && a.CustomerEmail != null && a.StartsAt > now)
            .OrderBy(a => a.CancelledAt).Take(BatchSize)
            .ToListAsync(cancellationToken);
        foreach (var appointment in cancellations)
        {
            await SendAsync(appointment, templates.Cancellation(settings, appointment), a => a.CancellationSentAt = now, cancellationToken);
        }
    }

    private async Task SendAsync(Appointment appointment, EmailMessage message, Action<Appointment> markSent, CancellationToken cancellationToken)
    {
        try
        {
            await transport.SendAsync(message, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSendFailed(logger, exception, appointment.Reference);
            return;
        }

        markSent(appointment);
        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Booking email for {Reference} failed; it is tried again on the next sweep.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string reference);
}

/// <summary>The customer emails. Every value is HTML-encoded; times are in the business's time zone.</summary>
internal sealed class BookingEmailTemplates(ManageLinks links)
{
    public EmailMessage Confirmation(BusinessSettings settings, Appointment appointment) => Render(
        settings,
        appointment,
        subject: $"Booked: {appointment.ServiceName} on {When(settings, appointment, "ddd d MMM")}",
        heading: "You're booked in",
        intro: $"Thanks, {FirstName(appointment)}. Here are the details of your appointment.",
        footer: $"Plans changed? You can cancel online up to {settings.CancellationCutoffHours} hours before.",
        actionLabel: "View or cancel booking");

    public EmailMessage Reminder(BusinessSettings settings, Appointment appointment) => Render(
        settings,
        appointment,
        subject: $"Reminder: {appointment.ServiceName} {When(settings, appointment, "ddd d MMM 'at' HH:mm")}",
        heading: "See you soon",
        intro: $"Hi {FirstName(appointment)}, this is a reminder of your upcoming appointment.",
        footer: "If you can't make it, please let us know as soon as you can.",
        actionLabel: "View booking");

    public EmailMessage Cancellation(BusinessSettings settings, Appointment appointment) => Render(
        settings,
        appointment,
        subject: $"Cancelled: {appointment.ServiceName} on {When(settings, appointment, "ddd d MMM")}",
        heading: "Your appointment is cancelled",
        intro: $"Hi {FirstName(appointment)}, this appointment has been cancelled.",
        footer: "We'd love to see you another time.",
        actionLabel: null);

    private EmailMessage Render(
        BusinessSettings settings, Appointment appointment, string subject, string heading, string intro, string footer, string? actionLabel)
    {
        var html = HtmlEncoder.Default;
        var when = When(settings, appointment, "dddd d MMMM yyyy, HH:mm");
        (string Label, string Value)[] details =
        [
            ("Service", appointment.ServiceName),
            ("When", when),
            ("With", appointment.StaffMember?.Name ?? ""),
            ("Reference", appointment.Reference),
            ("Where", settings.Address ?? settings.Name),
        ];
        var url = actionLabel is null ? null : links.UrlFor(appointment);

        var text = $"{heading}\n\n{intro}\n\n"
            + string.Join("\n", details.Where(d => d.Value.Length > 0).Select(d => $"{d.Label}: {d.Value}"))
            + (url is null ? "" : $"\n\n{actionLabel}: {url}")
            + $"\n\n{footer}\n\n{settings.Name}";

        var rows = string.Concat(details.Where(d => d.Value.Length > 0).Select(d =>
            $"<tr><td style=\"padding:4px 16px 4px 0;color:#6b6b63\">{html.Encode(d.Label)}</td><td style=\"padding:4px 0;font-weight:600\">{html.Encode(d.Value)}</td></tr>"));
        var button = url is null
            ? ""
            : $"<p style=\"margin:24px 0\"><a href=\"{html.Encode(url)}\" style=\"background:#2f5d50;color:#ffffff;padding:12px 20px;border-radius:8px;text-decoration:none;display:inline-block\">{html.Encode(actionLabel!)}</a></p>";
        var body = $"""
            <!doctype html>
            <html>
            <body style="margin:0;background:#f6f4ef;font-family:-apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif;color:#1f2420;line-height:1.5">
            <div style="max-width:520px;margin:0 auto;padding:32px 24px">
            <p style="font-size:14px;color:#6b6b63;margin:0 0 16px">{html.Encode(settings.Name)}</p>
            <div style="background:#ffffff;border-radius:12px;padding:28px">
            <h1 style="font-size:22px;margin:0 0 8px">{html.Encode(heading)}</h1>
            <p style="margin:0 0 20px">{html.Encode(intro)}</p>
            <table style="border-collapse:collapse;font-size:15px">{rows}</table>
            {button}
            <p style="margin:20px 0 0;color:#6b6b63;font-size:14px">{html.Encode(footer)}</p>
            </div>
            </div>
            </body>
            </html>
            """;

        return new EmailMessage(appointment.CustomerEmail!, subject, text, body);
    }

    private static string FirstName(Appointment appointment) => appointment.CustomerName.Split(' ', 2)[0];

    private static string When(BusinessSettings settings, Appointment appointment, string format) =>
        BusinessClock.For(settings.TimeZone).ToLocal(appointment.StartsAt).ToString(format, CultureInfo.GetCultureInfo("en-GB"));
}
