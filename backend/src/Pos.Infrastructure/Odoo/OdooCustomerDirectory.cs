using System.Text.Json;
using Microsoft.Extensions.Options;
using Pos.Application.Catalog;
using Pos.Application.Common;

namespace Pos.Infrastructure.Odoo;

public sealed class OdooCustomerDirectory(OdooJson2Client client, IOptions<OdooOptions> options) : ICustomerDirectory
{
    public async Task<IReadOnlyList<CustomerMatch>> SearchAsync(string term, int limit, CancellationToken ct)
    {
        if (options.Value.PosConfigId is not { } posId)
            throw new ValidationException("customers.scope_required", "Configure Odoo:PosConfigId para buscar clientes.");
        try
        {
            var config = await client.CallAsync("pos.config", "search_read", new
            {
                domain = new object[] { new object[] { "id", "=", posId } },
                fields = new[] { "company_id" },
                limit = 1,
            }, ct);
            if (config.ValueKind != JsonValueKind.Array || config.GetArrayLength() != 1)
                throw Invalid();
            var company = config[0].GetProperty("company_id")[0].GetInt32();
            var literal = term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
            object[] domain =
            [
                new object[] { "active", "=", true },
                new object[] { "customer_rank", ">", 0 },
                new object[] { "type", "=", "contact" },
                "|", new object[] { "company_id", "=", company }, new object[] { "company_id", "=", false },
                "|", new object[] { "name", "ilike", literal }, new object[] { "ref", "=", term }
            ];
            var rows = await client.CallAsync("res.partner", "search_read",
                new { domain, fields = new[] { "id", "name" }, limit, order = "name asc, id asc" }, ct);
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > limit)
                throw Invalid();
            return rows.EnumerateArray().Select(row => new CustomerMatch(
                row.GetProperty("id").GetInt32(), row.GetProperty("name").GetString() ?? throw Invalid())).ToArray();
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Invalid();
        }
    }

    private static IntegrationException Invalid() =>
        new(IntegrationFailureKind.InvalidResponse, "Odoo devolvió una búsqueda de clientes incompleta o inconsistente.");
}
