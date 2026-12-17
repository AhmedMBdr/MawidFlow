using System.Runtime.CompilerServices;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Notifications;

[assembly: InternalsVisibleTo("MawidFlow.UnitTests")]

namespace MawidFlow.Infrastructure.Demo;

internal sealed record DemoPersonaSpec(
    Guid UserId,
    string Email,
    string FullName,
    string Role);

internal sealed record DemoSeedDataset(
    BusinessSettings Settings,
    IReadOnlyList<Provider> Providers,
    IReadOnlyList<Service> Services,
    IReadOnlyList<ProviderService> ProviderServices,
    IReadOnlyList<WorkingHour> WorkingHours,
    IReadOnlyList<BlockedTimeSlot> BlockedTimeSlots,
    IReadOnlyList<Customer> Customers,
    IReadOnlyList<Appointment> Appointments,
    IReadOnlyList<NotificationLog> NotificationLogs);

internal static class DemoProfileCatalog
{
    public static readonly IReadOnlyList<DemoPersonaSpec> Personas =
    [
        new(DemoIds.AdminUserId, "admin@demo.mawidflow.test", "Nadia Al-Khatib", StaffRoles.Admin),
        new(DemoIds.ReceptionistUserId, "reception@demo.mawidflow.test", "Huda Saleh", StaffRoles.Receptionist),
        new(DemoIds.DrSaraUserId, "dr.sara@demo.mawidflow.test", "Dr. Sara Al-Mansour", StaffRoles.Provider)
    ];

    private static readonly string[] CustomerNames =
    [
        "أميرة محمود / Amira Mahmoud",
        "يوسف إبراهيم / Youssef Ibrahim",
        "سلمى طارق / Salma Tarek",
        "كريم عبدالله / Karim Abdullah",
        "نور الهدى / Nour El-Hoda",
        "مصطفى عادل / Mostafa Adel",
        "مريم فؤاد / Mariam Fouad",
        "خالد سمير / Khaled Samir",
        "دينا حسام / Dina Hossam",
        "أحمد ناصر / Ahmed Nasser",
        "هبة رشيد / Heba Rashid",
        "طارق زياد / Tarek Ziad",
        "رنا وليد / Rana Walid",
        "زياد منصور / Ziad Mansour",
        "لينا كمال / Lina Kamal",
        "عمر شريف / Omar Sherif",
        "ياسمين هاني / Yasmine Hany",
        "فارس جمال / Fares Gamal",
        "تسنيم بكر / Tasneem Bakr",
        "رامي عصام / Rami Essam",
        "ندى علاء / Nada Alaa",
        "حازم مجدي / Hazem Magdy",
        "شروق أيمن / Shorouk Ayman",
        "بلال وائل / Belal Wael",
        "جنى صلاح / Jana Salah"
    ];

    public static DemoSeedDataset Build(
        DemoProfile profile,
        DateTime nowUtc,
        ITemplateRenderer templateRenderer,
        string publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(templateRenderer);

        var utcNow = NotificationLogBuilder.EnsureUtc(nowUtc);
        var settings = CreateSettings(profile, utcNow);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var today = BusinessTimeConverter.ToBusinessLocalDate(utcNow, tz);

        var providers = CreateProviders(utcNow);
        var services = CreateServices(profile, utcNow);
        var providerServices = CreateProviderServices();
        var workingHours = CreateWorkingHours(profile, providers);
        var blockedSlot = CreateBlockedSlot(profile, today, tz, utcNow);
        var customers = CreateCustomers(profile, utcNow);
        var appointments = CreateAppointments(profile, today, tz, utcNow, providers, services, providerServices, customers);
        var notifications = CreateNotificationLogs(settings, providers, services, customers, appointments, utcNow, templateRenderer, publicBaseUrl);

        return new DemoSeedDataset(
            settings,
            providers,
            services,
            providerServices,
            workingHours,
            [blockedSlot],
            customers,
            appointments,
            notifications);
    }

