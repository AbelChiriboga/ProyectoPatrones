# Reporte de Pruebas de Rendimiento y Benchmark bajo 1,000,000 de Registros

- **Fecha:** 2026-11-22 18:50:50 UTC
- **Alcance de la evidencia histórica:** consultas directas sobre SQLite sintético. **PostgreSQL/Odoo y API con 1M en ≤3 s: NO VALIDADO.**
- **Volumen evaluado:** **1,000,000 registros por tabla principal** (Total acumulado: 5,000,000 filas entre productos, clientes, ventas, líneas de venta y pagos).

## Defensa 09 · Datos de demostración del 23 de noviembre de 2026

**APTO CON LIMITACIONES.** Con autorización explícita se recuperó el piloto aislado `patrones-defensa06-odoo`, base `pos_defense06_pilot`, con Odoo 20. Se reutilizaron los 200 clientes y 200 productos existentes. Se crearon por ORM dos cajas, dos diarios y medios de efectivo propios y se abrieron dos sesiones con el mecanismo POS nativo. La API .NET generó **20 órdenes confirmadas, 20 líneas y 20 pagos** usando cotización verificada, registro normal a través de JSON-2 y un diario separado. Cada caja quedó con 10 órdenes. Las ventas usaron el contrato vigente, que mantiene la selección de cliente como consulta.

| Escenario medido en loopback | Muestras y resultado |
|---|---|
| JSON-2 directo | 4 casos, 20 muestras y un calentamiento por caso, 0 errores. Máximo **58,986 ms**. Nombre y referencia identificaron al mismo cliente; código interno y código de barras identificaron al mismo producto. |
| API .NET sobre Odoo piloto | 43 casos, 215 muestras y un calentamiento por caso, 0 errores. Máximo **249,391 ms** en detalle; máximo de calentamiento **302,627 ms**. Búsquedas positivas, vacías, límites y cursor comprobados. |
| Consolidado Admin | Máximo **174,291 ms** (v1) y **178,037 ms** (legacy) en la primera ejecución. **USD 437,00**, 20 órdenes, **USD 218,50** y 10 órdenes por caja, 10 pagos por método, cotejados contra órdenes y pagos leídos independientemente por JSON-2. |
| Autorización | 401 sin JWT y 403 para cajero en reporte. En ambas cajas, el propietario consultó detalle y operación y encontró su orden en historial. El otro cajero recibió historial sin la orden y 404 en detalle y operación, en v1 y legacy. |
| Repetición de solo lectura | 20 órdenes únicas y 0 altas. Las otras 215 muestras HTTP y 20 JSON-2 terminaron con 0 errores. Máximos **199,606 ms** por la API y **54,315 ms** por JSON-2. [Evidencia de repetición](evidencias/defensa09_piloto_repeticion.json) |

El informe de [siembra y mediciones](evidencias/defensa09_piloto_http.json) conserva estados HTTP, filas, tiempos, errores y conteos sin credenciales. React Vite respondió 200 en su HTML y en el módulo que apunta a la API del piloto; el origen exacto obtuvo CORS 204 y el origen del POS estable no recibió permiso. Fue una comprobación por terminal. La revisión visual de Defensa 08 fue confirmada por el usuario. El piloto quedó separado del POS estable; los hashes de P09 y su diario se conservaron.

### Viabilidad y tamaño para una etapa posterior

El piloto pasó de 51.772.439 a **52.288.535 bytes** de base registrada. El host tenía **577,61 GB** libres en C:, **16,97 GiB** libres en Windows y Docker veía **16 CPU y 15,46 GiB**. El tamaño del lote incluye configuración de cajas y sesiones. Para dimensionar una fase futura, un supuesto de 1 KiB por cliente, 2 KiB por plantilla y variante juntas, y 8–20 KiB por orden más líneas, pagos e índices implica aproximadamente **11–24 GB** para un millón de cada conjunto. Reservar como hipótesis **34–71 GB** para base, WAL, trabajo y recuperación. Sustituir esos supuestos por bytes medidos, capacidad efectiva del disco de Docker y picos de memoria de lotes representativos antes de autorizar el salto.

