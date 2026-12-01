using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pos.Api.Controllers;
using Pos.Application.Auth;
using Pos.Application.Sales;

namespace Pos.UnitTests.Contract;

/// <summary>Misma API de pruebas, con RN-09 activa y un addon pos_sale_approval simulado.</summary>
public sealed class SaleRuleApiTestFactory : PosApiTestFactory
{
    public FakeApprovals Approvals { get; } = new();

    public sealed class FakeApprovals : ISaleApprovalGateway
    {
        public ConcurrentDictionary<Guid, SaleBlock> Blocks { get; } = new();

        public Task<SaleBlock?> FindAsync(Guid operationId, CancellationToken ct) =>
            Task.FromResult(Blocks.TryGetValue(operationId, out var block) ? block : null);

        public Task<SaleBlock> CreateAsync(SaleBlockRequest request, CancellationToken ct) =>
            Task.FromResult(Blocks[request.OperationId] = new SaleBlock(Blocks.Count + 1, request.OperationId, SaleApprovalState.Blocked));

        public Task MarkUsedAsync(int blockId, CancellationToken ct) => Task.CompletedTask;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sales:Rules:EvenItemsOverAmount:Enabled"] = "true",
            ["Sales:Rules:EvenItemsOverAmount:Threshold"] = "200",
            ["Sales:Rules:EvenItemsOverAmount:CountMode"] = "DistinctProducts",
        }));
        builder.ConfigureTestServices(services => services.AddSingleton<ISaleApprovalGateway>(Approvals));
    }
}

/// <summary>RN-09 por HTTP: aviso en preview/cotización y 422 "Regla cumplida" (bloqueo en Odoo) al registrar.</summary>
public sealed class SaleRuleContractTests(SaleRuleApiTestFactory factory) : IClassFixture<SaleRuleApiTestFactory>
{
    private async Task<HttpClient> CashierAsync()
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(PosApiTestFactory.CashierUser, PosApiTestFactory.CashierPass));
        var token = (await login.Content.ReadFromJsonAsync<LoginResult>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Preview_with_two_distinct_products_over_200_warns_regla_cumplida()
    {
        var client = await CashierAsync();
        // 2 productos distintos (3 unidades: 2 × 120 + 45.50 = 285.50 USD).
        var response = await client.PostAsJsonAsync("/api/v1/sales/preview",
            new PreviewSaleRequest([new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Regla cumplida", (await response.Content.ReadFromJsonAsync<SalePreviewDto>())!.RuleMessage);
    }

    [Fact]
    public async Task Preview_with_single_product_and_even_units_over_200_has_no_warning()
    {
        var client = await CashierAsync();
        // 1 solo producto con 2 unidades pares (240.00 USD) → no cumple la regla.
        var response = await client.PostAsJsonAsync("/api/v1/sales/preview",
            new PreviewSaleRequest([new SaleLineRequest(1, 2)], "none"));

        var preview = (await response.Content.ReadFromJsonAsync<SalePreviewDto>())!;
        Assert.Equal(240.00m, preview.Total);
        Assert.Null(preview.RuleMessage);
    }

    [Fact]
    public async Task Register_matching_the_rule_returns_422_blocked_until_approved_in_odoo()
    {
        var client = await CashierAsync();
        var sale = new CheckoutRequest(10, [new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none");

        var quote = await client.PostAsJsonAsync("/api/v1/sales/quote", sale);
        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        Assert.Equal("Regla cumplida", (await quote.Content.ReadFromJsonAsync<CheckoutDto>())!.RuleMessage);

        var operationId = Guid.NewGuid();
        var response = await client.PostAsJsonAsync("/api/v1/sales", new RegisterSaleRequest(operationId, sale, 1, 285.50m));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<JsonDocument>())!.RootElement;
        Assert.Equal("Regla cumplida", problem.GetProperty("detail").GetString());
        Assert.Equal("sale.rule_matched", problem.GetProperty("code").GetString());
        Assert.Equal(422, problem.GetProperty("status").GetInt32());
        Assert.Equal("blocked", problem.GetProperty("approvalStatus").GetString());
        Assert.Equal(operationId, problem.GetProperty("operationId").GetGuid());
        Assert.Equal(SaleApprovalState.Blocked, factory.Approvals.Blocks[operationId].State);

        // Un administrador desbloquea en Odoo → la misma operación se registra.
        factory.Approvals.Blocks[operationId] = factory.Approvals.Blocks[operationId] with { State = SaleApprovalState.Approved };
        var retry = await client.PostAsJsonAsync("/api/v1/sales", new RegisterSaleRequest(operationId, sale, 1, 285.50m));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal("confirmed", (await retry.Content.ReadFromJsonAsync<OperationResult>())!.Status);
    }
}
