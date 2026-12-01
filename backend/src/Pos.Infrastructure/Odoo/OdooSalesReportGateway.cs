using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pos.Application.Common;
using Pos.Application.Reports;

namespace Pos.Infrastructure.Odoo;

/// <summary>Aggregates paid POS activity via Odoo JSON-2 in the authorized company.</summary>
public sealed class OdooSalesReportGateway(OdooJson2Client client, IOptions<OdooOptions> options) : ISalesReportReader
{
    private const int MaxBoxes = 500;
    private const int MaxGroups = 2_000;

    public async Task<SalesReport> GetReportAsync(SalesReportQuery query, CancellationToken ct)
    {
        var anchorId = options.Value.PosConfigId
            ?? throw new ValidationException("report.scope_required", "Configure Odoo:PosConfigId para delimitar la compañía del reporte.");
        try
        {
            var anchor = await ReadBoxes([new object[] { "id", "=", anchorId }], ["company_id", "currency_id"], 1, ct);
            if (anchor.Length != 1)
                throw new ValidationException("report.scope_required", "No se encontró la caja que delimita la compañía del reporte.");
            var company = Relation(anchor[0].GetProperty("company_id"));
            var boxes = await ReadBoxes([new object[] { "company_id", "=", company.Id }], ["id", "name"], MaxBoxes + 1, ct);
            if (boxes.Length > MaxBoxes)
                throw CapacityExceeded();
            var names = boxes.ToDictionary(box => box.GetProperty("id").GetInt32(), box => box.GetProperty("name").GetString() ?? throw Invalid());
            if (!names.ContainsKey(anchorId))
                throw Invalid();

            var orders = Domain(query, names.Keys.ToArray());
            var fields = await client.CallAsync("pos.order", "fields_get",
                new { allfields = new[] { "employee_id" }, attributes = new[] { "type" } }, ct);
            if (fields.ValueKind != JsonValueKind.Object)
                throw Invalid();
            var hasEmployees = fields.TryGetProperty("employee_id", out _);
            string[] dimensions = hasEmployees ? ["config_id", "currency_id", "employee_id"] : ["config_id", "currency_id"];
            var orderGroups = await ReadGroups("pos.order", orders, dimensions, "amount_total", ct);
            var currency = Relation(anchor[0].GetProperty("currency_id"));
            if (orderGroups.Length > 0)
                currency = Relation(orderGroups[0].GetProperty("currency_id"));
            if (orderGroups.Any(group => Relation(group.GetProperty("currency_id")).Id != currency.Id))
                throw new ValidationException("report.mixed_currency", "El período incluye varias monedas. Acote el rango para obtener un total en una moneda.");

            var byBox = new Dictionary<int, (int Count, decimal Total)>();
            var byCashier = new Dictionary<(int Id, string Name), (int Count, decimal Total)>();
            foreach (var group in orderGroups)
            {
                var box = Relation(group.GetProperty("config_id"));
                if (!names.ContainsKey(box.Id))
                    throw Invalid();
                var cashier = hasEmployees && group.GetProperty("employee_id").ValueKind == JsonValueKind.Array
                    ? Relation(group.GetProperty("employee_id"))
                    : (0, "Sin empleado POS identificado");
                var total = ReadAggregate(group, "amount_total");
                Accumulate(byBox, box.Id, total);
                Accumulate(byCashier, cashier, total);
            }

            var methods = new Dictionary<(int Id, string Name), (int Count, decimal Total)>();
            if (orderGroups.Length > 0)
            {
                // Filter on the associated order. Group payments separately to avoid multiplying order totals.
                var payments = orders.Select(condition =>
                    new object[] { $"pos_order_id.{condition[0]}", condition[1], condition[2] }).ToArray();
                var paymentGroups = await ReadGroups("pos.payment", payments, ["payment_method_id"], "amount", ct);
                foreach (var group in paymentGroups)
                    methods.Add(Relation(group.GetProperty("payment_method_id")), ReadAggregate(group, "amount"));
            }

            return new(query.From, query.To, byBox.Values.Sum(box => box.Count),
                byBox.Values.Sum(box => box.Total), currency.Name,
                byCashier.OrderBy(row => row.Key.Name).Select(row => new CashierSummary(row.Key.Name, row.Value.Count, row.Value.Total)).ToArray(),
                methods.OrderBy(row => row.Key.Name).Select(row => new PaymentMethodSummary(row.Key.Name, row.Value.Count, row.Value.Total)).ToArray())
            {
                ByBox = names.OrderBy(row => row.Key).Select(row =>
                {
                    var totals = byBox.GetValueOrDefault(row.Key);
                    return new BoxSummary(row.Key, row.Value, totals.Count, totals.Total);
                }).ToArray()
            };
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            throw Invalid();
        }
    }

    private static object[][] Domain(SalesReportQuery query, int[] boxes)
    {
        var domain = new List<object[]>
        {
            new object[] { "config_id", "in", boxes },
            new object[] { "state", "in", new[] { "paid", "done", "invoiced" } }
        };
        if (query.From.HasValue)
            domain.Add(new object[] { "date_order", ">=", FormatDate(query.From.Value) });
        if (query.To.HasValue)
            domain.Add(new object[] { "date_order", "<=", FormatDate(query.To.Value) });
        return domain.ToArray();
    }

    private static string FormatDate(DateTimeOffset date) =>
        date.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private async Task<JsonElement[]> ReadBoxes(object[][] domain, string[] fields, int limit, CancellationToken ct)
    {
        var result = await client.CallAsync("pos.config", "search_read",
            new { domain, fields, limit, order = "id", context = new { active_test = false } }, ct);
        return Rows(result, limit);
    }

    private async Task<JsonElement[]> ReadGroups(string model, object[][] domain, string[] groupby, string amount, CancellationToken ct)
    {
        var limit = MaxGroups + 1;
        var result = await client.CallAsync(model, "formatted_read_group", new
        {
            domain, groupby, aggregates = new[] { $"{amount}:sum", "__count" }, limit
        }, ct);
        var rows = Rows(result, limit);
        if (rows.Length > MaxGroups)
            throw CapacityExceeded();
        return rows;
    }

    private static JsonElement[] Rows(JsonElement value, int limit) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= limit
            ? value.EnumerateArray().ToArray()
            : throw Invalid();

    private static (int Id, string Name) Relation(JsonElement value) =>
        (value[0].GetInt32(), value[1].GetString() ?? throw Invalid());

    private static (int Count, decimal Total) ReadAggregate(JsonElement group, string amount)
    {
        var count = group.GetProperty("__count").GetInt32();
        if (count <= 0)
            throw Invalid();
        return (count, group.GetProperty($"{amount}:sum").GetDecimal());
    }

    private static void Accumulate<TKey>(Dictionary<TKey, (int Count, decimal Total)> groups, TKey key,
        (int Count, decimal Total) value) where TKey : notnull
    {
        var current = groups.GetValueOrDefault(key);
        groups[key] = (checked(current.Count + value.Count), current.Total + value.Total);
    }

    private static IntegrationException Invalid() =>
        new(IntegrationFailureKind.InvalidResponse, "Respuesta agregada del reporte POS incompleta o inconsistente.");

    private static ValidationException CapacityExceeded() =>
        new("report.capacity_exceeded", "El reporte excede la cantidad de cajas o grupos. Acote el período o revise el alcance de cajas.");
}
