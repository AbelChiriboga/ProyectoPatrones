using Pos.Infrastructure.Odoo;
using Pos.Application.Common;
using Pos.Application.Sales;
using Pos.Infrastructure.Sales;
using System.Text.Json;
namespace Pos.UnitTests.Infrastructure;
public sealed class OdooSaleGatewayTests {
    [Fact] public void Global_tax_rounding_matches_company_group_not_sum_of_rounded_lines() {
        var accumulator=new Dictionary<int,decimal>();
        var a=OdooSaleGateway.AllocateTax(1.5m,15m,1,true,accumulator);
        var b=OdooSaleGateway.AllocateTax(0.9m,15m,1,true,accumulator);
        Assert.Equal(0.36m,a+b);
        Assert.Equal(0.37m,OdooSaleGateway.AllocateTax(1.5m,15m,1,false,[])+OdooSaleGateway.AllocateTax(0.9m,15m,1,false,[]));
    }
    [Fact] public async Task History_requires_explicit_scope() {
        var handler=StubHttpHandler.Json("[]");
        var gateway=new OdooSaleGateway(handler.CreateClient(),StubHttpHandler.Options());
        await Assert.ThrowsAsync<ValidationException>(()=>gateway.HistoryAsync(0,20,default));
        Assert.Null(handler.LastRequest);
    }
    [Fact] public async Task Detail_query_is_limited_to_configured_pos() {
        var handler=StubHttpHandler.Json("[]");
        var gateway=new OdooSaleGateway(handler.CreateClient(8),StubHttpHandler.Options(8));
        Assert.Null(await gateway.DetailAsync(2,default));
        Assert.Contains("config_id",handler.LastBody);Assert.Contains("8",handler.LastBody);
    }
    [Fact] public async Task Unexpected_odoo_shape_is_not_a_sale() {
        var handler=StubHttpHandler.Json("{}");
        var gateway=new OdooSaleGateway(handler.CreateClient(1),StubHttpHandler.Options(1));
        await Assert.ThrowsAsync<IntegrationException>(()=>gateway.FindAsync(Guid.NewGuid(),default));
    }
    [Fact]
    public async Task Reopened_journal_requires_remote_order_identity_to_match_the_confirmed_record()
    {
        var path = Path.Combine(Path.GetTempPath(), "pos-ownership-" + Guid.NewGuid().ToString("N"));
        var uuid = Guid.NewGuid();
        var saved = new FileSaleOperationStore(path);
        var request = new RegisterSaleRequest(uuid, new CheckoutRequest(10, [new(1, 1)], null), 1, 1m);
        Assert.True(saved.TryCreate(new SaleOperation(uuid, "cajero1", "fixture", request)));
        saved.Confirm(new OperationResult(uuid, "confirmed", new SaleDetail(15, uuid,
            "Order 15", "paid", "USD", 1m, 0m, 1m, 10, [new(1, 1, 1m, 0m, 1m, 0m, [])], [new(1, "Cash")])));

        var body = JsonSerializer.Serialize(new object[]
        {
            new { id = 17, uuid, session_id = new object[] { 10, "POS" } },
            new { id = 15, uuid, session_id = new object[] { 11, "Other POS session" } },
            new
            {
                id = 15, uuid, session_id = new object[] { 10, "POS" },
                name = "Order 15", amount_total = 1m, currency_id = new object[] { 1, "USD" }, state = "paid"
            },
        });
        var handler = StubHttpHandler.Json(body);
        var reopened = new OdooSaleGateway(handler.CreateClient(8), StubHttpHandler.Options(8), new FileSaleOperationStore(path));

        var page = await reopened.SearchAsync(new("", 0, 20, "CAJERO1"), default);
        Assert.Equal(15, Assert.Single(page.Items).Id);
        Assert.Empty((await reopened.SearchAsync(new("", 0, 20, "cajero"), default)).Items);
    }
}
