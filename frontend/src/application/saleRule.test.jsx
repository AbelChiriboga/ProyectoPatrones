import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { createUseCases } from './useCases.js';
import { createPendingSale } from '../infrastructure/pendingSale.js';
import { ApiError } from '../infrastructure/httpPosApi.js';
import { classifySaleOutcome, mapSaleFailureMessage } from '../ui/salesErrors.js';
import { createSalesPresenter } from '../ui/salesPresenter.js';
import { BlockedSaleNotice } from '../ui/SalesPanel.jsx';
import { RuleWarning } from '../ui/SalesViews.jsx';


// RN-09: número de unidades par y total > 200 → "Regla cumplida"; se desbloquea en Odoo y se reintenta la misma operación.
const ruleError = () => new ApiError(422, 'sale.rule_matched', 'Regla cumplida', { approvalStatus: 'blocked' });

function memoryStorage() {
  const data = new Map();
  return { getItem: k => data.get(k) ?? null, setItem: (k, v) => data.set(k, v), removeItem: k => data.delete(k) };
}

function setup(registerSale) {
  const api = { registerSale };
  const session = { read: () => ({ username: 'cajero1' }) };
  let n = 0;
  const pending = createPendingSale(memoryStorage(), () => `op-${++n}`);
  return { api, pending, useCases: createUseCases({ api, session, pending }) };
}

const sale = { sessionId: 1, lines: [{ productId: 1, quantity: 2 }], discountCode: 'none' };

describe('RN-09 Regla cumplida', () => {
  it('shows the exact message and treats it as a rejection', () => {
    expect(mapSaleFailureMessage(ruleError(), { hasPending: true })).toBe('Regla cumplida');
    expect(classifySaleOutcome(ruleError(), { hasPending: true })).toBe('rejected');
  });

  it('keeps the blocked operation and retries the SAME operationId', async () => {
    const registerSale = vi.fn()
      .mockRejectedValueOnce(ruleError())
      .mockRejectedValueOnce(ruleError())
      .mockResolvedValueOnce({ status: 'confirmed', sale: { reference: 'Shop/1' } });
    const { useCases, pending } = setup(registerSale);

    await expect(useCases.confirmSale(sale, 1, 276)).rejects.toMatchObject({ code: 'sale.rule_matched' });
    expect(pending.read('cajero1')).toMatchObject({ operationId: 'op-1', blocked: true });

    // Todavía bloqueada en Odoo: sigue pendiente.
    await expect(useCases.retryBlockedSale()).rejects.toMatchObject({ code: 'sale.rule_matched' });
    // Desbloqueada por el administrador: se registra la misma operación.
    await expect(useCases.retryBlockedSale()).resolves.toMatchObject({ status: 'confirmed' });

    expect(registerSale.mock.calls.map(([request]) => request.operationId)).toEqual(['op-1', 'op-1', 'op-1']);
    expect(registerSale.mock.calls[2][0]).not.toHaveProperty('blocked');
    expect(pending.read('cajero1')).toBeNull();
  });

  it('a new sale cannot start until the blocked one is retried or discarded', async () => {
    const { useCases, pending } = setup(vi.fn().mockRejectedValue(ruleError()));
    await expect(useCases.confirmSale(sale, 1, 276)).rejects.toBeTruthy();

    await expect(useCases.confirmSale(sale, 1, 276)).rejects.toMatchObject({ code: 'sale.pending' });
    useCases.discardBlockedSale();
    expect(pending.read('cajero1')).toBeNull();
  });

  it('presenter blocks charging and exposes retry for the blocked sale', async () => {
    const { useCases } = setup(vi.fn().mockRejectedValue(ruleError()));
    await useCases.confirmSale(sale, 1, 276).catch(() => {});
    // Al recargar la página, la venta bloqueada sigue guardada y se puede reintentar.
    const presenter = createSalesPresenter({ ...useCases, activeSession: vi.fn(), quoteSale: vi.fn() });
    await presenter.retryBlocked();

    const state = presenter.read();
    expect(state.error).toBe('Regla cumplida');
    expect(state.ruleBlocked).toBe(true);
    expect(state.pending.blocked).toBe(true);
    expect(await presenter.confirm()).toBe(false);

    expect(presenter.discardBlocked()).toBe(true);
    expect(presenter.read().pending).toBeNull();
  });

  it('renders the blocked notice with "Regla cumplida", Bloqueado state and the retry button', () => {
    const html = renderToStaticMarkup(<BlockedSaleNotice state={{ pending: { blocked: true }, busy: '' }} onRetry={() => {}} onDiscard={() => {}} />);
    expect(html).toContain('Regla cumplida');
    expect(html).toContain('Bloqueado');
    expect(html).toContain('Pendiente de aprobación en Odoo');
    expect(html).toContain('Reintentar cobro');
    expect(renderToStaticMarkup(<BlockedSaleNotice state={{ pending: null, busy: '' }} />)).toBe('');
  });

  it('warns in preview/quote when the API reports the rule', () => {
    expect(renderToStaticMarkup(<RuleWarning message="Regla cumplida" />)).toContain('Regla cumplida');
    expect(renderToStaticMarkup(<RuleWarning message={null} />)).toBe('');
  });
});
