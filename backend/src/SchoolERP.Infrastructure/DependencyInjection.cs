using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Infrastructure.Persistence;
using SchoolERP.Infrastructure.Security;

namespace SchoolERP.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");

        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<ExecutionContextOverride>();
        services.AddScoped<AuditingInterceptor>();
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(cs, npg => npg.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                                     .EnableRetryOnFailure(3))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<AuditingInterceptor>(), sp.GetRequiredService<TenantSessionInterceptor>()));
        var rls = new RowLevelSecurityOptions();
        config.GetSection("Database:RowLevelSecurity").Bind(rls);
        services.AddSingleton(rls);
        services.AddScoped<TenantSessionInterceptor>();
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IStudentAccessData>(sp => sp.GetRequiredService<AppDbContext>());

        // Security
        services.AddOptions<JwtOptions>().Bind(config.GetSection(JwtOptions.Section))
            .Validate(o => o.SigningKey.Length >= 32, "Jwt:SigningKey must be at least 32 characters.").ValidateOnStart();
        services.AddOptions<SecurityOptions>().Bind(config.GetSection(SecurityOptions.Section))
            .Validate(o => o.TokenHashKey.Length >= 32, "Security:TokenHashKey must be at least 32 characters.").ValidateOnStart();
        services.AddSingleton(config.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
        services.AddSingleton<ISecretHasher, SecretHasher>();
        services.AddSingleton<IAccessTokenService, JwtAccessTokenService>();
        services.AddSingleton<IOtpSender, Messaging.ChannelOtpSender>();

        // Application services
        services.AddScoped<AuthService>();
        services.AddSingleton(config.GetSection("Auth:TwoFactor").Get<TwoFactorOptions>() ?? new TwoFactorOptions());
        services.AddScoped<TwoFactorService>();
        services.AddScoped<AccountSessionService>();
        services.AddScoped<SecuritySettingsService>();
        services.AddScoped<Application.Identity.SecurityAuditService>();
        services.AddSingleton<ITwoFactorSecretProtector, Security.DataProtectionTwoFactorProtector>();
        services.AddSingleton<IQrCodeRenderer, Security.QrCoderRenderer>();
        services.AddScoped<SchoolService>();
        services.AddScoped<UserService>();
        services.AddScoped<RoleService>();
        services.AddScoped<PermissionSeeder>();
        services.AddScoped<StudentAccessService>();

        // Phase 3: school configuration
        services.AddSingleton<IFileStorage, Storage.LocalFileStorage>();
        services.AddScoped<Application.Configuration.FileService>();
        services.AddScoped<Application.Configuration.SchoolProfileService>();
        services.AddScoped<Application.Configuration.BranchService>();
        services.AddScoped<Application.Configuration.AcademicSessionService>();
        services.AddScoped<Application.Configuration.ClassService>();
        services.AddScoped<Application.Configuration.SubjectService>();
        services.AddScoped<Application.Configuration.CalendarService>();
        services.AddScoped<Application.Configuration.GradingService>();

        // Phase 4: people
        services.AddSingleton<Application.People.ISpreadsheet, Spreadsheets.ClosedXmlSpreadsheet>();
        services.AddScoped<Application.People.NumberingService>();
        services.AddScoped<Application.People.LoginProvisioningService>();
        services.AddScoped<Application.People.ParentService>();
        services.AddScoped<Application.People.StudentService>();
        services.AddScoped<Application.People.StudentImportService>();
        services.AddScoped<Application.People.EmployeeService>();

        // Phase 5: mobile
        services.AddScoped<Application.Mobile.MeService>();

        // Phase 6: attendance & leave
        services.AddScoped<Application.Attendance.AttendanceSettingsService>();
        services.AddScoped<Application.Attendance.AttendanceCalendar>();
        services.AddScoped<Application.Attendance.StudentAttendanceService>();
        services.AddScoped<Application.Attendance.StudentLeaveService>();
        services.AddScoped<Application.Attendance.AttendanceReportService>();
        services.AddScoped<Application.Attendance.StaffAttendanceService>();
        services.AddScoped<Application.Attendance.StaffLeaveService>();

        // Phase 7: homework, assignments & study material
        services.AddScoped<Application.Common.NotificationQueue>();
        services.AddScoped<Application.Learning.HomeworkViewer>();
        services.AddScoped<Application.Learning.HomeworkService>();
        services.AddScoped<Application.Learning.SubmissionService>();
        services.AddScoped<Application.Learning.HomeworkReportService>();
        services.AddScoped<Application.Learning.MaterialService>();

        // Phase 8: examinations & report cards
        services.AddScoped<Application.Exams.ExamAccess>();
        services.AddScoped<Application.Exams.ResultCalculator>();
        services.AddScoped<Application.Exams.ExamSetupService>();
        services.AddScoped<Application.Exams.MarksService>();
        services.AddScoped<Application.Exams.ResultService>();
        services.AddSingleton<Application.Exams.IReportCardPdf, Reports.ReportCardPdf>();

        // Phase 9: fees, accounting & payroll
        services.AddScoped<Application.Fees.FeeAccess>();
        services.AddScoped<Application.Fees.FeeSettingsService>();
        services.AddScoped<Application.Fees.FeePosting>();
        services.AddScoped<Application.Fees.DemandEngine>();
        services.AddScoped<Application.Fees.FeeSetupService>();
        services.AddScoped<Application.Fees.StudentFeeService>();
        services.AddScoped<Application.Fees.SchoolHeaderProvider>();
        services.AddScoped<Application.Fees.ReceiptWriter>();
        services.AddScoped<Application.Fees.CollectionService>();
        services.AddScoped<Application.Fees.RefundService>();
        services.AddScoped<Application.Fees.SettlementService>();
        services.AddScoped<Application.Fees.FeeReportService>();
        services.AddScoped<Application.Payroll.PayrollService>();
        services.AddSingleton<Application.Fees.IFeeReceiptPdf, Reports.FeeReceiptPdf>();
        services.AddSingleton<Application.Payroll.IPayslipPdf, Reports.PayslipPdf>();
        // Phase 10: online payments
        var paymentOptions = new Application.Payments.PaymentOptions
        {
            PublicBaseUrl = config["Payments:PublicBaseUrl"] ?? "http://localhost:5080",
            SimulatorEnabled = config.GetValue("Payments:Simulator:Enabled", false),
            CheckoutLinkMinutes = config.GetValue("Payments:CheckoutLinkMinutes", 30)
        };
        services.AddSingleton(paymentOptions);
        services.AddSingleton<Application.Payments.ISecretProtector, Payments.DataProtectionSecretProtector>();
        services.AddHttpClient("razorpay", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient("cashfree", c => c.Timeout = TimeSpan.FromSeconds(20));
        if (paymentOptions.SimulatorEnabled)
        {
            services.AddSingleton<Payments.GatewaySimulatorStore>();
            services.AddSingleton<Application.Payments.IGatewaySimulator>(sp => sp.GetRequiredService<Payments.GatewaySimulatorStore>());
            services.AddHttpClient("razorpay-sim").ConfigurePrimaryHttpMessageHandler(sp => new Payments.GatewaySimulatorHandler(sp.GetRequiredService<Payments.GatewaySimulatorStore>()));
            services.AddHttpClient("cashfree-sim").ConfigurePrimaryHttpMessageHandler(sp => new Payments.GatewaySimulatorHandler(sp.GetRequiredService<Payments.GatewaySimulatorStore>()));
        }
        services.AddSingleton<Application.Payments.IPaymentGateway, Payments.RazorpayGateway>();
        services.AddSingleton<Application.Payments.IPaymentGateway, Payments.CashfreeGateway>();
        services.AddScoped<Application.Payments.GatewayConfigService>();
        services.AddScoped<Application.Payments.OnlinePaymentService>();

        // Phase 12: communication and notifications
        var messagingOptions = new Application.Communication.MessagingOptions { SimulatorEnabled = config.GetValue("Notifications:Simulator:Enabled", false) };
        services.AddSingleton(messagingOptions);
        services.AddHttpClient("msg91", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient("whatsapp", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient("expo", c => c.Timeout = TimeSpan.FromSeconds(30));
        if (messagingOptions.SimulatorEnabled)
        {
            services.AddSingleton<Messaging.MessagingSimulatorStore>();
            foreach (var name in new[] { "msg91-sim", "whatsapp-sim", "expo-sim" })
                services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(sp => new Messaging.MessagingSimulatorHandler(sp.GetRequiredService<Messaging.MessagingSimulatorStore>()));
        }
        services.AddSingleton<Application.Communication.IChannelProvider, Messaging.Msg91SmsProvider>();
        services.AddSingleton<Application.Communication.IChannelProvider, Messaging.SmtpEmailProvider>();
        services.AddSingleton<Application.Communication.IChannelProvider, Messaging.MetaWhatsAppProvider>();
        services.AddSingleton<Application.Communication.IPushSender, Messaging.ExpoPushSender>();
        services.AddScoped<Application.Communication.NotificationSettingsService>();
        services.AddScoped<Application.Communication.ChannelConfigService>();
        services.AddScoped<Application.Communication.NotificationDispatcher>();
        services.AddScoped<Application.Communication.CommunicationAccess>();
        services.AddScoped<Application.Communication.InboxService>();
        services.AddScoped<Application.Communication.AnnouncementService>();
        services.AddScoped<Application.Communication.MessagingService>();
        services.AddScoped<Application.Communication.MeetingService>();
        services.AddScoped<Application.Communication.CommunicationHistoryService>();
        services.AddScoped<Application.Communication.DeliveryReportService>();
        services.AddSingleton<Jobs.NotificationDispatchJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.NotificationDispatchJob>());

        // Phase 11: timetables, substitutions and the academic calendar
        services.AddScoped<Application.Timetabling.TimetableSettingsService>();
        services.AddScoped<Application.Timetabling.TimetableAccess>();
        services.AddScoped<Application.Timetabling.TimetableLookup>();
        services.AddScoped<Application.Timetabling.TimetableService>();
        services.AddScoped<Application.Timetabling.TimetableViewService>();
        services.AddScoped<Application.Timetabling.SubstitutionService>();
        services.AddScoped<Application.Timetabling.TimetableReportService>();
        services.AddScoped<Application.Configuration.AcademicCalendarService>();
        services.AddSingleton<Application.Timetabling.ITimetablePdf, Reports.TimetablePdf>();
        services.AddSingleton<Application.Configuration.IAcademicCalendarPdf, Reports.AcademicCalendarPdf>();
        services.AddScoped<Application.Payments.ReconciliationService>();
        services.AddSingleton<Jobs.PaymentStatusJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.PaymentStatusJob>());
        services.AddSingleton<Jobs.LateFeeJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.LateFeeJob>());
        // Phase 13: library and transport
        services.AddScoped<Application.Fees.ModuleFeeLink>();
        services.AddScoped<Application.Library.LibrarySettingsService>();
        services.AddScoped<Application.Library.LibraryAccess>();
        services.AddScoped<Application.Library.Borrowers>();
        services.AddScoped<Application.Library.CatalogService>();
        services.AddScoped<Application.Library.CirculationService>();
        services.AddScoped<Application.Transport.TransportSettingsService>();
        services.AddScoped<Application.Transport.TransportAccess>();
        services.AddScoped<Application.Transport.FleetService>();
        services.AddScoped<Application.Transport.RouteService>();
        services.AddScoped<Application.Transport.TransportLiveService>();
        services.AddSingleton<Application.Transport.IRouteSheetPdf, Reports.RouteSheetPdf>();
        services.AddSingleton<Jobs.LibraryTransportJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.LibraryTransportJob>());
        services.AddSingleton<Jobs.GpsSimulator>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.GpsSimulator>());
        // Phase 14: online admission
        services.AddSingleton(new Application.Admissions.AdmissionOptions
        {
            PortalBaseUrl = config["Admissions:PortalBaseUrl"] ?? "http://localhost:3000"
        });
        services.AddScoped<Application.Admissions.AdmissionSettingsService>();
        services.AddScoped<Application.Admissions.AdmissionAccess>();
        services.AddScoped<Application.Admissions.AdmissionTimeline>();
        services.AddScoped<Application.Admissions.AdmissionNumbering>();
        services.AddScoped<Application.Admissions.AdmissionCoreService>();
        services.AddScoped<Application.Admissions.AdmissionFeeService>();
        services.AddScoped<Application.Admissions.PublicAdmissionService>();
        services.AddScoped<Application.Admissions.AdmissionOfficeService>();
        services.AddScoped<Application.Admissions.EnquiryService>();
        // Phase 15: reports and analytics
        services.AddScoped<Application.Reports.ReportContext>();
        services.AddScoped<Application.Reports.ReportService>();
        services.AddScoped<Application.Reports.SavedReportService>();
        services.AddScoped<Application.Reports.DashboardService>();
        services.AddScoped<Application.Reports.ExamReportData>();
        services.AddSingleton<Application.Reports.IReportPdf, Reports.ReportPdf>();
        foreach (var t in typeof(Application.Reports.IReport).Assembly.GetTypes().Where(t => typeof(Application.Reports.IReport).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false }))
            services.AddScoped(typeof(Application.Reports.IReport), t);
        services.AddSingleton<Jobs.ReportDigestJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Jobs.ReportDigestJob>());
        services.AddScoped<DevDataSeeder>();

        return services;
    }
}

public sealed class SystemClock : IClock
{
    /// <summary>Demo seeding only: back-dates "now" so seeded history (receipts, counters, payroll) has realistic dates.</summary>
    internal static readonly AsyncLocal<DateTime?> SeedOverride = new();

    public DateTime UtcNow => SeedOverride.Value ?? DateTime.UtcNow;
}

/// <summary>Used only by `dotnet ef` at design time.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
                 ?? "Host=localhost;Port=5432;Database=school_erp;Username=postgres;Password=postgres";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
        return new AppDbContext(options, new NoTenant());
    }

    private sealed class NoTenant : ICurrentTenant
    {
        public Guid? SchoolId => null;
        public Guid? BranchId => null;
    }
}
