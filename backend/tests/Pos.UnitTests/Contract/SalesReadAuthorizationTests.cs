using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pos.Application.Auth;
using Pos.Application.Sales;
using Pos.Infrastructure.Odoo;
using Pos.UnitTests.Infrastructure;

namespace Pos.UnitTests.Contract;

public sealed class SalesReadAuthorizationTests
{
    [Theory]
    [InlineData("/api")]
    [InlineData("/api/v1")]
    public async Task Both_aliases_apply_ownership_to_every_sales_read(string prefix)
    {
        var aliceId = Guid.NewGuid();
        var olderAliceId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var unverifiedId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        var orders = new[] { (Id: 104, Uuid: unverifiedId), (Id: 103, Uuid: otherId), (Id: 102, Uuid: aliceId), (Id: 101, Uuid: olderAliceId) };
        var odoo = new StubHttpHandler(async request =>
        {
            Assert.EndsWith("/search_read", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var clauses = body.RootElement.GetProperty("domain").EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.Array).ToDictionary(x => x[0].GetString()!);
            return request.RequestUri.AbsolutePath.Split('/')[^2] switch
            {
                "pos.order" => JsonResponse(orders.Where(order =>
                        (!clauses.TryGetValue("uuid", out var uuid) || (uuid[1].GetString() == "in"
                            ? uuid[2].EnumerateArray().Any(id => id.GetGuid() == order.Uuid)
                            : uuid[2].GetGuid() == order.Uuid)) &&
                        (!clauses.TryGetValue("id", out var id) || (id[1].GetString() == "<"
                            ? order.Id < id[2].GetInt32() : order.Id == id[2].GetInt32())) &&
                        (!clauses.TryGetValue("name", out var name) || $"Order {order.Id}".Contains(name[2].GetString()!, StringComparison.OrdinalIgnoreCase)))
                    .Take(body.RootElement.GetProperty("limit").GetInt32()).Select(order => new
                    {
                        id = order.Id, uuid = order.Uuid, name = $"Order {order.Id}", state = "paid",
                        date_order = "2026-11-23 17:00:00", session_id = new object[] { 10, "POS" },
                        currency_id = new object[] { 1, "USD" }, amount_total = 1m, amount_tax = 0m, amount_paid = 1m,
                        user_id = new object[] { 7, "pos_integration" }, employee_id = new object[] { 8, "cajero1" },
                    }).ToArray()),
                "pos.order.line" => JsonResponse(new[] { new { product_id = new object[] { 1, "P" }, qty = 1,
                    price_unit = 1m, discount = 0m, price_subtotal = 1m, price_subtotal_incl = 1m, tax_ids = Array.Empty<int>() } }),
                "pos.payment" => JsonResponse(new[] { new { payment_method_id = new object[] { 1, "Cash" }, amount = 1m } }),
                _ => throw new InvalidOperationException("Unexpected Odoo read.")
            };
        });

        using var root = new PosApiTestFactory();
        using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISaleGateway>();
            services.RemoveAll<ISaleHistoryReader>();
            services.AddScoped<OdooSaleGateway>(sp =>
                new(odoo.CreateClient(1), StubHttpHandler.Options(1), sp.GetRequiredService<ISaleOperationStore>()));
            services.AddScoped<ISaleGateway>(sp => sp.GetRequiredService<OdooSaleGateway>());
            services.AddScoped<ISaleHistoryReader>(sp => sp.GetRequiredService<OdooSaleGateway>());
        }));
        var journal = app.Services.GetRequiredService<ISaleOperationStore>();
        Seed(journal, aliceId, PosApiTestFactory.CashierUser, 102);
        Seed(journal, olderAliceId, PosApiTestFactory.CashierUser, 101);
        Seed(journal, otherId, PosApiTestFactory.Cashier2User, 103);
        Seed(journal, pendingId, PosApiTestFactory.CashierUser, null);

        using var anonymous = app.CreateClient();
        foreach (var route in new[] { "", "/history", "/102", $"/operations/{aliceId}" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(prefix + "/sales" + route)).StatusCode);

        using var alice = app.CreateClient();
        using var other = app.CreateClient();
        using var admin = app.CreateClient();
        await Login(alice, PosApiTestFactory.CashierUser, PosApiTestFactory.CashierPass);
        await Login(other, PosApiTestFactory.Cashier2User, PosApiTestFactory.Cashier2Pass);
        await Login(admin, PosApiTestFactory.AdminUser, PosApiTestFactory.AdminPass);

        var sales = prefix + "/sales";
        Assert.Equal(new[] { 102 }, await HistoryIds(alice, sales + "/history?limit=1", page: true));
        Assert.Equal(new[] { 103 }, await HistoryIds(other, sales + "/history", page: true));
        Assert.Equal(new[] { 101 }, await HistoryIds(alice, sales + "/history?beforeId=102", page: true));
        Assert.Empty(await HistoryIds(alice, sales + "/history?search=Order%20103", page: true));
        Assert.Equal(new[] { 102, 101 }, await HistoryIds(alice, sales, page: false));
        Assert.Equal(new[] { 103 }, await HistoryIds(other, sales, page: false));
        Assert.Equal(new[] { 104, 103, 102, 101 }, await HistoryIds(admin, sales + "/history", page: true));
        Assert.Equal(new[] { 104, 103, 102, 101 }, await HistoryIds(admin, sales, page: false));

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync(sales + "/102")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(sales + "/102")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(sales + "/104")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(sales + "/104")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync(sales + $"/operations/{aliceId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(sales + $"/operations/{aliceId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(sales + $"/operations/{pendingId}")).StatusCode);
        var pending = await alice.GetFromJsonAsync<OperationResult>(sales + $"/operations/{pendingId}");
        Assert.Equal("uncertain", pending?.Status);
        Assert.Null(pending?.Sale);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync(prefix + "/reports/sales")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(prefix + "/reports/sales")).StatusCode);
    }

    private static HttpResponseMessage JsonResponse<T>(T body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private static void Seed(ISaleOperationStore journal, Guid uuid, string owner, int? id)
    {
        var request = new RegisterSaleRequest(uuid, new CheckoutRequest(10, [new(1, 1)], null), 1, 1m);
        Assert.True(journal.TryCreate(new SaleOperation(uuid, owner, "fixture", request)));
        if (id.HasValue)
            journal.Confirm(new OperationResult(uuid, "confirmed", new SaleDetail(id.Value, uuid,
                $"Order {id}", "paid", "USD", 1m, 0m, 1m, 10, [new(1, 1, 1m, 0m, 1m, 0m, [])], [new(1, "Cash")])));
    }

    private static async Task Login(HttpClient client, string user, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(user, password));
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResult>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
    }

    private static async Task<int[]> HistoryIds(HttpClient client, string route, bool page)
    {
        using var json = await client.GetFromJsonAsync<JsonDocument>(route);
        var rows = page ? json!.RootElement.GetProperty("items") : json!.RootElement;
        return rows.EnumerateArray().Select(row => row.GetProperty("id").GetInt32()).ToArray();
    }
}
