using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Booking.Api.Features.Bookings;

/// <summary>What customers use, without an account: browse, pick a time, book, view and cancel through their link.</summary>
internal static class PublicBookingEndpoints
{
    public const string BookingRateLimit = "bookings";

    public static IServiceCollection AddBookings(this IServiceCollection services)
    {
        services.AddOptions<BookingOptions>()
            .BindConfiguration(BookingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<BookingService>();
        services.AddScoped<BookingEmailSweep>();
        services.AddScoped<BookingEmailTemplates>();
        services.AddScoped<IBookingEmailQueue, JobBookingEmailQueue>();
        services.AddSingleton<ManageLinks>();
        services.AddScoped<SendBookingEmailsJob>();
        services.AddRecurringJob<SendBookingEmailsJob>(SendBookingEmailsJob.Name, SendBookingEmailsJob.Cron);

        // A tighter limit than the global one for the one public write: a few bookings a minute per address.
        services.AddRateLimiter(options => options.AddPolicy(BookingRateLimit, context =>
        {
            if (!context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue.Enabled)
            {
                return RateLimitPartition.GetNoLimiter("disabled");
            }

            var perMinute = context.RequestServices.GetRequiredService<IOptions<BookingOptions>>().Value.BookingsPerMinute;
            return RateLimitPartition.GetFixedWindowLimiter(
                $"ip:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        }));
        return services;
    }

    public static RouteGroupBuilder MapPublicBookingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/public").WithTags("Public booking").AllowAnonymous();
        group.MapGet("/business", BusinessAsync).WithName("GetBusiness").WithSummary("The business, its services and its people");
        group.MapGet("/open-days", OpenDaysAsync).WithName("GetOpenDays").WithSummary("Local days with at least one free time for a service");
        group.MapGet("/slots", SlotsAsync).WithName("GetSlots").WithSummary("Free times for a service on one local day");
        group.MapPost("/bookings", BookAsync).RequireRateLimiting(BookingRateLimit).WithIdempotency().WithName("CreateBooking").WithSummary("Book a free time");
        group.MapGet("/bookings/{token}", GetBookingAsync).WithName("GetMyBooking").WithSummary("A booking, by the secret in its manage link");
        group.MapPost("/bookings/{token}/cancel", CancelAsync).RequireRateLimiting(BookingRateLimit).WithName("CancelMyBooking").WithSummary("Cancel a booking, up to the cut-off");
        return group;
    }

    private static async Task<Ok<BusinessResponse>> BusinessAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var settings = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        var services = await db.Services.AsNoTracking()
            .Where(s => s.IsActive)
            .Include(s => s.Staff.Where(staff => staff.IsActive))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);
        var staff = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new BusinessResponse(
            settings.Name,
            settings.Tagline,
            settings.Address,
            settings.Phone,
            settings.ContactEmail,
            settings.TimeZone,
            settings.Currency,
            settings.MaxDaysAhead,
            settings.CancellationCutoffHours,
            [.. services.Where(s => s.Staff.Count > 0).Select(s => new PublicServiceResponse(s.Id, s.Name, s.Description, s.DurationMinutes, s.PriceMinor, [.. s.Staff.Select(p => p.Id)]))],
            [.. staff.Select(s => new PublicStaffResponse(s.Id, s.Name, s.Title))]));
    }

    private static async Task<Results<Ok<OpenDaysResponse>, ProblemHttpResult>> OpenDaysAsync(
        Guid serviceId, Guid? staffId, DateOnly from, DateOnly to, BookingService bookings, CancellationToken cancellationToken)
    {
        if (to < from || to.DayNumber - from.DayNumber > 62)
        {
            return BookingProblems.BadRange();
        }

        var (days, error) = await bookings.OpenDaysAsync(serviceId, staffId, from, to, cancellationToken);
        return error == BookingError.None ? TypedResults.Ok(new OpenDaysResponse(days)) : BookingProblems.For(error);
    }

    private static async Task<Results<Ok<SlotsResponse>, ProblemHttpResult>> SlotsAsync(
        Guid serviceId, Guid? staffId, DateOnly day, BookingService bookings, CancellationToken cancellationToken)
    {
        var (slots, error) = await bookings.SlotsAsync(serviceId, staffId, day, cancellationToken);
        return error == BookingError.None
            ? TypedResults.Ok(new SlotsResponse(day, [.. slots.Select(s => new SlotResponse(s.Start, s.StaffMemberIds))]))
            : BookingProblems.For(error);
    }

    private static async Task<Results<Created<BookingCreatedResponse>, ProblemHttpResult>> BookAsync(
        CreateBookingRequest request, BookingService bookings, HttpContext http, CancellationToken cancellationToken)
    {
        var outcome = await bookings.BookOnlineAsync(
            new NewBooking(request.ServiceId, request.StaffId, request.Start, request.Name, request.Email, request.Phone, request.Note),
            cancellationToken);
        if (outcome.Appointment is not { } appointment)
        {
            return BookingProblems.For(outcome.Error);
        }

        var settings = await bookings.SettingsAsync(cancellationToken);
        await LoadStaffAsync(http, appointment, cancellationToken);
        return TypedResults.Created(
            ApiVersions.PathFor(http, $"public/bookings/{outcome.ManageToken}"),
            new BookingCreatedResponse(outcome.ManageToken!, CustomerView(settings, appointment, http)));
    }

    private static async Task<Results<Ok<CustomerBookingResponse>, NotFound>> GetBookingAsync(
        string token, AppDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var appointment = await FindByTokenAsync(db, token, cancellationToken);
        if (appointment is null)
        {
            return TypedResults.NotFound();
        }

        var settings = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        return TypedResults.Ok(CustomerView(settings, appointment, http));
    }

    private static async Task<Results<Ok<CustomerBookingResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        string token, AppDbContext db, BookingService bookings, HttpContext http, CancellationToken cancellationToken)
    {
        var appointment = await FindByTokenAsync(db, token, cancellationToken);
        if (appointment is null)
        {
            return TypedResults.NotFound();
        }

        var error = await bookings.CancelByCustomerAsync(appointment, cancellationToken);
        if (error != BookingError.None)
        {
            return BookingProblems.For(error);
        }

        var settings = await bookings.SettingsAsync(cancellationToken);
        return TypedResults.Ok(CustomerView(settings, appointment, http));
    }

