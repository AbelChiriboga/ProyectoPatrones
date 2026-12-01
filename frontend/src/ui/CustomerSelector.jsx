import { useEffect, useRef, useState } from 'react';

export default function CustomerSelector({ search, selected, onSelect }) {
  const [term, setTerm] = useState('');
  const [result, setResult] = useState({ status: 'idle', items: [] });
  const [attempt, setAttempt] = useState(0);
  const input = useRef(null);
  const query = term.trim();
  const current = result.query === query ? result : { status: 'loading', items: [] };
  const valid = term.length <= 100 && !/[\p{C}\p{Zl}\p{Zp}]/u.test(term) && /[\p{L}\p{N}]/u.test(query);
  const searching = Boolean(search && valid && query.length >= 2);

  useEffect(() => {
    if (!searching) return;
    let cancelled = false;
    const timer = setTimeout(async () => {
      try {
        const items = await search(query);
        if (!cancelled) setResult({ query, status: 'ready', items });
      } catch {
        if (!cancelled) setResult({ query, status: 'error', items: [] });
      }
    }, 300);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [search, query, searching, attempt]);

  function clear() {
    setTerm('');
    setResult({ status: 'idle', items: [] });
    input.current?.focus();
  }
  function choose(customer) {
    onSelect(customer);
    clear();
  }

  return <div className="customer-selector">
    <label htmlFor="customer-select">Buscar cliente por nombre o referencia</label>
    <div className="search-controls">
      <input ref={input} id="customer-select" type="search" value={term} maxLength={100}
        aria-invalid={query.length >= 2 && !valid} aria-describedby="customer-help"
        onChange={event => {
          const value = event.target.value;
          if (value.trim() !== query) setResult({ status: 'idle', items: [] });
          setTerm(value);
        }} />
      {term && <button type="button" className="secondary" onClick={clear}>Limpiar búsqueda de clientes</button>}
    </div>
    <p className="hint" id="customer-help">Desde dos caracteres. La selección es de consulta y no se registra en la venta.</p>
    {selected && <button type="button" className="secondary" onClick={() => choose(null)}>Quitar selección de cliente</button>}
    {query.length >= 2 && !valid && <p role="alert">Use un nombre o referencia sin caracteres de control.</p>}
    {searching && current.status === 'loading' && <p role="status">Buscando clientes…</p>}
    {searching && current.status === 'error' && <div className="notice notice-error">
      <p role="alert">No se pudo consultar clientes. Revise la conexión e intente nuevamente.</p>
      <button type="button" className="secondary" onClick={() => {
        setResult({ status: 'idle', items: [] });
        setAttempt(value => value + 1);
      }}>Reintentar clientes</button>
    </div>}
    {searching && current.status === 'ready' && (current.items.length === 0
      ? <p role="status">Sin clientes coincidentes.</p>
      : <><p className="result-count" role="status">Clientes mostrados: {current.items.length}</p>
      <ul aria-label="Clientes encontrados">{current.items.map(customer => (
        <li key={customer.id}><button type="button" className="secondary" onClick={() => choose(customer)}>{customer.name}</button></li>
      ))}</ul></>)}
  </div>;
}
