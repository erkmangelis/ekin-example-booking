using Microsoft.EntityFrameworkCore;

namespace Booking.Api.Features.Bookings;

/// <summary>Why a booking or a change was refused. The endpoints turn each into a problem response.</summary>
internal enum BookingError
{
    None,
    ServiceNotFound,
    StaffNotFound,
    OutsideBookingWindow,
    SlotTaken,
    TooLateToCancel,
    AlreadyCancelled,
    NotCancellable,
}

internal sealed record BookingOutcome(Appointment? Appointment, BookingError Error, string? ManageToken = null)
{
    public static BookingOutcome Failed(BookingError error) => new(null, error);
}

internal sealed record NewBooking(
    Guid ServiceId,
    Guid? StaffMemberId,
    DateTimeOffset StartsAt,
    string CustomerName,
    string? CustomerEmail,
    string? CustomerPhone,
    string? CustomerNote);

/// <summary>Free times, bookings and cancellations: the rules of the business in one place.</summary>
internal sealed class BookingService(AppDbContext db, TimeProvider time, IBookingEmailQueue emails, ManageLinks links)
{
    public async Task<BusinessSettings> SettingsAsync(CancellationToken cancellationToken) =>
        await db.BusinessSettings.SingleAsync(cancellationToken);

    /// <summary>The free times on one local day, for one person or for anyone who offers the service.</summary>
    public async Task<(IReadOnlyList<Slot> Slots, BookingError Error)> SlotsAsync(
        Guid serviceId, Guid? staffMemberId, DateOnly day, CancellationToken cancellationToken)
    {
        var settings = await SettingsAsync(cancellationToken);
        var (service, error) = await BookableServiceAsync(serviceId, staffMemberId, cancellationToken);
        if (service is null)
        {
            return ([], error);
        }

        var clock = BusinessClock.For(settings.TimeZone);
        if (!InBookingWindow(settings, clock, day))
        {
            return ([], BookingError.None);
        }

        var staff = await StaffDaysAsync(service, staffMemberId, clock, day, day, cancellationToken);
        return (FreeOn(settings, clock, service, day, staff), BookingError.None);
    }

    /// <summary>The local days from <paramref name="from"/> to <paramref name="to"/> that have at least one free time.</summary>
    public async Task<(IReadOnlyList<DateOnly> Days, BookingError Error)> OpenDaysAsync(
        Guid serviceId, Guid? staffMemberId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var settings = await SettingsAsync(cancellationToken);
        var (service, error) = await BookableServiceAsync(serviceId, staffMemberId, cancellationToken);
        if (service is null)
        {
            return ([], error);
        }

        var clock = BusinessClock.For(settings.TimeZone);
        var today = clock.Today(time);
        from = from < today ? today : from;
        var last = today.AddDays(settings.MaxDaysAhead);
        to = to > last ? last : to;
        if (to < from)
        {
            return ([], BookingError.None);
        }

        var staff = await StaffDaysAsync(service, staffMemberId, clock, from, to, cancellationToken);
        var open = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (FreeOn(settings, clock, service, day, staff).Count > 0)
            {
                open.Add(day);
            }
        }

