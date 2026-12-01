# Matriz de Trazabilidad Integral (RF / RN / RNF / CA / P) — Entrega Final

> **Criterio de honestidad académica y técnica:**  
> Se auditan y distinguen explícitamente:
> - **306 pruebas automatizadas aprobadas al 100%** en esta sesión:
>   - **139 pruebas .NET** en Pos.UnitTests (111 unitarias de dominio/aplicación/infraestructura + 28 de contrato y E2E HTTP vía WebApplicationFactory).
>   - **156 pruebas React / Vitest** en frontend (14 archivos de suite cubriendo dominio, aplicación, componentes UI y flujo POS Odoo).
>   - **11 pruebas Python** en scripts (6 de precedencia y lanzador + 5 de verificación de red LAN).
> - **5 pruebas de integración real .NET omitidas** en Pos.IntegrationTests por requerir instancia Odoo 20 y API Key activa en servidor aislado.
> - **Evidencia histórica real P09** documentada en [semana3-p09.json](evidencias/semana3-p09.json).
> - **Defensa 05, 1M en ≤1 s**. Verificado en SQL PostgreSQL sintético para diez casos. Pendiente sobre HTTP con Odoo masivo y LAN. [Benchmark](BENCHMARK_1M.md)
> - **LAN multi-PC** comprobada manualmente por el usuario hasta una cotización en el POS estable. La prueba con Odoo masivo queda pendiente. [Guía LAN](GUIA_DESPLIEGUE_LAN.md)

### Requisitos del docente para la defensa del 24 de noviembre de 2026

| Criterio | Estado | Evidencia al cierre |
|---|---|---|
| Dos equipos físicos | Validación manual previa, alcance reducido | Desde una segunda PC se comprobó acceso a 5038/5173, login, catálogo y cotización. Defensa 06 repitió HTTP en loopback. |
| Datos precargados, 1 millón por tabla relevante | Parcial | 5 millones de filas conservadas en PostgreSQL sintético. Odoo estable tiene 4 productos y 2 órdenes pagadas. Piloto aislado con 200 clientes y 200 productos, sin transacciones POS. |
| Máximo 1 s en búsquedas y paginación | Parcial | Búsqueda por nombre/código de producto, listas vacías y páginas dentro del umbral en el POS estable. Cliente y código de barras positivos verificados por ORM en el piloto. Faltan esos casos por HTTP y la medición en Odoo masivo desde la LAN. |
| Reporte Admin de todas las cajas | Pendiente por HTTP real | Agregación Odoo cotejada en integración de lectura. Hay una sola caja real en esta instalación y no hay cuenta Admin configurada para validar el endpoint. Falta medir el reporte autorizado en Odoo masivo desde la LAN. |
| Autorización de ventas y operación histórica P09 | Parcial | HTTP 401 sin JWT y 403 de reporte para cajero. El dueño accede a historial, detalle y operación P09 en v1 y legacy. Falta una segunda cuenta Cashier para la prueba cruzada real. |

