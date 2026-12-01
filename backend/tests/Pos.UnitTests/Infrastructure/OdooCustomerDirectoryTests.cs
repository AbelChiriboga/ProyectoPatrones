using System.Net;
using System.Text.Json;
using Pos.Application.Catalog;
using Pos.Application.Common;
using Pos.Infrastructure.Odoo;

namespace Pos.UnitTests.Infrastructure;

public sealed class OdooCustomerDirectoryTests
{
    [Fact]
    public async Task Searches_active_scoped_customers_with_bounded_public_projection()
    {
        var reads = 0;
        var handler = new StubHttpHandler(async request =>
        {
            reads++;
            if (reads == 1)
                return Ok("[{\"company_id\":[2,\"Company\"]}]");

            Assert.EndsWith("/res.partner/search_read", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var payload = body.RootElement;
            Assert.Equal(["id", "name"], payload.GetProperty("fields").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(3, payload.GetProperty("limit").GetInt32());
            var domain = payload.GetProperty("domain").EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Array).ToArray();
            Assert.Contains(domain, clause => clause[0].GetString() == "customer_rank" && clause[1].GetString() == ">");
            Assert.Contains(domain, clause => clause[0].GetString() == "company_id" && clause[2].ValueKind == JsonValueKind.Number && clause[2].GetInt32() == 2);
            Assert.Contains(domain, clause => clause[0].GetString() == "name" && clause[2].GetString() == @"ACME\_100\%");
            Assert.Contains(domain, clause => clause[0].GetString() == "ref" && clause[2].GetString() == "ACME_100%");
            return Ok("[{\"id\":3,\"name\":\"ACME\"}]");
        });
        var useCase = new SearchCustomersUseCase(new OdooCustomerDirectory(handler.CreateClient(1), StubHttpHandler.Options(1)));
        Assert.Empty(await useCase.ExecuteAsync("A", null, default));
        await Assert.ThrowsAsync<ValidationException>(() => useCase.ExecuteAsync("ACME", 21, default));
        await Assert.ThrowsAsync<ValidationException>(() => useCase.ExecuteAsync("AB\nC", 10, default));
        Assert.Equal(0, reads);
        Assert.Equal(new CustomerMatch(3, "ACME"), Assert.Single(await useCase.ExecuteAsync(" ACME_100% ", 3, default)));
        Assert.Equal(2, reads);
    }

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
}
