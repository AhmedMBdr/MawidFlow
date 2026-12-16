using System.Reflection;
using MawidFlow.Application;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure;
using Xunit;

namespace MawidFlow.UnitTests.Domain;

public sealed class DomainModelContractTests
{
    [Fact]
    public void EntityId_New_ProducesVersion7Guid()
    {
        var id = EntityId.New();

        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(7, id.Version);
    }

    [Fact]
    public void BusinessSettings_HasIntIdDefaultingToOne_AndUintRowVersion()
    {
        var settings = new BusinessSettings();

        Assert.IsType<int>(settings.Id);
        Assert.Equal(1, settings.Id);

        var rowVersionProp = typeof(BusinessSettings).GetProperty(nameof(BusinessSettings.RowVersion));
        Assert.NotNull(rowVersionProp);
        Assert.Equal(typeof(uint), rowVersionProp.PropertyType);
    }

    [Fact]
    public void Appointment_HasGuidId_AndUintRowVersion()
    {
        var idProp = typeof(Appointment).GetProperty(nameof(Appointment.Id));
        Assert.NotNull(idProp);
        Assert.Equal(typeof(Guid), idProp.PropertyType);

        var rowVersionProp = typeof(Appointment).GetProperty(nameof(Appointment.RowVersion));
        Assert.NotNull(rowVersionProp);
        Assert.Equal(typeof(uint), rowVersionProp.PropertyType);
    }

    [Theory]
    [InlineData(typeof(RefreshToken))]
    [InlineData(typeof(Provider))]
    [InlineData(typeof(Service))]
    [InlineData(typeof(WorkingHour))]
    [InlineData(typeof(BlockedTimeSlot))]
    [InlineData(typeof(Customer))]
    [InlineData(typeof(Appointment))]
    [InlineData(typeof(NotificationLog))]
    public void NonSingletonEntities_HaveGuidId(Type entityType)
    {
        var idProp = entityType.GetProperty("Id");
        Assert.NotNull(idProp);
        Assert.Equal(typeof(Guid), idProp.PropertyType);
    }

    [Fact]
    public void ProviderService_HasCompositeKeyProperties()
    {
        Assert.Equal(typeof(Guid), typeof(ProviderService).GetProperty(nameof(ProviderService.ProviderId))?.PropertyType);
        Assert.Equal(typeof(Guid), typeof(ProviderService).GetProperty(nameof(ProviderService.ServiceId))?.PropertyType);
    }

    [Fact]
    public void WorkingHour_UsesShortDayOfWeek_AndTimeOnlyBounds()
    {
        Assert.Equal(typeof(short), typeof(WorkingHour).GetProperty(nameof(WorkingHour.DayOfWeek))?.PropertyType);
        Assert.Equal(typeof(TimeOnly), typeof(WorkingHour).GetProperty(nameof(WorkingHour.StartTime))?.PropertyType);
        Assert.Equal(typeof(TimeOnly), typeof(WorkingHour).GetProperty(nameof(WorkingHour.EndTime))?.PropertyType);
    }

    [Fact]
    public void Enums_MatchSchemaCheckConstraintsVerbatim()
    {
        Assert.Equal(
            ["Pending", "Confirmed", "CheckedIn", "Completed", "Cancelled", "NoShow"],
            Enum.GetNames<AppointmentStatus>());

        Assert.Equal(
            ["Unpaid", "DepositPaid", "PaidAtDesk"],
            Enum.GetNames<PaymentStatus>());

        Assert.Equal(
            ["Email", "WhatsAppLink"],
            Enum.GetNames<NotificationChannel>());

        Assert.Equal(
            ["BookingCreated", "BookingConfirmed", "BookingRescheduled", "BookingCancelled", "AppointmentReminder"],
            Enum.GetNames<NotificationTemplateKey>());

        Assert.Equal(
            ["Pending", "Sent", "Failed", "Suppressed", "Generated", "Opened"],
            Enum.GetNames<NotificationStatus>());

        Assert.Equal(
            ["DoctorPatient", "SpecialistClient", "ConsultantGuest"],
            Enum.GetNames<TerminologyPreset>());
    }

    [Fact]
    public void MawidFlowOptions_DefaultsMatchSpecSection17()
    {
        var options = new MawidFlowOptions();

        Assert.Equal("MawidFlow", MawidFlowOptions.SectionName);
        Assert.Equal(15, options.SlotStepMinutes);
        Assert.Equal(60, options.PublicMinLeadMinutes);
        Assert.Equal(60, options.PublicHorizonDays);
        Assert.Equal(365, options.StaffHorizonDays);
        Assert.Equal(15, options.WalkInBackdateMinutes);
        Assert.Equal(15, options.NoShowGraceMinutes);
        Assert.Equal(5, options.AlternativeSlotsMax);

        Assert.Equal(15, options.Jwt.AccessTokenMinutes);
        Assert.Equal(7, options.Jwt.RefreshTokenDays);

        Assert.Equal(95, options.Email.DailyCap);
        Assert.Equal(5, options.Email.MaxAttempts);

        Assert.False(options.Demo.Enabled);
        Assert.Equal(60, options.Demo.ResetCooldownSeconds);

        Assert.Equal(5, options.ManageLookup.MaxFailures);
        Assert.Equal(30, options.ManageLookup.LockoutMinutes);
    }

    [Fact]
    public void IPaymentGateway_HasZeroImplementationsAcrossAllAssemblies()
    {
        Assembly[] assemblies =
        [
            typeof(DomainAssemblyMarker).Assembly,
            typeof(ApplicationAssemblyMarker).Assembly,
            typeof(InfrastructureAssemblyMarker).Assembly,
            typeof(Program).Assembly
        ];

        var implementations = assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => typeof(IPaymentGateway).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .ToArray();

        Assert.Empty(implementations);
    }
}
