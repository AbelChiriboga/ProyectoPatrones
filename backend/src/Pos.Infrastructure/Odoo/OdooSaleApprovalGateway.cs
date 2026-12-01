using System.Text.Json;
using Pos.Application.Common;
using Pos.Application.Sales;

namespace Pos.Infrastructure.Odoo;

/// <summary>
/// Adaptador de <see cref="ISaleApprovalGateway"/> sobre el modelo pos.sale.block del addon pos_sale_approval.
/// Usa la API key técnica: el usuario de integración crea y consulta bloqueos y marca una aprobación como usada,
/// pero no puede aprobar (eso lo hace un administrador desde Odoo).
/// </summary>
public sealed class OdooSaleApprovalGateway(OdooJson2Client odoo) : ISaleApprovalGateway
{
    internal const string Model = "pos.sale.block";

    public async Task<SaleBlock?> FindAsync(Guid operationId, CancellationToken ct)
    {
        var rows = await odoo.CallAsync(Model, "search_read", new
        {
            domain = new object[] { new object[] { "operation_id", "=", operationId.ToString() } },
            fields = new[] { "id", "operation_id", "state" },
            limit = 2,
        }, ct);

        if (rows.ValueKind != JsonValueKind.Array)
            throw Invalid();
        var found = rows.EnumerateArray().ToArray();
        if (found.Length > 1)
            throw Invalid();
        return found.Length == 0 ? null : ToBlock(found[0]);
    }

    public async Task<SaleBlock> CreateAsync(SaleBlockRequest request, CancellationToken ct)
    {
        var result = await odoo.CallAsync(Model, "create", new
        {
            vals_list = new[]
            {
                new Dictionary<string, object>
                {
                    ["operation_id"] = request.OperationId.ToString(),
                    ["cashier"] = request.Cashier,
                    ["units"] = request.Units,
                    ["amount_total"] = request.Total,
                    ["currency"] = request.Currency,
                    ["rule_name"] = request.RuleName,
                    // Comando one2many (0, 0, valores): crea cada línea junto con el bloqueo.
                    ["line_ids"] = request.Lines.Select(l => new object[]
                    {
                        0, 0, new { product_id = l.ProductId, qty = l.Quantity, price_unit = l.UnitPrice },
                    }).ToArray(),
                },
            },
        }, ct);

        var id = result.ValueKind switch
        {
            JsonValueKind.Array when result.GetArrayLength() == 1 && result[0].ValueKind == JsonValueKind.Number => result[0].GetInt32(),
            JsonValueKind.Number => result.GetInt32(),
            _ => throw Invalid(),
        };
        return new SaleBlock(id, request.OperationId, SaleApprovalState.Blocked);
    }

    public Task MarkUsedAsync(int blockId, CancellationToken ct) =>
        odoo.CallAsync(Model, "action_mark_used", new { ids = new[] { blockId } }, ct);

    private static SaleBlock ToBlock(JsonElement row)
    {
        try
        {
            var state = row.GetProperty("state").GetString() switch
            {
                "blocked" => SaleApprovalState.Blocked,
                "approved" => SaleApprovalState.Approved,
                "used" => SaleApprovalState.Used,
                _ => throw Invalid(),
            };
            return new SaleBlock(row.GetProperty("id").GetInt32(), Guid.Parse(row.GetProperty("operation_id").GetString()!), state);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw Invalid();
        }
    }

    private static IntegrationException Invalid() =>
        new(IntegrationFailureKind.InvalidResponse, "Odoo devolvió un bloqueo de venta con formato inesperado.");
}
