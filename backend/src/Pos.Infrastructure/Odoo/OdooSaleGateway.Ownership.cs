using System.Text.Json;
using Pos.Application.Sales;

namespace Pos.Infrastructure.Odoo;

public sealed partial class OdooSaleGateway
{
    private async Task<JsonElement[]> ReadOrderPage(
        object[] domain, string[] fields, int limit, string? owner, int? orderId, int beforeId, CancellationToken ct)
    {
        if (owner is null)
            return await Read("pos.order", domain, fields, ct, limit);

        if (journal is null)
            return [];

        // Only journal-confirmed identities are candidates. Merge the highest IDs from each batch
        // so pages and cursors count visible orders, not unrelated Odoo rows.
        var page = new SortedDictionary<int, JsonElement>();
        var candidates = journal.ConfirmedOperationIds()
            .Select(id => ReadConfirmedSale(journal, id, owner, ct))
            .OfType<SaleDetail>()
            .Where(sale => (orderId is null || sale.Id == orderId) && (beforeId == 0 || sale.Id < beforeId));

        foreach (var batch in candidates.Chunk(100))
        {
            var byUuid = batch.ToDictionary(sale => sale.Uuid);
            var rows = await Read("pos.order",
                [..domain, new object[] { "uuid", "in", byUuid.Keys.Select(id => id.ToString("D")).ToArray() }],
                fields, ct, batch.Length);
            foreach (var row in rows)
            {
                if (!TryMatchConfirmedOrder(row, byUuid, out var id) || (orderId.HasValue && orderId != id))
                    continue;

                page.TryAdd(id, row);
                if (page.Count > limit)
                    page.Remove(page.First().Key);
            }
        }

        return page.Values.Reverse().ToArray();
    }

    private static SaleDetail? ReadConfirmedSale(ISaleOperationStore store, Guid id, string owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var claim = store.Read(id);
            if (claim?.Id != id || claim.Request?.OperationId != id ||
                !string.Equals(claim.Owner, owner, StringComparison.OrdinalIgnoreCase))
                return null;

            var result = store.Result(id);
            return result is { Status: "confirmed", Sale: { Id: > 0 } sale } &&
                result.OperationId == id && sale.Uuid == id && sale.SessionId == claim.Request.Sale?.SessionId
                ? sale : null;
        }
        catch (Exception error) when (error is SaleConflictException or JsonException or IOException)
        {
            // A missing, incomplete or corrupt confirmation is not proof of ownership.
            return null;
        }
    }

    private static bool TryMatchConfirmedOrder(
        JsonElement row, IReadOnlyDictionary<Guid, SaleDetail> candidates, out int id)
    {
        id = 0;
        return row.TryGetProperty("uuid", out var uuid) && uuid.ValueKind == JsonValueKind.String &&
            Guid.TryParse(uuid.GetString(), out var operationId) && candidates.TryGetValue(operationId, out var sale) &&
            row.TryGetProperty("id", out var orderId) && orderId.ValueKind == JsonValueKind.Number &&
            orderId.TryGetInt32(out id) && id == sale.Id &&
            row.TryGetProperty("session_id", out var session) && session.ValueKind == JsonValueKind.Array &&
            session.GetArrayLength() > 0 && session[0].ValueKind == JsonValueKind.Number &&
            session[0].TryGetInt32(out var sessionId) && sessionId == sale.SessionId;
    }
}
