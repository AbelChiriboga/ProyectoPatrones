using System.Net;
using System.Text.Json;
using Pos.Application.Common;
using Pos.Application.Sales;
using Pos.Infrastructure.Odoo;

namespace Pos.UnitTests.Infrastructure;

/// <summary>Adaptador del addon pos_sale_approval (modelo pos.sale.block) sobre JSON-2.</summary>
public sealed class OdooSaleApprovalGatewayTests
{
    private static readonly Guid Operation = Guid.Parse("7f8a1e1c-0000-4000-8000-000000000001");

    [Theory]
    [InlineData("blocked", SaleApprovalState.Blocked)]
    [InlineData("approved", SaleApprovalState.Approved)]
    [InlineData("used", SaleApprovalState.Used)]
    public async Task Find_reads_the_block_state_by_operation(string odooState, SaleApprovalState expected)
    {
        var handler = StubHttpHandler.Json($$"""[{"id": 4, "operation_id": "{{Operation}}", "state": "{{odooState}}"}]""");

        var block = await new OdooSaleApprovalGateway(handler.CreateClient()).FindAsync(Operation, CancellationToken.None);

        Assert.Equal(new SaleBlock(4, Operation, expected), block);
        Assert.Equal("/json/2/pos.sale.block/search_read", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Contains(Operation.ToString(), handler.LastBody);
    }

    [Fact]
    public async Task Find_returns_null_when_there_is_no_block()
    {
        var handler = StubHttpHandler.Json("[]");
        Assert.Null(await new OdooSaleApprovalGateway(handler.CreateClient()).FindAsync(Operation, CancellationToken.None));
    }

    [Fact]
    public async Task Create_sends_the_sale_with_its_lines_and_returns_a_blocked_record()
    {
        var handler = StubHttpHandler.Json("[12]");
        var request = new SaleBlockRequest(Operation, "cajero1", 2, 276m, "USD", [new SaleBlockLine(3, 2, 120m)], "Regla cumplida: unidades pares");

        var block = await new OdooSaleApprovalGateway(handler.CreateClient()).CreateAsync(request, CancellationToken.None);

        Assert.Equal(new SaleBlock(12, Operation, SaleApprovalState.Blocked), block);
        Assert.Equal("/json/2/pos.sale.block/create", handler.LastRequest!.RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(handler.LastBody!);
        var vals = body.RootElement.GetProperty("vals_list")[0];
        Assert.Equal(Operation.ToString(), vals.GetProperty("operation_id").GetString());
        Assert.Equal(2, vals.GetProperty("units").GetInt32());
        Assert.Equal(276m, vals.GetProperty("amount_total").GetDecimal());
        Assert.False(vals.TryGetProperty("state", out _)); // el estado lo fija Odoo (siempre "blocked")
        var line = vals.GetProperty("line_ids")[0];
        Assert.Equal(0, line[0].GetInt32());
        Assert.Equal(3, line[2].GetProperty("product_id").GetInt32());
    }

    [Fact]
    public async Task Mark_used_calls_the_addon_method()
    {
        var handler = StubHttpHandler.Json("true");
        await new OdooSaleApprovalGateway(handler.CreateClient()).MarkUsedAsync(12, CancellationToken.None);

        Assert.Equal("/json/2/pos.sale.block/action_mark_used", handler.LastRequest!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Unknown_state_or_missing_addon_fail_closed()
    {
        var weird = StubHttpHandler.Json($$"""[{"id": 4, "operation_id": "{{Operation}}", "state": "raro"}]""");
        await Assert.ThrowsAsync<IntegrationException>(() => new OdooSaleApprovalGateway(weird.CreateClient()).FindAsync(Operation, CancellationToken.None));

        var missingAddon = StubHttpHandler.Json("""{"name": "KeyError", "message": "pos.sale.block"}""", HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<IntegrationException>(() => new OdooSaleApprovalGateway(missingAddon.CreateClient()).FindAsync(Operation, CancellationToken.None));
    }
}
