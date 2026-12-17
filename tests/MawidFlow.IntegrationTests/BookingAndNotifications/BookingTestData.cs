using System.Data.Common;
using System.Text.Json;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MawidFlow.IntegrationTests.BookingAndNotifications;

public sealed class AdjustableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private readonly object _lock = new();
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public void Advance(TimeSpan delta)
    {
        lock (_lock)
        {
            _utcNow = _utcNow.Add(delta);
        }
    }

    public void SetUtcNow(DateTimeOffset utcNow)
    {
        lock (_lock)
        {
            _utcNow = utcNow.ToUniversalTime();
        }
    }
}

public sealed class StubEmailSender : IEmailSender
{
    private readonly object _lock = new();
    private readonly List<EmailMessage> _calls = [];
    private readonly Queue<Func<EmailMessage, CancellationToken, Task<EmailSendResult>>> _scripted = new();
    private readonly List<(int TargetCount, TaskCompletionSource Waiter)> _startedWaiters = [];
    private readonly List<(int TargetCount, TaskCompletionSource Waiter)> _completedWaiters = [];
    private int _completedCount;

    public TimeSpan Delay { get; set; } = TimeSpan.Zero;
    public EmailSendResult DefaultResult { get; set; } = new(Succeeded: true, ProviderMessageId: "stub-msg-1");
    public Func<EmailMessage, CancellationToken, Task<EmailSendResult>>? CustomHandler { get; set; }

    public int CallCount
    {
        get
        {
            lock (_lock)
            {
                return _calls.Count;
            }
        }
    }

    public IReadOnlyList<EmailMessage> Calls
    {
        get
        {
            lock (_lock)
            {
                return _calls.ToArray();
            }
        }
    }

    public void EnqueueResult(EmailSendResult result)
    {
        lock (_lock)
        {
            _scripted.Enqueue((_, _) => Task.FromResult(result));
        }
    }

    public void EnqueueException(Exception exception)
    {
        lock (_lock)
        {
            _scripted.Enqueue((_, _) => Task.FromException<EmailSendResult>(exception));
        }
    }

    public void EnqueueHandler(Func<EmailMessage, CancellationToken, Task<EmailSendResult>> handler)
    {
        lock (_lock)
        {
            _scripted.Enqueue(handler);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _calls.Clear();
            _scripted.Clear();
            _completedCount = 0;
        }
    }

    public Task WaitForStartedCallsAsync(int expectedCount, TimeSpan? timeout = null, CancellationToken ct = default) =>
        WaitCoreAsync(_startedWaiters, () => _calls.Count >= expectedCount, expectedCount, timeout, ct);

    public Task WaitForCallsAsync(int expectedCount, TimeSpan? timeout = null, CancellationToken ct = default) =>
        WaitCoreAsync(_completedWaiters, () => _completedCount >= expectedCount, expectedCount, timeout, ct);

    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        Func<EmailMessage, CancellationToken, Task<EmailSendResult>>? handler;
        TimeSpan delay;
        EmailSendResult defaultResult;

        lock (_lock)
        {
            _calls.Add(message);
            NotifyWaitersLocked(_startedWaiters, _calls.Count);
            handler = _scripted.Count > 0 ? _scripted.Dequeue() : CustomHandler;
            delay = Delay;
            defaultResult = DefaultResult;
        }

        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, ct);
            }

            if (handler is not null)
            {
                return await handler(message, ct);
            }

            return defaultResult;
        }
        finally
        {
            lock (_lock)
            {
                _completedCount++;
                NotifyWaitersLocked(_completedWaiters, _completedCount);
            }
        }
    }

    private async Task WaitCoreAsync(
        List<(int TargetCount, TaskCompletionSource Waiter)> waiters,
        Func<bool> isSatisfied,
        int expectedCount,
        TimeSpan? timeout,
        CancellationToken ct)
    {
        Task waitTask;
        lock (_lock)
        {
            if (isSatisfied())
            {
                return;
            }

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Add((expectedCount, tcs));
            waitTask = tcs.Task;
        }

        await waitTask.WaitAsync(timeout ?? TimeSpan.FromSeconds(10), ct);
    }

    private static void NotifyWaitersLocked(List<(int TargetCount, TaskCompletionSource Waiter)> waiters, int currentCount)
    {
        for (var i = waiters.Count - 1; i >= 0; i--)
        {
            if (currentCount >= waiters[i].TargetCount)
            {
                waiters[i].Waiter.TrySetResult();
                waiters.RemoveAt(i);
            }
        }
    }
}

public sealed class SequenceReferenceCodeGenerator(params IEnumerable<string> initialCodes) : IReferenceCodeGenerator
{
    private readonly object _lock = new();
    private readonly Queue<string> _codes = new(initialCodes);
    private readonly ReferenceCodeGenerator _fallback = new();

    public void Enqueue(params string[] codes)
    {
        lock (_lock)
        {
            foreach (var code in codes)
            {
                _codes.Enqueue(code);
            }
        }
    }

    public string Generate(DateTime utcNow, TimeZoneInfo businessTimeZone)
    {
        lock (_lock)
        {
            if (_codes.TryDequeue(out var code))
            {
                return code;
            }
        }

        return _fallback.Generate(utcNow, businessTimeZone);
    }

