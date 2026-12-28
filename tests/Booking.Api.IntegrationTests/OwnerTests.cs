using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Booking.Api.IntegrationTests;

/// <summary>The owner's side: who may use it, manual bookings, the week's hours, and customer data requests.</summary>
public sealed class OwnerTests(ApiFactory api)
{
    [Theory]
    [InlineData("/v1/owner/appointments?from=2027-01-01&to=2027-01-07")]
    [InlineData("/v1/owner/settings")]
    [InlineData("/v1/owner/services")]
    public async Task Customers_and_users_without_the_permission_cannot_open_the_owner_side(string path)
    {
        using var anonymous = api.CreateClient();
        var member = await TestUsers.SignInNewUserAsync(api);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);
        member.Client.Dispose();
    }

    [Fact]
    public async Task Sign_up_is_closed_unless_the_setting_opens_it()
    {
        await using var closed = api.WithWebHostBuilder(builder => builder.UseSetting("Identity:AllowRegistration", "false"));
        using var client = closed.CreateClient();

        var response = await client.PostAsJsonAsync("/v1/auth/register", new { email = $"{Guid.NewGuid():N}@example.com", password = TestUsers.Password }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_owner_adds_a_person_and_a_service_then_books_outside_hours_but_never_on_top_of_another()
    {
        var owner = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        var person = await PostAsync(owner.Client, "/v1/owner/staff", new
        {
            name = $"Person {Guid.NewGuid():N}"[..20],
            title = "Stylist",
            color = "sky",
            isActive = true,
            sortOrder = 0,
            serviceIds = Array.Empty<Guid>(),
            hours = new[] { new { day = "Monday", start = "09:00", end = "12:00" }, new { day = "Monday", start = "13:00", end = "17:00" } },
        });
        var service = await PostAsync(owner.Client, "/v1/owner/services", new
        {
            name = $"Service {Guid.NewGuid():N}",
            durationMinutes = 60,
            bufferMinutes = 0,
            priceMinor = 4000,
            isActive = true,
            sortOrder = 0,
            staffIds = new[] { person.GetProperty("id").GetGuid() },
        });
        var start = DateTimeOffset.UtcNow.AddDays(5).Date.AddHours(21); // Late evening: outside hours.
        object Booking(DateTimeOffset at) => new { serviceId = service.GetProperty("id").GetGuid(), staffId = person.GetProperty("id").GetGuid(), start = at, name = "Walk In" };

        var first = await owner.Client.PostAsJsonAsync("/v1/owner/appointments", Booking(start), TestContext.Current.CancellationToken);
        var overlap = await owner.Client.PostAsJsonAsync("/v1/owner/appointments", Booking(start.AddMinutes(30)), TestContext.Current.CancellationToken);

        Assert.Equal("Monday", person.GetProperty("hours")[0].GetProperty("day").GetString());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        owner.Client.Dispose();
    }

    [Fact]
    public async Task Overlapping_hours_are_refused()
    {
        var owner = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var response = await owner.Client.PostAsJsonAsync("/v1/owner/staff", new
        {
            name = "Overlap",
            color = "sky",
            isActive = true,
            sortOrder = 0,
            serviceIds = Array.Empty<Guid>(),
            hours = new[] { new { day = "Friday", start = "09:00", end = "13:00" }, new { day = "Friday", start = "12:00", end = "17:00" } },
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        owner.Client.Dispose();
    }

    [Fact]
    public async Task A_customer_data_request_exports_their_bookings_and_erasure_removes_them()
    {
        var owner = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        var person = await PostAsync(owner.Client, "/v1/owner/staff", new { name = "Data Person", color = "plum", isActive = true, sortOrder = 0, serviceIds = Array.Empty<Guid>(), hours = Array.Empty<object>() });
        var service = await PostAsync(owner.Client, "/v1/owner/services", new { name = $"Service {Guid.NewGuid():N}", durationMinutes = 30, bufferMinutes = 0, priceMinor = 0, isActive = true, sortOrder = 0, staffIds = new[] { person.GetProperty("id").GetGuid() } });
        var email = $"{Guid.NewGuid():N}@Example.com";
        await PostAsync(owner.Client, "/v1/owner/appointments", new { serviceId = service.GetProperty("id").GetGuid(), staffId = person.GetProperty("id").GetGuid(), start = DateTimeOffset.UtcNow.AddDays(8), name = "Private Person", email, phone = "+44 7700 900123" });

        var export = await PostAsync(owner.Client, "/v1/owner/customers/export", new { email });
        var erased = await PostAsync(owner.Client, "/v1/owner/customers/erase", new { email });
        var after = await PostAsync(owner.Client, "/v1/owner/customers/export", new { email });

        Assert.Equal("Private Person", Assert.Single(export.GetProperty("appointments").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(1, erased.GetProperty("appointments").GetInt32());
        Assert.Empty(after.GetProperty("appointments").EnumerateArray());
        owner.Client.Dispose();
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }
}
