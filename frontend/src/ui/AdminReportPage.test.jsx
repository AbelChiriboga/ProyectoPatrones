import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import AdminReportPage, { AdminReportView } from './AdminReportPage.jsx';
import { createReportPresenter } from './reportPresenter.js';

const globalReport = {
  totalOrders: 2,
  grandTotal: 12.42,
  currency: 'USD',
  byBox: [{ id: 1, name: 'Caja POS', orderCount: 2, total: 12.42 }],
  byCashier: [{ cashier: 'Sin empleado POS identificado', orderCount: 2, total: 12.42 }],
  byPaymentMethod: [{ method: 'Efectivo', count: 2, total: 12.42 }],
};
const emptyReport = { totalOrders: 0, grandTotal: 0, currency: 'USD', byBox: [], byCashier: [], byPaymentMethod: [] };
const globalQuery = { from: undefined, to: undefined };
const noop = () => {};
function setup() {
  const getSalesReport = vi.fn().mockResolvedValue(globalReport);
  const presenter = createReportPresenter({ getSalesReport });
  const render = () => renderToStaticMarkup(
    <AdminReportView state={presenter.read()} presenter={presenter} username="admin1" onLogout={noop} />
  );
  return { getSalesReport, presenter, render };
}

describe('AdminReportPage', () => {
  it('renders labeled date controls, Consultar, Limpiar filtros and logout', () => {
    const html = renderToStaticMarkup(
      <AdminReportPage useCases={{ getSalesReport: vi.fn() }} username="admin1" onLogout={noop} />
    );
    expect(html).toContain('Reportes — Administrador');
    expect(html).toContain('admin1');
    expect(html).toContain('Filtrar por fecha');
    expect(html).toContain('<label>Desde<input');
    expect(html).toContain('<label>Hasta<input');
    expect(html).toContain('Consultar</button>');
    expect(html).toContain('Limpiar filtros</button>');
    expect(html).toContain('Cerrar sesión');
  });

  it('loads the global result once and skips clearing if already clean', async () => {
    const { getSalesReport, presenter, render } = setup();
    await Promise.all([presenter.start(), presenter.start()]);
    await presenter.clear();
    expect(getSalesReport).toHaveBeenCalledExactlyOnceWith(globalQuery);
    const html = render();
    expect(html).toContain('Alcance del resultado: <strong>Todos los registros</strong>');
    expect(html).toContain('1 fila');
    expect(html).toContain('USD');
    expect(html).toContain('Odoo no identifica al empleado POS');
    expect(html).toContain('role="region" aria-label="Desglose por caja" tabindex="0"');
  });

  it('keeps the applied period distinct from edits and preserves date serialization', async () => {
    const { getSalesReport, presenter, render } = setup();
    await presenter.start();
    presenter.edit('from', '2026-11-01');
    presenter.edit('to', '2026-11-23');
    expect(render()).toContain('cambios de filtro sin aplicar');
    expect(render()).toContain('Todos los registros');
    expect(getSalesReport).toHaveBeenCalledTimes(1);
    await presenter.consult();
    expect(getSalesReport).toHaveBeenLastCalledWith({
      from: '2026-11-01T00:00:00.000Z',
      to: new Date('2026-11-23T23:59:59').toISOString(),
    });
    expect(render()).toContain('Del 01/11/2026 al 23/11/2026');
    expect(render()).not.toContain('sin aplicar');
  });

  it('rejects an inverted range without a request and clears validation with a single global request', async () => {
    const { getSalesReport, presenter, render } = setup();
    await presenter.start();
    presenter.edit('from', '2026-11-23');
    presenter.edit('to', '2026-11-01');
    await presenter.consult();
    expect(render()).toContain('role="alert"');
    expect(render()).toContain('aria-invalid="true"');
    expect(getSalesReport).toHaveBeenCalledTimes(1);
    await Promise.all([presenter.clear(), presenter.clear()]);
    expect(getSalesReport).toHaveBeenCalledTimes(2);
    expect(getSalesReport).toHaveBeenLastCalledWith(globalQuery);
    expect(presenter.read().draft).toEqual({ from: '', to: '' });
    expect(presenter.read().validation).toBe('');
    expect(render()).not.toContain('aria-invalid="true"');
  });

  it('returns to the general scope once when only a date was applied', async () => {
    const { getSalesReport, presenter, render } = setup();
    await presenter.start();
    presenter.edit('to', '2026-11-23');
    await presenter.consult();
    expect(getSalesReport).toHaveBeenLastCalledWith({
      from: undefined, to: new Date('2026-11-23T23:59:59').toISOString(),
    });
    expect(render()).toContain('Hasta el 23/11/2026');
    presenter.edit('to', '');
    await presenter.clear();
    expect(getSalesReport).toHaveBeenCalledTimes(3);
    expect(getSalesReport).toHaveBeenLastCalledWith(globalQuery);
    expect(render()).toContain('Alcance del resultado: <strong>Todos los registros</strong>');
  });

  it('hides old totals during loading and error, then retries the requested scope and renders an empty report', async () => {
    const { getSalesReport, presenter, render } = setup();
    await presenter.start();
    getSalesReport.mockRejectedValueOnce(new Error('internal exception')).mockResolvedValueOnce(emptyReport);
    presenter.edit('from', '2026-11-23');
    const failed = presenter.consult();
    expect(render()).toContain('Cargando reporte');
    expect(render()).not.toContain('Ventas totales');
    await failed;
    expect(render()).toContain('Reporte no disponible');
    expect(render()).toContain('Reintentar reporte');
    expect(render()).not.toContain('internal exception');
    expect(render()).not.toContain('Ventas totales');
    presenter.edit('from', '');
    await presenter.retry();
    expect(getSalesReport).toHaveBeenLastCalledWith({ from: '2026-11-23T00:00:00.000Z', to: undefined });
    expect(render()).toContain('Desde el 23/11/2026');
    expect(render()).toContain('No hay ventas para este alcance.');
    expect(render()).not.toContain('Reporte no disponible');
  });

  it('ignores an obsolete result after disposal and does not overlap active queries', async () => {
    const { getSalesReport, presenter } = setup();
    let resolve;
    getSalesReport.mockReturnValueOnce(new Promise(done => { resolve = done; })).mockResolvedValueOnce(emptyReport);
    const old = presenter.start();
    await presenter.consult();
    await presenter.clear();
    expect(getSalesReport).toHaveBeenCalledTimes(1);
    presenter.dispose();
    await presenter.start();
    resolve(globalReport);
    await old;
    expect(presenter.read().report).toBe(emptyReport);
  });
});