    private static async Task<Appointment?> FindByTokenAsync(AppDbContext db, string token, CancellationToken cancellationToken)
    {
        if (!ManageToken.LooksValid(token))
        {
            return null;
        }

        var hash = ManageToken.Hash(token);
        return await db.Appointments.Include(a => a.StaffMember).FirstOrDefaultAsync(a => a.ManageTokenHash == hash, cancellationToken);
    }

    private static async Task LoadStaffAsync(HttpContext http, Appointment appointment, CancellationToken cancellationToken)
    {
        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        await db.Entry(appointment).Reference(a => a.StaffMember).LoadAsync(cancellationToken);
    }

    private static CustomerBookingResponse CustomerView(BusinessSettings settings, Appointment appointment, HttpContext http)
    {
        var time = http.RequestServices.GetRequiredService<TimeProvider>();
        var cancelUntil = appointment.StartsAt.AddHours(-settings.CancellationCutoffHours);
        return new CustomerBookingResponse(
            appointment.Reference,
            appointment.ServiceName,
            appointment.StaffMember?.Name ?? "",
            appointment.StartsAt,
            appointment.EndsAt,
            appointment.Status.ToString(),
            appointment.PriceMinor,
            settings.Currency,
            settings.TimeZone,
            appointment.CustomerName,
            appointment.CustomerEmail,
            appointment.Status == AppointmentStatus.Confirmed && time.GetUtcNow() <= cancelUntil,
            cancelUntil,
            settings.Name,
            settings.Address,
            settings.Phone);
    }
}

/// <summary>Problem responses with a stable <c>code</c> a front end can switch on.</summary>
internal static class BookingProblems
{
    public static ProblemHttpResult For(BookingError error) => error switch
    {
        BookingError.ServiceNotFound => Problem(StatusCodes.Status404NotFound, "service_not_found", "Service not found", "That service is not offered."),
        BookingError.StaffNotFound => Problem(StatusCodes.Status404NotFound, "staff_not_found", "Team member not found", "That person does not offer this service."),
        BookingError.OutsideBookingWindow => Problem(StatusCodes.Status422UnprocessableEntity, "outside_booking_window", "Not bookable", "That day is outside the booking window."),
        BookingError.SlotTaken => Problem(StatusCodes.Status409Conflict, "slot_taken", "Time no longer free", "Someone else just took that time, or it is no longer available. Pick another."),
        BookingError.TooLateToCancel => Problem(StatusCodes.Status422UnprocessableEntity, "too_late_to_cancel", "Too late to cancel online", "The online cancellation window has passed. Please call the business."),
        BookingError.AlreadyCancelled => Problem(StatusCodes.Status409Conflict, "already_cancelled", "Already cancelled", "This appointment is no longer active."),
        BookingError.NotCancellable => Problem(StatusCodes.Status409Conflict, "not_allowed", "Not allowed", "This change is not possible for this appointment."),
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };

    public static ProblemHttpResult BadRange() =>
        Problem(StatusCodes.Status400BadRequest, "bad_range", "Bad date range", "The range must run forwards and cover at most 62 days.");

    public static ProblemHttpResult Problem(int status, string code, string title, string detail) =>
        TypedResults.Problem(detail, statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
