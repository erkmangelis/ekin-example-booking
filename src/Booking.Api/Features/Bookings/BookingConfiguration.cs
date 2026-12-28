using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Api.Features.Bookings;

internal sealed class BusinessSettingsConfiguration : IEntityTypeConfiguration<BusinessSettings>
{
    public void Configure(EntityTypeBuilder<BusinessSettings> builder)
    {
        builder.Property(settings => settings.Id).ValueGeneratedNever();
        builder.Property(settings => settings.Name).HasMaxLength(Limits.Name);
        builder.Property(settings => settings.TimeZone).HasMaxLength(64);
        builder.Property(settings => settings.Tagline).HasMaxLength(Limits.Text);
        builder.Property(settings => settings.Address).HasMaxLength(Limits.Text);
        builder.Property(settings => settings.Phone).HasMaxLength(Limits.Phone);
        builder.Property(settings => settings.ContactEmail).HasMaxLength(Limits.Email);
        builder.Property(settings => settings.Currency).HasMaxLength(3);
        // The one row, so a fresh install answers before the owner has filled in the settings.
        builder.HasData(new BusinessSettings { Name = "My business", TimeZone = "Europe/London", Currency = "GBP" });
    }
}

internal sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        builder.Property(service => service.Name).HasMaxLength(Limits.Name);
        builder.Property(service => service.Description).HasMaxLength(Limits.Text);
        builder.HasMany(service => service.Staff).WithMany(staff => staff.Services).UsingEntity("StaffServices");
    }
}

internal sealed class StaffMemberConfiguration : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> builder)
    {
        builder.Property(staff => staff.Name).HasMaxLength(Limits.Name);
        builder.Property(staff => staff.Title).HasMaxLength(Limits.Name);
        builder.Property(staff => staff.Color).HasMaxLength(16);
        builder.HasMany(staff => staff.Hours).WithOne().HasForeignKey(hours => hours.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WorkingHoursConfiguration : IEntityTypeConfiguration<WorkingHours>
{
    public void Configure(EntityTypeBuilder<WorkingHours> builder) =>
        builder.HasIndex(hours => new { hours.StaffMemberId, hours.Day });
}

internal sealed class TimeOffConfiguration : IEntityTypeConfiguration<TimeOff>
{
    public void Configure(EntityTypeBuilder<TimeOff> builder)
    {
        builder.Property(timeOff => timeOff.Reason).HasMaxLength(Limits.Name);
        builder.HasOne<StaffMember>().WithMany().HasForeignKey(timeOff => timeOff.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(timeOff => timeOff.LastDay);
    }
}

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.Property(appointment => appointment.Reference).HasMaxLength(BookingReference.Length);
        builder.HasIndex(appointment => appointment.Reference).IsUnique();
        builder.Property(appointment => appointment.ServiceName).HasMaxLength(Limits.Name);
        builder.Property(appointment => appointment.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(appointment => appointment.Source).HasConversion<string>().HasMaxLength(16);
        builder.Property(appointment => appointment.CustomerName).HasMaxLength(Limits.Name);
        builder.Property(appointment => appointment.CustomerEmail).HasMaxLength(Limits.Email);
        builder.Property(appointment => appointment.CustomerPhone).HasMaxLength(Limits.Phone);
        builder.Property(appointment => appointment.CustomerNote).HasMaxLength(Limits.Text);
        builder.Property(appointment => appointment.ManageTokenHash).HasMaxLength(64);
        builder.HasIndex(appointment => appointment.ManageTokenHash).IsUnique();
        builder.Property(appointment => appointment.ManageTokenProtected).HasMaxLength(512);
        builder.Property(appointment => appointment.Version).IsConcurrencyToken();

        // The calendar reads by time.
        builder.HasIndex(appointment => appointment.StartsAt);
        // A last line of defence against double booking: two confirmed appointments can never start
        // at the same time for the same person, whatever the code above it does.
        builder.HasIndex(appointment => new { appointment.StaffMemberId, appointment.StartsAt }, "IX_Appointments_NoDoubleBooking")
            .IsUnique()
            .HasFilter("\"Status\" = 'Confirmed'");

        builder.HasOne(appointment => appointment.Service).WithMany().HasForeignKey(appointment => appointment.ServiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(appointment => appointment.StaffMember).WithMany().HasForeignKey(appointment => appointment.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class Limits
{
    public const int Name = 100;
    public const int Text = 500;
    public const int Email = 254;
    public const int Phone = 32;
}
