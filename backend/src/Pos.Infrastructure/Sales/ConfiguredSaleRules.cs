using Microsoft.Extensions.Options;
using Pos.Domain.Sales;

namespace Pos.Infrastructure.Sales;

/// <summary>Configuración de RN-09 (sección Sales:Rules:EvenItemsOverAmount).</summary>
public sealed class EvenItemsOverAmountOptions
{
    public const string SectionName = "Sales:Rules:EvenItemsOverAmount";

    public bool Enabled { get; set; } = true;
    public decimal Threshold { get; set; } = 200m;
    /// <summary>DistinctProducts = productos distintos en el detalle; Units = suma de unidades.</summary>
    public ItemCountMode CountMode { get; set; } = ItemCountMode.DistinctProducts;
}

/// <summary>
/// Adaptador de configuración: construye la regla de dominio <see cref="EvenItemsOverAmountRule"/> con el
/// umbral y modo configurados; si está deshabilitada, nunca bloquea.
/// </summary>
public sealed class ConfiguredEvenItemsOverAmountRule(IOptions<EvenItemsOverAmountOptions> options) : ISaleRule
{
    private readonly EvenItemsOverAmountOptions _options = options.Value;
    private readonly EvenItemsOverAmountRule _rule = new(options.Value.Threshold, options.Value.CountMode);

    public string Code => _rule.Code;
    public string Message => _rule.Message;

    public bool IsSatisfiedBy(SaleRuleContext sale) => _options.Enabled && _rule.IsSatisfiedBy(sale);
}
