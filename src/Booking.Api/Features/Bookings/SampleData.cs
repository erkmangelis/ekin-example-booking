using Microsoft.EntityFrameworkCore;

namespace Booking.Api.Features.Bookings;

/// <summary>
/// A believable small business with three people, six services and three weeks of appointments
/// around today. Used by the development seed and by the demo. The same seed gives the same data.
/// </summary>
internal static class SampleData
{
    public const string OwnerEmail = "owner@linden.example";

    private static readonly string[] _firstNames =
        ["Olivia", "Noah", "Amelia", "Leo", "Isla", "Oscar", "Ava", "Arthur", "Mia", "Theo", "Freya", "Kai", "Ivy", "Elias", "Zara", "Hugo", "Lena", "Omar", "Nora", "Sami", "Elif", "Jonas", "Priya", "Mateo"];

    private static readonly string[] _lastNames =
        ["Bennett", "Hughes", "Patel", "Novak", "Fischer", "Rossi", "Kaya", "Moreau", "Silva", "Walsh", "Jensen", "Haddad", "Okoro", "Lindqvist", "Demir", "Costa"];

    public static async Task SeedAsync(AppDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await db.Services.AnyAsync(cancellationToken))
        {
            return;
        }

        var settings = await db.BusinessSettings.SingleAsync(cancellationToken);
        settings.Name = "Linden Studio";
        settings.Tagline = "Hair and skin care in a calm, light-filled studio.";
        settings.Address = "14 Linden Row, London N1 7AA";
        settings.Phone = "+44 20 7946 0321";
        settings.ContactEmail = "hello@linden.example";
        settings.TimeZone = "Europe/London";
        settings.Currency = "GBP";
        settings.SlotStepMinutes = 15;
        settings.MinNoticeMinutes = 60;
        settings.MaxDaysAhead = 45;
        settings.CancellationCutoffHours = 12;
        settings.ReminderLeadHours = 24;

        var now = time.GetUtcNow();
        var maya = Staff(now, "Maya Okafor", "Senior stylist", "sage", 0);
        var tom = Staff(now, "Tom Becker", "Stylist", "sky", 1);
        var ana = Staff(now, "Ana Ruiz", "Skin therapist", "plum", 2);

        Hours(maya, [DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday], ("09:00", "13:00"), ("14:00", "18:00"));
        Hours(tom, [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday], ("10:00", "14:00"), ("14:30", "19:00"));
        Hours(ana, [DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday], ("09:00", "17:00"));
        Hours(ana, [DayOfWeek.Sunday], ("10:00", "16:00"));

        var services = new[]
        {
            Service(now, "Cut and finish", "A consultation, wash, precision cut and blow-dry finish.", 60, 0, 5800, 0, maya, tom),
            Service(now, "Short cut", "A quick, sharp cut for short hair, clippers or scissors.", 30, 0, 3200, 1, tom, maya),
            Service(now, "Colour and gloss", "All-over colour or root touch-up, with a gloss for shine.", 120, 15, 11000, 2, maya),
            Service(now, "Blow-dry", "Wash and blow-dry, sleek or with volume.", 45, 0, 3500, 3, maya, tom),
            Service(now, "Signature facial", "Cleanse, exfoliation, massage and a mask chosen for your skin.", 60, 10, 7500, 4, ana),
            Service(now, "Brow shape and tint", "Shaping by wax and tweezers, with a tint to match.", 30, 0, 2800, 5, ana),
        };

        db.StaffMembers.AddRange(maya, tom, ana);
        db.Services.AddRange(services);

        var clock = BusinessClock.For(settings.TimeZone);
        var today = clock.Today(time);

        // The whole studio closes for a bank holiday in two weeks; Tom takes a long weekend.
        db.TimeOff.Add(new TimeOff { Id = Guid.NewGuid(), FirstDay = today.AddDays(16), LastDay = today.AddDays(16), Reason = "Bank holiday" });
        db.TimeOff.Add(new TimeOff { Id = Guid.NewGuid(), StaffMemberId = tom.Id, FirstDay = NextWeekday(today.AddDays(9), DayOfWeek.Friday), LastDay = NextWeekday(today.AddDays(9), DayOfWeek.Monday), Reason = "Long weekend" });

