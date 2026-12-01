using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Pos.Domain.Sessions;
using Pos.Infrastructure.Odoo;

namespace Pos.IntegrationTests;

/// <summary>Se omite si no hay una instancia de Odoo configurada mediante variables de entorno.</summary>
public sealed class OdooFactAttribute : FactAttribute
{
    public OdooFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("Odoo__ApiKey")))
            Skip = "Defina Odoo__ApiKey (y opcionalmente Odoo__BaseUrl, Odoo__Database) para ejecutar contra Odoo real.";
    }
}

/// <summary>Pruebas contra la instancia local de Odoo 20 Community (sin dobles de prueba).</summary>
public sealed class OdooIntegrationTests
{
    private static (OdooJson2Client Client, IOptions<OdooOptions> Options) Connect()
    {
        var settings = new OdooOptions();
        new ConfigurationBuilder().AddEnvironmentVariables().Build().GetSection(OdooOptions.SectionName).Bind(settings);
        if (string.IsNullOrWhiteSpace(settings.Database))
            settings.Database = "pos_db";

        var options = Options.Create(settings);
        var http = new HttpClient { BaseAddress = new Uri(settings.BaseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds) };
        return (new OdooJson2Client(http, options), options);
    }

    [OdooFact]
    public async Task Reads_sellable_pos_products_from_odoo()
    {
        var (client, _) = Connect();

        var products = await new OdooProductCatalog(client).SearchAsync(null, 50, CancellationToken.None);

        Assert.True(products.Count >= 2, "Odoo debe tener al menos dos productos vendibles en el POS.");
        Assert.All(products, p => Assert.True(p.UnitPrice >= 0));
    }

    [OdooFact]
    public async Task Searches_product_by_internal_code()
    {
        var (client, _) = Connect();

        var products = await new OdooProductCatalog(client).SearchAsync("CAFE-001", 10, CancellationToken.None);

        var product = Assert.Single(products);
        Assert.Equal("CAFE-001", product.Code);
    }

    [OdooFact]
    public async Task Search_without_matches_returns_empty_list()
    {
        var (client, _) = Connect();

        var products = await new OdooProductCatalog(client).SearchAsync("no-existe-xyz", 10, CancellationToken.None);

        Assert.Empty(products);
    }

    [OdooFact]
    public async Task Finds_open_pos_session_with_payment_methods()
    {
        var (client, options) = Connect();

        var session = await new OdooPosSessionGateway(client, options).FindActiveAsync(CancellationToken.None);

        Assert.NotNull(session);
        Assert.Equal(PosSessionState.Opened, session.State);
        Assert.NotEmpty(session.PaymentMethodIds);
    }
    [OdooFact]
    public async Task Reads_bounded_history_pages_and_reference_search_without_writing_orders()
    {
        var (client, options) = Connect();
        var session = await new OdooPosSessionGateway(client, options).FindActiveAsync(CancellationToken.None);
        Assert.NotNull(session);
        options.Value.PosConfigId = session.ConfigId;
        var reader = new OdooSaleGateway(client, options);
        var page = await reader.SearchAsync(new("", 0, 1), CancellationToken.None);
        Assert.True(page.Items.Count <= 1);
        foreach (var item in page.Items) {
            Assert.True(item.Id > 0); Assert.False(string.IsNullOrWhiteSpace(item.Reference));
            Assert.NotNull(item.DateUtc);
            var found = await reader.SearchAsync(new(item.Reference, 0, 20), CancellationToken.None);
            Assert.Contains(found.Items, row => row.Id == item.Id);
        }
        if (page.HasMore) {
            Assert.NotNull(page.NextBeforeId);
            var next = await reader.SearchAsync(new("", page.NextBeforeId.Value, 1), CancellationToken.None);
            Assert.All(next.Items, row => Assert.True(row.Id < page.NextBeforeId.Value));
        }
    }
    [OdooFact]
    public async Task Aggregates_real_sales_by_box_without_loading_orders_into_the_api()
    {
        var (client, options) = Connect();
        var report = await new OdooSalesReportGateway(client, options)
            .GetReportAsync(new(null, null), CancellationToken.None);
        Assert.NotEmpty(report.ByBox);
        Assert.Equal(report.TotalOrders, report.ByBox.Sum(box => box.OrderCount));
        Assert.Equal(report.GrandTotal, report.ByBox.Sum(box => box.Total));
        Assert.Equal(report.TotalOrders, report.ByCashier.Sum(cashier => cashier.OrderCount));

        var boxIds = report.ByBox.Select(box => box.Id).ToArray();
        var headers = await client.CallAsync("pos.order", "search_read", new
        {
            domain = new object[] { new object[] { "config_id", "in", boxIds },
                new object[] { "state", "in", new[] { "paid", "done", "invoiced" } } },
            fields = new[] { "id", "amount_total" },
            limit = 101
        }, CancellationToken.None);
        // Independent cross-check for the local fixture, without reading an unbounded report.
        if (headers.GetArrayLength() > 100)
            return;
        Assert.Equal(headers.GetArrayLength(), report.TotalOrders);
        Assert.Equal(headers.EnumerateArray().Sum(row => row.GetProperty("amount_total").GetDecimal()), report.GrandTotal);
        var payments = await client.CallAsync("pos.payment", "search_read", new
        {
            domain = new object[] { new object[] { "pos_order_id", "in",
                headers.EnumerateArray().Select(row => row.GetProperty("id").GetInt32()).ToArray() } },
            fields = new[] { "amount" },
            limit = 201
        }, CancellationToken.None);
        if (payments.GetArrayLength() <= 200)
        {
            Assert.Equal(payments.GetArrayLength(), report.ByPaymentMethod.Sum(row => row.Count));
            Assert.Equal(payments.EnumerateArray().Sum(row => row.GetProperty("amount").GetDecimal()),
                report.ByPaymentMethod.Sum(row => row.Total));
        }
    }

    [OdooFact]
    public async Task Reads_customer_directory_with_no_match_from_the_configured_company()
    {
        var (client, options) = Connect();
        var matches = await new OdooCustomerDirectory(client, options)
            .SearchAsync("pos-verification-no-match-832756", 2, CancellationToken.None);
        Assert.Empty(matches);
    }
}
