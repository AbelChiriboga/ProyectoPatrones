using Microsoft.Extensions.Options;
using Pos.Application.Catalog;
using Pos.Application.Common;
using Pos.Application.Sales;
using Pos.Application.Sessions;
using Pos.Domain.Catalog;
using Pos.Domain.Discounts;
using Pos.Domain.Sales;
using Pos.Domain.Sessions;
using Pos.Infrastructure.Sales;

namespace Pos.UnitTests.Application;

/// <summary>
/// RN-09 en los casos de uso: preview y cotización solo avisan; al registrar, la venta se bloquea en Odoo
/// hasta que un administrador la desbloquea, y nunca se envía sin aprobación (fail closed).
/// </summary>
public sealed class SaleRuleWorkflowTests
{
    private sealed class Catalog(decimal price = 120m) : IProductCatalog
    {
        public Task<IReadOnlyList<Product>> SearchAsync(string? term, int limit, CancellationToken ct) => Task.FromResult<IReadOnlyList<Product>>([]);
        public Task<IReadOnlyList<Product>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Product>>([new Product(1, "P1", "Mesa", price, [1], null), new Product(2, "P2", "Silla", 45.5m, [1], null)]);
    }

    private sealed class Sessions : IPosSessionGateway
    {
        public Task<PosSession?> FindActiveAsync(CancellationToken ct) =>
            Task.FromResult<PosSession?>(new PosSession(1, "POS/1", PosSessionState.Opened, 1, "USD", [1]));
    }

    /// <summary>Odoo simulado: la cotización suma un 15 % de impuestos; la venta enviada queda confirmada.</summary>
    private sealed class Gateway : ISaleGateway
    {
        public List<Guid> Sent { get; } = [];
        private CheckoutDto? _last;

        public Task<CheckoutDto> QuoteAsync(SalePreviewDto preview, int sessionId, CancellationToken ct) =>
            Task.FromResult(new CheckoutDto(sessionId, "USD", Math.Round(preview.Total * 1.15m, 2),
                preview.Lines.Select(l => new CheckoutLine(l.ProductId, l.Quantity, l.UnitPrice, 0m, l.Subtotal, 0m, [1])).ToArray(),
                [new PaymentMethodDto(1, "Efectivo")]));

        public Task SendAsync(Guid uuid, CheckoutDto quote, int methodId, CancellationToken ct)
        {
            Sent.Add(uuid);
            _last = quote;
            return Task.CompletedTask;
        }

        public Task<SaleDetail?> FindAsync(Guid uuid, CancellationToken ct) =>
            Task.FromResult(_last is null || !Sent.Contains(uuid) ? null : new SaleDetail(
                7, uuid, "Shop/0007", "paid", "USD", _last.Total, 0m, _last.Total, 1, _last.Lines, [new PaymentMethodDto(1, "Efectivo")]));

        public Task<SaleDetail?> DetailAsync(int id, CancellationToken ct) => Task.FromResult<SaleDetail?>(null);
        public Task<IReadOnlyList<SaleDetail>> HistoryAsync(int beforeId, int limit, CancellationToken ct) => Task.FromResult<IReadOnlyList<SaleDetail>>([]);
    }

    private sealed class Store : ISaleOperationStore
    {
        private readonly Dictionary<Guid, SaleOperation> _ops = [];
        private readonly Dictionary<Guid, OperationResult> _results = [];
        public bool TryCreate(SaleOperation operation) => _ops.TryAdd(operation.Id, operation);
        public SaleOperation? Read(Guid id) => _ops.GetValueOrDefault(id);
        public OperationResult? Result(Guid id) => _results.GetValueOrDefault(id);
        public void Confirm(OperationResult result) => _results[result.OperationId] = result;
    }

    /// <summary>Addon pos_sale_approval simulado.</summary>
    private sealed class Approvals : ISaleApprovalGateway
    {
        public Dictionary<Guid, SaleBlock> Blocks { get; } = [];
        public List<SaleBlockRequest> Created { get; } = [];
        public List<int> Used { get; } = [];
        public Exception? Failure { get; set; }