    public string GenerateForYear(int businessLocalYear)
    {
        lock (_lock)
        {
            if (_codes.TryDequeue(out var code))
            {
                return code;
            }
        }

        return _fallback.GenerateForYear(businessLocalYear);
    }
}

public sealed class PreCommitFailTransactionInterceptor : DbTransactionInterceptor
{
    private int _armed;
    private int _failureCount;

    public void Arm() => Volatile.Write(ref _armed, 1);

    public void Disarm() => Volatile.Write(ref _armed, 0);

    public int FailureCount => Volatile.Read(ref _failureCount);

    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result)
    {
        if (Volatile.Read(ref _armed) == 1)
        {
            Interlocked.Increment(ref _failureCount);
            throw new InvalidOperationException("Simulated pre-commit transaction failure.");
        }

        return base.TransactionCommitting(transaction, eventData, result);
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _armed) == 1)
        {
            Interlocked.Increment(ref _failureCount);
            throw new InvalidOperationException("Simulated pre-commit transaction failure.");
        }

        return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }
}

public sealed record SeededBookingSchedule(
    Service Service,
    Provider Provider,
    IReadOnlyList<WorkingHour> WorkingHours);

public static class BookingTestData
{
    public static JsonSerializerOptions JsonOptions => CatalogTestData.JsonOptions;

    public static HttpClient CreateClient(MawidFlowWebApplicationFactory factory) =>
        CatalogTestData.CreateClient(factory);

    public static async Task ResetDatabaseAsync(PostgresTestFixture fixture)
    {
        await using var db = fixture.CreateDbContext();
        await db.NotificationLogs.ExecuteDeleteAsync();
        await db.Appointments.ExecuteDeleteAsync();
        await db.BlockedTimeSlots.ExecuteDeleteAsync();
        await db.WorkingHours.ExecuteDeleteAsync();
        await db.ProviderServices.ExecuteDeleteAsync();
        await db.Providers.ExecuteDeleteAsync();
        await db.Services.ExecuteDeleteAsync();
        await db.Customers.ExecuteDeleteAsync();

        var settings = await db.BusinessSettings.SingleAsync(s => s.Id == 1);
        settings.NameAr = "عيادة موعد فلو";
        settings.NameEn = "MawidFlow Clinic";
        settings.LogoUrl = null;
        settings.PrimaryColor = "#0F766E";
        settings.TimeZoneId = "Africa/Cairo";
        settings.DefaultLocale = "ar";
        settings.Currency = "EGP";
        settings.WhatsAppNumber = "+201000000000";
        settings.CancellationCutoffHours = 12;
        settings.TerminologyPreset = TerminologyPreset.DoctorPatient;
        settings.UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();
    }

    public static async Task<SeededBookingSchedule> SeedScheduleAsync(
        IServiceProvider sp,
        int durationMinutes = 30,
        int bufferMinutes = 10,
        decimal price = 350m,
        string serviceNameAr = "كشف عام",
        string serviceNameEn = "General Consultation",
        string providerNameAr = "د. أحمد علي",
        string providerNameEn = "Dr. Ahmed Ali",
        int providerDisplayOrder = 0,
        params (DayOfWeek Day, TimeOnly Start, TimeOnly End)[] shifts)
    {
        var service = await CatalogTestData.SeedServiceAsync(
            sp,
            nameAr: serviceNameAr,
            nameEn: serviceNameEn,
            durationMinutes: durationMinutes,
            bufferMinutes: bufferMinutes,
            price: price);

        var provider = await CatalogTestData.SeedProviderAsync(
            sp,
            nameAr: providerNameAr,
            nameEn: providerNameEn,
            displayOrder: providerDisplayOrder,
            serviceIds: [service.Id]);

        var effectiveShifts = shifts.Length > 0
            ? shifts
            : [(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0))];

        var hours = await SeedWorkingHoursAsync(sp, provider.Id, effectiveShifts);
        return new SeededBookingSchedule(service, provider, hours);
    }

    public static async Task<IReadOnlyList<WorkingHour>> SeedWorkingHoursAsync(
        IServiceProvider sp,
        Guid providerId,
        params (DayOfWeek Day, TimeOnly Start, TimeOnly End)[] shifts)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var entities = shifts.Select(s => new WorkingHour
        {
            Id = Guid.CreateVersion7(),
            ProviderId = providerId,
            DayOfWeek = (short)s.Day,
            StartTime = s.Start,
            EndTime = s.End
        }).ToArray();

        db.WorkingHours.AddRange(entities);
        await db.SaveChangesAsync();
        return entities;
    }

    public static async Task<BlockedTimeSlot> SeedBlockedSlotAsync(
        IServiceProvider sp,
        Guid? providerId,
        DateTime startUtc,
        DateTime endUtc,
        string? reason = "Blocked")
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var block = new BlockedTimeSlot
        {
            Id = Guid.CreateVersion7(),
            ProviderId = providerId,
            StartUtc = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc),
            EndUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc),
            Reason = reason,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime
        };

        db.BlockedTimeSlots.Add(block);
        await db.SaveChangesAsync();
        return block;
    }
}
