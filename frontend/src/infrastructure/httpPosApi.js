// Adaptador HTTP del puerto "api": habla con la API .NET (nunca directamente con Odoo).

export class ApiError extends Error {
  constructor(status, code, message, details = {}) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    // Datos adicionales del ProblemDetails (p. ej. remainingAttempts en el login).
    this.remainingAttempts = Number.isInteger(details.remainingAttempts) ? details.remainingAttempts : null;
    this.locked = details.locked === true || status === 423;
  }
}

export function createHttpPosApi({ baseUrl, getToken, onUnauthorized, fetchFn = (...args) => fetch(...args) }) {
  async function request(path, { method = 'GET', body, authenticated = true } = {}) {
    const headers = { Accept: 'application/json' };
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    const token = getToken();
    if (authenticated && token) headers.Authorization = `Bearer ${token}`;

    let response;
    try {
      response = await fetchFn(`${baseUrl}${path}`, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
      });
    } catch {
      throw new ApiError(0, 'network.unavailable', 'No se pudo conectar con el servidor. Verifique que la API esté en ejecución.');
    }

    if (response.status === 401 && authenticated) {
      onUnauthorized?.();
      throw new ApiError(401, 'auth.session_expired', 'Su sesión expiró. Inicie sesión nuevamente.');
    }

    if (!response.ok) {
      // La API responde siempre con ProblemDetails: { detail, code }.
      const problem = await response.json().catch(() => ({}));
      throw new ApiError(response.status, problem.code ?? 'server.error', problem.detail ?? 'Ocurrió un error inesperado.', problem);
    }
    return response.json();
  }

  return {
    activeSession: () => request('/api/pos/sessions/active'),
    quoteSale: (sale) => request('/api/sales/quote', { method: 'POST', body: sale }),
    registerSale: (sale) => request('/api/sales', { method: 'POST', body: sale }),
    saleOperation: (id) => request(`/api/sales/operations/${encodeURIComponent(id)}`),
    salesHistoryPage: ({ search = '', beforeId = 0, limit = 20 } = {}) =>
      request(`/api/sales/history?search=${encodeURIComponent(search)}&beforeId=${beforeId}&limit=${limit}`),
    salesHistory: (beforeId = 0) => request(`/api/sales?beforeId=${beforeId}&limit=20`),
    saleDetail: (id) => request(`/api/sales/${encodeURIComponent(id)}`),
    login: (credentials) => request('/api/auth/login', { method: 'POST', body: credentials, authenticated: false }),
    searchProducts: (term) => request(`/api/products?search=${encodeURIComponent(term)}`),
    listDiscounts: () => request('/api/discounts'),
    previewSale: (sale) => request('/api/sales/preview', { method: 'POST', body: sale }),
    salesReport: ({ from, to } = {}) => {
      const params = new URLSearchParams();
      if (from) params.set('from', from);
      if (to) params.set('to', to);
      const qs = params.toString();
      return request(`/api/reports/sales${qs ? '?' + qs : ''}`);
    },
  };
}
