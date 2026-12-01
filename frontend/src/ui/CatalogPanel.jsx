import { useRef } from 'react';
import { focusedSearchMatch } from './catalogPresenter.js';

const price = value => new Intl.NumberFormat('es-EC', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value);
export default function CatalogPanel({ state, onSearch, onRetry, onAdd }) {
  const composing = useRef(false);
  const searchInput = useRef(null);
  const ready = state.status === 'ready';

  const clear = () => { onSearch(''); searchInput.current?.focus(); };
  const handleKeyDown = e => {
    if (e.key === 'Escape') {
      e.preventDefault();
      clear();
    } else if (e.key === 'Enter' && !e.repeat && !composing.current && !e.nativeEvent?.isComposing) {
      const product = focusedSearchMatch(state);
      if (product) {
        e.preventDefault();
        onAdd(product);
        if (product.code?.toLowerCase() === state.searchedTerm.toLowerCase()) clear();
      }
    }
  };

  return <section className="card catalog-panel" aria-labelledby="catalog-title">
    <div className="panel-heading"><div><p className="eyebrow">Elige los productos</p><h2 id="catalog-title">Catálogo</h2></div></div>
    <label className="input-label" htmlFor="product-search">Buscar producto</label>
    <div className="search-controls">
      <input ref={searchInput} id="product-search" className="search-input" type="search" aria-label="Buscar productos"
        placeholder="Nombre, código o código de barras" value={state.term}
        aria-invalid={!!state.inputError} aria-describedby={`search-help${state.inputError ? ' search-error' : ''}`}
        onCompositionStart={() => { composing.current = true; }}
        onCompositionEnd={e => { composing.current = false; onSearch(e.currentTarget.value); }}
        onChange={e => { if (!composing.current && !e.nativeEvent.isComposing) onSearch(e.target.value); }}
        onKeyDown={handleKeyDown} />
      {(state.term || state.inputError) && <button type="button" className="secondary" onClick={clear}>Limpiar búsqueda de productos</button>}
    </div>
    <p className="hint" id="search-help">Hasta 100 caracteres. Enter agrega una coincidencia exacta o un único resultado cuando termina la búsqueda.</p>
    {state.inputError && <p className="error field-error" role="alert" id="search-error">{state.inputError} Se conserva la búsqueda válida anterior.</p>}
    {(state.status === 'idle' || state.status === 'loading') && !state.inputError && <p className="empty-state" role="status">Consultando catálogo…</p>}
    {state.status === 'error' && <div className="notice notice-error" role="alert"><p>{state.networkError}</p><button className="secondary" onClick={onRetry}>Reintentar catálogo</button></div>}
    {ready && <>
      {state.networkError && <div className="notice notice-warning">
        <p role="status">{state.networkError}</p><button type="button" className="secondary" onClick={onRetry}>Reintentar catálogo</button>
      </div>}
      {state.inputError && <p className="hint">Resultados conservados de {state.searchedTerm ? `«${state.searchedTerm}»` : 'la consulta de catálogo'}.</p>}
      {!state.inputError && <p className="result-count" role="status">{state.products.length ? `${state.products.length} productos mostrados` : state.searchedTerm
        ? `No se encontraron productos para «${state.searchedTerm}».` : 'No hay productos disponibles en el catálogo.'}</p>}
      {state.products.length > 0 && <div className="catalog-results" role="region" aria-label="Resultados del catálogo" tabIndex={0}>
        <ul className="products">{state.products.map(product => <li key={product.id}>
          <div className="product-name"><strong>{product.name}</strong><span className="product-code">{product.code ?? 'Sin código'}</span></div>
          <span className="price" aria-label="Precio de catálogo">{price(product.unitPrice)}</span>
          <button type="button" onClick={() => onAdd(product)}>Agregar</button>
        </li>)}</ul>
      </div>}
    </>}
  </section>;
}
