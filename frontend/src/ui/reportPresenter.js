const emptyPeriod = { from: '', to: '' };
const hasDates = period => Boolean(period?.from || period?.to);

export function canClearReportFilters(state) {
  return state.status !== 'loading' && (hasDates(state.draft) || hasDates(state.period));
}

export function reportPeriodLabel(period) {
  const formatDate = date => date.split('-').reverse().join('/');
  if (period.from && period.to) return 'Del ' + formatDate(period.from) + ' al ' + formatDate(period.to);
  if (period.from) return 'Desde el ' + formatDate(period.from);
  if (period.to) return 'Hasta el ' + formatDate(period.to);
  return 'Todos los registros';
}

export function createReportPresenter(useCases) {
  let state = { draft: emptyPeriod, period: emptyPeriod, report: null, status: 'idle', error: '', validation: '' };
  let generation = 0;
  const listeners = new Set();
  const patch = values => {
    state = { ...state, ...values };
    listeners.forEach(listener => listener());
  };

  async function load(period) {
    if (state.status === 'loading') return;
    const request = ++generation;
    patch({ period, report: null, status: 'loading', error: '', validation: '' });
    try {
      const report = await useCases.getSalesReport({
        from: period.from ? new Date(period.from).toISOString() : undefined,
        to: period.to ? new Date(period.to + 'T23:59:59').toISOString() : undefined,
      });
      if (request === generation) patch({ report, status: 'ready' });
    } catch (error) {
      if (request === generation) patch({
        status: 'error',
        error: error?.status === 401 ? 'Su sesión expiró. Inicie sesión nuevamente.'
          : error?.status === 403 ? 'Su cuenta no tiene acceso al reporte de ventas.'
            : 'No se pudo cargar el reporte. Revise la conexión o intente otro período.',
      });
    }
  }

  return {
    read: () => state,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    start() {
      if (state.status === 'idle') return load(emptyPeriod);
    },
    dispose() {
      generation += 1;
      if (state.status === 'loading') patch({ status: 'idle' });
    },
    edit(field, value) {
      if (state.status !== 'loading') patch({ draft: { ...state.draft, [field]: value }, validation: '' });
    },
    consult() {
      const { from, to } = state.draft;
      if (from && to && from > to) {
        patch({ validation: 'La fecha Desde debe ser anterior o igual a la fecha Hasta.' });
        return;
      }
      return load(state.draft);
    },
    clear() {
      if (!canClearReportFilters(state)) return;
      patch({ draft: emptyPeriod, validation: '' });
      return load(emptyPeriod);
    },
    retry() {
      if (state.status === 'error') return load(state.period);
    },
  };
}
