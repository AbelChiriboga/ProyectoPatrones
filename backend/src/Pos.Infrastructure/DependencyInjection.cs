using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pos.Application.Auth;
using Pos.Application.Catalog;
using Pos.Application.Reports;
using Pos.Application.Sessions;
using Pos.Infrastructure.Odoo;
using Pos.Infrastructure.Security;

namespace Pos.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OdooOptions>()
            .Bind(configuration.GetSection(OdooOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<OdooJson2Client>((provider, client) =>
        {
            var odoo = provider.GetRequiredService<IOptions<OdooOptions>>().Value;
            client.BaseAddress = new Uri(odoo.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(odoo.TimeoutSeconds);
        });

        services.Configure<OperatorsOptions>(configuration.GetSection(OperatorsOptions.SectionName));
        services.AddSingleton<IOperatorAuthenticator, ConfiguredOperatorAuthenticator>();

        // Usuarios de Odoo como operadores del POS (se consulta si no coincide un operador configurado).
        // Sin cookies: cada validación es independiente y no se reutilizan sesiones de Odoo entre usuarios.
        services.AddHttpClient<IOperatorDirectory, OdooOperatorDirectory>((provider, client) =>
        {
            var odoo = provider.GetRequiredService<IOptions<OdooOptions>>().Value;
            client.BaseAddress = new Uri(odoo.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(odoo.TimeoutSeconds);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false });

        // RN-09: número de productos distintos par y total > umbral bloquean la venta. Configurable en Sales:Rules:EvenItemsOverAmount.
        services.Configure<Pos.Infrastructure.Sales.EvenItemsOverAmountOptions>(
            configuration.GetSection(Pos.Infrastructure.Sales.EvenItemsOverAmountOptions.SectionName));
        services.AddSingleton<Pos.Domain.Sales.ISaleRule, Pos.Infrastructure.Sales.ConfiguredEvenItemsOverAmountRule>();
        // Ventas bloqueadas por RN-09 y su desbloqueo por un administrador (addon pos_sale_approval).
        services.AddScoped<Pos.Application.Sales.ISaleApprovalGateway, OdooSaleApprovalGateway>();

        // Bloqueo tras N intentos fallidos: contador durable en archivo local y archivado del usuario en Odoo.
        services.AddSingleton(_ =>
        {
            var lockout = configuration.GetSection(LockoutOptions.SectionName).Get<LockoutOptions>() ?? new LockoutOptions();
            return lockout.MaxFailedAttempts >= 1
                ? lockout
                : throw new InvalidOperationException("Auth:Lockout:MaxFailedAttempts debe ser mayor o igual a 1.");
        });
        services.AddSingleton<ILoginAttemptStore>(_ => new FileLoginAttemptStore(
            configuration["Auth:Lockout:StorePath"] ?? Path.Combine(AppContext.BaseDirectory, ".pos-login-attempts", "attempts.json")));
        services.AddHttpClient<IUserLockGateway, OdooUserLockGateway>((provider, client) =>
        {
            var odoo = provider.GetRequiredService<IOptions<OdooOptions>>().Value;
            client.BaseAddress = new Uri(odoo.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(odoo.TimeoutSeconds);
        });

        services.AddScoped<IProductCatalog, OdooProductCatalog>();
        services.AddScoped<IPosSessionGateway, OdooPosSessionGateway>();
        services.AddScoped<Pos.Application.Sales.ISaleGateway, OdooSaleGateway>();
        services.AddScoped<Pos.Application.Sales.ISaleHistoryReader, OdooSaleGateway>();
        services.AddSingleton<Pos.Application.Sales.ISaleOperationStore>(_ => new Pos.Infrastructure.Sales.FileSaleOperationStore(
            configuration["Sales:JournalPath"] ?? Path.Combine(AppContext.BaseDirectory, ".pos-operations")));

        // Reporte global de ventas (solo Admin)
        services.AddScoped<ISalesReportReader, OdooSalesReportGateway>();
        return services;
    }
}
