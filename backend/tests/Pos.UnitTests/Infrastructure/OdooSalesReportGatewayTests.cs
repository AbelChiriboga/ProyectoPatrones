using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Pos.Application.Common;
using Pos.Application.Reports;
using Pos.Infrastructure.Odoo;

namespace Pos.UnitTests.Infrastructure;

public sealed class OdooSalesReportGatewayTests
{
    [Fact]
    public async Task Consolidates_all_readable_company_boxes_and_counts_payments_separately()
    {
        var fixture = new Fixture();
        var from = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.FromHours(-5));
        var report = await fixture.Gateway.GetReportAsync(new(from, from.AddDays(1)), default);

        Assert.Equal(1_203, report.TotalOrders);
        Assert.Equal(12_030m, report.GrandTotal);
        Assert.Equal("USD", report.Currency);
        Assert.Equal([3, 4, 5], report.ByBox.Select(box => box.Id));
        Assert.Equal([600, 603, 0], report.ByBox.Select(box => box.OrderCount));
        Assert.Equal(report.GrandTotal, report.ByBox.Sum(box => box.Total));
        Assert.Equal(report.GrandTotal, report.ByCashier.Sum(cashier => cashier.Total));
        Assert.Contains(report.ByCashier, row => row.Cashier == "Sin empleado POS identificado" && row.OrderCount == 603);
        Assert.Equal(2_406, report.ByPaymentMethod.Sum(method => method.Count));
        Assert.Equal(report.GrandTotal, report.ByPaymentMethod.Sum(method => method.Total));
        Assert.Equal(2, fixture.GroupCalls);
    }

    [Fact]
    public async Task Empty_report_covers_authorized_boxes_and_uses_anchor_currency()
    {
        var fixture = new Fixture { Empty = true };
        var report = await fixture.Gateway.GetReportAsync(new(null, null), default);
        Assert.Equal("USD", report.Currency);
        Assert.Equal(0, report.TotalOrders);
        Assert.All(report.ByBox, box => Assert.Equal(0, box.OrderCount));
        Assert.Empty(report.ByCashier);
        Assert.Empty(report.ByPaymentMethod);
        Assert.Equal(1, fixture.GroupCalls);
    }

    [Theory]
    [InlineData(true, "report.mixed_currency")]
    [InlineData(false, "report.capacity_exceeded")]
    public async Task Rejects_mixed_currency_or_excess_groups_without_a_partial_report(bool mixed, string code)
    {
        var fixture = new Fixture { MixedCurrency = mixed, Overflow = !mixed };
        var error = await Assert.ThrowsAsync<ValidationException>(() => fixture.Gateway.GetReportAsync(new(null, null), default));
        Assert.Equal(code, error.Code);
        Assert.Equal(1, fixture.GroupCalls);
    }

    [Fact]
    public async Task Failure_of_payment_aggregation_rejects_every_total()
    {
        var fixture = new Fixture { FailPayments = true };
        await Assert.ThrowsAsync<IntegrationException>(() => fixture.Gateway.GetReportAsync(new(null, null), default));
    }

    private sealed class Fixture
    {
        public bool Empty { get; init; }
        public bool MixedCurrency { get; init; }
        public bool Overflow { get; init; }
        public bool FailPayments { get; init; }
        public int GroupCalls { get; private set; }

        public OdooSalesReportGateway Gateway
        {
            get
            {
                var handler = new StubHttpHandler(Respond);
                return new(handler.CreateClient(3), StubHttpHandler.Options(3));
            }
        }

        private async Task<HttpResponseMessage> Respond(HttpRequestMessage request)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var args = body.RootElement;
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/pos.order/fields_get"))
                return Reply(new { employee_id = new { type = "many2one" } });

            var domain = args.GetProperty("domain").EnumerateArray().ToArray();
            if (path.EndsWith("/pos.config/search_read"))
            {
                Assert.False(args.GetProperty("context").GetProperty("active_test").GetBoolean());
                if (domain[0][0].GetString() == "id")
                    return Reply(new[] { new { company_id = new object[] { 2, "Demo" }, currency_id = new object[] { 1, "USD" } } });
                Assert.Equal("company_id", domain[0][0].GetString());
                Assert.Equal(2, domain[0][2].GetInt32());
                return Reply(new[] { new { id = 3, name = "Caja A" }, new { id = 4, name = "Caja B" }, new { id = 5, name = "Caja C" } });
            }

            Assert.EndsWith("/formatted_read_group", path);
            GroupCalls++;
            var payment = path.Contains("/pos.payment/");
            var prefix = payment ? "pos_order_id." : "";
            Assert.Contains(domain, clause => clause[0].GetString() == prefix + "config_id" &&
                clause[2].EnumerateArray().Select(id => id.GetInt32()).Order().SequenceEqual([3, 4, 5]));
            Assert.Contains(domain, clause => clause[0].GetString() == prefix + "state" &&
                clause[2].EnumerateArray().Select(state => state.GetString()).SequenceEqual(["paid", "done", "invoiced"]));
            if (domain.Length > 2)
            {
                Assert.Contains(domain, clause => clause[0].GetString() == prefix + "date_order" && clause[1].GetString() == ">=" &&
                    clause[2].GetString() == "2026-11-23 10:00:00");
                Assert.Contains(domain, clause => clause[0].GetString() == prefix + "date_order" && clause[1].GetString() == "<=" &&
                    clause[2].GetString() == "2026-11-24 10:00:00");
            }
            if (payment)
                return FailPayments ? new(HttpStatusCode.ServiceUnavailable)
                    : Reply(new[] { Payment(1, "Efectivo", 1203, 4812m), Payment(2, "Otro", 1203, 7218m) });

            if (Empty)
                return Reply(Array.Empty<object>());
            if (Overflow)
                return Reply(Enumerable.Repeat(Order(3, "Caja A", 1, "USD", 1, 10m, false), 2001).ToArray());

            var source = Enumerable.Range(1, 1203).Select(id => (Box: id <= 600 ? 3 : 4, Total: 10m));
            return Reply(source.GroupBy(order => order.Box).Select(group => Order(
                group.Key, group.Key == 3 ? "Caja A" : "Caja B", MixedCurrency && group.Key == 4 ? 6 : 1,
                MixedCurrency && group.Key == 4 ? "EUR" : "USD", group.Count(), group.Sum(order => order.Total),
                group.Key == 3 ? new object[] { 8, "Employee A" } : false)).ToArray());
        }

        private static Dictionary<string, object> Order(int box, string name, int currency, string code, int count, decimal amount, object employee) =>
            new() { ["config_id"] = new object[] { box, name }, ["currency_id"] = new object[] { currency, code },
                ["employee_id"] = employee, ["__count"] = count, ["amount_total:sum"] = amount };
        private static Dictionary<string, object> Payment(int id, string name, int count, decimal amount) =>
            new() { ["payment_method_id"] = new object[] { id, name }, ["__count"] = count, ["amount:sum"] = amount };
        private static HttpResponseMessage Reply<T>(T data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };
    }
}