        var random = new Random(20261228);
        foreach (var person in new[] { maya, tom, ana })
        {
            var offered = services.Where(s => s.Staff.Contains(person)).ToArray();
            for (var day = today.AddDays(-7); day <= today.AddDays(13); day = day.AddDays(1))
            {
                // Busier near today and towards the weekend, like a real diary.
                var distance = Math.Abs(day.DayNumber - today.DayNumber);
                var fill = 0.42 - (distance * 0.015) + (day.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday ? 0.1 : 0);
                foreach (var stretch in person.Hours.Where(h => h.Day == day.DayOfWeek).OrderBy(h => h.Start))
                {
                    var at = clock.ToUtc(day, stretch.Start);
                    var close = clock.ToUtc(day, stretch.End);
                    while (at < close)
                    {
                        var service = offered[random.Next(offered.Length)];
                        var end = at.AddMinutes(service.DurationMinutes);
                        if (end > close || random.NextDouble() > fill)
                        {
                            at = at.AddMinutes(random.Next(2) == 0 ? 15 : 30);
                            continue;
                        }

                        db.Appointments.Add(Appointment(random, now, person, service, at));
                        // The next one starts on the quarter hour, as online bookings do.
                        var free = end.AddMinutes(service.BufferMinutes);
                        at = free.AddMinutes((15 - (free.Minute % 15)) % 15);
                    }
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static StaffMember Staff(DateTimeOffset now, string name, string title, string color, int order) =>
        new() { Id = Guid.CreateVersion7(now), Name = name, Title = title, Color = color, SortOrder = order };

    private static void Hours(StaffMember staff, DayOfWeek[] days, params (string Start, string End)[] stretches)
    {
        foreach (var day in days)
        {
            foreach (var (start, end) in stretches)
            {
                staff.Hours.Add(new WorkingHours { Id = Guid.NewGuid(), StaffMemberId = staff.Id, Day = day, Start = TimeOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture), End = TimeOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture) });
            }
        }
    }

    private static Service Service(DateTimeOffset now, string name, string description, int minutes, int buffer, int price, int order, params StaffMember[] staff)
    {
        var service = new Service { Id = Guid.CreateVersion7(now), Name = name, Description = description, DurationMinutes = minutes, BufferMinutes = buffer, PriceMinor = price, SortOrder = order };
        service.Staff.AddRange(staff);
        return service;
    }

    private static Appointment Appointment(Random random, DateTimeOffset now, StaffMember staff, Service service, DateTimeOffset start)
    {
        var first = _firstNames[random.Next(_firstNames.Length)];
        var last = _lastNames[random.Next(_lastNames.Length)];
        var past = start < now;
        var roll = random.NextDouble();
        var status = past
            ? (roll < 0.05 ? AppointmentStatus.NoShow : roll < 0.1 ? AppointmentStatus.Cancelled : AppointmentStatus.Confirmed)
            : (roll < 0.06 ? AppointmentStatus.Cancelled : AppointmentStatus.Confirmed);
        var phoneBooking = random.NextDouble() < 0.2;
        var created = start.AddDays(-random.Next(2, 20)).AddMinutes(-random.Next(600));
        if (created > now)
        {
            created = now.AddHours(-random.Next(1, 48));
        }

        // Seeded bookings already had their emails; only new ones send.
        var sent = created.AddSeconds(5);
        return new Appointment
        {
            Id = Guid.CreateVersion7(created),
            Reference = BookingReference.New(),
            ServiceId = service.Id,
            StaffMemberId = staff.Id,
            ServiceName = service.Name,
            PriceMinor = service.PriceMinor,
            StartsAt = start,
            EndsAt = start.AddMinutes(service.DurationMinutes),
            BlockedUntil = start.AddMinutes(service.DurationMinutes + service.BufferMinutes),
            Status = status,
            Source = phoneBooking ? AppointmentSource.Owner : AppointmentSource.Online,
            CustomerName = $"{first} {last}",
            CustomerEmail = phoneBooking && random.Next(2) == 0 ? null : $"{first}.{last}@example.com".ToLowerInvariant(),
            CustomerPhone = random.NextDouble() < 0.7 ? $"+44 7700 9{random.Next(10000, 99999)}" : null,
            CustomerNote = random.NextDouble() < 0.12 ? "First visit, please allow a few extra minutes." : null,
            CreatedAt = created,
            CancelledAt = status == AppointmentStatus.Cancelled ? created.AddDays(1) : null,
            ConfirmationSentAt = sent,
            ReminderSentAt = start.AddHours(-24) < now && start.AddHours(-24) > created ? start.AddHours(-24) : null,
            CancellationSentAt = status == AppointmentStatus.Cancelled ? sent : null,
            Version = Guid.NewGuid(),
        };
    }

    private static DateOnly NextWeekday(DateOnly from, DayOfWeek day)
    {
        while (from.DayOfWeek != day)
        {
            from = from.AddDays(1);
        }

        return from;
    }
}