    private static BusinessSettings CreateSettings(DemoProfile profile, DateTime utcNow) => profile switch
    {
        DemoProfile.Cairo => new BusinessSettings
        {
            Id = 1,
            NameAr = "عيادة النيل التخصصية",
            NameEn = "Nile Specialty Clinic",
            PrimaryColor = "#0F766E",
            TimeZoneId = "Africa/Cairo",
            DefaultLocale = "ar",
            Currency = "EGP",
            WhatsAppNumber = "+201000000001",
            CancellationCutoffHours = 12,
            TerminologyPreset = TerminologyPreset.DoctorPatient,
            UpdatedAtUtc = utcNow
        },
        DemoProfile.Riyadh => new BusinessSettings
        {
            Id = 1,
            NameAr = "عيادات الرياض التخصصية",
            NameEn = "Riyadh Specialty Clinics",
            PrimaryColor = "#0F766E",
            TimeZoneId = "Asia/Riyadh",
            DefaultLocale = "ar",
            Currency = "SAR",
            WhatsAppNumber = "+966500000001",
            CancellationCutoffHours = 24,
            TerminologyPreset = TerminologyPreset.DoctorPatient,
            UpdatedAtUtc = utcNow
        },
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unsupported demo profile.")
    };

    private static List<Provider> CreateProviders(DateTime utcNow) =>
    [
        new()
        {
            Id = DemoIds.DrSaraProviderId,
            UserId = DemoIds.DrSaraUserId,
            NameAr = "د. سارة المنصور",
            NameEn = "Dr. Sara Al-Mansour",
            SpecialtyAr = "الأمراض الجلدية",
            SpecialtyEn = "Dermatology",
            IsActive = true,
            DisplayOrder = 1,
            CreatedAtUtc = utcNow
        },
        new()
        {
            Id = DemoIds.DrOmarProviderId,
            UserId = null,
            NameAr = "د. عمر حسن",
            NameEn = "Dr. Omar Hassan",
            SpecialtyAr = "طب الأسنان",
            SpecialtyEn = "Dentistry",
            IsActive = true,
            DisplayOrder = 2,
            CreatedAtUtc = utcNow
        },
        new()
        {
            Id = DemoIds.DrLaylaProviderId,
            UserId = null,
            NameAr = "د. ليلى كريم",
            NameEn = "Dr. Layla Karim",
            SpecialtyAr = "العلاج الطبيعي",
            SpecialtyEn = "Physiotherapy",
            IsActive = true,
            DisplayOrder = 3,
            CreatedAtUtc = utcNow
        }
    ];

    private static List<Service> CreateServices(DemoProfile profile, DateTime utcNow)
    {
        var isCairo = profile == DemoProfile.Cairo;
        return
        [
            new()
            {
                Id = DemoIds.ServiceIds[0],
                NameAr = "كشف جلدية",
                NameEn = "Dermatology Consultation",
                DurationMinutes = 30,
                BufferMinutes = 10,
                Price = isCairo ? 500m : 250m,
                IsActive = true,
                DisplayOrder = 1,
                CreatedAtUtc = utcNow
            },
            new()
            {
                Id = DemoIds.ServiceIds[1],
                NameAr = "جلسة ليزر للبشرة",
                NameEn = "Laser Skin Session",
                DurationMinutes = 45,
                BufferMinutes = 15,
                Price = isCairo ? 1200m : 600m,
                IsActive = true,
                DisplayOrder = 2,
                CreatedAtUtc = utcNow
            },
            new()
            {
                Id = DemoIds.ServiceIds[2],
                NameAr = "فحص وتنظيف أسنان",
                NameEn = "Dental Checkup & Scaling",
                DurationMinutes = 30,
                BufferMinutes = 10,
                Price = isCairo ? 450m : 220m,
                IsActive = true,
                DisplayOrder = 3,
                CreatedAtUtc = utcNow
            },
            new()
            {
                Id = DemoIds.ServiceIds[3],
                NameAr = "حشو وعلاج أسنان",
                NameEn = "Dental Filling",
                DurationMinutes = 60,
                BufferMinutes = 15,
                Price = isCairo ? 850m : 420m,
                IsActive = true,
                DisplayOrder = 4,
                CreatedAtUtc = utcNow
            },
            new()
            {
                Id = DemoIds.ServiceIds[4],
                NameAr = "تقييم علاج طبيعي",
                NameEn = "Physiotherapy Evaluation",
                DurationMinutes = 45,
                BufferMinutes = 10,
                Price = isCairo ? 600m : 300m,
                IsActive = true,
                DisplayOrder = 5,
                CreatedAtUtc = utcNow
            },
            new()
            {
                Id = DemoIds.ServiceIds[5],
                NameAr = "متابعة سريعة",
                NameEn = "Quick Follow-Up",
                DurationMinutes = 15,
                BufferMinutes = 0,
                Price = isCairo ? 250m : 120m,
                IsActive = true,
                DisplayOrder = 6,
                CreatedAtUtc = utcNow
            }
        ];
    }

