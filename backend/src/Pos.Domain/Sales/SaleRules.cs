using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>Cómo se cuenta el "número de productos" de una venta.</summary>
public enum ItemCountMode
{
    /// <summary>Suma de unidades de todas las líneas (2 cafés + 1 galleta = 3).</summary>
    Units,
    /// <summary>Cantidad de productos distintos (2 cafés + 1 galleta = 2).</summary>
    DistinctProducts,
}

/// <summary>Datos de la venta que evalúan las reglas: cantidades por producto y total final.</summary>
public sealed record SaleRuleContext(IReadOnlyList<(int ProductId, int Quantity)> Lines, decimal Total)
{
    public int CountItems(ItemCountMode mode) => mode switch
    {
        ItemCountMode.DistinctProducts => Lines.Select(l => l.ProductId).Distinct().Count(),
        _ => Lines.Sum(l => l.Quantity),
    };
}

/// <summary>
/// Regla de negocio que bloquea una venta (patrón Specification): si <see cref="IsSatisfiedBy"/> es verdadero,
/// la venta no se puede cotizar ni registrar en Odoo.
/// </summary>
public interface ISaleRule
{
    string Code { get; }
    string Message { get; }
    bool IsSatisfiedBy(SaleRuleContext sale);
}

/// <summary>
/// RN-09: si el número de productos distintos agregados al detalle es par y el total de la venta es mayor que el umbral (200 USD),
/// la compra se bloquea con el mensaje "Regla cumplida". Umbral y forma de contar son configurables.
/// </summary>
public sealed class EvenItemsOverAmountRule(decimal threshold = 200m, ItemCountMode countMode = ItemCountMode.DistinctProducts) : ISaleRule
{
    public const string RuleCode = "sale.rule_matched";
    public const string RuleMessage = "Regla cumplida";

    public decimal Threshold { get; } = threshold;
    public ItemCountMode CountMode { get; } = countMode;
    public string Code => RuleCode;
    public string Message => RuleMessage;

    public bool IsSatisfiedBy(SaleRuleContext sale)
    {
        var items = sale.CountItems(CountMode);
        return items > 0 && items % 2 == 0 && sale.Total > Threshold;
    }
}

/// <summary>Una regla de negocio bloquea la venta (se traduce a HTTP 422 con su mensaje).</summary>
public sealed class SaleRuleViolationException(ISaleRule rule) : DomainException(rule.Code, rule.Message);

/// <summary>Evalúa todas las reglas registradas y lanza la primera que se cumpla.</summary>
public static class SaleRules
{
    public static void EnsureNoneSatisfied(IEnumerable<ISaleRule> rules, SaleRuleContext sale)
    {
        foreach (var rule in rules)
            if (rule.IsSatisfiedBy(sale))
                throw new SaleRuleViolationException(rule);
    }
}
