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

        services.AddScoped<IProductCatalog, OdooProductCatalog>();
        services.AddScoped<ICustomerDirectory, OdooCustomerDirectory>();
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