    private static List<ProviderService> CreateProviderServices() =>
    [
        new() { ProviderId = DemoIds.DrSaraProviderId, ServiceId = DemoIds.ServiceIds[0] },
        new() { ProviderId = DemoIds.DrSaraProviderId, ServiceId = DemoIds.ServiceIds[1] },
        new() { ProviderId = DemoIds.DrSaraProviderId, ServiceId = DemoIds.ServiceIds[5] },
        new() { ProviderId = DemoIds.DrOmarProviderId, ServiceId = DemoIds.ServiceIds[2] },
        new() { ProviderId = DemoIds.DrOmarProviderId, ServiceId = DemoIds.ServiceIds[3] },
        new() { ProviderId = DemoIds.DrOmarProviderId, ServiceId = DemoIds.ServiceIds[5] },
        new() { ProviderId = DemoIds.DrLaylaProviderId, ServiceId = DemoIds.ServiceIds[4] },
        new() { ProviderId = DemoIds.DrLaylaProviderId, ServiceId = DemoIds.ServiceIds[5] }
    ];

    private static List<WorkingHour> CreateWorkingHours(DemoProfile profile, IReadOnlyList<Provider> providers)
    {
        short[] days = profile == DemoProfile.Cairo ? [6, 0, 1, 2, 3, 4] : [0, 1, 2, 3, 4];
        (TimeOnly Start, TimeOnly End)[] shifts = profile == DemoProfile.Cairo
            ? [(new TimeOnly(10, 0), new TimeOnly(14, 0)), (new TimeOnly(17, 0), new TimeOnly(21, 0))]
            : [(new TimeOnly(9, 0), new TimeOnly(13, 0)), (new TimeOnly(16, 0), new TimeOnly(20, 0))];

        var rows = new List<WorkingHour>(days.Length * shifts.Length * providers.Count);
        var idx = 0;
        foreach (var provider in providers)
        {
            foreach (var day in days)
            {
                foreach (var (start, end) in shifts)
                {
                    rows.Add(new WorkingHour
                    {
                        Id = DemoIds.WorkingHourIds[idx++],
                        ProviderId = provider.Id,
                        DayOfWeek = day,
                        StartTime = start,
                        EndTime = end
                    });
                }
            }
        }

        return rows;
    }

    private static BlockedTimeSlot CreateBlockedSlot(
        DemoProfile profile,
        DateOnly today,
        TimeZoneInfo tz,
        DateTime utcNow)
    {
        var blockDate = today.AddDays(2);
        var (startLocal, endLocal) = profile == DemoProfile.Cairo
            ? (new TimeOnly(13, 0), new TimeOnly(14, 0))
            : (new TimeOnly(12, 0), new TimeOnly(13, 0));

        return new BlockedTimeSlot
        {
            Id = DemoIds.ClinicBlockId,
            ProviderId = null,
            StartUtc = BusinessTimeConverter.ConvertLocalToUtc(blockDate, startLocal, tz),
            EndUtc = BusinessTimeConverter.ConvertLocalToUtc(blockDate, endLocal, tz),
            Reason = "Staff Briefing / اجتماع الفريق",
            CreatedAtUtc = utcNow
        };
    }

