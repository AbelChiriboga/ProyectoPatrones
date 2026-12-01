import { useEffect, useMemo, useSyncExternalStore } from 'react';
import { canClearReportFilters, createReportPresenter, reportPeriodLabel } from './reportPresenter.js';
import { displayAmount } from './salesViewModel.js';

function ReportBreakdown({ title, label, countLabel, currency, rows, note }) {
  return <section className="card">
    <h2>{title}</h2>
    <p className="hint">{rows.length} {rows.length === 1 ? 'fila' : 'filas'}</p>
    {note && <p className="hint">{note}</p>}
    {rows.length ? <div className="table-scroll" role="region" aria-label={title} tabIndex={0}>
      <table>
        <thead><tr><th scope="col">{label}</th><th scope="col" className="num">{countLabel}</th>
          <th scope="col" className="num">Total ({currency})</th></tr></thead>
        <tbody>{rows.map(row => <tr key={row.key}>
          <th scope="row">{row.name}</th><td className="num">{row.count}</td><td className="num">{displayAmount(row.total)}</td>
        </tr>)}</tbody>
      </table>
    </div> : <p className="muted">Sin datos para este desglose.</p>}
  </section>;
}

export function AdminReportView({ state, presenter, username, onLogout }) {
  const { draft, period, report, status, validation, error } = state;
  const loading = status === 'loading' || status === 'idle';
  const scope = reportPeriodLabel(period);
  const hasEdits = draft.from !== period.from || draft.to !== period.to;
  const invalid = Boolean(validation);
  const cashierRows = report?.byCashier ?? [];
  const unidentified = cashierRows.some(row => row.cashier === 'Sin empleado POS identificado');
  return <main className="admin-report">
    <header className="admin-report__header card">
      <div><h1>Reportes — Administrador</h1><p className="muted">Usuario: <strong>{username}</strong></p></div>
      <button type="button" onClick={onLogout} className="btn-logout">Cerrar sesión</button>
    </header>
    <form className="card admin-report__filters" aria-labelledby="report-filter-title" noValidate
      onSubmit={event => { event.preventDefault(); presenter.consult(); }}>
      <h2 id="report-filter-title">Filtrar por fecha</h2>
      <div className="admin-report__filter-row">
        <label>Desde
          <input type="date" value={draft.from} disabled={loading} aria-invalid={invalid}
            aria-describedby={invalid ? 'report-range-error' : undefined} onChange={event => presenter.edit('from', event.target.value)} />
        </label>
        <label>Hasta
          <input type="date" value={draft.to} disabled={loading} aria-invalid={invalid}
            aria-describedby={invalid ? 'report-range-error' : undefined} onChange={event => presenter.edit('to', event.target.value)} />
        </label>
        <div className="admin-report__actions">
          <button type="submit" disabled={loading}>Consultar</button>
          <button type="button" className="secondary" disabled={loading || !canClearReportFilters(state)}
            onClick={presenter.clear}>Limpiar filtros</button>
        </div>
      </div>
      {invalid && <p id="report-range-error" className="error" role="alert">{validation}</p>}
      {hasEdits && <p className="hint" role="status">Hay cambios de filtro sin aplicar.</p>}
    </form>

    {loading && <p className="card" role="status">Cargando reporte · {scope}…</p>}
    {status === 'error' && <div className="card notice notice-error">
      <div role="alert"><strong>Reporte no disponible · {scope}</strong><p>{error}</p></div>
      <button type="button" className="secondary" onClick={presenter.retry}>Reintentar reporte</button>
    </div>}
    {report && <>
      <section className="card" aria-labelledby="report-summary-title">
        <h2 id="report-summary-title">Resumen de ventas</h2>
        <p role="status">Alcance del resultado: <strong>{scope}</strong></p>
        {report.totalOrders === 0 && <p className="hint">No hay ventas para este alcance.</p>}
        <dl className="admin-report__kpi">
          <div><dt>Total de órdenes</dt><dd>{report.totalOrders}</dd></div>
          <div><dt>Ventas totales</dt><dd>{displayAmount(report.grandTotal, report.currency)}</dd></div>
        </dl>
      </section>
      <ReportBreakdown title="Desglose por caja" label="Caja" countLabel="Órdenes" currency={report.currency}
        rows={(report.byBox ?? []).map(row => ({ key: row.id, name: row.name, count: row.orderCount, total: row.total }))} />
      <ReportBreakdown title="Desglose por empleado POS" label="Empleado POS" countLabel="Órdenes" currency={report.currency}
        rows={cashierRows.map((row, index) => ({ key: index, name: row.cashier, count: row.orderCount, total: row.total }))}
        note={unidentified ? 'Odoo no identifica al empleado POS en esas órdenes.' : undefined} />
      <ReportBreakdown title="Desglose por método de pago" label="Método" countLabel="Transacciones" currency={report.currency}
        rows={(report.byPaymentMethod ?? []).map((row, index) => ({ key: index, name: row.method, count: row.count, total: row.total }))} />
    </>}
  </main>;
}

export default function AdminReportPage({ useCases, username, onLogout }) {
  const presenter = useMemo(() => createReportPresenter(useCases), [useCases]);
  const state = useSyncExternalStore(presenter.subscribe, presenter.read, presenter.read);
  useEffect(() => {
    let active = true;
    queueMicrotask(() => { if (active) presenter.start(); });
    return () => { active = false; presenter.dispose(); };
  }, [presenter]);
  return <AdminReportView state={state} presenter={presenter} username={username} onLogout={onLogout} />;
}
