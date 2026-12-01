import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Cart } from '../domain/cart.js';
import CatalogPanel from './CatalogPanel.jsx';
import PosPage from './PosPage.jsx';
import SalesPanel from './SalesPanel.jsx';
import { createCatalogPresenter } from './catalogPresenter.js';
import { createSalesPresenter } from './salesPresenter.js';
import { displayAmount } from './salesViewModel.js';

const products = Array.from({ length: 50 }, (_, index) => ({
  id: index + 1, name: 'Producto ' + (index + 1), code: 'D06-' + (index + 1), unitPrice: 2.75,
}));
const fullCart = () => products.slice(0, 4).reduce((cart, product) => cart.addProduct(product, 2), Cart.empty());
const checkoutAttributes = html => html.match(/<button\b([^>]*)>\s*Revisar y continuar a cobro/)?.[1] ?? null;

// Server rendering only: no browser, DOM emulator, HTTP requests or sales.
describe('week 3 is mounted in the POS', () => {
  it('includes the sale ticket and a separate guided checkout step', () => {
    const html = renderToStaticMarkup(<PosPage useCases={{ pendingSale: () => null }} username="operador" onLogout={() => {}} />);
    expect(html).toContain('Catálogo');
    expect(html).toContain('Carrito');
    expect(html).toContain('href="#cobro"');
    expect(html).toContain('Revisar y continuar a cobro');
    expect(checkoutAttributes(html)).toContain('disabled=""');
    expect(html).not.toContain('aria-label="Productos del carrito"');
    expect(html).not.toContain('Confirmar venta y efectivo');
    expect(html).toContain('href="#historial"');
    expect(html).not.toContain('Ver historial');
    expect(html).not.toContain('al registrar la venta (semana 3)');
  });

  it('makes reconciliation accessible for a pending operation after remount', () => {
    const html = renderToStaticMarkup(<PosPage initialView="operaciones" useCases={{ pendingSale: () => ({ operationId: 'pending-test' }) }} username="operador" onLogout={() => {}} />);
    expect(html).toContain('pending-test');
    expect(html).toContain('Consultar operación pendiente');
    expect(html).toContain('href="#historial"');
    expect(html).not.toContain('Ver historial');
  });

  it('keeps all 50 results in a named region and leaves search, clear and count outside', async () => {
    const searchProducts = vi.fn().mockResolvedValue(products);
    const catalog = createCatalogPresenter({ searchProducts });
    catalog.edit('D06');
    await catalog.load();
    const html = renderToStaticMarkup(<CatalogPanel state={catalog.read()} />);
    const results = html.indexOf('class="catalog-results"');
    expect(html).toContain('role="region" aria-label="Resultados del catálogo" tabindex="0"');
    for (const text of ['id="product-search"', 'Limpiar búsqueda de productos', '50 productos mostrados']) {
      expect(html.indexOf(text)).toBeGreaterThan(-1);
      expect(html.indexOf(text)).toBeLessThan(results);
    }
    expect(html.match(/>Agregar<\/button>/g)).toHaveLength(50);
    expect(html).toContain('D06-50');
    expect(searchProducts).toHaveBeenCalledExactlyOnceWith('D06');
    catalog.dispose();
  });

  it('puts one enabled checkout action before the lists and keeps the cart summary outside its list', () => {
    const cart = fullCart();
    const lines = cart.toRequestLines();
    const html = renderToStaticMarkup(<PosPage initialCart={cart} useCases={{ pendingSale: () => null }} username="operador" />);
    const toolbar = html.match(/<section[^>]*aria-label="Acciones de venta"[^>]*>.*?<\/section>/)?.[0];
    expect(toolbar).toContain('<dt>Subtotal provisional</dt><dd>' + displayAmount(cart.subtotal));
    expect(toolbar).toContain('aria-controls="sale-cart"');
    expect(toolbar).toContain('id="sale-actions"');
    expect(html).toContain('aria-controls="sale-actions"');
    expect(html).toContain('id="sale-cart"');
    expect(html).toContain('id="cart-title" tabindex="-1"');
    expect(html.indexOf('aria-label="Acciones de venta"')).toBeLessThan(html.indexOf('class="sale-columns"'));
    expect(html.match(/Revisar y continuar a cobro/g)).toHaveLength(1);
    expect(checkoutAttributes(html)).not.toContain('disabled');
    const cartLines = html.match(/<div class="cart-lines"[^>]*>.*?<\/ul><\/div>/)?.[0];
    expect(cartLines).toContain('role="region" aria-label="Productos del carrito" tabindex="0"');
    expect(cartLines.match(/aria-label="Quitar Producto \d"/g)).toHaveLength(4);
    expect(cartLines).not.toContain('discount-code');
    expect(cartLines).not.toContain('customer-select');
    expect(html).toContain('id="discount-code"');
    expect(html).toContain('id="customer-select"');
    expect(cart.toRequestLines()).toEqual(lines);
  });

  it('disables the action with a nonempty cart and keeps the pending operation notice linked', () => {
    const useCases = { pendingSale: () => ({ operationId: 'pending-test' }), confirmSale: vi.fn() };
    const html = renderToStaticMarkup(<PosPage initialCart={fullCart()} useCases={useCases} username="operador" />);
    expect(checkoutAttributes(html)).toContain('disabled=""');
    expect(checkoutAttributes(html)).toContain('aria-describedby="checkout-pending"');
    expect(html).toContain('id="checkout-pending"');
    expect(html).toContain('Consulta su resultado antes de cobrar otra vez');
    expect(useCases.confirmSale).not.toHaveBeenCalled();
  });

  it('disables the action while the sale presenter is busy and retains the provisional subtotal', async () => {
    const cart = fullCart();
    let finishQuote;
    const result = new Promise(resolve => { finishQuote = resolve; });
    const useCases = { pendingSale: () => null, activeSession: async () => ({ id: 1 }), quoteSale: () => result };
    const presenter = createSalesPresenter(useCases);
    presenter.setSale({ lines: cart.toRequestLines(), discountCode: 'none' });
    const quoting = presenter.quote();
    const html = renderToStaticMarkup(
      <SalesPanel cart={cart} provisionalSubtotal={30} useCases={useCases} presenter={presenter} discountCode="none" />
    );
    expect(checkoutAttributes(html)).toContain('disabled=""');
    expect(html).toContain('Consultando cotización');
    expect(html).toContain('<dt>Subtotal provisional</dt><dd>' + displayAmount(30));
    finishQuote({ methods: [] });
    await quoting;
  });
});
