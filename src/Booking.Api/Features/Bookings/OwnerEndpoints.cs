using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Booking.Api.Features.Bookings;

/// <summary>The owner's screens: the calendar, manual bookings, services, team, hours, days off, settings and customer data.</summary>
internal static class OwnerEndpoints
{
    public static RouteGroupBuilder MapOwnerEndpoints(this IEndpointRouteBuilder routes)
    {
        var owner = routes.MapGroup("/owner").WithTags("Owner").RequirePermission(Permissions.BookingsManage);

        owner.MapGet("/appointments", ListAppointmentsAsync).WithName("ListAppointments").WithSummary("Appointments starting on the given local days");
        owner.MapGet("/appointments/{id:guid}", GetAppointmentAsync).WithName("GetAppointment");
        owner.MapPost("/appointments", BookAsync).WithIdempotency().WithName("CreateAppointment").WithSummary("Book for a phone call or a walk-in");
        owner.MapPost("/appointments/{id:guid}/cancel", CancelAsync).WithName("CancelAppointment");
        owner.MapPost("/appointments/{id:guid}/no-show", NoShowAsync).WithName("MarkNoShow");

        owner.MapGet("/settings", GetSettingsAsync).WithName("GetSettings");
        owner.MapPut("/settings", UpdateSettingsAsync).WithName("UpdateSettings");

        owner.MapGet("/services", ListServicesAsync).WithName("ListServices");
        owner.MapPost("/services", CreateServiceAsync).WithIdempotency().WithName("CreateService");
        owner.MapPut("/services/{id:guid}", UpdateServiceAsync).WithName("UpdateService");
        owner.MapDelete("/services/{id:guid}", DeleteServiceAsync).WithName("DeleteService").WithSummary("Delete a service, or hide it when it has bookings");

        owner.MapGet("/staff", ListStaffAsync).WithName("ListStaff");
        owner.MapPost("/staff", CreateStaffAsync).WithName("CreateStaff");
        owner.MapPut("/staff/{id:guid}", UpdateStaffAsync).WithName("UpdateStaff");
        owner.MapDelete("/staff/{id:guid}", DeleteStaffAsync).WithName("DeleteStaff").WithSummary("Delete a team member, or hide them when they have bookings");

        owner.MapGet("/time-off", ListTimeOffAsync).WithName("ListTimeOff");
        owner.MapPost("/time-off", CreateTimeOffAsync).WithName("CreateTimeOff");
        owner.MapDelete("/time-off/{id:guid}", DeleteTimeOffAsync).WithName("DeleteTimeOff");

        owner.MapPost("/customers/export", ExportCustomerAsync).WithName("ExportCustomer").WithSummary("Everything stored about one customer, by email");
        owner.MapPost("/customers/erase", EraseCustomerAsync).WithName("EraseCustomer").WithSummary("Remove a customer's personal data from every appointment");

        return owner;
    }

    // Appointments

    private static async Task<Results<Ok<AppointmentResponse[]>, ProblemHttpResult>> ListAppointmentsAsync(
        DateOnly from, DateOnly to, AppDbContext db, CancellationToken cancellationToken)
    {
        if (to < from || to.DayNumber - from.DayNumber > 62)
        {
            return BookingProblems.BadRange();
        }

        var settings = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        var clock = BusinessClock.For(settings.TimeZone);
        var start = clock.ToUtc(from, TimeOnly.MinValue);
        var end = clock.ToUtc(to.AddDays(1), TimeOnly.MinValue);
        var appointments = await db.Appointments.AsNoTracking()
            .Include(a => a.StaffMember)
            .Where(a => a.StartsAt >= start && a.StartsAt < end)
            .OrderBy(a => a.StartsAt)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(appointments.Select(AppointmentResponse.From).ToArray());
    }

    private static async Task<Results<Ok<AppointmentResponse>, NotFound>> GetAppointmentAsync(Guid id, AppDbContext db, CancellationToken cancellationToken)
    {
        var appointment = await db.Appointments.AsNoTracking().Include(a => a.StaffMember).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        return appointment is null ? TypedResults.NotFound() : TypedResults.Ok(AppointmentResponse.From(appointment));
    }

