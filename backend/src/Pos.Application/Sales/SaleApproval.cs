using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.Application.Sales;

/// <summary>Estado de una venta bloqueada por una regla de negocio (RN-09) en Odoo.</summary>
public enum SaleApprovalState
{
    /// <summary>Bloqueada: espera que un administrador la desbloquee en Odoo.</summary>
    Blocked,
    /// <summary>Desbloqueada en Odoo: la misma operación ya se puede registrar.</summary>
    Approved,
    /// <summary>La aprobación ya se usó para registrar la venta.</summary>
    Used,
}

public sealed record SaleBlock(int Id, Guid OperationId, SaleApprovalState State);

public sealed record SaleBlockLine(int ProductId, int Quantity, decimal UnitPrice);

/// <summary>Datos que se guardan en Odoo para que el administrador revise la venta bloqueada.</summary>
public sealed record SaleBlockRequest(
    Guid OperationId, string Cashier, int Units, decimal Total, string Currency,
    IReadOnlyList<SaleBlockLine> Lines, string RuleName);

/// <summary>Puerto de salida: registro de ventas bloqueadas y su desbloqueo (addon pos_sale_approval de Odoo).</summary>
public interface ISaleApprovalGateway
{
    Task<SaleBlock?> FindAsync(Guid operationId, CancellationToken ct);
    Task<SaleBlock> CreateAsync(SaleBlockRequest request, CancellationToken ct);
    Task MarkUsedAsync(int blockId, CancellationToken ct);
}

/// <summary>
/// La venta cumple una regla de bloqueo y no está desbloqueada (HTTP 422, detail "Regla cumplida").
/// Lleva el identificador de la operación para reintentar el mismo cobro cuando se apruebe en Odoo.
/// </summary>
public sealed class SaleBlockedException(ISaleRule rule, Guid operationId, SaleApprovalState state)
    : DomainException(rule.Code, rule.Message)
{
    public Guid OperationId { get; } = operationId;
    public SaleApprovalState State { get; } = state;
}