        public Task<SaleBlock?> FindAsync(Guid operationId, CancellationToken ct) =>
            Failure is not null ? throw Failure : Task.FromResult(Blocks.GetValueOrDefault(operationId));

        public Task<SaleBlock> CreateAsync(SaleBlockRequest request, CancellationToken ct)
        {
            if (Failure is not null) throw Failure;
            Created.Add(request);
            return Task.FromResult(Blocks[request.OperationId] = new SaleBlock(Blocks.Count + 1, request.OperationId, SaleApprovalState.Blocked));
        }

        public Task MarkUsedAsync(int blockId, CancellationToken ct)
        {
            Used.Add(blockId);
            var key = Blocks.Single(b => b.Value.Id == blockId).Key;
            Blocks[key] = Blocks[key] with { State = SaleApprovalState.Used };
            return Task.CompletedTask;
        }

        public void Approve(Guid operationId) => Blocks[operationId] = Blocks[operationId] with { State = SaleApprovalState.Approved };
    }

    private static readonly ISaleRule[] Rule = [new EvenItemsOverAmountRule()];
    private readonly Gateway _gateway = new();
    private readonly Store _store = new();
    private readonly Approvals _approvals = new();

    private static PreviewSaleUseCase Preview(IEnumerable<ISaleRule>? rules = null, decimal price = 120m) =>
        new(new Catalog(price), new DiscountPolicyRegistry([new NoDiscountPolicy()]), rules ?? Rule);

    private SaleWorkflow Workflow(ISaleApprovalGateway? approvals = null, decimal price = 120m) =>
        new(Preview(price: price), new Sessions(), _gateway, _store, Rule, approvals ?? _approvals);

