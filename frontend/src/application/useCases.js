import { parseCatalogSearch } from './catalogSearch.js';
import { parseHistorySearch } from './historyQuery.js';

// Casos de uso del frontend. Dependen de dos puertos que se inyectan desde fuera:
//
//   api     -> { login({username, password}), searchProducts(term), listDiscounts(), previewSale({lines, discountCode}) }
//   session -> { read(), save(token, username), clear() }
//
// No importan React ni fetch (RNF-02): se pueden probar con dobles y cambiar de framework sin tocarlos.

export class UseCaseError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'UseCaseError';
    this.code = code;
  }
}

const EMPTY_PREVIEW = Object.freeze({ lines: [], subtotal: 0, discountCode: 'none', discount: 0, total: 0 });

export const SALE_RULE_CODE = 'sale.rule_matched';

export function createUseCases({ api, session, pending }) {
  async function sendSale(owner, request) {
    try {
      const result = await api.registerSale(request);
      if (result.status === 'confirmed') pending.clear(owner);
      return result;
    } catch (error) {
      // RN-09: se conserva la operación (mismo identificador) hasta que un administrador la desbloquee en Odoo.
      if (error.code === SALE_RULE_CODE) pending.save(owner, { ...request, blocked: true });
      // Only a definitive pre-send validation allows correcting the cart with a fresh identity.
      // Aprobación ya usada: la venta pudo registrarse; queda como operación pendiente de consulta.
      else if (error.code === 'sale.approval_used') pending.save(owner, request);
      else if ([400, 401, 403, 404, 422].includes(error.status) || error.code === 'sale.total_changed') pending.clear(owner);
      throw error;
    }
  }

  return {
    activeSession: () => api.activeSession(),
    quoteSale: (sale) => api.quoteSale(sale),
    pendingSale: () => pending?.read(session.read()?.username),
    async confirmSale(sale, paymentMethodId, expectedTotal) {
      const owner = session.read()?.username;
      if (pending.read(owner)) throw new UseCaseError('sale.pending', 'Consulte primero la operación pendiente.');
      const request = { operationId: pending.newId(), sale, paymentMethodId, expectedTotal };
      pending.save(owner, request);
      return sendSale(owner, request);
    },
    // RN-09: venta bloqueada ("Regla cumplida") pendiente de aprobación en Odoo. Se reintenta la MISMA operación.
    async retryBlockedSale() {
      const owner = session.read()?.username;
      const stored = pending.read(owner);
      if (!stored?.blocked) throw new UseCaseError('sale.no_blocked', 'No hay una venta bloqueada para reintentar.');
      const { blocked: _blocked, ...request } = stored;
      return sendSale(owner, request);
    },
    discardBlockedSale() {
      const owner = session.read()?.username;
      if (pending.read(owner)?.blocked) pending.clear(owner);
    },
    async reconcileSale() {
      const owner = session.read()?.username;
      const request = pending.read(owner);
      if (!request) throw new UseCaseError('sale.no_pending', 'No hay operación pendiente.');
      const result = await api.saleOperation(request.operationId);
      if (result.status === 'confirmed') pending.clear(owner);
      return result;
    },
    salesHistoryPage({ search = '', beforeId = 0, limit = 20 } = {}) {
      const term = parseHistorySearch(search);
      if (!Number.isInteger(beforeId) || beforeId < 0 || !Number.isInteger(limit) || limit < 1 || limit > 100)
        throw new UseCaseError('history.pagination', 'Paginación inválida.');
      return api.salesHistoryPage({ search: term, beforeId, limit });
    },
    salesHistory: (beforeId) => api.salesHistory(beforeId),
    saleDetail: (id) => api.saleDetail(id),
    currentUser() {
      return session.read()?.username ?? null;
    },

    currentRole() {
      return session.read()?.role ?? 'Cashier';
    },

    getSalesReport({ from, to } = {}) {
      return api.salesReport({ from, to });
    },

    async login(username, password) {
      if (!username?.trim() || !password) {
        throw new UseCaseError('auth.credentials_required', 'Ingrese usuario y contraseña.');
      }
      const result = await api.login({ username: username.trim(), password });
      session.save(result.token, result.username, result.role ?? 'Cashier');
      return result.username;
    },

    logout() {
      session.clear();
    },

    searchProducts(term) {
      return api.searchProducts(parseCatalogSearch(term ?? ''));
    },

    listDiscounts() {
      return api.listDiscounts();
    },

    // Operaciones del carrito (RF-03 a RF-05): las reglas viven en el dominio (Cart).
    addToCart(cart, product, quantity = 1) {
      return cart.addProduct(product, quantity);
    },

    changeQuantity(cart, productId, quantity) {
      return cart.changeQuantity(productId, quantity);
    },

    removeFromCart(cart, productId) {
      return cart.removeProduct(productId);
    },

    // Total provisional (P07/P08): la API calcula con los precios de Odoo y aplica solo descuentos autorizados.
    async previewSale(cart, discountCode) {
      if (cart.isEmpty) {
        return EMPTY_PREVIEW;
      }
      const code = discountCode && discountCode !== 'none' ? discountCode : null;
      return api.previewSale({ lines: cart.toRequestLines(), discountCode: code });
    },
  };
}