    private static List<Customer> CreateCustomers(DemoProfile profile, DateTime utcNow)
    {
        var phonePrefix = profile == DemoProfile.Cairo ? "+20101" : "+966501";
        var customers = new List<Customer>(25);

        for (var i = 0; i < 25; i++)
        {
            var number = i + 1;
            customers.Add(new Customer
            {
                Id = DemoIds.CustomerIds[i],
                FullName = CustomerNames[i],
                PhoneNormalized = $"{phonePrefix}{number:000000}",
                Email = $"patient{number:00}@demo.mawidflow.test",
                PreferredLocale = i % 3 == 2 ? "en" : "ar",
                NoShowCount = 0,
                CreatedAtUtc = utcNow.AddDays(-10),
                UpdatedAtUtc = utcNow
            });
        }

        return customers;
    }

    private static List<Appointment> CreateAppointments(
        DemoProfile profile,
        DateOnly today,
        TimeZoneInfo tz,
        DateTime utcNow,
        IReadOnlyList<Provider> providers,
        IReadOnlyList<Service> services,
        IReadOnlyList<ProviderService> providerServices,
        List<Customer> customers)
    {
        TimeOnly[] slotStarts = profile == DemoProfile.Cairo
            ? [new TimeOnly(10, 0), new TimeOnly(11, 30), new TimeOnly(17, 0), new TimeOnly(18, 30)]
            : [new TimeOnly(9, 0), new TimeOnly(10, 30), new TimeOnly(16, 0), new TimeOnly(17, 30)];

        var servicesById = services.ToDictionary(s => s.Id);
        var providerServiceMap = providers.ToDictionary(
            p => p.Id,
            p => providerServices.Where(ps => ps.ProviderId == p.Id).Select(ps => servicesById[ps.ServiceId]).ToArray());

        var appointments = new List<Appointment>(60);
        var apptIndex = 0;

        void AddAppointment(
            int dayOffset,
            int providerIdx,
            int slotIdx,
            AppointmentStatus status,
            PaymentStatus paymentStatus,
            string? cancellationReason = null)
        {
            var provider = providers[providerIdx];
            var providerSvcs = providerServiceMap[provider.Id];
            var service = providerSvcs[apptIndex % providerSvcs.Length];
            var customer = customers[apptIndex % customers.Count];

            var date = today.AddDays(dayOffset);
            var startUtc = BusinessTimeConverter.ConvertLocalToUtc(date, slotStarts[slotIdx], tz);
            var endUtc = startUtc.AddMinutes(service.DurationMinutes);
            var bufferEndUtc = endUtc.AddMinutes(service.BufferMinutes);

            DateTime? cancelledAtUtc = status == AppointmentStatus.Cancelled
                ? (dayOffset < 0 ? startUtc.AddHours(-6) : utcNow.AddHours(-2))
                : null;

            if (status == AppointmentStatus.NoShow)
            {
                customer.NoShowCount++;
            }

            appointments.Add(new Appointment
            {
                Id = DemoIds.AppointmentIds[apptIndex],
                ReferenceCode = $"MWF-{today.Year:0000}-{1001 + apptIndex:0000}",
                CustomerId = customer.Id,
                ProviderId = provider.Id,
                ServiceId = service.Id,
                StartUtc = startUtc,
                EndUtc = endUtc,
                BufferEndUtc = bufferEndUtc,
                Status = status,
                PaymentStatus = paymentStatus,
                PriceSnapshot = service.Price,
                InternalNotes = status == AppointmentStatus.CheckedIn ? "Arrived at front desk." : null,
                CancellationReason = status == AppointmentStatus.Cancelled ? cancellationReason : null,
                CancelledAtUtc = cancelledAtUtc,
                CreatedByUserId = dayOffset == 0 && slotIdx == 0 ? DemoIds.ReceptionistUserId : null,
                CreatedAtUtc = utcNow.AddDays(-5),
                UpdatedAtUtc = utcNow
            });

            apptIndex++;
        }

        // Days -3, -2, -1: 6/day (2 per provider) = 18 terminal appointments
        int[] pastSlots = [0, 2];
        for (var day = -3; day <= -1; day++)
        {
            for (var p = 0; p < 3; p++)
            {
                foreach (var s in pastSlots)
                {
                    var outcome = (apptIndex % 5) switch
                    {
                        3 => (AppointmentStatus.Cancelled, PaymentStatus.Unpaid, "Patient requested reschedule"),
                        4 => (AppointmentStatus.NoShow, PaymentStatus.Unpaid, (string?)null),
                        _ => (AppointmentStatus.Completed, PaymentStatus.PaidAtDesk, (string?)null)
                    };
                    AddAppointment(day, p, s, outcome.Item1, outcome.Item2, outcome.Item3);
                }
            }
        }

        // Day 0 (today): 12 appointments (4 per provider across all 4 active statuses)
        (AppointmentStatus Status, PaymentStatus Payment)[] todaySpecs =
        [
            (AppointmentStatus.Completed, PaymentStatus.PaidAtDesk),
            (AppointmentStatus.CheckedIn, PaymentStatus.DepositPaid),
            (AppointmentStatus.Confirmed, PaymentStatus.Unpaid),
            (AppointmentStatus.Pending, PaymentStatus.Unpaid)
        ];
        for (var p = 0; p < 3; p++)
        {
            for (var s = 0; s < 4; s++)
            {
                AddAppointment(0, p, s, todaySpecs[s].Status, todaySpecs[s].Payment);
            }
        }

        // Days +1..+3: 6/day (2 per provider) = 18 appointments
        for (var day = 1; day <= 3; day++)
        {
            for (var p = 0; p < 3; p++)
            {
                foreach (var s in pastSlots)
                {
                    if (apptIndex is 35 or 44)
                    {
                        AddAppointment(day, p, s, AppointmentStatus.Cancelled, PaymentStatus.Unpaid, "Schedule conflict");
                    }
                    else
                    {
                        var status = apptIndex % 2 == 0 ? AppointmentStatus.Confirmed : AppointmentStatus.Pending;
                        var payment = status == AppointmentStatus.Confirmed ? PaymentStatus.DepositPaid : PaymentStatus.Unpaid;
                        AddAppointment(day, p, s, status, payment);
                    }
                }
            }
        }

        // Days +4..+7: 3/day (1 per provider) = 12 appointments
        for (var day = 4; day <= 7; day++)
        {
            for (var p = 0; p < 3; p++)
            {
                var status = apptIndex % 2 == 0 ? AppointmentStatus.Confirmed : AppointmentStatus.Pending;
                AddAppointment(day, p, 0, status, PaymentStatus.Unpaid);
            }
        }

        return appointments;
    }