    // 2 productos distintos (2 × 120 + 45.5 = 285.5 sin impuestos → 328.32 con impuestos; 3 unidades impares) → cumple la regla.
    private static RegisterSaleRequest TwoProductsOrder(Guid? id = null) =>
        new(id ?? Guid.NewGuid(), new CheckoutRequest(1, [new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none"), 1, 328.32m);

    [Fact]
    public async Task Preview_only_warns_with_the_exact_message()
    {
        var preview = await Preview().ExecuteAsync([new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none", CancellationToken.None);

        Assert.Equal(285.5m, preview.Total);
        Assert.Equal("Regla cumplida", preview.RuleMessage);
    }

    [Fact]
    public async Task Single_product_over_200_even_with_even_units_has_no_warning()
    {
        var preview = await Preview().ExecuteAsync([new SaleLineRequest(1, 2)], "none", CancellationToken.None);
        Assert.Null(preview.RuleMessage);
    }

    [Fact]
    public async Task Quote_warns_using_the_final_total_with_taxes_and_creates_no_block()
    {
        // Sin impuestos 2 × 70 + 45.5 = 185.5 (preview sin aviso); con impuestos 213.32 > 200 → aviso en la cotización.
        var quote = await Workflow(price: 70m).QuoteAsync(
            new CheckoutRequest(1, [new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none"), CancellationToken.None);

        Assert.Equal(213.32m, quote.Total);
        Assert.Equal("Regla cumplida", quote.RuleMessage);
        Assert.Empty(_approvals.Created);
    }

    [Fact]
    public async Task First_register_creates_the_block_in_odoo_and_never_sends_the_sale()
    {
        var request = TwoProductsOrder();

        var error = await Assert.ThrowsAsync<SaleBlockedException>(() => Workflow().RegisterAsync("cajero1", request, CancellationToken.None));

        Assert.Equal("Regla cumplida", error.Message);
        Assert.Equal(request.OperationId, error.OperationId);
        Assert.Equal(SaleApprovalState.Blocked, error.State);
        var created = Assert.Single(_approvals.Created);
        Assert.Equal(("cajero1", 2, 328.32m, "USD"), (created.Cashier, created.Units, created.Total, created.Currency));
        Assert.Equal([new SaleBlockLine(1, 2, 120m), new SaleBlockLine(2, 1, 45.5m)], created.Lines);
        Assert.Empty(_gateway.Sent);
        Assert.Null(_store.Read(request.OperationId));
    }

    [Fact]
    public async Task Retrying_while_still_blocked_keeps_it_blocked_without_duplicating()
    {
        var request = TwoProductsOrder();
        await Assert.ThrowsAsync<SaleBlockedException>(() => Workflow().RegisterAsync("cajero1", request, CancellationToken.None));

        await Assert.ThrowsAsync<SaleBlockedException>(() => Workflow().RegisterAsync("cajero1", request, CancellationToken.None));

        Assert.Single(_approvals.Created);
        Assert.Empty(_gateway.Sent);
    }

    [Fact]
    public async Task After_admin_approval_the_same_operation_is_registered_and_marked_used()
    {
        var request = TwoProductsOrder();
        await Assert.ThrowsAsync<SaleBlockedException>(() => Workflow().RegisterAsync("cajero1", request, CancellationToken.None));
        _approvals.Approve(request.OperationId);

        var result = await Workflow().RegisterAsync("cajero1", request, CancellationToken.None);

        Assert.Equal("confirmed", result.Status);
        Assert.Equal([request.OperationId], _gateway.Sent);
        Assert.Equal(SaleApprovalState.Used, _approvals.Blocks[request.OperationId].State);

        // Reintento idempotente: el diario local responde sin volver a enviar ni consultar la aprobación.
        Assert.Equal("confirmed", (await Workflow().RegisterAsync("cajero1", request, CancellationToken.None)).Status);
        Assert.Single(_gateway.Sent);
    }

    [Fact]
    public async Task An_already_used_approval_cannot_register_a_new_sale()
    {
        var request = TwoProductsOrder();
        _approvals.Blocks[request.OperationId] = new SaleBlock(9, request.OperationId, SaleApprovalState.Used);

        var error = await Assert.ThrowsAsync<SaleConflictException>(() => Workflow().RegisterAsync("cajero1", request, CancellationToken.None));

        Assert.Equal("sale.approval_used", error.Code);
        Assert.Empty(_gateway.Sent);
    }

    [Fact]
    public async Task If_odoo_cannot_record_the_block_the_sale_is_not_registered()
    {
        _approvals.Failure = new IntegrationException(IntegrationFailureKind.Unavailable, "Odoo caído");

        await Assert.ThrowsAsync<IntegrationException>(() => Workflow().RegisterAsync("cajero1", TwoProductsOrder(), CancellationToken.None));

        Assert.Empty(_gateway.Sent);
    }

    [Fact]
    public async Task Without_an_approval_gateway_the_sale_is_blocked()
    {
        var workflow = new SaleWorkflow(Preview(), new Sessions(), _gateway, _store, Rule);

        await Assert.ThrowsAsync<SaleBlockedException>(() => workflow.RegisterAsync("cajero1", TwoProductsOrder(), CancellationToken.None));
        Assert.Empty(_gateway.Sent);
    }

    [Fact]
    public async Task Sales_that_do_not_match_the_rule_never_touch_the_approval_gateway()
    {
        // 1 producto distinto aunque tenga 2 unidades pares: 2 × 120 = 240 → 276 con impuestos.
        var request = new RegisterSaleRequest(Guid.NewGuid(),
            new CheckoutRequest(1, [new SaleLineRequest(1, 2)], "none"), 1, 276m);
        _approvals.Failure = new InvalidOperationException("no debe consultarse");

        Assert.Equal("confirmed", (await Workflow().RegisterAsync("cajero1", request, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Disabled_configured_rule_does_not_warn()
    {
        var disabled = new ConfiguredEvenItemsOverAmountRule(Options.Create(new EvenItemsOverAmountOptions { Enabled = false }));
        Assert.Null((await Preview([disabled]).ExecuteAsync([new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none", CancellationToken.None)).RuleMessage);

        var higher = new ConfiguredEvenItemsOverAmountRule(Options.Create(new EvenItemsOverAmountOptions { Threshold = 300m }));
        Assert.Null((await Preview([higher]).ExecuteAsync([new SaleLineRequest(1, 2), new SaleLineRequest(2, 1)], "none", CancellationToken.None)).RuleMessage);
    }
}
