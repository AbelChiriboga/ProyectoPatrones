using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.UnitTests.Domain;

/// <summary>RN-09: número de productos distintos par y total mayor a 200 → "Regla cumplida" (venta bloqueada).</summary>
public sealed class EvenItemsOverAmountRuleTests
{
    private static SaleRuleContext Sale(decimal total, params (int ProductId, int Quantity)[] lines) => new(lines, total);

    [Theory]
    [InlineData(240.00)]   // 2 productos distintos y > 200
    [InlineData(200.01)]   // apenas sobre el umbral
    public void Even_distinct_products_over_200_block_the_sale(decimal total)
    {
        Assert.True(new EvenItemsOverAmountRule().IsSatisfiedBy(Sale(total, (1, 4), (2, 1))));
    }

    [Fact]
    public void Four_distinct_products_with_odd_total_units_block_the_sale()
    {
        // 4 productos distintos (par), 11+17+44+25 = 97 unidades (impar), total 232.01 > 200.
        Assert.True(new EvenItemsOverAmountRule().IsSatisfiedBy(
            Sale(232.01m, (3, 11), (4, 17), (5, 44), (6, 25))));
    }

    [Theory]
    [InlineData(360.00)]   // 1 producto, aunque tenga unidades pares
    [InlineData(232.88)]   // 1 producto con 54 unidades
    public void Single_product_over_200_is_not_blocked_even_with_even_units(decimal total)
    {
        Assert.False(new EvenItemsOverAmountRule().IsSatisfiedBy(Sale(total, (1, 54))));
    }

    [Fact]
    public void Odd_distinct_products_or_amount_not_over_200_are_not_blocked()
    {
        var rule = new EvenItemsOverAmountRule();
        Assert.False(rule.IsSatisfiedBy(Sale(250m, (1, 2), (2, 2), (3, 2)))); // 3 productos (impar)
        Assert.False(rule.IsSatisfiedBy(Sale(200.00m, (1, 1), (2, 1))));        // igual a 200 (no mayor)
        Assert.False(rule.IsSatisfiedBy(Sale(150.00m, (1, 1), (2, 1))));        // menor a 200
    }

    [Fact]
    public void Units_mode_remains_configurable_when_explicitly_requested()
    {
        var rule = new EvenItemsOverAmountRule(200m, ItemCountMode.Units);
        Assert.True(rule.IsSatisfiedBy(Sale(250m, (1, 1), (2, 1))));
        Assert.False(rule.IsSatisfiedBy(Sale(250m, (1, 2), (2, 1))));
    }

    [Fact]
    public void Threshold_is_configurable()
    {
        Assert.True(new EvenItemsOverAmountRule(50m).IsSatisfiedBy(Sale(60m, (1, 1), (2, 1))));
        Assert.False(new EvenItemsOverAmountRule(500m).IsSatisfiedBy(Sale(400m, (1, 1), (2, 1))));
    }

    [Fact]
    public void Violation_is_a_domain_exception_with_the_exact_message()
    {
        var error = Assert.Throws<SaleRuleViolationException>(() =>
            SaleRules.EnsureNoneSatisfied([new EvenItemsOverAmountRule()], Sale(240m, (1, 1), (2, 1))));

        Assert.IsAssignableFrom<DomainException>(error);
        Assert.Equal("Regla cumplida", error.Message);
        Assert.Equal("sale.rule_matched", error.Code);
    }
}
