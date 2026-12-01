using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pos.Application.Common;
using Pos.Application.Sessions;
using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.Application.Sales;

public sealed class SaleWorkflow(
    PreviewSaleUseCase preview,
    IPosSessionGateway sessions,
    ISaleGateway gateway,
    ISaleOperationStore store,
    IEnumerable<ISaleRule>? rules = null,
    ISaleApprovalGateway? approvals = null)
{
    private const int MaxQuantityPerLine = 100000;

    /// <summary>Cotización oficial; si una regla de bloqueo se cumple solo avisa (RuleMessage), sin crear registros.</summary>
    public async Task<CheckoutDto> QuoteAsync(CheckoutRequest request, CancellationToken ct)
    {
        var quote = await QuoteWithoutRulesAsync(request, ct);
        return MatchedRule(request, quote) is { } rule ? quote with { RuleMessage = rule.Message } : quote;
    }

    private async Task<CheckoutDto> QuoteWithoutRulesAsync(CheckoutRequest request, CancellationToken ct)
    {
        ValidateCheckoutLines(request.Lines);
        var session = await sessions.FindActiveAsync(ct) ?? throw new DomainException("session.none_open", "Abra una sesión POS.");
        session.EnsureAcceptsSales();
        if (session.Id != request.SessionId)
            throw new DomainException("session.changed", "La sesión seleccionada no está abierta.");

        var salePreview = await preview.ExecuteAsync(request.Lines, request.DiscountCode, ct);
        return await gateway.QuoteAsync(salePreview, session.Id, ct);
    }

    /// <summary>RN-09: se evalúa con el total final de la cotización (descuento e impuestos).</summary>
    private ISaleRule? MatchedRule(CheckoutRequest request, CheckoutDto quote) =>
        (rules ?? []).FirstOrDefault(r => r.IsSatisfiedBy(
            new SaleRuleContext(request.Lines.Select(l => (l.ProductId, l.Quantity)).ToList(), quote.Total)));

    /// <summary>
    /// Venta que cumple una regla: solo se registra si un administrador la desbloqueó en Odoo.
    /// Sin bloqueo previo lo crea (estado "blocked"); cualquier fallo con Odoo impide registrar (fail closed).
    /// </summary>
    private async Task<SaleBlock> EnsureApprovedAsync(ISaleRule rule, string owner, RegisterSaleRequest request, CheckoutDto quote, CancellationToken ct)
    {
        if (approvals is null)
            throw new SaleBlockedException(rule, request.OperationId, SaleApprovalState.Blocked);

        var block = await approvals.FindAsync(request.OperationId, ct);
        if (block is null)
        {
            var distinctProducts = request.Sale.Lines.Select(l => l.ProductId).Distinct().Count();
            var lines = quote.Lines.Select(l => new SaleBlockLine(l.ProductId, l.Quantity, l.UnitPrice)).ToList();
            await approvals.CreateAsync(new SaleBlockRequest(
                request.OperationId, owner, distinctProducts, quote.Total, quote.Currency, lines,
                $"{rule.Message}: {distinctProducts} productos en el detalle (par) y total mayor a 200"), ct);
            throw new SaleBlockedException(rule, request.OperationId, SaleApprovalState.Blocked);
        }

        return block.State switch
        {
            SaleApprovalState.Approved => block,
            SaleApprovalState.Used => throw new SaleConflictException(
                "La aprobación de esta venta ya fue utilizada; consulte la operación.", "sale.approval_used"),
            _ => throw new SaleBlockedException(rule, request.OperationId, SaleApprovalState.Blocked),
        };
    }

    public async Task<OperationResult> RegisterAsync(string owner, RegisterSaleRequest request, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.Sale is null || request.PaymentMethodId <= 0)
            throw new ValidationException("sale.invalid_request", "Operación, venta y método de pago requeridos.");

        var (canonical, fingerprint) = Canonicalize(request);
        if (store.Read(request.OperationId) is { } existing)
            return await ResolveExistingOperationAsync(owner, fingerprint, existing, ct);

        var quote = await QuoteWithoutRulesAsync(request.Sale, ct);
        if (!quote.Methods.Any(m => m.Id == request.PaymentMethodId))
            throw new DomainException("payment.invalid_method", "Seleccione efectivo habilitado en esta sesión.");
        if (quote.Total != request.ExpectedTotal)
            throw new SaleConflictException("El total cambió; vuelva a consultar la cotización.", "sale.total_changed");

        // RN-09: una venta que cumple la regla nunca llega a Odoo sin el desbloqueo de un administrador.
        var approval = MatchedRule(request.Sale, quote) is { } rule
            ? await EnsureApprovedAsync(rule, owner, request, quote, ct)
            : null;

        if (!store.TryCreate(new(request.OperationId, owner, fingerprint, canonical)))
        {
            var concurrent = store.Read(request.OperationId)
                ?? throw new SaleConflictException("No se pudo recuperar la operación concurrente.");
            return await ResolveExistingOperationAsync(owner, fingerprint, concurrent, ct);
        }

        // Durable claim precedes any network write. An abandoned claim is never sent again.
        OperationResult result;
        try
        {
            await gateway.SendAsync(request.OperationId, quote, request.PaymentMethodId, ct);
            result = await StatusAsync(owner, request.OperationId, ct);
        }
        catch (Exception e) when (e is IntegrationException or OperationCanceledException)
        {
            return new(request.OperationId, "uncertain");
        }

        // La aprobación se consume solo con la venta confirmada; si falla el marcado, el diario local
        // ya garantiza que esta operación no se vuelva a enviar.
        if (approval is not null && approvals is not null && result.Status == "confirmed")
        {
            try { await approvals.MarkUsedAsync(approval.Id, ct); }
            catch (IntegrationException) { }
        }
        return result;
    }

    public async Task<OperationResult> StatusAsync(string owner, Guid id, CancellationToken ct)
    {
        var op = store.Read(id);
        if (op is null || op.Owner != owner)
            throw new NotFoundException("operation.not_found", "Operación no encontrada.");
        if (store.Result(id) is { } saved)
            return saved;

        try
        {
            var sale = await gateway.FindAsync(id, ct);
            if (sale is not null && MatchesOperation(sale, id, op.Request))
            {
                var result = new OperationResult(id, "confirmed", sale);
                store.Confirm(result);
                return result;
            }
        }
        catch (IntegrationException)
        {
            // Keep uncertain state on transient read failure so the operator can reconcile safely.
        }

        return new(id, "uncertain");
    }

    public Task<IReadOnlyList<SaleDetail>> HistoryAsync(int beforeId, int limit, CancellationToken ct)
    {
        if (beforeId < 0 || limit is < 1 or > 100)
            throw new ValidationException("sales.pagination", "Paginación inválida.");
        return gateway.HistoryAsync(beforeId, limit, ct);
    }

    public async Task<SaleDetail> DetailAsync(int id, CancellationToken ct) =>
        id <= 0
            ? throw new ValidationException("sales.id", "Identificador inválido.")
            : await gateway.DetailAsync(id, ct) ?? throw new NotFoundException("sales.not_found", "Venta no encontrada.");

    private static void ValidateCheckoutLines(IReadOnlyList<SaleLineRequest>? lines)
    {
        if (lines is null || lines.Count == 0)
            throw new DomainException("sale.empty", "La venta debe contener productos.");

        var hasInvalidLine = lines.Any(l => l.ProductId <= 0 || l.Quantity <= 0 || l.Quantity > MaxQuantityPerLine);
        var exceedsProductTotal = lines.GroupBy(l => l.ProductId).Any(g => g.Sum(l => (long)l.Quantity) > MaxQuantityPerLine);
        if (hasInvalidLine || exceedsProductTotal)
            throw new ValidationException("sale.invalid_lines", "Productos o cantidades inválidos.");
    }

    private static (RegisterSaleRequest Canonical, string Fingerprint) Canonicalize(RegisterSaleRequest request)
    {
        var canonical = request with
        {
            Sale = request.Sale with
            {
                Lines = request.Sale.Lines?.OrderBy(l => l.ProductId).ThenBy(l => l.Quantity).ToArray()!,
                DiscountCode = request.Sale.DiscountCode?.Trim().ToLowerInvariant() ?? "none"
            }
        };
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical))));
        return (canonical, fingerprint);
    }

    private Task<OperationResult> ResolveExistingOperationAsync(
        string owner, string fingerprint, SaleOperation existing, CancellationToken ct)
    {
        if (existing.Owner != owner || existing.Fingerprint != fingerprint)
            throw new SaleConflictException("El identificador ya está vinculado a otra intención de venta.");
        return StatusAsync(owner, existing.Id, ct);
    }

    private static bool MatchesOperation(SaleDetail sale, Guid id, RegisterSaleRequest request)
    {
        if (sale.Uuid != id || sale.SessionId != request.Sale.SessionId ||
            sale.State is not ("paid" or "done") ||
            sale.Total != request.ExpectedTotal || sale.Paid != sale.Total ||
            sale.Methods.Count != 1 || sale.Methods[0].Id != request.PaymentMethodId ||
            sale.Lines.Count == 0)
            return false;

        var expectedLines = AggregateQuantities(request.Sale.Lines.Select(l => (l.ProductId, l.Quantity)));
        var actualLines = AggregateQuantities(sale.Lines.Select(l => (l.ProductId, l.Quantity)));
        return actualLines.SequenceEqual(expectedLines);
    }

    private static IEnumerable<(int ProductId, long Quantity)> AggregateQuantities(IEnumerable<(int ProductId, int Quantity)> lines) =>
        lines.GroupBy(l => l.ProductId)
             .Select(g => (g.Key, g.Sum(l => (long)l.Quantity)))
             .OrderBy(item => item.Key);
}
