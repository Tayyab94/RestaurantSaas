using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Auth;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Services;
using RestaurantSaaS.Contracts.Services;
using RestaurantSaaS.Application.Features.Licensing;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Tables;

namespace RestaurantSaaS.Application;

public static class DependencyInjection
{
    /// <summary>Registers the dispatcher, behaviors, validators and every request handler.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<IRequestContextAccessor, RequestContextAccessor>();
        services.AddScoped<UserSessionBuilder>();
        services.AddScoped<SignInService>();
        services.AddScoped<AuditTrail>();
        services.AddScoped<SettingStore>();
        services.AddScoped<NumberSequenceService>();
        services.AddScoped<TableStatusService>();
        services.AddScoped<OrderTotalsService>();
        services.AddScoped<Features.Billing.InvoiceMath>();
        services.AddScoped<OrderApprovalChecker>();
        services.AddScoped<Features.Printing.PrintContextReader>();
        services.AddScoped<Features.Printing.KotWriter>();
        services.TryAddScoped<IRequestInfo, NullRequestInfo>();
        services.AddScoped<TenantProvisioner>();
        services.AddSingleton<Features.Notifications.LiveBroker>();
        services.AddScoped<Features.Notifications.NotificationPublisher>();
        services.AddScoped<Features.Licensing.KeyPasswordGuard>();
        services.AddSingleton<LicenseStateCache>();
        services.AddScoped<LicenseServerService>();
        services.AddScoped<LicenseChecker>();
        services.AddScoped<ILicenseGate, LicenseGate>();
        services.AddScoped<ILicenseServerClient>(provider =>
            provider.GetRequiredService<LicenseOptions>().ServerMode == LicenseServerMode.Embedded
                ? ActivatorUtilities.CreateInstance<EmbeddedLicenseServerClient>(provider)
                : ActivatorUtilities.CreateInstance<HttpLicenseServerClient>(provider));

        services.AddValidatorsFromAssembly(assembly, includeInternalTypes: true);

        // Order matters: the first registered behavior runs first (authorization, then validation).
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>));
        // ADD right after the AuthorizationBehavior line (before the validation behavior):
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(LicenseBehavior<,>));

        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

        foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false }))
        {
            foreach (var contract in type.GetInterfaces()
                         .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)))
            {
                services.AddScoped(contract, type);
            }
        }

        return services;
    }

    /// <summary>The UI service implementations that call the application in-process (the Web server UI).</summary>
    public static IServiceCollection AddLocalClientServices(this IServiceCollection services)
    {
        services.AddScoped<LocalExecutor>();
        services.AddScoped<IAuthService, LocalAuthService>();
        services.AddScoped<IUserService, LocalUserService>();
        services.AddScoped<IDashboardService, LocalDashboardService>();
        services.AddScoped<ITenantService, LocalTenantService>();
        services.AddScoped<ISetupService, LocalSetupService>();
        services.AddScoped<IOnboardingService, LocalOnboardingService>();
        services.AddScoped<IPreferenceService, LocalPreferenceService>();
        services.AddScoped<IRoleService, LocalRoleService>();
        services.AddScoped<IApprovalService, LocalApprovalService>();
        services.AddScoped<IAuditService, LocalAuditService>();
        services.AddScoped<ILicenseService, LocalLicenseService>();
        services.AddScoped<ISettingsService, LocalSettingsService>();
        services.AddScoped<IMenuService, LocalMenuService>();
        services.AddScoped<ITableService, LocalTableService>();
        services.AddScoped<ICustomerService, LocalCustomerService>();
        services.AddScoped<IOrderService, LocalOrderService>();
        services.AddScoped<IPrintService, LocalPrintService>();
        services.AddScoped<IBillingService, LocalBillingService>();
        services.AddScoped<IReportService, LocalReportService>();
        services.AddScoped<INotificationService, LocalNotificationService>();
        services.AddScoped<IKitchenService, LocalKitchenService>();
        services.AddScoped<IShiftService, LocalShiftService>();
        services.AddScoped<ILiveConnection, LocalLiveConnection>();
        return services;
    }
}