    private static async Task<Results<Created<AppointmentResponse>, ProblemHttpResult>> BookAsync(
        OwnerBookingRequest request, BookingService bookings, AppDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var outcome = await bookings.BookByOwnerAsync(
            new NewBooking(request.ServiceId, request.StaffId, request.Start, request.Name, NullIfBlank(request.Email), request.Phone, request.Note),
            cancellationToken);
        if (outcome.Appointment is not { } appointment)
        {
            return BookingProblems.For(outcome.Error);
        }

        await db.Entry(appointment).Reference(a => a.StaffMember).LoadAsync(cancellationToken);
        return TypedResults.Created(ApiVersions.PathFor(http, $"owner/appointments/{appointment.Id}"), AppointmentResponse.From(appointment));
    }

    private static Task<Results<Ok<AppointmentResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        Guid id, AppDbContext db, BookingService bookings, CancellationToken cancellationToken) =>
        ChangeAsync(id, db, bookings.CancelByOwnerAsync, cancellationToken);

    private static Task<Results<Ok<AppointmentResponse>, NotFound, ProblemHttpResult>> NoShowAsync(
        Guid id, AppDbContext db, BookingService bookings, CancellationToken cancellationToken) =>
        ChangeAsync(id, db, bookings.MarkNoShowAsync, cancellationToken);

    private static async Task<Results<Ok<AppointmentResponse>, NotFound, ProblemHttpResult>> ChangeAsync(
        Guid id, AppDbContext db, Func<Appointment, CancellationToken, Task<BookingError>> change, CancellationToken cancellationToken)
    {
        var appointment = await db.Appointments.Include(a => a.StaffMember).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (appointment is null)
        {
            return TypedResults.NotFound();
        }

        var error = await change(appointment, cancellationToken);
        return error == BookingError.None ? TypedResults.Ok(AppointmentResponse.From(appointment)) : BookingProblems.For(error);
    }

    // Settings

    private static async Task<Ok<SettingsResponse>> GetSettingsAsync(AppDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(SettingsResponse.From(await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken)));

    private static async Task<Results<Ok<SettingsResponse>, ProblemHttpResult>> UpdateSettingsAsync(
        UpdateSettingsRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!BusinessClock.IsKnownZone(request.TimeZone))
        {
            return BookingProblems.Problem(StatusCodes.Status400BadRequest, "unknown_time_zone", "Unknown time zone", "Use an IANA time zone such as Europe/London.");
        }

        var settings = await db.BusinessSettings.SingleAsync(cancellationToken);
        settings.Name = request.Name.Trim();
        settings.Tagline = NullIfBlank(request.Tagline);
        settings.Address = NullIfBlank(request.Address);
        settings.Phone = NullIfBlank(request.Phone);
        settings.ContactEmail = NullIfBlank(request.ContactEmail);
        settings.TimeZone = request.TimeZone;
        settings.Currency = request.Currency;
        settings.SlotStepMinutes = request.SlotStepMinutes;
        settings.MinNoticeMinutes = request.MinNoticeMinutes;
        settings.MaxDaysAhead = request.MaxDaysAhead;
        settings.CancellationCutoffHours = request.CancellationCutoffHours;
        settings.ReminderLeadHours = request.ReminderLeadHours;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(SettingsResponse.From(settings));
    }

    // Services

    private static async Task<Ok<ServiceResponse[]>> ListServicesAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var services = await db.Services.AsNoTracking().Include(s => s.Staff).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(services.Select(ServiceResponse.From).ToArray());
    }

    private static async Task<Results<Created<ServiceResponse>, ProblemHttpResult>> CreateServiceAsync(
        SaveServiceRequest request, AppDbContext db, HttpContext http, TimeProvider time, CancellationToken cancellationToken)
    {
        var service = new Service { Id = Guid.CreateVersion7(time.GetUtcNow()), Name = request.Name };
        if (await ApplyAsync(service, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.Services.Add(service);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created(ApiVersions.PathFor(http, $"owner/services/{service.Id}"), ServiceResponse.From(service));
    }

    private static async Task<Results<Ok<ServiceResponse>, NotFound, ProblemHttpResult>> UpdateServiceAsync(
        Guid id, SaveServiceRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var service = await db.Services.Include(s => s.Staff).FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (service is null)
        {
            return TypedResults.NotFound();
        }

        if (await ApplyAsync(service, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ServiceResponse.From(service));
    }

    private static async Task<ProblemHttpResult?> ApplyAsync(Service service, SaveServiceRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var staff = await db.StaffMembers.Where(s => request.StaffIds.Contains(s.Id)).ToListAsync(cancellationToken);
        if (staff.Count != request.StaffIds.Distinct().Count())
        {
            return BookingProblems.For(BookingError.StaffNotFound);
        }

        service.Name = request.Name.Trim();
        service.Description = NullIfBlank(request.Description);
        service.DurationMinutes = request.DurationMinutes;
        service.BufferMinutes = request.BufferMinutes;
        service.PriceMinor = request.PriceMinor;
        service.IsActive = request.IsActive;
        service.SortOrder = request.SortOrder;
        service.Staff.Clear();
        service.Staff.AddRange(staff);
        return null;
    }

    private static async Task<Results<NoContent, NotFound>> DeleteServiceAsync(Guid id, AppDbContext db, CancellationToken cancellationToken)
    {
        var service = await db.Services.Include(s => s.Staff).FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (service is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.Appointments.AnyAsync(a => a.ServiceId == id, cancellationToken))
        {
            service.IsActive = false; // Past bookings keep pointing at it.
        }
        else
        {
            db.Services.Remove(service);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    // Team

    private static async Task<Ok<StaffResponse[]>> ListStaffAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.Services).Include(s => s.Hours).AsSplitQuery()
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(staff.Select(StaffResponse.From).ToArray());
    }

    private static async Task<Results<Created<StaffResponse>, ProblemHttpResult>> CreateStaffAsync(
        SaveStaffRequest request, AppDbContext db, HttpContext http, TimeProvider time, CancellationToken cancellationToken)
    {
        var staff = new StaffMember { Id = Guid.CreateVersion7(time.GetUtcNow()), Name = request.Name };
        if (await ApplyAsync(staff, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.StaffMembers.Add(staff);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created(ApiVersions.PathFor(http, $"owner/staff/{staff.Id}"), StaffResponse.From(staff));
    }

    private static async Task<Results<Ok<StaffResponse>, NotFound, ProblemHttpResult>> UpdateStaffAsync(
        Guid id, SaveStaffRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var staff = await db.StaffMembers.Include(s => s.Services).Include(s => s.Hours).AsSplitQuery().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (staff is null)
        {
            return TypedResults.NotFound();
        }

        if (await ApplyAsync(staff, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(StaffResponse.From(staff));
    }

    private static async Task<ProblemHttpResult?> ApplyAsync(StaffMember staff, SaveStaffRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!StaffColors.All.Contains(request.Color))
        {
            return BookingProblems.Problem(StatusCodes.Status400BadRequest, "unknown_color", "Unknown colour", $"Use one of: {string.Join(", ", StaffColors.All)}.");
        }

        if (HoursProblem(request.Hours) is { } hoursProblem)
        {
            return hoursProblem;
        }

        var services = await db.Services.Where(s => request.ServiceIds.Contains(s.Id)).ToListAsync(cancellationToken);
        if (services.Count != request.ServiceIds.Distinct().Count())
        {
            return BookingProblems.For(BookingError.ServiceNotFound);
        }

        staff.Name = request.Name.Trim();
        staff.Title = NullIfBlank(request.Title);
        staff.Color = request.Color;
        staff.IsActive = request.IsActive;
        staff.SortOrder = request.SortOrder;
        staff.Services.Clear();
        staff.Services.AddRange(services);
        db.WorkingHours.RemoveRange(staff.Hours);
        staff.Hours.Clear();
        staff.Hours.AddRange(request.Hours.Select(h => new WorkingHours { Id = Guid.NewGuid(), StaffMemberId = staff.Id, Day = h.Day, Start = h.Start, End = h.End }));
        return null;
    }

    /// <summary>Each stretch must end after it starts, and stretches on one day must not overlap.</summary>
    private static ProblemHttpResult? HoursProblem(HoursRequest[] hours)
    {
        foreach (var day in hours.GroupBy(h => h.Day))
        {
            if (!Enum.IsDefined(day.Key))
            {
                return BookingProblems.Problem(StatusCodes.Status400BadRequest, "bad_hours", "Bad opening hours", "Unknown day of the week.");
            }

            var ordered = day.OrderBy(h => h.Start).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].End <= ordered[i].Start || (i > 0 && ordered[i].Start < ordered[i - 1].End))
                {
                    return BookingProblems.Problem(StatusCodes.Status400BadRequest, "bad_hours", "Bad opening hours", $"Hours on {day.Key} must end after they start and must not overlap.");
                }
            }
        }

        return null;
    }

    private static async Task<Results<NoContent, NotFound>> DeleteStaffAsync(Guid id, AppDbContext db, CancellationToken cancellationToken)
    {
        var staff = await db.StaffMembers.Include(s => s.Services).Include(s => s.Hours).FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (staff is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.Appointments.AnyAsync(a => a.StaffMemberId == id, cancellationToken))
        {
            staff.IsActive = false;
        }
        else
        {
            db.StaffMembers.Remove(staff);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    // Days off

    private static async Task<Ok<TimeOffResponse[]>> ListTimeOffAsync(AppDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var settings = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        var today = BusinessClock.For(settings.TimeZone).Today(time);
        var list = await db.TimeOff.AsNoTracking().Where(t => t.LastDay >= today).OrderBy(t => t.FirstDay).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(TimeOffResponse.From).ToArray());
    }

    private static async Task<Results<Created<TimeOffResponse>, ProblemHttpResult>> CreateTimeOffAsync(
        CreateTimeOffRequest request, AppDbContext db, HttpContext http, TimeProvider time, CancellationToken cancellationToken)
    {
        if (request.LastDay < request.FirstDay || request.LastDay.DayNumber - request.FirstDay.DayNumber > 366)
        {
            return BookingProblems.BadRange();
        }

        if (request.StaffId is { } staffId && !await db.StaffMembers.AnyAsync(s => s.Id == staffId, cancellationToken))
        {
            return BookingProblems.For(BookingError.StaffNotFound);
        }

        var timeOff = new TimeOff
        {
            Id = Guid.CreateVersion7(time.GetUtcNow()),
            StaffMemberId = request.StaffId,
            FirstDay = request.FirstDay,
            LastDay = request.LastDay,
            Reason = NullIfBlank(request.Reason),
        };
        db.TimeOff.Add(timeOff);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created(ApiVersions.PathFor(http, $"owner/time-off/{timeOff.Id}"), TimeOffResponse.From(timeOff));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteTimeOffAsync(Guid id, AppDbContext db, CancellationToken cancellationToken)
    {
        var deleted = await db.TimeOff.Where(t => t.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }

    // Customer data (GDPR / KVKK: access and erasure)

    private static async Task<Ok<CustomerExport>> ExportCustomerAsync(CustomerRequest request, AppDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var appointments = await db.Appointments.AsNoTracking().Include(a => a.StaffMember)
            .Where(a => a.CustomerEmail == email)
            .OrderBy(a => a.StartsAt)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new CustomerExport(
            email,
            time.GetUtcNow(),
            [.. appointments.Select(a => new CustomerExportAppointment(
                a.Reference, a.ServiceName, a.StaffMember?.Name ?? "", a.StartsAt, a.Status.ToString(), a.CustomerName, a.CustomerEmail, a.CustomerPhone, a.CustomerNote, a.CreatedAt))]));
    }

    private static async Task<Ok<CustomerErased>> EraseCustomerAsync(CustomerRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var erased = await db.Appointments
            .Where(a => a.CustomerEmail == email)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(a => a.CustomerName, "Erased customer")
                    .SetProperty(a => a.CustomerEmail, (string?)null)
                    .SetProperty(a => a.CustomerPhone, (string?)null)
                    .SetProperty(a => a.CustomerNote, (string?)null)
                    .SetProperty(a => a.ManageTokenHash, (string?)null)
                    .SetProperty(a => a.ManageTokenProtected, (string?)null),
                cancellationToken);
        return TypedResults.Ok(new CustomerErased(erased));
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