[Mediciones, método y comandos de repetición](BENCHMARK_1M.md#defensa-06--cierre-del-23-de-noviembre-de-2026).

---

## Defensa 08 · Usabilidad y revisión responsive

La ausencia de «Limpiar filtros» fue observada por el usuario y confirmada en código. El cierre anterior incluye [evidencia HTTP de Admin y del aislamiento de P09 en v1 y legacy](evidencias/defensa07_roles_20261123-205805.json), con 200 para el reporte Admin y 404 para detalle y operación de P09 consultados por el otro cajero. La LAN manual anterior llegó hasta cotización. Este bloque se verificó con Vitest, compilación y revisión estática.

| Heurística | Hallazgo y cambio | Archivos y verificación |
|---|---|---|
| H1 · Visibilidad del estado | El reporte omitía el alcance aplicado. Ahora presenta alcance, carga, vacío y error. Historial y clientes anuncian la cantidad visible. | `AdminReportPage.jsx`, `SalesViews.jsx` y `CustomerSelector.jsx`. Pruebas de alcance, carga, vacío y conteo de órdenes. |
| H2 · Lenguaje del operador | El aviso de red hablaba de sincronización. Ahora indica que se vuelve a consultar el resultado pendiente. El desglose explica la ausencia de empleado POS en Odoo. | `SalesPanel.jsx` y `AdminReportPage.jsx`. Pruebas de reconciliación y del reporte. |
| H3 · Control y libertad | Admin carecía de restablecimiento. «Limpiar filtros» vuelve al global con una consulta y se desactiva si ya está limpio. Productos, clientes y órdenes tienen limpieza explícita con retorno de foco al campo. | `reportPresenter.js`, `AdminReportPage.jsx`, `CatalogPanel.jsx`, `CustomerSelector.jsx` y `SalesViews.jsx`. Pruebas de restablecimiento y cursor. |
| H4 · Consistencia | Las tablas Admin carecían del contenedor de desplazamiento del historial. Ambas usan una región local con foco y acciones secundarias con el mismo estilo. | `styles.css`, `AdminReportPage.jsx` y `SalesViews.jsx`. Marcado automatizado. Distribución pendiente de revisión manual. |
| H5 · Prevención de errores | Un rango invertido podía salir a la API y Enter en catálogo podía usar una respuesta anterior. Se valida el rango localmente y Enter exige resultados vigentes. «Exacto» también se bloquea durante envío o resultado pendiente. | `reportPresenter.js`, `catalogPresenter.js`, `CatalogPanel.jsx` y `SalesPanel.jsx`. Pruebas de rango, respuestas tardías y bloqueo. Se conserva la confirmación al quitar una línea y antes de cobrar. |
| H6 · Reconocimiento | Limpiar texto y quitar la selección consultiva de cliente son acciones distintas. El reporte marca fechas editadas pendientes de aplicar. | `CustomerSelector.jsx` y `AdminReportPage.jsx`. Alcance probado con Vitest. Interacción y foco real pendientes. |
| H7 · Flexibilidad | Se conserva el debounce remoto y la paginación por cursor. Enter agrega una coincidencia exacta inequívoca o el único resultado tras finalizar la consulta. | `CatalogPanel.jsx`, `catalogPresenter.js` y `SalesViews.jsx`. Pruebas de selección, búsqueda remota y primera página. |
| H8 · Presentación | Las filas de acciones del carrito eran rígidas y el texto del cliente no podía partirse. Ahora se ajustan controles y etiquetas, y las tablas se desplazan dentro de su zona. | `styles.css`. Compilación y revisión estática. Los cuatro anchos quedan pendientes de revisión manual. |
| H9 · Recuperación | El reporte no tenía reintento dedicado y clientes solo sugería volver a buscar. Se puede reintentar el alcance fallido o la misma búsqueda. El login y el reporte muestran mensajes controlados. | `AdminReportPage.jsx`, `reportPresenter.js`, `CustomerSelector.jsx` y `LoginPage.jsx`. Pruebas de error y recuperación de reporte e historial. |
| H10 · Ayuda | La interacción por rol y la revisión responsive requerían pasos repetibles. Se añadieron abajo, junto con la condición para consultar una operación incierta. | Esta matriz y la [guía LAN](GUIA_DESPLIEGUE_LAN.md). Revisión manual pendiente. |

### Checklist manual por rol y tamaño

1. En cada ancho **360, 768, 1024 y 1440 px**, probar inicio de sesión y cierre por ambos roles. Recorrer la página con Tab y Shift+Tab. Verificar foco visible, texto legible, botones accesibles y ausencia de desplazamiento horizontal del documento. En Admin e Historial, desplazar horizontalmente dentro de cada área de tabla cuando sea necesario.
2. **Admin:** comprobar el reporte general, editar dos fechas y verificar que las cifras siguen identificadas como globales hasta pulsar «Consultar». Invertir las fechas y comprobar el error local. Consultar un rango sin ventas. Para probar el error de red, desconectar solo el cliente, consultar, reconectarlo y usar «Reintentar reporte». Pulsar «Limpiar filtros» y comprobar ambas fechas vacías, el alcance «Todos los registros» y el botón de limpieza desactivado. Revisar moneda, cajas y filas visibles.
3. **Cajero:** buscar productos por nombre y código. Probar código de barras y cliente por nombre o referencia si hay registros elegibles. Limpiar cada búsqueda y confirmar que conserva el carrito y la selección consultiva anterior. Probar «Quitar» y cancelar para verificar que conserva la línea. En historial, buscar una referencia, avanzar de página si hay resultados suficientes y limpiar para regresar a página 1. Abrir y cerrar un detalle con teclado.
4. **Cobro y pendientes:** cotizar el carrito, usar «Exacto» y un billete para revisar el vuelto informativo. Evitar la confirmación o Enter en el campo de efectivo durante este ensayo. En «Operaciones pendientes», comprobar el estado vacío o consultar únicamente una operación incierta ya existente y autorizada. Usar las pruebas automatizadas para el escenario incierto cuando no haya una operación existente.
5. A **360 px**, comprobar columnas, filtros y acciones apilados. A **768 px**, comprobar catálogo y carrito apilados y controles utilizables. A **1024 y 1440 px**, comprobar que catálogo, carrito y los dos paneles de cobro aprovechan sus columnas y que el contenido largo sigue completo.

**Automatización del bloque:** 166 pruebas frontend aprobadas en 14 archivos, build Vite y `git diff --check` correctos. Las pruebas .NET e integraciones de Odoo corresponden a bloques anteriores. La revisión visual, las coincidencias positivas HTTP de clientes y códigos de barras y Odoo masivo por HTTP en ≤1 s continúan pendientes.

## Defensa 10 · Ergonomía de Venta

La cuadrícula ya alineaba catálogo y carrito arriba en escritorio. La lista sin límite visual prolongaba la página y la acción de cobro estaba después de ambas tarjetas. En anchos de hasta 860 px las tarjetas se apilaban. La consulta remota del catálogo entrega hasta 50 resultados por defecto y no tiene cursor, paginador ni «Cargar más». El cursor de Historial conserva su funcionamiento.

| Heurística | Cambio en Venta | Evidencia |
|---|---|---|
| H4 · Consistencia | Catálogo y carrito conservan el borde superior común cuando hay espacio para dos columnas. El subtotal de la barra usa el mismo importe provisional del carrito. | `PosPage.jsx`, `SalesPanel.jsx` y `styles.css`. Pruebas de marcado y subtotal. |
| H7 · Flexibilidad y eficiencia | Una sola acción de cobro queda antes de las listas y se mantiene visible al desplazar cuando la altura lo permite. «Ir al carrito» y «Volver a acciones de venta» trasladan el foco sin cambiar de ruta. | `PosPage.jsx`, `SalesPanel.jsx` y `PosPage.test.jsx`. Pruebas de orden, destino y bloqueo con carrito vacío, envío en curso u operación pendiente. Foco real pendiente. |
| H8 · Presentación | Con dos columnas y altura suficiente solo se desplazan las listas de resultados y líneas. Búsqueda, conteo, cliente, descuento y resumen quedan fuera de esas áreas. En una columna, el contenido conserva su flujo natural. | `CatalogPanel.jsx`, `PosPage.jsx` y `styles.css`. Prueba con 50 resultados y cuatro líneas, más revisión estática. Distribución y desplazamiento pendientes de revisión visual. |

### Checklist del piloto para Defensa 10

Si el piloto ya está abierto, recargar [React local](http://127.0.0.1:15173). Si está detenido, desde la raíz ejecutar `python -B ../defensa09-local/ejecutar_piloto.py --serve --box A` e iniciar sesión como `piloto-caja-a`. [Guía del piloto](GUIA_DESPLIEGUE_LAN.md#demostración-local-con-datos-del-piloto)

1. A **360 px**, consultar el catálogo sin filtro y comprobar que se anuncian 50 resultados. Usar «Ir al carrito», verificar carrito vacío y acción de cobro desactivada. Agregar cuatro productos distintos. Abrir el teclado en la búsqueda en un dispositivo táctil y confirmar que el campo, los resultados y los mensajes siguen accesibles.
2. A **768, 1024 y 1440 px**, comprobar con altura suficiente que ambas tarjetas empiezan al mismo nivel. Usar Tab para enfocar cada lista, desplazarse hasta su última fila y comprobar que la búsqueda, el conteo, el cliente, el descuento y el resumen quedan fuera de las listas. Comprobar ausencia de desplazamiento horizontal del documento.
3. En los cuatro tamaños, buscar una referencia como `D06-P-0020`, esperar el resultado, probar Enter y limpiar la búsqueda. El carrito debe conservar las líneas, cantidades y descuento. El catálogo debe recuperar sus 50 resultados con la búsqueda general. En Historial, comprobar el estado de «Anterior» y «Siguiente» y el cursor si hay suficientes órdenes.
4. Probar Tab, Shift+Tab y **zoom 200 %** en los cuatro tamaños. Revisar que foco, mensajes y controles no queden tapados. Con poca altura, usar «Volver a acciones de venta» al terminar el carrito. Comparar el subtotal provisional de ambas ubicaciones. Continuar a Cobro, revisar la cotización y regresar a Venta sin confirmar el pago.

**Verificación automatizada:** 170 pruebas frontend, build y `git diff --check`. La verificación visual del bloque queda a cargo del usuario. El alcance de este cambio es la ergonomía de Venta. HTTP masivo y LAN del piloto siguen pendientes.

## Defensa 11 · Piloto en red autorizada

El usuario confirmó la validación visual de Defensa 10. Este bloque añadió `--lan-ip` al lanzador privado del piloto. React toma la dirección y el puerto del API de la ejecución, el API conserva loopback y enlaza solo la IPv4 seleccionada para la LAN. CORS admite exactamente el origen de React. La selección valida una IPv4 privada asignada a una interfaz conectada y rechaza una dirección vencida antes de pedir contraseñas. Odoo solo publica loopback y PostgreSQL del piloto no publica puertos.

| Comprobación | Resultado |
|---|---|
| Lanzador | Cinco pruebas dirigidas. Se validaron modo local, dirección inválida o inactiva, puertos, CORS y aislamiento de configuraciones, y rechazo de una terminal que mostraría la contraseña. |
| Arranque y seguridad en loopback | React 200, API protegida 401, OpenAPI y Swagger 404. CORS 204 con el origen exacto y sin concesión al origen del POS estable. API, React y Odoo escucharon solo en 127.0.0.1. Se revocó la clave efímera creada por el ensayo. |
| Datos y roles en loopback | Login 200 con Admin y los dos cajeros. Búsquedas positivas, aislamiento en ambas cajas y reporte de **20 órdenes y USD 437,00**, cotejado mediante JSON-2. **215 muestras HTTP de API, 0 errores, máximo 203,851 ms**. 20 muestras JSON-2, 0 errores, máximo 49,562 ms. 0 altas y hashes de P09 y del diario estable intactos. [Evidencia de loopback](evidencias/defensa11_piloto_loopback.json) |
| IPv4 propia de la PC servidora | En el punto de acceso personal autorizado `servidor-piloto.invalid`, React 200, API sin JWT 401, OpenAPI y Swagger 404, y CORS 204 solo para el origen `:15173`. React escuchó en la IPv4 seleccionada, API en esa IPv4 y loopback, Odoo solo en loopback y PostgreSQL del piloto sin publicación. |
| Datos y roles por la IPv4 propia | Admin y dos cajeros autenticados. Búsquedas positivas, aislamiento en ambas cajas y reporte cotejado de **20 órdenes y USD 437,00**. **215 muestras HTTP de API, 0 errores, máximo 204,362 ms**. Reporte Admin v1 máximo 197,787 ms. Se conservaron P09 y el diario estable, con 0 altas y revocación de la clave. [Evidencia por IPv4 propia](evidencias/defensa11_piloto_ipv4_servidor.json) |
| Segunda PC y escala docente | Pendientes la validación desde la segunda PC y la prueba de Odoo con 1M de filas por tabla relevante y máximo HTTP de 1 s. [Procedimiento LAN](GUIA_DESPLIEGUE_LAN.md#piloto-en-la-lan-autorizada) |

La primera ejecución por IPv4 se aplazó al detectar el perfil Público de Windows. Se ejecutó tras confirmar el usuario que era su punto de acceso personal y autorizarlo expresamente. El firewall y el perfil de red se conservaron. No se repitió la suite general de aplicación; las 170 pruebas React corresponden a Defensa 10.

## 1. Requisitos Funcionales (RF-01 a RF-21)

| ID | Requisito | Estado | Patrón de Diseño / Arquitectura | Archivo / Componente | Prueba Automatizada | Commit de Referencia |
|---|---|---|---|---|---|---|
| **RF-01** | Autenticación de operador POS con JWT | Cumplido | Port/Adapter (Hexagonal) + Token Issuer | [AuthController.cs](../backend/src/Pos.Api/Controllers/AuthController.cs), [LoginUseCase.cs](../backend/src/Pos.Application/Auth/LoginUseCase.cs), JwtTokenIssuer.cs | `LoginUseCaseTests.cs`, `ApiContractTests.cs` (`Auth_Login_ValidCredentials_Returns200WithBearerJwt`) | `145babc`, `0ea0af3` |
| **RF-02** | Consulta de sesión POS activa | Cumplido | Gateway / Anti-Corruption Layer | [PosSessionsController.cs](../backend/src/Pos.Api/Controllers/PosSessionsController.cs), [GetActiveSessionUseCase.cs](../backend/src/Pos.Application/Sessions/GetActiveSessionUseCase.cs), [OdooPosSessionGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooPosSessionGateway.cs) | `GetActiveSessionUseCaseTests.cs`, `ApiContractTests.cs` (`PosSessions_Active_Returns200WithActiveSessionContract`) | `0d1565c`, `f5634fb` |
| **RF-03** | Búsqueda y catálogo de productos reales | Cumplido | Catalog Adapter + In-Memory Cache (Presenter) | [ProductsController.cs](../backend/src/Pos.Api/Controllers/ProductsController.cs), SearchProductsUseCase.cs, [OdooProductCatalog.cs](../backend/src/Pos.Infrastructure/Odoo/OdooProductCatalog.cs), [catalogPresenter.js](../frontend/src/ui/catalogPresenter.js) | `SearchProductsUseCaseTests.cs`, `odooPosWorkflow.test.jsx`, `ApiContractTests.cs` (`Products_List_Returns200AndValidJsonArrayContract`) | `0ea0af3`, `28afbba` |
| **RF-04** | Filtrado de productos vendibles en POS (`sale_ok`, `available_in_pos`) | Cumplido | Domain Filter Specification | [OdooProductCatalog.cs](../backend/src/Pos.Infrastructure/Odoo/OdooProductCatalog.cs) | `OdooAdaptersTests.cs` | `0ea0af3`, `f5634fb` |
| **RF-05** | Carrito editable (agregar, modificar cantidad, eliminar) | Cumplido | Aggregate Root / Value Object | [cart.js](../frontend/src/domain/cart.js), [QuantityInput.jsx](../frontend/src/ui/QuantityInput.jsx), [RemoveProductDialog.jsx](../frontend/src/ui/RemoveProductDialog.jsx) | `cart.test.js`, `quality.test.js`, `odooPosWorkflow.test.jsx` | `145babc`, `a66f1ba` |
| **RF-06** | Cálculo provisional en backend (subtotal y descuentos) | Cumplido | Domain Entity Calculation | [SalesController.cs](../backend/src/Pos.Api/Controllers/SalesController.cs), [PreviewSaleUseCase.cs](../backend/src/Pos.Application/Sales/PreviewSaleUseCase.cs), [Sale.cs](../backend/src/Pos.Domain/Sales/Sale.cs) | `PreviewSaleUseCaseTests.cs`, `ApiContractTests.cs` (`SaleFlow_Preview_ReturnsProvisionalSubtotalAndDiscount`) | `145babc`, `aab672c` |
| **RF-07 / RF-08** | Consulta y aplicación de descuentos autorizados | Cumplido | Strategy (GoF) + Registry | [IDiscountPolicy.cs](../backend/src/Pos.Domain/Discounts/IDiscountPolicy.cs), [DiscountPolicies.cs](../backend/src/Pos.Domain/Discounts/DiscountPolicies.cs), [DiscountPolicyRegistry.cs](../backend/src/Pos.Domain/Discounts/DiscountPolicyRegistry.cs), [DiscountsController.cs](../backend/src/Pos.Api/Controllers/DiscountsController.cs) | `DiscountPolicyTests.cs`, `PreviewSaleUseCaseTests.cs`, `P10ExtensibilityTests.cs`, `ApiContractTests.cs` (`SaleFlow_Preview_WithPromo10_AppliesDiscountStrategyCorrectly`) | `145babc`, `4f7bc76` |
| **RF-09** | Confirmar cotización oficial con impuestos en Odoo | Cumplido | Anti-Corruption Layer / Remote Quote | [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) (`QuoteAsync`), [OdooSaleGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.cs) | `SaleWorkflowTests.cs`, `ApiContractTests.cs` (`SaleFlow_Quote_ReturnsSessionCheckoutWithPaymentMethods`) | `0d1565c`, `f5634fb` |
| **RF-10** | Selección de método de pago en efectivo exacto | Cumplido | Payment Specification | [OdooSaleGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.cs) (`ReadCashMethodsAsync`), [SalesPanel.jsx](../frontend/src/ui/SalesPanel.jsx) | `guidedFlow.test.jsx`, `odooPosWorkflow.test.jsx`, `ApiContractTests.cs` | `0d1565c`, `c08760c` |
| **RF-11** | Registrar venta y pago en Odoo (`sync_from_ui`) | Cumplido (histórico / unitario) | Gateway / RPC Json-2 Adapter | [OdooSaleGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.cs) (`SendAsync`); evidencia real [semana3-p09.json](evidencias/semana3-p09.json) | `SaleWorkflowTests.cs`, `ApiContractTests.cs` (`SaleFlow_FullEndToEnd_Register_ConfirmsSale_And_RepetitionIsIdempotent`) | `0d1565c`, `be9fedf` |
| **RF-12** | Mostrar ID Odoo, estado y resultado en frontend | Cumplido | Presenter / Model-View-Presenter | [salesPresenter.js](../frontend/src/ui/salesPresenter.js), [SalesViews.jsx](../frontend/src/ui/SalesViews.jsx) | `guidedFlow.test.jsx`, `quality.test.js` | `f545c0b`, `c08760c` |
| **RF-13** | Historial paginado con búsqueda por referencia | Cumplido | Keyset Pagination / Query Object | [SearchSalesHistoryUseCase.cs](../backend/src/Pos.Application/Sales/SearchSalesHistoryUseCase.cs), [OdooSaleGateway.History.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.History.cs), SalesHistoryPage.jsx | `SearchSalesHistoryTests.cs`, `liveHistory.test.jsx`, `ApiContractTests.cs` (`SalesHistory_List_Returns200AndValidStructure`) | `d988672`, `6d5ed9e`, `28afbba` |
| **RF-14** | Detalle completo de orden vendida | Cumplido | Detail Query / Gateway Adapter | [SalesController.cs](../backend/src/Pos.Api/Controllers/SalesController.cs) (`Detail`), [OdooSaleGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.cs) | `historyDialogs.test.jsx`, `ApiContractTests.cs` (`SalesDetail_ExistingId_Returns200WithSaleLines`) | `d988672`, `6d5ed9e` |
| **RF-15** | Validación estricta antes de cotizar/enviar | Cumplido | Fail-Fast Validation / Guard Clauses | [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) (`ValidateCheckoutLines`), quantityEditor.js | `rigorous.test.jsx`, `SaleWorkflowTests.cs` | `c08760c`, `f16fc72` |
| **RF-16** | Idempotencia y protección ante reintentos/concurrencia | Cumplido | Idempotent Operation Journal (Durable Claim) | [FileSaleOperationStore.cs](../backend/src/Pos.Infrastructure/Sales/FileSaleOperationStore.cs), [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) | `SaleWorkflowTests.cs`, `sales.test.js`, `ApiContractTests.cs` (`SaleFlow_FullEndToEnd_Register_ConfirmsSale_And_RepetitionIsIdempotent`) | `0d1565c`, `f545c0b` |
| **RF-17** | Manejo de fallos sin falso éxito (HTTP 202 uncertain) | Cumplido | Uncertain State / Two-Phase Reconciliation | [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs), [salesErrors.js](../frontend/src/ui/salesErrors.js), [pendingSale.js](../frontend/src/infrastructure/pendingSale.js) | `httpPosApi.test.js`, `SaleWorkflowTests.cs` | `0d1565c`, `f22c555` |
| **RF-18** | Roles Administrador y Cajero en autenticación JWT | Cumplido | Role-Based Authorization + Claim-Based Security | OperatorRoles.cs, [LoginUseCase.cs](../backend/src/Pos.Application/Auth/LoginUseCase.cs), [AuthController.cs](../backend/src/Pos.Api/Controllers/AuthController.cs), [Program.cs](../backend/src/Pos.Api/Program.cs) | `LoginWithRoleTests.cs`, `OperatorRoleTests.cs`, `ApiContractTests.cs` (`Auth_Login_ValidCredentials_Returns200WithBearerJwt`) | En sesión final |
| **RF-19** | Historial individual filtrado por cajero autenticado | Cumplido | Policy-Based Filtering / Ownership Isolation | [SearchSalesHistoryUseCase.cs](../backend/src/Pos.Application/Sales/SearchSalesHistoryUseCase.cs), [OdooSaleGateway.History.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.History.cs) | `SearchSalesHistoryWithOwnerTests.cs`, `ApiContractTests.cs` (`SaleFlow_Reconcile_DifferentCashier_Returns404NotFound`) | En sesión final |
| **RF-20** | Reporte Admin para las cajas autorizadas de la compañía | Verificado con adaptador JSON-2 real y contratos simulados. HTTP Admin real pendiente | Agregación remota de órdenes y pagos | OdooSalesReportGateway y AdminReportPage | Escenario simulado de 1.203 órdenes y varias cajas. Odoo real del POS pequeño cotejado contra lecturas independientes | En defensa 05 |
| **RF-21** | Flujo POS Odoo ágil (búsqueda instantánea, atajos, vuelto reactivo) | Cumplido | Presenter + Reactive Observer | [catalogPresenter.js](../frontend/src/ui/catalogPresenter.js), [CatalogPanel.jsx](../frontend/src/ui/CatalogPanel.jsx), [PosPage.jsx](../frontend/src/ui/PosPage.jsx), [SalesPanel.jsx](../frontend/src/ui/SalesPanel.jsx) | [odooPosWorkflow.test.jsx](../frontend/src/ui/odooPosWorkflow.test.jsx) (10 pruebas completas) | En sesión final |

---

## 2. Reglas de Negocio (RN-01 a RN-08)

| ID | Regla | Estado | Patrón / Invariante | Evidencia de Código | Prueba Automatizada |
|---|---|---|---|---|---|
| **RN-01** | Venta confirmada requiere al menos una línea | Cumplido | Entity Invariant | [Sale.cs](../backend/src/Pos.Domain/Sales/Sale.cs) (`Confirm`), [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) | `SaleTests.cs`, `SaleWorkflowTests.cs`, `ApiContractTests.cs` |
| **RN-02** | Cantidades enteras positivas y dentro de límite (1 a 99) | Cumplido | Value Object Validation | [SaleLine.cs](../backend/src/Pos.Domain/Sales/SaleLine.cs), [cart.js](../frontend/src/domain/cart.js) | `SaleTests.cs`, `cart.test.js`, `quality.test.js` |
| **RN-03** | Precios y subtotales autoritativos provienen de Odoo | Cumplido | Anti-Corruption Layer + Expected Total Guard | [PreviewSaleUseCase.cs](../backend/src/Pos.Application/Sales/PreviewSaleUseCase.cs), [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) (`409 sale.total_changed`) | `PreviewSaleUseCaseTests.cs`, `ApiContractTests.cs` (`SaleFlow_Register_ExpectedTotalMismatch_Returns409TotalChanged`) |
| **RN-04** | Solo políticas de descuento habilitadas en servidor | Cumplido | Strategy (GoF) + Registry Guard | [DiscountPolicyRegistry.cs](../backend/src/Pos.Domain/Discounts/DiscountPolicyRegistry.cs) | `DiscountPolicyTests.cs`, `PreviewSaleUseCaseTests.cs` |
| **RN-05** | Coherencia de sesión abierta, productos vendibles y método efectivo | Cumplido | Domain Service / Pre-checkout Verification | [OdooSaleGateway.cs](../backend/src/Pos.Infrastructure/Odoo/OdooSaleGateway.cs) (`ReadValidatedCheckoutContextAsync`) | `SaleWorkflowTests.cs`, `GetActiveSessionUseCaseTests.cs` |
| **RN-06** | Venta confirmada es inmutable | Cumplido | Domain State Invariant | [Sale.cs](../backend/src/Pos.Domain/Sales/Sale.cs) (`EnsureEditable`) | `SaleTests.cs` |
| **RN-07** | Pago exitoso solo tras verificar confirmación en Odoo | Cumplido | Two-Phase Order Reconciliation | [SaleWorkflow.cs](../backend/src/Pos.Application/Sales/SaleWorkflow.cs) (`StatusAsync` + `MatchesOperation`) | `SaleWorkflowTests.cs`, `sales.test.js` |
| **RN-08** | Misma operación (`operationId`) no genera duplicados en Odoo | Cumplido | SHA-256 Payload Hash + Durable Claim Lock | [FileSaleOperationStore.cs](../backend/src/Pos.Infrastructure/Sales/FileSaleOperationStore.cs) | `SaleWorkflowTests.cs`, `ApiContractTests.cs` (`SaleFlow_FullEndToEnd_Register_ConfirmsSale_And_RepetitionIsIdempotent`, `SaleFlow_Register_AlteredPayloadWithSameOperationId_Returns409Conflict`) |

---

## 3. Requisitos No Funcionales y Clean Architecture (RNF / CA)

| Código | Requisito No Funcional | Estado | Arquitectura / Solución | Evidencia de Código / Documentación | Prueba de Validación |
|---|---|---|---|---|---|
| **CA-BE** | Clean Architecture Backend | Cumplido | Onion / Hexagonal (Domain $\leftarrow$ Application $\leftarrow$ Infrastructure $\leftarrow$ Api) | [Pos.Domain.csproj](../backend/src/Pos.Domain/Pos.Domain.csproj) (0 dependencias externas), [Pos.Application.csproj](../backend/src/Pos.Application/Pos.Application.csproj) (solo Domain) | Compilación estricta .NET 10, pruebas unitarias desacopladas sin mocks de base de datos |
| **CA-FE** | Clean Architecture Frontend | Cumplido | Separación estricta Domain / Application / Infrastructure / UI | frontend/src/domain y frontend/src/application sin imports de React ni fetch | `cart.test.js`, `sales.test.js` (156 pruebas Vitest en 14 archivos) |
| **RNF-Rendimiento** | Defensa 05, máximo 1 s con 1M por tabla relevante | **Parcial** | PostgreSQL 16 sintético: máximo SQL 717,787 ms. HTTP con Odoo masivo y LAN pendientes | [Benchmark](BENCHMARK_1M.md) | Conteos, planes y muestras separados de las lecturas HTTP del POS pequeño |
| **RNF-Despliegue-LAN** | Conectividad multi-PC en red local | **Parcial** | Prueba manual previa desde una segunda PC hasta cotización. IP privada explícita, CORS por origen y URL React dinámica | [Guía LAN](GUIA_DESPLIEGUE_LAN.md) | Pruebas de scripts y HTTP local en Defensa 06. Pendiente con Odoo masivo. |
| **RNF-Versionamiento** | Versionamiento formal de API y OpenAPI 3.0 | Cumplido | Dual routing `/api/v1/...` y `/api/...`, `ApiVersioningMiddleware`, Swagger UI con Bearer JWT | ApiVersioningMiddleware.cs, [Program.cs](../backend/src/Pos.Api/Program.cs) | `ApiContractTests.cs` (`ApiVersioning_RequestsIncludeVersionHeaders`, `Swagger_OpenApi_SchemaIsValid`) |
| **RNF-Seguridad** | Cero fugas de credenciales, JWT HS256 y `ProblemDetails` | Cumplido | Odoo API Key restringida a Backend .NET, Claims en JWT, RFC 7807 | PosExceptionHandler.cs, [OdooJson2Client.cs](../backend/src/Pos.Infrastructure/Odoo/OdooJson2Client.cs) | `ApiContractTests.cs`, `PosExceptionHandlerTests.cs` |
| **RNF-Usabilidad** | Bloqueo de doble clic, atajos de teclado y diálogo seguro | Cumplido | Model-View-Presenter + Accessible Modal | [SafeDialog.jsx](../frontend/src/ui/SafeDialog.jsx), [CatalogPanel.jsx](../frontend/src/ui/CatalogPanel.jsx), [salesPresenter.js](../frontend/src/ui/salesPresenter.js) | `odooPosWorkflow.test.jsx`, `historyDialogs.test.jsx`, `rigorous.test.jsx` |

---

## 4. Pruebas Mínimas Oficiales y Casos de Prueba (P01 a P15)

| Caso | Descripción | Categoría | Estado | Evidencia de Prueba |
|---|---|---|---|---|
| **P01** | Venta vacía es rechazada con código de validación | Unitaria / Dominio | **Aprobada** | `SaleTests.cs` (`Confirm_Throws_WhenLinesAreEmpty`), `SaleWorkflowTests.cs`, `ApiContractTests.cs` (`SaleFlow_Preview_EmptyLines_Returns400BadRequest`) |
| **P02** | Cantidad inválida (0, negativa o mayor a 99) rechazada | Unitaria / Dominio | **Aprobada** | `SaleTests.cs` (`AddLine_Throws_WhenQuantityIsZeroOrNegative`), `PreviewSaleUseCaseTests.cs`, `cart.test.js` |
| **P03** | Sesión POS cerrada o inválida impide cotizar/vender | Unitaria / Aplicación | **Aprobada** | `GetActiveSessionUseCaseTests.cs`, `SaleWorkflowTests.cs` |
| **P04** | Producto inexistente o inactivo en POS rechazado | Unitaria / Infraestructura | **Aprobada** | `PreviewSaleUseCaseTests.cs`, `OdooAdaptersTests.cs`, `SaleWorkflowTests.cs` |
| **P05** | Fallo de conexión o timeout sin falso éxito | Unitaria / Resiliencia | **Aprobada** | `SaleWorkflowTests.cs` (`Register_WhenGatewayThrows_ReturnsAcceptedWithUncertainStatus`), `OdooSaleGatewayTests.cs` |
| **P06** | Repetición idempotente y concurrencia por `operationId` | Unitaria / Concurrencia | **Aprobada** | `SaleWorkflowTests.cs` (`Concurrent_requests_send_once`), `ApiContractTests.cs` (`SaleFlow_FullEndToEnd_Register_ConfirmsSale_And_RepetitionIsIdempotent`) |
| **P07** | Carrito, cantidades y total provisional reactivo en frontend | Unitaria / Frontend | **Aprobada** | `cart.test.js`, `quality.test.js`, `odooPosWorkflow.test.jsx` |
| **P08** | Error comprensible en UI ante indisponibilidad del backend | Unitaria / Frontend | **Aprobada** | `httpPosApi.test.js`, `guidedFlow.test.jsx`, `rigorous.test.jsx` |
| **P09** | Venta real en Odoo (2 productos + pago en efectivo) | Integración Real | **Histórica Verificada** | [semana3-p09.json](evidencias/semana3-p09.json) |
| **P10** | Extensibilidad limpia: agregar política o adaptador sin tocar casos de uso | Unitaria / Extensibilidad | **Aprobada** | [P10ExtensibilityTests.cs](../backend/tests/Pos.UnitTests/Application/P10ExtensibilityTests.cs) (2 pruebas de intercambio OCP) |
| **P11** | Contrato HTTP formal, versión dual y OpenAPI 3.0 | Contrato E2E | **Aprobada** | [ApiContractTests.cs](../backend/tests/Pos.UnitTests/Contract/ApiContractTests.cs) (28 pruebas E2E en memoria) |
| **P12** | Control de acceso por roles (Admin vs Cashier) y aislamiento de historial | Integración / Seguridad | **Aprobada** | `LoginWithRoleTests.cs`, `OperatorRoleTests.cs`, `SearchSalesHistoryWithOwnerTests.cs`, `ApiContractTests.cs` |
| **P13** | Reportes consolidados protegidos con desglose por cajero y métodos | Integración / Reportes | **Aprobada** | `GetSalesReportUseCaseTests.cs`, `AdminReportPage.test.jsx`, `ApiContractTests.cs` |
| **P14** | Defensa 05, rendimiento bajo carga | Estrés / Benchmark | **Parcial** | PostgreSQL sintético con 5M filas y cuatro cajas. HTTP Odoo masivo y LAN pendientes. [Benchmark](BENCHMARK_1M.md) |
| **P15** | Despliegue en red local (LAN) y validación del diagnóstico | Integración / LAN | **Parcial** | El usuario confirmó manualmente la cotización en dos PCs. `test_lan_scripts.py` y HTTP local verificados en Defensa 06. |

---

## 5. Resumen Cuantitativo de Pruebas

```text
========================================================================================
                      SUITE DE PRUEBAS AUTOMATIZADAS DEL PROYECTO
========================================================================================
  Categoría                      Módulo / Suite                     Pruebas    Resultado
----------------------------------------------------------------------------------------
  .NET Backend (Unitarias)       backend/tests/Pos.UnitTests         111        100% OK
  .NET Backend (Contratos/E2E)   backend/tests/Pos.UnitTests          28        100% OK
  React Frontend (Vitest)        frontend/src                         156        100% OK
  Python (Lanzador y Precedencia) scripts/test_run_week3.py             6        100% OK
  Python (Diagnóstico LAN)       scripts/test_lan_scripts.py           5        100% OK
----------------------------------------------------------------------------------------
  TOTAL PRUEBAS AUTOMATIZADAS                                        306        100% OK
========================================================================================
  Pruebas de Integración Odoo    backend/tests/Pos.IntegrationTests    5        Omitidas*
  Prueba Real Histórica P09      docs/evidencias/semana3-p09.json      1        Histórica
========================================================================================
* Omitidas conscientemente por requerir instancia Odoo 20 activa y API Key privada.
```
