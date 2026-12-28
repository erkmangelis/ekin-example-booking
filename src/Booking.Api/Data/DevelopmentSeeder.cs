using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Booking.Api.Data;

/// <summary>Sample data for local development. Never runs outside the Development environment.</summary>
internal sealed partial class DevelopmentSeeder(
    AppDbContext db,
    UserManager<AppUser> users,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<DevelopmentSeeder> logger)
{
    public const string UserEmail = SampleData.OwnerEmail;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        // The password comes from user secrets: dotnet user-secrets set DevelopmentSeed:UserPassword "<password>"
        var password = configuration["DevelopmentSeed:UserPassword"];
        if (string.IsNullOrEmpty(password))
        {
            LogSeedSkipped(logger);
            return;
        }

        await SeedOwnerAsync(users, UserEmail, password);
        await SampleData.SeedAsync(db, time, cancellationToken);
    }

    /// <summary>Creates a confirmed admin who can open the owner's screens, unless they exist already.</summary>
    public static async Task SeedOwnerAsync(UserManager<AppUser> users, string email, string password)
    {
        if (await users.FindByEmailAsync(email) is not null)
        {
            return;
        }

        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not create the owner: {string.Join("; ", created.Errors.Select(error => error.Description))}");
        }

        await users.AddToRoleAsync(user, Roles.Admin);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seed skipped: set DevelopmentSeed:UserPassword in user secrets to create " + UserEmail + " with the sample business.")]
    private static partial void LogSeedSkipped(ILogger logger);
}
