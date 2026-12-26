using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Payroll;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.OfflineCopies;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EduCore.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "EduCore";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured. " +
                "Set it in appsettings.Development.json, user secrets, or the environment variable " +
                $"ConnectionStrings__{ConnectionStringName}.");
        }

        services.AddDbContext<EduCoreDbContext>(options =>
            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));

        services.AddSingleton<ITenantResolver, TenantResolver>();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantContextSetter>(sp => sp.GetRequiredService<TenantContext>());

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CentreClock>();
        services.AddSingleton(new CentreLockOptions(configuration.GetValue("Locks:TimeoutMilliseconds", 10_000)));
        services.AddScoped<CentreLocks>();
        services.AddScoped<LimitService>();
        services.AddScoped<Setup.SetupService>();
        services.AddScoped<Backups.CentreExport>();
        services.AddScoped<Backups.PlatformBackup>();
        services.AddScoped<Exports.ListExport>();
        services.AddScoped<CatalogService>();
        services.AddScoped<TeacherService>();
        services.AddScoped<GroupService>();
        services.AddScoped<StudentService>();
        services.AddScoped<StudentImportService>();
        services.AddScoped<StudentReportService>();
        services.AddScoped<ReportLinkService>();
        services.AddScoped<EnrollmentService>();
        services.AddScoped<SessionChangeService>();
        services.AddScoped<WaitingListService>();
        services.AddScoped<AttendanceService>();
        services.AddScoped<StudentCardService>();
        services.AddScoped<BooksService>();
        services.AddScoped<SiblingDiscountService>();
        services.AddScoped<ChargeService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<StaffService>();
        services.AddScoped<StaffTitleService>();
        services.AddScoped<StaffAccess>();
        services.AddScoped<TeacherAccountService>();
        services.AddScoped<Teaching.TeacherScope>();
        services.AddScoped<Teaching.TeacherPortalService>();
        services.AddScoped<CentreManagerService>();
        services.AddScoped<BillingReportService>();
        services.AddScoped<TrendService>();
        services.AddSingleton(sp => new Alerts.AlertCache(
            sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(configuration.GetValue("Alerts:CacheSeconds", 60))));
        services.AddScoped<Alerts.AlertService>();
        services.AddScoped<ReminderService>();
        services.AddScoped<ReminderQueueService>();
        services.AddScoped<AbsenceReportService>();
        services.AddScoped<FeatureService>();
        services.AddScoped<PlatformCentreService>();
        services.AddScoped<PlatformAccountService>();
        services.AddScoped<PlatformBillingService>();
        services.AddSingleton(OfflinePublicKey.From(configuration));
        services.AddScoped<OfflineCopyService>();
        services.AddScoped<AuditLog>();
        services.AddScoped<BrandingService>();
        services.AddKeyedScoped(BrandingKeys.Platform, (sp, _) => BrandingService.ForPlatform(
            sp.GetRequiredService<EduCoreDbContext>(), sp.GetRequiredService<FeatureService>(), sp.GetRequiredService<AuditLog>()));
        services.AddScoped<ExpenseService>();
        services.AddScoped<PayrollService>();
        services.AddScoped<ExamService>();

        services.AddDataProtection().SetApplicationName("EduCore");
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
            new ConfigureOptions<KeyManagementOptions>(o =>
                o.XmlRepository = new DataProtectionKeyStore(sp.GetRequiredService<IServiceScopeFactory>())));

        return services;
    }

    /// <summary>Registers the EF Core user and role stores and EduCore's account services.</summary>
    public static IdentityBuilder AddEduCoreStores(this IdentityBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddEntityFrameworkStores<EduCoreDbContext>()
            .AddClaimsPrincipalFactory<EduCoreClaimsPrincipalFactory>();
        builder.Services.AddScoped<UserAccountService>();
        return builder;
    }
}