    private static List<NotificationLog> CreateNotificationLogs(
        BusinessSettings settings,
        IReadOnlyList<Provider> providers,
        IReadOnlyList<Service> services,
        IReadOnlyList<Customer> customers,
        IReadOnlyList<Appointment> appointments,
        DateTime utcNow,
        ITemplateRenderer templateRenderer,
        string publicBaseUrl)
    {
        var providersById = providers.ToDictionary(p => p.Id);
        var servicesById = services.ToDictionary(s => s.Id);
        var customersById = customers.ToDictionary(c => c.Id);

        var specs = new (
            int ApptIndex,
            NotificationChannel Channel,
            NotificationTemplateKey TemplateKey,
            NotificationStatus Status,
            short AttemptCount,
            string? LastError,
            string? ProviderMessageId,
            DateTime? SentAtUtc)[]
        {
            (18, NotificationChannel.Email, NotificationTemplateKey.BookingConfirmed, NotificationStatus.Sent, 1, null, "demo_resend_001", utcNow.AddMinutes(-90)),
            (19, NotificationChannel.Email, NotificationTemplateKey.BookingCreated, NotificationStatus.Sent, 1, null, "demo_resend_002", utcNow.AddMinutes(-60)),
            (30, NotificationChannel.Email, NotificationTemplateKey.BookingConfirmed, NotificationStatus.Sent, 1, null, "demo_resend_003", utcNow.AddMinutes(-30)),
            (31, NotificationChannel.Email, NotificationTemplateKey.BookingCreated, NotificationStatus.Failed, 5, "Simulated Resend 504 Gateway Timeout", null, null),
            (35, NotificationChannel.Email, NotificationTemplateKey.BookingCancelled, NotificationStatus.Failed, 5, "Simulated Resend 504 Gateway Timeout", null, null),
            (32, NotificationChannel.Email, NotificationTemplateKey.BookingConfirmed, NotificationStatus.Suppressed, 0, "Suppressed in demo mode (recipient not in allowlist)", null, null),
            (33, NotificationChannel.Email, NotificationTemplateKey.BookingCreated, NotificationStatus.Suppressed, 0, "Suppressed in demo mode (recipient not in allowlist)", null, null),
            (20, NotificationChannel.WhatsAppLink, NotificationTemplateKey.BookingConfirmed, NotificationStatus.Generated, 0, null, null, null),
            (21, NotificationChannel.WhatsAppLink, NotificationTemplateKey.AppointmentReminder, NotificationStatus.Generated, 0, null, null, null),
            (22, NotificationChannel.WhatsAppLink, NotificationTemplateKey.BookingCreated, NotificationStatus.Opened, 0, null, null, null)
        };

        var logs = new List<NotificationLog>(specs.Length);
        for (var i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            var appt = appointments[spec.ApptIndex];
            var customer = customersById[appt.CustomerId];
            var provider = providersById[appt.ProviderId];
            var service = servicesById[appt.ServiceId];

            var context = new TemplateRenderContext(
                BusinessNameAr: settings.NameAr,
                BusinessNameEn: settings.NameEn,
                PrimaryColor: settings.PrimaryColor,
                TimeZoneId: settings.TimeZoneId,
                Currency: settings.Currency,
                TerminologyPreset: settings.TerminologyPreset,
                CustomerName: customer.FullName,
                CustomerPhoneNormalized: customer.PhoneNormalized,
                ProviderNameAr: provider.NameAr,
                ProviderNameEn: provider.NameEn,
                ServiceNameAr: service.NameAr,
                ServiceNameEn: service.NameEn,
                ReferenceCode: appt.ReferenceCode,
                StartUtc: appt.StartUtc,
                EndUtc: appt.EndUtc,
                PriceSnapshot: appt.PriceSnapshot,
                ManageUrl: NotificationLogBuilder.BuildManageUrl(publicBaseUrl, appt.ReferenceCode),
                CancellationReason: appt.CancellationReason);

            if (spec.Channel == NotificationChannel.Email)
            {
                var rendered = templateRenderer.RenderEmail(spec.TemplateKey, customer.PreferredLocale, context);
                logs.Add(new NotificationLog
                {
                    Id = DemoIds.NotificationIds[i],
                    AppointmentId = appt.Id,
                    CustomerId = customer.Id,
                    Channel = NotificationChannel.Email,
                    TemplateKey = spec.TemplateKey,
                    Locale = customer.PreferredLocale,
                    Recipient = customer.Email!,
                    Subject = rendered.Subject,
                    Body = rendered.HtmlBody,
                    Status = spec.Status,
                    AttemptCount = spec.AttemptCount,
                    NextAttemptAtUtc = null,
                    LastError = spec.LastError,
                    ProviderMessageId = spec.ProviderMessageId,
                    CreatedAtUtc = utcNow.AddMinutes(-95),
                    SentAtUtc = spec.SentAtUtc
                });
            }
            else
            {
                var rendered = templateRenderer.RenderWhatsApp(spec.TemplateKey, customer.PreferredLocale, context);
                logs.Add(new NotificationLog
                {
                    Id = DemoIds.NotificationIds[i],
                    AppointmentId = appt.Id,
                    CustomerId = customer.Id,
                    Channel = NotificationChannel.WhatsAppLink,
                    TemplateKey = spec.TemplateKey,
                    Locale = customer.PreferredLocale,
                    Recipient = customer.PhoneNormalized,
                    Subject = null,
                    Body = rendered.WhatsAppUrl,
                    Status = spec.Status,
                    AttemptCount = 0,
                    NextAttemptAtUtc = null,
                    LastError = null,
                    ProviderMessageId = null,
                    CreatedAtUtc = utcNow.AddMinutes(-45),
                    SentAtUtc = null
                });
            }
        }

        return logs;
    }
}