La meta sigue siendo 1M de contactos elegibles y 1M de variantes POS, más 1M de órdenes pagadas con al menos 1M de líneas y 1M de pagos. Una etapa autorizada aparte debe medir primero lotes de 1.000 y luego 10.000 en cuatro cajas de una compañía, con sesiones abiertas válidas, medios de pago y moneda coherentes. Cargar maestros por ORM o importación de Odoo y transacciones mediante el flujo POS válido, con UUID estables y verificación de unicidad, relaciones, sumas y recuperación antes de ampliar. No extrapolar tiempos con 20 órdenes. Luego medir búsquedas representativas, sus páginas y el reporte Admin contrastado por caja y pago desde ambas PCs. **Sigue sin validarse Odoo masivo por HTTP en ≤1 s ni desde dos equipos físicos.** Los 5M de filas sintéticas del benchmark PostgreSQL pertenecen a una base separada. [Arranque alternativo y checklist](GUIA_DESPLIEGUE_LAN.md#demostración-local-con-datos-del-piloto)

## Defensa 07 · Cierre operativo del 23 de noviembre de 2026

**APTO CON LIMITACIONES.** Se repitieron 337 pruebas (153 .NET, 7 integraciones reales Odoo de lectura, 156 React y 21 Python), con 0 fallos, 0 omisiones y ambas compilaciones correctas. Se preservaron el diario y P09 por comparación de SHA-256.

| Escenario | Volumen y alcance | Máximo y errores |
|---|---|---|
| HTTP Odoo estable, API en Production y loopback | 4 productos, 0 con código de barras, 0 clientes elegibles, 1 caja, 2 órdenes, 6 líneas y 2 pagos. 25 casos, 125 muestras y 25 calentamientos. | **193,018 ms** en cotización, 0 errores. Máximo de calentamiento **264,632 ms**. [HTTP](evidencias/defensa07_http_local.json) |
| PostgreSQL sintético precargado | 1M por tabla en productos, clientes, órdenes, líneas y pagos, 4 cajas y **654.924.823 bytes**. 10 consultas medidas 5 veces, con pagos conciliados y resultados iguales a Defensa 05. | **487,741 ms** de ejecución SQL y **592,418 ms** con cliente psql y Docker, ambos en reporte de pagos. 0 fallos. [SQL](evidencias/defensa07_postgresql_1m.json) |
| Piloto Odoo aislado, ORM de solo lectura | 200 contactos elegibles y 200 productos sintéticos, **51.772.439 bytes** de base. Cero órdenes, líneas, pagos y sesiones. 5 casos positivos, 5 muestras por caso después del calentamiento. | **0,898 ms** en producto por nombre, 0 errores. Cada filtro devolvió el registro sintético esperado. [ORM](evidencias/defensa07_piloto_odoo_lectura.json) |

En el POS estable, se comprobó 401 sin JWT, 403 en reportes para cajero y 200 para el propietario de P09 en historial, detalle y operación confirmada, en v1 y legacy. Solo se autenticó `cajero1` como `Cashier`. El reporte Admin real, la denegación a un segundo cajero y las búsquedas positivas HTTP de cliente y código de barras quedan pendientes. La LAN manual del usuario llegó hasta cotización en el POS estable. La [guía de ensayo](GUIA_DESPLIEGUE_LAN.md) incluye preparación privada de cuentas, diagnóstico sin Python y repetición.

El ensayo local con la API temporal en Production y Vite confirmó 200 en React, 404 en OpenAPI, 401 con ambos alias de descuentos y CORS 204 con el origen exacto de React. Ambos procesos temporales terminaron tras la comprobación.

```powershell
# POS estable. Usar un nombre de archivo nuevo en cada repetición.
$env:DOTNET_ENVIRONMENT = 'Production'
python -B scripts/verify_defense06.py --port 55007 --output docs/evidencias/defensa07_http_repeticion.json
# PostgreSQL sintético, conserva filas e índices
python -B scripts/benchmark_postgresql.py --measure-only --output docs/evidencias/defensa07_postgresql_repeticion.json
```

### Decisión sobre una futura carga masiva en Odoo

El piloto sigue disponible en sus dos volúmenes y se dejó detenido. El equipo disponía de **578,67 GB** libres en C:, **15,81 GiB** libres de RAM en Windows y Docker veía **16 CPU y 15,46 GiB** de memoria. Las dos bases medidas confirman que cabe el piloto. El volumen de Odoo masivo, su WAL, índices, adjuntos y copia de recuperación deben medirse con un lote representativo antes de comprometer espacio y tiempo.

Con autorización separada, preparar un proyecto Odoo/PostgreSQL aislado con base, volúmenes, diarios y credenciales propios. Probar primero lotes acotados en cuatro cajas reportables de la misma compañía, en una moneda, con sesiones válidas, empleados y métodos de pago propios. Usar ORM o importación soportada para contactos y productos. Probar la creación de órdenes con el flujo `pos.order.sync_from_ui` que integra el proyecto, en la instalación aislada. Verificar que cada orden pagada enlace cliente, caja, sesión, líneas de productos y pagos que cuadren. El objetivo de escala es 1M de contactos, 1M de variantes de producto, 1M de órdenes, al menos 1M de líneas y al menos 1M de pagos. Mantener lotes reiniciables identificados por UUID y validar unicidad, integridad, totales y recuperación antes de escalar. Los límites de 500 cajas y 2.000 grupos del reporte se conservan.

Medir crecimiento real de base e índices, WAL y pico de disco, RAM, duración y recuperación antes de autorizar cada escalón. Usar una copia recuperable del piloto y detener la carga si el presupuesto comprobado para datos, índices y recuperación excede la capacidad disponible. Después, con el volumen precargado, medir reporte Admin de las cuatro cajas con cotejo independiente, búsquedas de cliente y producto, paginación y errores desde la segunda PC física. El criterio de máximo **1 s por HTTP sobre Odoo masivo sigue pendiente**.

## Defensa 06 · Cierre del 23 de noviembre de 2026

**APTO CON LIMITACIONES.** Se repitieron 337 pruebas (153 .NET, 7 integraciones Odoo de lectura, 156 React y 21 Python), con 0 fallos y 0 omisiones. Compilaron .NET y React. El Vite de este repositorio respondió HTTP 200 en `/` y `/src/main.jsx` desde terminal. El diario y la evidencia histórica P09 conservaron su contenido.

| Entorno | Datos verificados | Evidencia y alcance |
|---|---|---|
| POS estable, Odoo 20 / `pos_db` | 4 productos POS, 0 con código de barras, 0 clientes elegibles, 1 caja, 2 órdenes pagadas, 6 líneas y 2 pagos | [HTTP en loopback](evidencias/defensa06_http_local.json), 25 casos con 1 calentamiento y 5 muestras por caso. 125 muestras y 25 calentamientos con 0 errores. Máximo medido 147,583 ms, en cotización (p50 140,257 ms, p95 147,583 ms). Máximo del calentamiento 195,470 ms. |
| PostgreSQL 16.15 sintético, `patrones-defensa05-sql` | 1 millón por cada una de las cinco tablas, 4 cajas, 10 cajeros | Conteos confirmados sin regeneración. Se conservó la [medición anterior](evidencias/benchmark_postgresql_1m.json), máximo SQL 717,787 ms y máximo psql 866,022 ms. Servicio privado, sin puertos publicados. |
| Piloto Odoo `20.0-20261015` y PostgreSQL 16.15, `patrones-defensa06-odoo` | 200 clientes y 200 variantes POS sintéticas. Cero órdenes, líneas, pagos y sesiones | [Evidencia ORM](evidencias/defensa06_piloto_odoo.json). Dos lotes de 20 y 180 por modelo en 208,013 ms y 1.168,692 ms. Una coincidencia por nombre y referencia de cliente y por nombre, código y código de barras de producto. Tiempos de creación ORM, sin puerto publicado. |

En HTTP el cajero autenticado recibió 403 en reportes y 200 al consultar su historial, detalle y operación confirmada P09, tanto en v1 como en legacy. Sin JWT, ambos alias devolvieron 401 para reporte, historial y clientes. Se comprobó la coincidencia por código y nombre de producto, listas vacías, límite 1, rechazo de límites fuera de rango, cursor del historial y cotización. El JSON registra parámetros sin datos personales, estados HTTP, tamaños, filas, muestras y percentiles. Las cuentas Admin y de segundo cajero, los clientes elegibles y los códigos de barras faltaban en el POS estable. Continúan pendientes el cotejo HTTP del reporte Admin con órdenes y pagos leídos de Odoo, la denegación entre cajeros y las búsquedas positivas de cliente y código de barras por HTTP.

### Repetición segura

```powershell
python -B scripts/verify-week3.py
python -B scripts/verify_defense06.py --port 55006 --output docs/evidencias/defensa06_http_repeticion.json
npm --prefix frontend test
npm --prefix frontend run build
python -B scripts/test_run_week3.py
python -B scripts/test_lan_scripts.py
python -B scripts/test_verify_week3.py
git diff --check
```

La verificación HTTP usa Odoo local por loopback y termina su API temporal al finalizar. Con las cuentas autorizadas ya configuradas según el [README](../README.md), el mismo comando valida también el reporte y el acceso cruzado. La operación P09 se consulta solo si existe un resultado durable confirmado y coincide con la evidencia, para evitar escritura por conciliación. Usar archivos de evidencia nuevos en cada repetición. Para conservar la carga de PostgreSQL, usar la opción `--measure-only` indicada en Defensa 05.

El piloto se creó con `python -B scripts/pilot_odoo_master_data.py --output docs/evidencias/defensa06_piloto_odoo.json` en un proyecto inicialmente vacío, con imágenes locales `odoo:20.0` y `postgres:16`. La ejecución completó la carga con `--resume` tras comprobar la instalación de POS. `--resume` exige la base del piloto activa e inicializada y rechaza un piloto con datos de la carga. El comando inicial rechaza cualquier proyecto piloto previo. Conservar los volúmenes para inspección; el fixture de carga se crea por ORM con su propia red privada, base y contraseña generada al arrancar. El piloto funciona sin API POS y no requiere diario de operaciones. Si se añade una API a una futura prueba aislada, asignar puertos de loopback libres, diarios y credenciales exclusivos antes de cualquier prueba, y conservar separado el sistema estable.

Al cierre, Odoo estable seguía en loopback y PostgreSQL sintético estaba disponible en su red privada. Se detuvo solo el PostgreSQL del piloto después de confirmar la persistencia del lote; se conservaron sus dos volúmenes. Las instancias temporales de API y Vite terminaron tras las comprobaciones.

Se observó capacidad para el piloto (16 CPU visibles para Docker, 15,46 GiB de RAM de Docker y ~579 GB libres en `C:`). La prueba masiva en Odoo requiere autorización y presupuesto medido de tiempo, RAM y disco, lotes ORM/importación con puntos de recuperación y verificación de integridad entre cajas, sesiones, órdenes, líneas y pagos. Debe usar datos precargados en una instalación Odoo distinta de la estable y medir allí HTTP (búsquedas y reporte Admin) desde la segunda PC física. La aceptación del máximo de 1 s sobre ese conjunto sigue pendiente. La demostración manual previa entre dos PCs cubrió hasta cotización en el POS estable; este bloque midió HTTP local.

## Defensa 05 · Resultados del 23 de noviembre de 2026

### PostgreSQL sintético aislado

Se precargaron **1.000.000 de filas por tabla** en productos, clientes, órdenes, líneas y pagos, más 4 cajas y 10 cajeros de configuración. El piloto de 20.000 filas por tabla tomó 637,544 ms. El resto de la carga tomó 29,742 s y la base final ocupa 654.924.823 bytes. Las claves foráneas se validaron durante la carga. En las cuatro cajas, 800.000 órdenes pagadas sumaron 43.999.680,00 y los pagos conciliaron al mismo importe. Es un esquema sintético en PostgreSQL 16.15.

Cada consulta se midió cinco veces antes y después de crear índices mediante EXPLAIN (ANALYZE, BUFFERS). Los resultados coinciden por SHA-256. El p95 por rango más próximo equivale al mayor de cinco tiempos. La primera muestra se tomó después de comprobar el resultado; no hubo purga de caché.

| Caso | Máximo SQL antes (ms) | Máximo SQL después (ms) |
|---|---:|---:|
| Producto exacto / parcial / sin coincidencias | 38,326 / 197,101 / 217,660 | 0,159 / 25,483 / 0,352 |
| Cliente exacto / parcial / sin coincidencias | 37,170 / 218,447 / 244,809 | 0,057 / 19,572 / 0,277 |
| Historial por cursor / detalle | 0,391 / 34,139 | 0,245 / 0,174 |
| Reporte global / pagos | 236,496 / 536,480 | 318,414 / 717,787 |

El máximo posterior incluyendo el cliente psql y docker exec fue **866,022 ms**. Las dos agregaciones de rango amplio fueron más lentas en la segunda serie. Los índices experimentales aceleraron las búsquedas, con trigramas para ILIKE parcial; no se instaló ningún índice en Odoo. Los planes, muestras y filas están en [evidencia PostgreSQL](evidencias/benchmark_postgresql_1m.json).

### HTTP de lectura en el POS estable

Se midieron ocho casos con JWT y API temporal en loopback, cinco peticiones por caso. Los casos de catálogo por código/nombre, historial, cursor, detalle, búsqueda sin coincidencias y cotización devolvieron 200 con el contenido esperado. El máximo fue **279,027 ms**, en cotización. El catálogo tenía cuatro productos y el POS real una caja con dos órdenes pagadas y dos pagos. Sin clientes elegibles ni códigos de barras poblados, las coincidencias positivas de esos campos quedan pendientes. [Evidencia HTTP local](evidencias/benchmark_odoo_http_local.json)

El adaptador del reporte usa formatted_read_group de Odoo. Limita el alcance a las cajas legibles de la compañía de la caja configurada, incluye estados paid, done e invoiced y agrega pagos por separado. Comprueba moneda y rechaza un exceso de 500 cajas o 2.000 grupos para evitar un resultado parcial. Sin empleado POS identificado, agrupa bajo esa categoría; la cuenta de integración no se atribuye como cajero. Las integraciones cotejaron la agregación real con órdenes y pagos leídos, y el escenario simulado cubrió 1.203 órdenes en varias cajas. Sin cuenta Admin real disponible, el acceso y la latencia del reporte por HTTP quedan pendientes. Las dos lecturas agregadas no comparten una instantánea.

**1M en ≤1 s en Odoo por HTTP y LAN masiva siguen sin validar.** La LAN manual del usuario se verificó hasta cotización en el POS estable.

### Repetición y demostración

El PostgreSQL precargado permanece en el volumen del proyecto patrones-defensa05-sql, con red interna y ningún puerto publicado. En la PC servidora, en PowerShell desde la raíz:

```powershell
docker start patrones-defensa05-sql-db-perf-1
python -B scripts/benchmark_postgresql.py --measure-only --output docs/evidencias/benchmark_postgresql_repeticion.json
```

La repetición conserva los datos y mide con los índices existentes. Para una ejecución desde cero se requiere un proyecto patrones-defensa05-sql sin contenedor ni volumen previo, Docker Linux, la imagen postgres:16 y espacio suficiente. Genere una contraseña nueva solo para ese proyecto mediante la variable PERF_DB_PASSWORD, ejecute docker compose -p patrones-defensa05-sql -f infra/docker-compose.perf.yml up -d --no-recreate y luego el benchmark sin --measure-only con un nombre nuevo de evidencia. El script verifica contenedor, red, volumen, base y socket Unix antes de cargar. Realiza el piloto y se detiene si la proyección supera el presupuesto. No se conecta a la base de Odoo.

Para repetir HTTP del POS estable, use python -B scripts/benchmark_odoo_http.py --output docs/evidencias/benchmark_odoo_http_repeticion.json. Requiere Odoo en loopback, operador autorizado y puerto temporal 5049 libre. La API temporal conserva el diario y se detiene al finalizar.

Para la segunda PC, use la [guía LAN](GUIA_DESPLIEGUE_LAN.md) y python -B scripts/verify_lan.py --server-ip <IP_SERVIDOR>. El cliente LAN solo se conecta a React y a la API del POS estable. El PostgreSQL sintético se muestra desde terminal en el servidor; no hay un POS Odoo masivo al que conectar el cliente.

---

## Evidencia histórica anterior · SQLite

## 1. Configuración del Entorno Aislado

La ejecución registrada usó `sqlite3` y datos generados por [benchmark_1m.py](../scripts/benchmark_1m.py) en `infra/pos_perf_1m.db`. El script recrea ese archivo de prueba y genera el reporte y la [evidencia JSON](evidencias/benchmark_1m_report.json). Las mediciones excluyen ASP.NET Core, JSON-2, Odoo y PostgreSQL. El Compose PostgreSQL de rendimiento es un entorno separado y no acredita que esta prueba se haya ejecutado allí.

---

## 2. Inserción Masiva (Bulk Insert / Seeding Optimizado)

Se implementó inserción por lotes con generación mediante secuencias y `executemany` en una sola transacción:

| Tabla Principal | Registros Poblados | Tiempo de Inserción (s) | Throughput (reg/s) |
|---|---|---|---|
| `products` (Catálogo) | 1,000,000 | 27.69 s | 36,108 reg/s |
| `customers` (Clientes) | 1,000,000 | 36.12 s | 27,685 reg/s |
| `sales` (Ventas POS) | 1,000,000 | 110.05 s (ventas + líneas + pagos) | 27,260 reg/s |
| `sale_lines` (Detalle ventas) | 1,000,000 | incluido arriba | incluido arriba |
| `payments` (Pagos) | 1,000,000 | incluido arriba | incluido arriba |
| **Total General** | **5,000,000 filas** | **174.05 s** | **28,728 reg/s** |

---

## 3. Análisis de Planes de Ejecución (EXPLAIN QUERY PLAN)

Se evaluaron las consultas antes y después de aplicar índices compuestos y cubrientes:

### Consulta 1: Búsqueda en Catálogo POS
- **SQL:**
  ```sql
  SELECT id, default_code, name, lst_price, qty_available
  FROM products
  WHERE sale_ok = 1 AND available_in_pos = 1 AND name LIKE 'Café%'
  ORDER BY name ASC LIMIT 20;
  ```
- **Sin índice:** `SCAN products | USE TEMP B-TREE FOR ORDER BY` (Full Table Scan de 1,000,000 registros).
- **Con índice cubriente `idx_products_pos_search`:** `SEARCH products USING INDEX idx_products_pos_search (sale_ok=? AND available_in_pos=?)`.
- **Mejora:** De 1197.45 ms a **742.733 ms** (2x más rápido).

---

### Consulta 2: Historial por Cajero y Paginación Keyset vs Offset
- **Paginación Offset Ineficiente:**
  ```sql
  SELECT id, pos_reference, date_order, amount_total FROM sales
  WHERE config_id = 1 AND user_id = 2 ORDER BY id DESC LIMIT 20 OFFSET 500000;
  ```
  *Plan:* `SEARCH sales USING INDEX idx_sales_cashier_history_keyset (config_id=? AND user_id=?)` (Escaneo de 500,020 filas para descartarlas). Tiempo promedio: **102.86 ms**.
- **Paginación Keyset Optimizada (Aditiva en backend):**
  ```sql
  SELECT id, pos_reference, date_order, amount_total FROM sales
  WHERE config_id = 1 AND user_id = 2 AND id < 500000 ORDER BY id DESC LIMIT 20;
  ```
  *Plan:* `SEARCH sales USING INDEX idx_sales_cashier_history_keyset (config_id=? AND user_id=? AND id<?)` (Búsqueda B-Tree directa en el punto exacto del cursor). Tiempo promedio: **1.041 ms**.
- **Impacto:** Keyset pagination es **98.8x más rápido** y evitó recorrer el OFFSET en esta consulta sintética.

---

### Consulta 3: Reportes Globales Consolidados (Admin)
- **SQL (Agrupación por Cajero en Rango de Fechas):**
  ```sql
  SELECT user_id, COUNT(*) AS order_count, ROUND(SUM(amount_total), 2) AS grand_total
  FROM sales
  WHERE config_id = 1 AND date_order >= '2026-03-01 00:00:00' AND date_order <= '2026-03-31 23:59:59'
  GROUP BY user_id ORDER BY user_id ASC;
  ```
- **Sin índice:** `SCAN sales | USE TEMP B-TREE FOR GROUP BY` (1735.61 ms).
- **Con índice compuesto `idx_sales_reports_date`:** `SEARCH sales USING COVERING INDEX idx_sales_reports_date (config_id=? AND date_order>? AND date_order<?) | USE TEMP B-TREE FOR GROUP BY` (**346.576 ms**).

---

## 4. Resultados del Benchmark (5 Iteraciones por Consulta)

| Consulta Crítica | Latencia Mínima | Latencia Promedio | Latencia P95 | Latencia Máxima | Límite Máximo | Cumplimiento |
|---|---|---|---|---|---|---|
| **1. Búsqueda Catálogo POS** | 614.166 ms | **742.733 ms** | 929.263 ms | 929.263 ms | 3,000 ms | **CUMPLE** |
| **2. Historial Cajero (Keyset)** | 0.788 ms | **1.041 ms** | 1.341 ms | 1.341 ms | 3,000 ms | **CUMPLE** |
| **3. Reporte Consolidado Cajero** | 287.150 ms | **346.576 ms** | 433.676 ms | 433.676 ms | 3,000 ms | **CUMPLE** |
| **4. Reporte Consolidado Pagos** | 631.918 ms | **743.440 ms** | 832.000 ms | 832.000 ms | 3,000 ms | **CUMPLE** |

> [!NOTE]
> El máximo registrado en la tabla fue **929.263 ms** para SQL directo en SQLite. Se conservan las cifras históricas sin trasladarlas a la API o a Odoo.

---

## 5. Optimizaciones Técnicas Incorporadas

1. **Paginación Keyset (Cursor-Based):** Eliminación del `OFFSET` en el historial (`SearchSalesHistoryUseCase`), permitiendo paginar con `id < beforeId`. La latencia del historial real, que también valida el dueño en el diario durable, está pendiente de medir.
2. **Proyecciones Estrictas:** Lectura únicamente de las columnas estrictamente necesarias en los DTOs (`id`, `name`, `amount_total`, etc.), evitando transferencias `SELECT *` innecesarias.
3. **Índices Cubrientes (Covering Indexes):** Índices compuestos que resuelven filtros y proyecciones directamente en el árbol B-Tree sin consultar páginas de datos de la tabla.
4. **Consultas de solo lectura:** la API accede al catálogo y los reportes mediante JSON-2. El benchmark histórico mide otro motor y acceso directo al SQL.
