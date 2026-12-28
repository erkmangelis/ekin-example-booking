using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Api.IntegrationTests;

/// <summary>The booking rules end to end: free times, booking, the manage link, cancelling and the emails.</summary>
public sealed class BookingTests(ApiFactory api)
{
    private static readonly BusinessClock _clock = BusinessClock.For("Europe/London");

    [Fact]
    public async Task A_customer_books_a_free_time_and_gets_a_confirmation_with_a_working_link()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);
        var email = $"{Guid.NewGuid():N}@example.com";

        var response = await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start, email), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Confirmed", created.GetProperty("booking").GetProperty("status").GetString());
        var confirmation = await Eventually.HoldsAsync(() => Task.FromResult(api.Emails.To(email)), mail => mail.Count > 0);
        Assert.StartsWith("Booked:", confirmation[0].Subject);
        var token = created.GetProperty("manageToken").GetString()!;
        Assert.Contains($"/b/{token}", confirmation[0].TextBody);

        var mine = await customer.GetFromJsonAsync<JsonElement>($"/v1/public/bookings/{token}", TestContext.Current.CancellationToken);
        Assert.Equal(start, mine.GetProperty("start").GetDateTimeOffset());
        Assert.True(mine.GetProperty("canCancel").GetBoolean());
    }

    [Fact]
    public async Task A_booked_time_is_no_longer_offered_and_cannot_be_booked_again()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);
        (await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var again = await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start), TestContext.Current.CancellationToken);
        var slots = await SlotsAsync(customer, shop);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("slot_taken", (await again.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("code").GetString());
        Assert.DoesNotContain(slots, slot => slot == start);
        // The 30 minute service has a 15 minute buffer, so the next time is 45 minutes later.
        Assert.DoesNotContain(slots, slot => slot == start.AddMinutes(30));
        Assert.Contains(slots, slot => slot == start.AddMinutes(45));
    }

    [Fact]
    public async Task Ten_customers_picking_the_same_time_at_once_give_one_booking()
    {
        var shop = await NewServiceAsync();
        using var probe = api.CreateClient();
        var start = await FirstFreeAsync(probe, shop);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var customer = api.CreateClient();
            return (await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start), TestContext.Current.CancellationToken)).StatusCode;
        }));

        Assert.Equal(1, attempts.Count(status => status == HttpStatusCode.Created));
        Assert.Equal(9, attempts.Count(status => status == HttpStatusCode.Conflict));
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Appointments.CountAsync(a => a.StaffMemberId == shop.StaffId && a.StartsAt == start, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_time_outside_the_hours_or_off_the_step_is_refused()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);

        var offStep = await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start.AddMinutes(7)), TestContext.Current.CancellationToken);
        var night = await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, _clock.ToUtc(shop.Day, new TimeOnly(23, 0))), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, offStep.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, night.StatusCode);
    }

    [Fact]
    public async Task Cancelling_frees_the_time_and_emails_the_customer()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);
        var email = $"{Guid.NewGuid():N}@example.com";
        var created = await (await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start, email), TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var token = created.GetProperty("manageToken").GetString();

        var cancel = await customer.PostAsync($"/v1/public/bookings/{token}/cancel", null, TestContext.Current.CancellationToken);
        var twice = await customer.PostAsync($"/v1/public/bookings/{token}/cancel", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Contains(await SlotsAsync(customer, shop), slot => slot == start);
        await Eventually.HoldsAsync(() => Task.FromResult(api.Emails.To(email)), mail => mail.Any(m => m.Subject.StartsWith("Cancelled:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Customers_cannot_cancel_online_after_the_cut_off()
    {
        var shop = await NewServiceAsync();
        var token = await InsertAsync(shop, DateTimeOffset.UtcNow.AddHours(3), createdAt: DateTimeOffset.UtcNow.AddDays(-2));
        using var customer = api.CreateClient();

        var response = await customer.PostAsync($"/v1/public/bookings/{token}/cancel", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("too_late_to_cancel", (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_reminder_goes_once_when_it_comes_due()
    {
        var shop = await NewServiceAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        await InsertAsync(shop, DateTimeOffset.UtcNow.AddHours(5), createdAt: DateTimeOffset.UtcNow.AddDays(-3), email: email);

        await SweepAsync();
        await SweepAsync();

        Assert.Single(api.Emails.To(email), mail => mail.Subject.StartsWith("Reminder:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task An_unknown_link_finds_nothing(string token)
    {
        using var customer = api.CreateClient();

        var response = await customer.GetAsync($"/v1/public/bookings/{token}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Booking_needs_a_name_and_a_real_email()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);

        var response = await customer.PostAsJsonAsync(
            "/v1/public/bookings",
            new { serviceId = shop.ServiceId, start, name = "", email = "nope" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("Name", out _));
        Assert.True(errors.TryGetProperty("Email", out _));
    }

    [Fact]
    public async Task The_public_endpoints_never_show_other_customers()
    {
        var shop = await NewServiceAsync();
        using var customer = api.CreateClient();
        var start = await FirstFreeAsync(customer, shop);
        var secret = $"{Guid.NewGuid():N}@example.com";
        (await customer.PostAsJsonAsync("/v1/public/bookings", Booking(shop, start, secret), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var business = await customer.GetStringAsync("/v1/public/business", TestContext.Current.CancellationToken);
        var slots = await customer.GetStringAsync($"/v1/public/slots?serviceId={shop.ServiceId}&day={shop.Day:yyyy-MM-dd}", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(secret, business, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, slots, StringComparison.Ordinal);
    }

    internal sealed record Shop(Guid ServiceId, Guid StaffId, DateOnly Day);

    /// <summary>A new person who works 09:00-17:00 every day and offers a new 30 minute service with a 15 minute buffer.</summary>
    private async Task<Shop> NewServiceAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staff = new StaffMember { Id = Guid.NewGuid(), Name = $"Staff {Guid.NewGuid():N}"[..20] };
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            staff.Hours.Add(new WorkingHours { Id = Guid.NewGuid(), StaffMemberId = staff.Id, Day = day, Start = new TimeOnly(9, 0), End = new TimeOnly(17, 0) });
        }

        var service = new Service { Id = Guid.NewGuid(), Name = $"Service {Guid.NewGuid():N}", DurationMinutes = 30, BufferMinutes = 15, PriceMinor = 2500 };
        service.Staff.Add(staff);
        db.AddRange(staff, service);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Shop(service.Id, staff.Id, _clock.Today(TimeProvider.System).AddDays(3));
    }

    private static async Task<IReadOnlyList<DateTimeOffset>> SlotsAsync(HttpClient client, Shop shop)
    {
        var body = await client.GetFromJsonAsync<JsonElement>($"/v1/public/slots?serviceId={shop.ServiceId}&staffId={shop.StaffId}&day={shop.Day:yyyy-MM-dd}", TestContext.Current.CancellationToken);
        return [.. body.GetProperty("slots").EnumerateArray().Select(slot => slot.GetProperty("start").GetDateTimeOffset())];
    }

    private static async Task<DateTimeOffset> FirstFreeAsync(HttpClient client, Shop shop) => (await SlotsAsync(client, shop))[0];

    private static object Booking(Shop shop, DateTimeOffset start, string? email = null) =>
        new { serviceId = shop.ServiceId, staffId = shop.StaffId, start, name = "Test Customer", email = email ?? $"{Guid.NewGuid():N}@example.com" };

    /// <summary>An appointment written straight to the database, for times a customer could not book online.</summary>
    private async Task<string> InsertAsync(Shop shop, DateTimeOffset start, DateTimeOffset createdAt, string? email = null)
    {
        var token = ManageToken.New();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Appointments.Add(new Appointment
        {
            Id = Guid.NewGuid(),
            Reference = BookingReference.New(),
            ServiceId = shop.ServiceId,
            StaffMemberId = shop.StaffId,
            ServiceName = "Test",
            StartsAt = start,
            EndsAt = start.AddMinutes(30),
            BlockedUntil = start.AddMinutes(45),
            Status = AppointmentStatus.Confirmed,
            Source = AppointmentSource.Online,
            CustomerName = "Test Customer",
            CustomerEmail = email ?? $"{Guid.NewGuid():N}@example.com",
            ManageTokenHash = ManageToken.Hash(token),
            ManageTokenProtected = scope.ServiceProvider.GetRequiredService<ManageLinks>().Protect(token),
            CreatedAt = createdAt,
            ConfirmationSentAt = createdAt,
            Version = Guid.NewGuid(),
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return token;
    }

    private async Task SweepAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BookingEmailSweep>().RunAsync(TestContext.Current.CancellationToken);
    }
}
