using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Notifications;
using Xunit;

namespace MawidFlow.UnitTests.Notifications;

public sealed class NotificationOutboxServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 17, 14, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AppointmentStartUtc = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AppointmentEndUtc = new(2026, 12, 20, 10, 30, 0, DateTimeKind.Utc);

    private static readonly BusinessSettingsSnapshot DefaultSettings = new(
        NameAr: "عيادة النور",
        NameEn: "Al-Noor Clinic",
        LogoUrl: null,
        PrimaryColor: "#0F766E",
        TimeZoneId: "Africa/Cairo",
        DefaultLocale: "ar",
        Currency: "EGP",
        WhatsAppNumber: "+201099998888",
        CancellationCutoffHours: 12,
        TerminologyPreset: TerminologyPreset.DoctorPatient,
        RowVersion: 1u,
        UpdatedAtUtc: FixedUtcNow);

    private readonly FakeOutboxStore _store = new();
    private readonly FakeSettingsService _settingsService = new(DefaultSettings);
    private readonly ITemplateRenderer _renderer = new TemplateRenderer();
    private readonly FakeNotificationQueue _queue = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(FixedUtcNow));
    private readonly MawidFlowOptions _options = new() { PublicBaseUrl = "https://mawidflow.test" };

    private NotificationOutboxService CreateSut() =>
        new(_store, _settingsService, _renderer, _queue, _clock, _options);

    [Theory]
    [InlineData(NotificationTemplateKey.BookingCreated)]
    [InlineData(NotificationTemplateKey.BookingConfirmed)]
    [InlineData(NotificationTemplateKey.BookingRescheduled)]
    [InlineData(NotificationTemplateKey.BookingCancelled)]
    [InlineData(NotificationTemplateKey.AppointmentReminder)]
    public void CreateWhatsAppLinkValidator_DefinedTemplateKey_Passes(NotificationTemplateKey templateKey)
    {
        var validator = new CreateWhatsAppLinkValidator();
        var result = validator.Validate(new CreateWhatsAppLinkRequest(templateKey));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateWhatsAppLinkValidator_UndefinedTemplateKey_FailsWithTemplateKeyInvalid()
    {
        var validator = new CreateWhatsAppLinkValidator();
        var result = validator.Validate(new CreateWhatsAppLinkRequest((NotificationTemplateKey)99));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("TemplateKey", error.PropertyName);
        Assert.Equal("TEMPLATE_KEY_INVALID", error.ErrorMessage);
    }

    [Fact]
    public async Task CreateWhatsAppLinkAsync_ExistingAppointment_PersistsGeneratedLogAndReturnsUrl()
    {
        var appointmentId = Guid.CreateVersion7();
        var customerId = Guid.CreateVersion7();
        _store.WhatsAppAppointment = new WhatsAppAppointmentData(
            AppointmentId: appointmentId,
            CustomerId: customerId,
            ReferenceCode: "MWF-2026-1042",
            StartUtc: AppointmentStartUtc,
            EndUtc: AppointmentEndUtc,
            PriceSnapshot: 350m,
            CancellationReason: null,
            CustomerName: "أحمد حسن",
            CustomerPhoneNormalized: "+201001234567",
            CustomerPreferredLocale: "ar",
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            ServiceNameAr: "كشف عام",
            ServiceNameEn: "General Consultation");

        var sut = CreateSut();
        var response = await sut.CreateWhatsAppLinkAsync(
            appointmentId,
            new CreateWhatsAppLinkRequest(NotificationTemplateKey.AppointmentReminder),
            CancellationToken.None);

        Assert.StartsWith("https://wa.me/201001234567?text=", response.Url, StringComparison.Ordinal);
        Assert.Contains("MWF-2026-1042", Uri.UnescapeDataString(response.Url), StringComparison.Ordinal);
        Assert.Contains("أحمد حسن", Uri.UnescapeDataString(response.Url), StringComparison.Ordinal);

        var added = Assert.Single(_store.AddedLogs);
        Assert.Equal(response.NotificationId, added.Id);
        Assert.Equal(appointmentId, added.AppointmentId);
        Assert.Equal(customerId, added.CustomerId);
        Assert.Equal(NotificationChannel.WhatsAppLink, added.Channel);
        Assert.Equal(NotificationTemplateKey.AppointmentReminder, added.TemplateKey);
        Assert.Equal("ar", added.Locale);
        Assert.Equal("+201001234567", added.Recipient);
        Assert.Null(added.Subject);
        Assert.Equal(response.Url, added.Body);
        Assert.Equal(NotificationStatus.Generated, added.Status);
        Assert.Equal((short)0, added.AttemptCount);
        Assert.Equal(FixedUtcNow, added.CreatedAtUtc);
        Assert.Equal(1, _store.SaveChangesCount);
        Assert.Empty(_queue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateWhatsAppLinkAsync_MissingAppointment_ThrowsNotFound()
    {
        var sut = CreateSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.CreateWhatsAppLinkAsync(
                Guid.CreateVersion7(),
                new CreateWhatsAppLinkRequest(NotificationTemplateKey.BookingConfirmed),
                CancellationToken.None));

        Assert.Equal(404, ex.Error.Status);
        Assert.Equal("not-found", ex.Error.Code);
        Assert.Empty(_store.AddedLogs);
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(-1, 25)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task ListAsync_InvalidPagination_ThrowsValidationFailed(int page, int pageSize)
    {
        var sut = CreateSut();
        var query = new NotificationListQuery(null, null, null, null, page, pageSize);

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.ListAsync(query, CancellationToken.None));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.Equal(0, _store.ListCalls);
    }

    [Fact]
    public async Task ListAsync_FromUtcAfterToUtc_ThrowsValidationFailed()
    {
        var sut = CreateSut();
        var query = new NotificationListQuery(
            null,
            null,
            FromUtc: FixedUtcNow,
            ToUtc: FixedUtcNow.AddMinutes(-1));

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.ListAsync(query, CancellationToken.None));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.Equal(0, _store.ListCalls);
    }

    [Fact]
    public async Task ListAsync_ValidQuery_MasksEmailAndPhoneAndReturnsUrlOnlyForWhatsAppLink()
    {
        var emailId = Guid.CreateVersion7();
        var whatsAppId = Guid.CreateVersion7();
        var apptId = Guid.CreateVersion7();

        _store.PageResult = new NotificationOutboxPage(
            [
                new NotificationOutboxItemData(
                    whatsAppId,
                    apptId,
                    "MWF-2026-0002",
                    NotificationChannel.WhatsAppLink,
                    NotificationTemplateKey.AppointmentReminder,
                    "+201001234567",
                    NotificationStatus.Generated,
                    0,
                    null,
                    FixedUtcNow,
                    null,
                    "https://wa.me/201001234567?text=Reminder"),
                new NotificationOutboxItemData(
                    emailId,
                    apptId,
                    "MWF-2026-0001",
                    NotificationChannel.Email,
                    NotificationTemplateKey.BookingCreated,
                    "ahmed@clinic.eg",
                    NotificationStatus.Sent,
                    1,
                    null,
                    FixedUtcNow.AddMinutes(-5),
                    FixedUtcNow.AddMinutes(-4),
                    "<html><body>Secret HTML</body></html>")
            ],
            Total: 2);

        var sut = CreateSut();
        var result = await sut.ListAsync(new NotificationListQuery(null, null, null, null, Page: 1, PageSize: 25), CancellationToken.None);

        Assert.Equal(1, result.Page);
        Assert.Equal(25, result.PageSize);
        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Items.Count);

        var whatsApp = result.Items[0];
        Assert.Equal(whatsAppId, whatsApp.Id);
        Assert.Equal("***4567", whatsApp.Recipient);
        Assert.Equal("https://wa.me/201001234567?text=Reminder", whatsApp.Url);

        var email = result.Items[1];
        Assert.Equal(emailId, email.Id);
        Assert.Equal("a***@clinic.eg", email.Recipient);
        Assert.Null(email.Url);
    }

    [Fact]
    public async Task RetryAsync_FailedEmail_ResetsToPendingSavesAndEnqueuesPostCommit()
    {
        var log = new NotificationLog
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Channel = NotificationChannel.Email,
            TemplateKey = NotificationTemplateKey.BookingCreated,
            Locale = "en",
            Recipient = "patient@example.com",
            Subject = "Booking Received",
            Body = "<p>Details</p>",
            Status = NotificationStatus.Failed,
            AttemptCount = 5,
            NextAttemptAtUtc = null,
            LastError = "Resend HTTP 500",
            CreatedAtUtc = FixedUtcNow.AddHours(-2)
        };
        _store.RecordForUpdate = new NotificationOutboxRecord(log, "MWF-2026-0099");

        var events = new List<string>();
        _store.OnSaveChanges = () => events.Add("save");
        _queue.OnEnqueue = _ => events.Add("enqueue");

        var sut = CreateSut();
        var response = await sut.RetryAsync(log.Id, CancellationToken.None);

        Assert.Equal(["save", "enqueue"], events);
        Assert.Equal(NotificationStatus.Pending, log.Status);
        Assert.Equal((short)0, log.AttemptCount);
        Assert.Equal(FixedUtcNow, log.NextAttemptAtUtc);
        Assert.Null(log.LastError);

        Assert.Equal(log.Id, response.Id);
        Assert.Equal("MWF-2026-0099", response.ReferenceCode);
        Assert.Equal("p***@example.com", response.Recipient);
        Assert.Equal(NotificationStatus.Pending, response.Status);
        Assert.Equal((short)0, response.AttemptCount);
        Assert.Null(response.Url);
        Assert.Equal([log.Id], _queue.EnqueuedIds);
    }

    [Theory]
    [InlineData(NotificationChannel.Email, NotificationStatus.Pending)]
    [InlineData(NotificationChannel.Email, NotificationStatus.Sent)]
    [InlineData(NotificationChannel.Email, NotificationStatus.Suppressed)]
    [InlineData(NotificationChannel.WhatsAppLink, NotificationStatus.Generated)]
    [InlineData(NotificationChannel.WhatsAppLink, NotificationStatus.Opened)]
    public async Task RetryAsync_NonFailedEmailOrWhatsApp_ThrowsInvalidTransition(
        NotificationChannel channel,
        NotificationStatus status)
    {
        var log = new NotificationLog
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Channel = channel,
            TemplateKey = NotificationTemplateKey.BookingCreated,
            Locale = "en",
            Recipient = channel == NotificationChannel.Email ? "patient@example.com" : "+201001234567",
            Body = "body",
            Status = status,
            CreatedAtUtc = FixedUtcNow
        };
        _store.RecordForUpdate = new NotificationOutboxRecord(log, "MWF-2026-0099");

        var sut = CreateSut();
        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.RetryAsync(log.Id, CancellationToken.None));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("invalid-transition", ex.Error.Code);
        Assert.Equal(0, _store.SaveChangesCount);
        Assert.Empty(_queue.EnqueuedIds);
    }

    [Fact]
    public async Task RetryAsync_MissingNotification_ThrowsNotFound()
    {
        var sut = CreateSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.RetryAsync(Guid.CreateVersion7(), CancellationToken.None));

        Assert.Equal(404, ex.Error.Status);
        Assert.Equal("not-found", ex.Error.Code);
    }

    [Fact]
    public async Task MarkOpenedAsync_WhatsAppLink_MarksOpenedAndSaves()
    {
        var log = new NotificationLog
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Channel = NotificationChannel.WhatsAppLink,
            TemplateKey = NotificationTemplateKey.AppointmentReminder,
            Locale = "ar",
            Recipient = "+201001234567",
            Body = "https://wa.me/201001234567?text=hi",
            Status = NotificationStatus.Generated,
            CreatedAtUtc = FixedUtcNow
        };
        _store.RecordForUpdate = new NotificationOutboxRecord(log, "MWF-2026-0055");

        var sut = CreateSut();
        await sut.MarkOpenedAsync(log.Id, CancellationToken.None);

        Assert.Equal(NotificationStatus.Opened, log.Status);
        Assert.Equal(1, _store.SaveChangesCount);
    }

    [Fact]
    public async Task MarkOpenedAsync_EmailNotification_ThrowsInvalidTransition()
    {
        var log = new NotificationLog
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Channel = NotificationChannel.Email,
            TemplateKey = NotificationTemplateKey.BookingCreated,
            Locale = "en",
            Recipient = "patient@example.com",
            Body = "<p>hello</p>",
            Status = NotificationStatus.Sent,
            CreatedAtUtc = FixedUtcNow
        };
        _store.RecordForUpdate = new NotificationOutboxRecord(log, "MWF-2026-0055");

        var sut = CreateSut();
        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.MarkOpenedAsync(log.Id, CancellationToken.None));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("invalid-transition", ex.Error.Code);
        Assert.Equal(0, _store.SaveChangesCount);
    }

    [Fact]
    public async Task MarkOpenedAsync_MissingNotification_ThrowsNotFound()
    {
        var sut = CreateSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.MarkOpenedAsync(Guid.CreateVersion7(), CancellationToken.None));

        Assert.Equal(404, ex.Error.Status);
        Assert.Equal("not-found", ex.Error.Code);
    }

    [Fact]
    public async Task SweepAsync_EnqueuesAllDuePendingEmailIdsAndReturnsCounts()
    {
        var id1 = Guid.CreateVersion7();
        var id2 = Guid.CreateVersion7();
        _store.DuePendingIds = [id1, id2];
        _store.PurgeResult = (PurgedLogs: 7, PurgedRefreshTokens: 3);

        var sut = CreateSut();
        var result = await sut.SweepAsync(CancellationToken.None);

        Assert.Equal(2, result.Enqueued);
        Assert.Equal(7, result.Purged);
        Assert.Equal(3, result.PurgedRefreshTokens);
        Assert.Equal([id1, id2], _queue.EnqueuedIds);
        Assert.Equal(FixedUtcNow, _store.LastLoadDueNowUtc);
        Assert.Equal(FixedUtcNow, _store.LastPurgeNowUtc);
    }

    private sealed class FakeOutboxStore : INotificationOutboxStore
    {
        public WhatsAppAppointmentData? WhatsAppAppointment { get; set; }
        public NotificationOutboxPage PageResult { get; set; } = new([], 0);
        public NotificationOutboxRecord? RecordForUpdate { get; set; }
        public IReadOnlyList<Guid> DuePendingIds { get; set; } = [];
        public (int PurgedLogs, int PurgedRefreshTokens) PurgeResult { get; set; }
        public List<NotificationLog> AddedLogs { get; } = [];
        public int SaveChangesCount { get; private set; }
        public int ListCalls { get; private set; }
        public DateTime? LastLoadDueNowUtc { get; private set; }
        public DateTime? LastPurgeNowUtc { get; private set; }
        public Action? OnSaveChanges { get; set; }

        public Task<WhatsAppAppointmentData?> GetAppointmentForWhatsAppAsync(Guid appointmentId, CancellationToken ct = default) =>
            Task.FromResult(WhatsAppAppointment is not null && WhatsAppAppointment.AppointmentId == appointmentId
                ? WhatsAppAppointment
                : null);

        public Task AddNotificationAsync(NotificationLog log, CancellationToken ct = default)
        {
            AddedLogs.Add(log);
            return Task.CompletedTask;
        }

        public Task<NotificationOutboxPage> ListAsync(NotificationListQuery query, CancellationToken ct = default)
        {
            ListCalls++;
            return Task.FromResult(PageResult);
        }

        public Task<NotificationOutboxRecord?> GetForUpdateAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(RecordForUpdate is not null && RecordForUpdate.Log.Id == id
                ? RecordForUpdate
                : null);

        public Task SaveChangesAsync(CancellationToken ct = default)
        {
            SaveChangesCount++;
            OnSaveChanges?.Invoke();
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Guid>> LoadDuePendingEmailIdsAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            LastLoadDueNowUtc = nowUtc;
            return Task.FromResult(DuePendingIds);
        }

        public Task<(int PurgedLogs, int PurgedRefreshTokens)> PurgeExpiredAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            LastPurgeNowUtc = nowUtc;
            return Task.FromResult(PurgeResult);
        }
    }

    private sealed class FakeSettingsService(BusinessSettingsSnapshot snapshot) : IBusinessSettingsService
    {
        public Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default) => Task.FromResult(snapshot);
        public Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminSettingsResponse> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeNotificationQueue : INotificationQueue
    {
        public List<Guid> EnqueuedIds { get; } = [];
        public Action<Guid>? OnEnqueue { get; set; }

        public ValueTask EnqueueAsync(Guid notificationLogId, CancellationToken ct = default)
        {
            EnqueuedIds.Add(notificationLogId);
            OnEnqueue?.Invoke(notificationLogId);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
