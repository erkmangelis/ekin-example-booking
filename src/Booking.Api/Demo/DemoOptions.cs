using System.ComponentModel.DataAnnotations;

namespace Booking.Api.Demo;

/// <summary>
/// The public demo, bound from <c>Demo</c>. Off by default; nothing here runs in a real deployment.
/// When on, every visitor gets a private copy of the sample database that lives as long as their tab.
/// </summary>
internal sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    /// <summary>Where the visitors' database files live. Wiped on start.</summary>
    [Required]
    public string Folder { get; set; } = Path.Combine(Path.GetTempPath(), "booking-demo");

    /// <summary>How many visitors can hold a copy at once; the next one waits for a copy to expire.</summary>
    [Range(1, 10_000)]
    public int MaxSessions { get; set; } = 200;

    /// <summary>A copy nobody has used for this long is deleted.</summary>
    [Range(1, 1440)]
    public int IdleMinutes { get; set; } = 45;

    /// <summary>The sample data is rebuilt this often, so "today" in it stays today.</summary>
    [Range(1, 48)]
    public int TemplateMaxAgeHours { get; set; } = 6;

    /// <summary>The sample owner's password, shown on the sign-in screen so visitors can sign in with one click.</summary>
    [Required]
    [MinLength(12)]
    public string OwnerPassword { get; set; } = "Linden-Demo-2026";

    /// <summary>New copies one address may ask for per minute.</summary>
    [Range(1, 1000)]
    public int SessionsPerMinute { get; set; } = 10;
}