        return (open, BookingError.None);
    }

    /// <summary>
    /// Books a free time online. The check and the insert run in one write transaction, so two
    /// customers who pick the same time at the same instant cannot both get it.
    /// </summary>
    public async Task<BookingOutcome> BookOnlineAsync(NewBooking request, CancellationToken cancellationToken)
    {
        // SQLite: BEGIN IMMEDIATE, so this transaction holds the write lock from its first read.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var settings = await SettingsAsync(cancellationToken);
        var (service, error) = await BookableServiceAsync(request.ServiceId, request.StaffMemberId, cancellationToken);
        if (service is null)
        {
            return BookingOutcome.Failed(error);
        }

        var clock = BusinessClock.For(settings.TimeZone);
        var day = clock.DayOf(request.StartsAt);
        if (!InBookingWindow(settings, clock, day))
        {
            return BookingOutcome.Failed(BookingError.OutsideBookingWindow);
        }

        var staff = await StaffDaysAsync(service, request.StaffMemberId, clock, day, day, cancellationToken);
        var slot = FreeOn(settings, clock, service, day, staff).FirstOrDefault(s => s.Start == request.StartsAt);
        if (slot is null)
        {
            return BookingOutcome.Failed(BookingError.SlotTaken);
        }

        // "Anyone": the person with the fewest bookings that day, so work spreads evenly.
        var staffMemberId = slot.StaffMemberIds
            .OrderBy(id => staff[id].Busy.Count)
            .First();

        var outcome = await InsertAsync(service, staffMemberId, request, AppointmentSource.Online, cancellationToken);
        if (outcome.Appointment is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await emails.NotifyAsync(cancellationToken);
        }

        return outcome;
    }

    /// <summary>
    /// The owner books for a phone call or a walk-in: any time, even outside opening hours or the
    /// notice period, but never on top of another appointment.
    /// </summary>
    public async Task<BookingOutcome> BookByOwnerAsync(NewBooking request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var service = await db.Services.FirstOrDefaultAsync(s => s.Id == request.ServiceId, cancellationToken);
        if (service is null)
        {
            return BookingOutcome.Failed(BookingError.ServiceNotFound);
        }

        if (request.StaffMemberId is not { } staffMemberId || !await db.StaffMembers.AnyAsync(s => s.Id == staffMemberId, cancellationToken))
        {
            return BookingOutcome.Failed(BookingError.StaffNotFound);
        }

        var needed = new Interval(request.StartsAt, request.StartsAt.AddMinutes(service.DurationMinutes + service.BufferMinutes));
        var clashes = await db.Appointments.AnyAsync(
            a => a.StaffMemberId == staffMemberId && a.Status == AppointmentStatus.Confirmed
                && a.StartsAt < needed.End && needed.Start < a.BlockedUntil,
            cancellationToken);
        if (clashes)
        {
            return BookingOutcome.Failed(BookingError.SlotTaken);
        }

        var outcome = await InsertAsync(service, staffMemberId, request, AppointmentSource.Owner, cancellationToken);
        if (outcome.Appointment is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await emails.NotifyAsync(cancellationToken);
        }

        return outcome;
    }

    /// <summary>The customer cancels through their link, up to the cut-off.</summary>
    public async Task<BookingError> CancelByCustomerAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        if (appointment.Status != AppointmentStatus.Confirmed)
        {
            return BookingError.AlreadyCancelled;
        }

        var settings = await SettingsAsync(cancellationToken);
        if (time.GetUtcNow() > appointment.StartsAt.AddHours(-settings.CancellationCutoffHours))
        {
            return BookingError.TooLateToCancel;
        }

        await CancelAsync(appointment, cancellationToken);
        return BookingError.None;
    }

    /// <summary>The owner cancels at any time, even after the cut-off.</summary>
    public async Task<BookingError> CancelByOwnerAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        if (appointment.Status != AppointmentStatus.Confirmed)
        {
            return BookingError.AlreadyCancelled;
        }

        await CancelAsync(appointment, cancellationToken);
        return BookingError.None;
    }

    /// <summary>Marks a started appointment the customer did not come to. Frees nothing: the time has passed.</summary>
    public async Task<BookingError> MarkNoShowAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        if (appointment.Status != AppointmentStatus.Confirmed)
        {
            return BookingError.NotCancellable;
        }

        if (appointment.StartsAt > time.GetUtcNow())
        {
            return BookingError.NotCancellable;
        }

        appointment.Status = AppointmentStatus.NoShow;
        appointment.Version = Guid.NewGuid();
        await db.SaveChangesAsync(cancellationToken);
        return BookingError.None;
    }

    private async Task CancelAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancelledAt = time.GetUtcNow();
        appointment.Version = Guid.NewGuid();
        await db.SaveChangesAsync(cancellationToken);
        await emails.NotifyAsync(cancellationToken);
    }

    private async Task<BookingOutcome> InsertAsync(
        Service service, Guid staffMemberId, NewBooking request, AppointmentSource source, CancellationToken cancellationToken)
    {
        var token = request.CustomerEmail is null ? null : ManageToken.New();
        var now = time.GetUtcNow();
        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(now),
            Reference = BookingReference.New(),
            ServiceId = service.Id,
            StaffMemberId = staffMemberId,
            ServiceName = service.Name,
            PriceMinor = service.PriceMinor,
            StartsAt = request.StartsAt,
            EndsAt = request.StartsAt.AddMinutes(service.DurationMinutes),
            BlockedUntil = request.StartsAt.AddMinutes(service.DurationMinutes + service.BufferMinutes),
            Status = AppointmentStatus.Confirmed,
            Source = source,
            CustomerName = request.CustomerName.Trim(),
            CustomerEmail = request.CustomerEmail?.Trim().ToLowerInvariant(),
            CustomerPhone = string.IsNullOrWhiteSpace(request.CustomerPhone) ? null : request.CustomerPhone.Trim(),
            CustomerNote = string.IsNullOrWhiteSpace(request.CustomerNote) ? null : request.CustomerNote.Trim(),
            ManageTokenHash = token is null ? null : ManageToken.Hash(token),
            ManageTokenProtected = token is null ? null : links.Protect(token),
            CreatedAt = now,
            Version = Guid.NewGuid(),
        };
        db.Appointments.Add(appointment);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
        {
            // The unique index caught a double booking the checks above missed (or, once in a
            // billion, a repeated reference code). Either way, this time is not available.
            db.ChangeTracker.Clear();
            return BookingOutcome.Failed(BookingError.SlotTaken);
        }

        return new BookingOutcome(appointment, BookingError.None, token);
    }

    private async Task<(Service? Service, BookingError Error)> BookableServiceAsync(
        Guid serviceId, Guid? staffMemberId, CancellationToken cancellationToken)
    {
        var service = await db.Services
            .Include(s => s.Staff.Where(staff => staff.IsActive))
            .ThenInclude(staff => staff.Hours)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, cancellationToken);
        if (service is null)
        {
            return (null, BookingError.ServiceNotFound);
        }

        if (staffMemberId is { } id && service.Staff.All(staff => staff.Id != id))
        {
            return (null, BookingError.StaffNotFound);
        }

        return (service, BookingError.None);
    }

    private bool InBookingWindow(BusinessSettings settings, BusinessClock clock, DateOnly day)
    {
        var today = clock.Today(time);
        return day >= today && day <= today.AddDays(settings.MaxDaysAhead);
    }

    private IReadOnlyList<Slot> FreeOn(
        BusinessSettings settings, BusinessClock clock, Service service, DateOnly day, IReadOnlyDictionary<Guid, StaffRange> staff) =>
        Availability.For(
            clock,
            day,
            TimeSpan.FromMinutes(service.DurationMinutes),
            TimeSpan.FromMinutes(service.BufferMinutes),
            TimeSpan.FromMinutes(settings.SlotStepMinutes),
            time.GetUtcNow().AddMinutes(settings.MinNoticeMinutes),
            staff.Values.Select(person => person.On(clock, day)));

    /// <summary>Loads hours, days off and bookings for the people who offer <paramref name="service"/>, once for a range of days.</summary>
    private async Task<IReadOnlyDictionary<Guid, StaffRange>> StaffDaysAsync(
        Service service, Guid? staffMemberId, BusinessClock clock, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var people = service.Staff.Where(staff => staffMemberId is null || staff.Id == staffMemberId).ToList();
        var ids = people.Select(staff => staff.Id).ToList();

        var timeOff = await db.TimeOff
            .Where(off => off.FirstDay <= to && off.LastDay >= from && (off.StaffMemberId == null || ids.Contains(off.StaffMemberId.Value)))
            .ToListAsync(cancellationToken);

        // A day before and after, so bookings near midnight in either direction are seen.
        var rangeStart = clock.ToUtc(from.AddDays(-1), TimeOnly.MinValue);
        var rangeEnd = clock.ToUtc(to.AddDays(2), TimeOnly.MinValue);
        var busy = await db.Appointments
            .Where(a => ids.Contains(a.StaffMemberId) && a.Status == AppointmentStatus.Confirmed && a.StartsAt < rangeEnd && a.BlockedUntil > rangeStart)
            .Select(a => new { a.StaffMemberId, a.StartsAt, a.BlockedUntil })
            .ToListAsync(cancellationToken);

        return people.ToDictionary(
            staff => staff.Id,
            staff => new StaffRange(
                staff,
                [.. timeOff.Where(off => off.StaffMemberId is null || off.StaffMemberId == staff.Id)],
                [.. busy.Where(b => b.StaffMemberId == staff.Id).Select(b => new Interval(b.StartsAt, b.BlockedUntil))]));
    }

    private sealed record StaffRange(StaffMember Staff, IReadOnlyList<TimeOff> TimeOff, IReadOnlyList<Interval> Busy)
    {
        public StaffDay On(BusinessClock clock, DateOnly day)
        {
            var hours = Staff.Hours
                .Where(h => h.Day == day.DayOfWeek)
                .OrderBy(h => h.Start)
                .Select(h => (h.Start, h.End))
                .ToList();
            var off = TimeOff.Any(t => t.FirstDay <= day && t.LastDay >= day);
            var dayStart = clock.ToUtc(day, TimeOnly.MinValue);
            var dayEnd = clock.ToUtc(day.AddDays(1), TimeOnly.MinValue);
            var busy = Busy.Where(b => b.Start < dayEnd && b.End > dayStart).ToList();
            return new StaffDay(Staff.Id, hours, off, busy);
        }
    }
}
