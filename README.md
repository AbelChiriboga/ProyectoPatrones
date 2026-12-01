# POS Integrado con Odoo 20 Community — Entrega Final y Cierre de Calidad

Sistema POS web de grado empresarial con **Clean Architecture** en **React + ASP.NET Core (.NET 10)** integrado de forma nativa con **Odoo 20 Community** vía RPC JSON-2. Implementa catálogo de productos en tiempo real, carrito interactivo reactivo, cálculo de descuentos mediante **Strategy GoF**, cotización fiscal autoritativa, cobro en efectivo con cálculo dinámico de cambio, garantía de **idempotencia durable** ante reintentos/concurrencia, conciliación en dos fases, historial de ventas con paginación por cursor, control de acceso basado en roles (**Admin** y **Cajero**), reportes consolidados financieros y despliegue multi-PC en red local (LAN).

```text
┌──────────────┐       HTTP / JSON       ┌────────────────────────┐      RPC JSON-2      ┌─────────────────────────┐
│ React (Vite) │ ◄─────────────────────► │ ASP.NET Core (.NET 10) │ ◄──────────────────► │ Odoo 20 Community (POS) │
└──────────────┘   Bearer JWT (Roles)    └────────────────────────┘   API Key (Segura)   └─────────────────────────┘
                                                     │                                                │
                                            Diario Durable (.claim)                             PostgreSQL 16
```

---

## 1. Documentación Clave del Proyecto

- **[Matriz de Trazabilidad Integral](docs/MATRIZ_TRAZABILIDAD.md):** Auditoría 100% de requisitos funcionales (RF-01 a RF-21), reglas de negocio (RN-01 a RN-08), requisitos no funcionales, pruebas P01 a P15 y commits del repositorio.
- **[Decisiones de Diseño](docs/DECISIONES_DISENO.md):** Fundamentación técnica de las 9 decisiones arquitectónicas y patrones GoF (Adapter, Strategy, Durable Claim, MVP, Keyset Pagination y CORS por origen explícito).
- **[Benchmark 1M y validación de defensa](docs/BENCHMARK_1M.md)**. PostgreSQL sintético precargado, mediciones HTTP del POS estable y piloto ORM aislado. Queda pendiente medir el POS Odoo masivo por HTTP desde dos equipos.
- **[Guía de Despliegue en Red Local (LAN)](docs/GUIA_DESPLIEGUE_LAN.md):** Checklist de conectividad, configuración de firewall y verificación paso a paso para entorno multi-PC.
- **[Especificación SDD Semana 3](docs/sdd/semana3/especificacion.md)** y **[Progreso SDD](docs/sdd/semana3/PROGRESS.md):** Especificación de arquitectura y trazabilidad ágil.

---

## 2. Prerrequisitos y Estructura del Repositorio

- **Git**, **.NET 10 SDK**, **Python 3.10+**, **Node.js 20+** y **Docker Desktop** con soporte para Compose v2.
- Shell recomendada: **PowerShell**.
- Puertos estándar:
  - Backend API: `5038` en loopback por defecto; LAN habilitada con una IP privada explícita
  - Frontend UI: `5173` en localhost o en la IP privada seleccionada
  - Odoo 20 POS: `8069` (loopback `127.0.0.1:8069`)
  - PostgreSQL del POS y del benchmark de defensa en redes Docker separadas, sin puertos publicados en el host

---

## 3. Guía de Ejecución Rápida

### A. Modo Local Estándar (Una Sola Máquina)

1. **Iniciar Odoo y PostgreSQL en Docker:**
   ```powershell
   docker compose -p patrones-semana3 --env-file infra/.env -f infra/docker-compose.yml -f infra/compose.env.local up -d
   ```

2. **Iniciar Backend API (.NET 10):**
   ```powershell
   python -B scripts/run-week3.py
   ```
   *La API escucha en `http://localhost:5038`. Swagger UI y `/openapi/v1.json` están disponibles solo en Development.*

3. **Iniciar Frontend React:**
   ```powershell
   npm --prefix frontend run dev -- --host localhost --port 5173 --strictPort
   ```
   *Acceso en `http://localhost:5173`.*

### B. Modo Red Local (LAN Multi-PC)

En el servidor, ejecutar `.\scripts\start_lan.ps1` para detectar la IPv4 privada, comprobar los puertos y obtener los comandos de arranque. El script imprime las instrucciones y consulta el estado; los servicios se inician desde sus propias terminales. Arrancar Odoo y PostgreSQL con el proyecto `patrones-semana3` y su override local, igual que en modo local.

Para la demostración LAN se usa `Production`, con `python -B scripts/run-week3.py --lan-ip <IP_SERVIDOR>` y Vite vinculado a esa IP en 5173. El lanzador habilita la API solo en loopback y en la IP seleccionada; CORS permite el origen exacto de Vite. El cliente abre `http://<IP_SERVIDOR>:5173` y React resuelve la API en el mismo host, puerto 5038, cuando `VITE_API_URL` no está definida. Ver el procedimiento y el diagnóstico desde la segunda PC en la [guía LAN](docs/GUIA_DESPLIEGUE_LAN.md).

El lanzador conserva la precedencia por clave: entorno explícito, User Secrets solo en Development, respaldo `infra/backend.env.local` para claves ausentes y valores JSON de la API. `DOTNET_ENVIRONMENT` prevalece sobre `ASPNETCORE_ENVIRONMENT`. En Production, antes de arrancar, deben estar disponibles la conexión Odoo, el ID del POS, la firma JWT y los operadores/roles existentes mediante entorno o respaldo local. Un operador sin rol configurado mantiene el valor predeterminado `Cashier`. El login POS usa estas cuentas, independientes de Odoo.

### C. Arranque y comprobación para la defensa

Seguir el [orden de arranque del ensayo](docs/GUIA_DESPLIEGUE_LAN.md#servidor-windows) y, si corresponde, preparar las [cuentas privadas de demostración](docs/GUIA_DESPLIEGUE_LAN.md#cuentas-autorizadas-para-el-ensayo). La guía incluye diagnóstico desde la segunda PC sin Python y recuperación ante conflictos de puerto. El [cierre operativo](docs/BENCHMARK_1M.md#defensa-07--cierre-operativo-del-23-de-noviembre-de-2026) registra lo comprobado y lo pendiente.

En la PC servidora, desde la raíz, ejecutar `./scripts/start_lan.ps1`. Usar la IPv4 privada que indique. Si hay más de una interfaz y la indicada no alcanza a la segunda PC, ejecutar el diagnóstico con `-ServerIp` y la IPv4 privada de la interfaz compartida. Revisar los PID de 5038 y 5173 y usar una sola instancia de cada servicio. Si los contenedores preparados están detenidos, iniciarlos con `docker compose -p patrones-semana3 --env-file infra/.env -f infra/docker-compose.yml -f infra/compose.env.local start db odoo`.

En terminales independientes, sustituir `IP_ACTUAL` por la dirección indicada en ambos comandos.

```powershell
# API, terminal 1
$env:DOTNET_ENVIRONMENT = 'Production'
python -B scripts/run-week3.py --lan-ip IP_ACTUAL

# React, terminal 2
npm --prefix frontend run dev -- --host IP_ACTUAL --port 5173 --strictPort
```

En la PC cliente, ejecutar `python -B scripts/verify_lan.py --server-ip IP_ACTUAL` y abrir `http://IP_ACTUAL:5173`. Con el cajero propietario, buscar un producto, cotizar el carrito y consultar la venta histórica P09. Con un segundo cajero, comprobar que P09 no aparece en su historial. Con Admin, abrir el reporte y comprobar las cajas y los totales. Para probar búsquedas positivas de clientes y por código de barras, usar los datos de demostración indicados abajo. Una venta nueva requiere autorización explícita. Odoo escucha en `127.0.0.1:8069` y PostgreSQL queda dentro de Docker.

Para habilitar las comprobaciones por rol, cada integrante autorizado puede añadir sus cuentas en privado al mecanismo vigente. En el JSON local ignorado `infra/backend.env.local` o en el entorno que inicia la API, usar tres claves por cuenta `Auth__Operators__N__Username`, `Auth__Operators__N__Password` y `Auth__Operators__N__Role`. Elegir los dos índices consecutivos libres siguientes y configurar respectivamente `Admin` y `Cashier`, conservando la cuenta existente. Si esa misma clave ya está configurada en el entorno, ese valor prevalece. En Development también se admiten las claves de User Secrets `Auth:Operators:N:Username`, `Auth:Operators:N:Password` y `Auth:Operators:N:Role`. Reiniciar solo la API de esa ejecución para cargar cambios. Comprobar permisos, P09 y búsquedas sin escribir ventas con `python -B scripts/verify_defense06.py --port 55006 --output docs/evidencias/defensa06_http_repeticion.json`. Usar un archivo de salida nuevo en cada repetición y ejecutar en el entorno de configuración que se desea verificar.

Para una demostración positiva, preparar en un Odoo de demostración autorizado un contacto activo de tipo contacto, con nombre, referencia interna y `customer_rank > 0`, compartido o de la compañía de la caja configurada. Usar el formulario o la importación soportada de Odoo y validar el rango de cliente por ORM. Preparar un producto vendible y disponible en el POS, con nombre, código interno y código de barras único. Buscar el contacto por nombre y referencia exacta y el producto por sus tres campos. El selector de cliente sirve para consulta. La venta continúa usando su contrato actual. La prueba por HTTP en el POS estable requiere registros elegibles en esa instalación y autorización para prepararlos.

---

## 4. Endpoints de la API y Control de Acceso

Todos los endpoints implementan **versionamiento dual** (`/api/v1/...` formal y `/api/...` retrocompatible) e inyectan las cabeceras `X-Api-Version: 1.0` y `api-supported-versions: 1.0`.

| Método | Ruta | Rol Requerido | Propósito / Contrato | Códigos de Estado |
|---|---|---|---|---|
| `POST` | `/api/v1/auth/login` | Público | Autenticación de operador y emisión de Bearer JWT con claims | `200`, `400`, `401` |
| `GET` | `/api/v1/pos/sessions/active` | `Cashier`, `Admin` | Consulta de la sesión activa de Odoo POS | `200`, `401`, `502` |
| `GET` | `/api/v1/products?search=&limit=` | `Cashier`, `Admin` | Catálogo de productos vendibles (`sale_ok`, `available_in_pos`) | `200`, `401` |
| `GET` | `/api/v1/discounts` | `Cashier`, `Admin` | Lista de políticas de descuento activas (`none`, `promo-10`, `bulk-15`) | `200`, `401` |
| `POST` | `/api/v1/sales/preview` | `Cashier`, `Admin` | Cálculo provisional de subtotal y descuento en backend | `200`, `400`, `401` |
| `POST` | `/api/v1/sales/quote` | `Cashier`, `Admin` | Cotización oficial en Odoo con desglose fiscal de impuestos | `200`, `400`, `401`, `409`, `502` |
| `POST` | `/api/v1/sales` | `Cashier`, `Admin` | Registro de venta en Odoo e idempotencia con diario durable | `200`, `202`, `400`, `401`, `409`, `502` |
| `GET` | `/api/v1/sales/operations/{uuid}` | `Cashier`, `Admin` | Conciliación de estado de operación por identificador único | `200`, `401`, `404` |
| `GET` | `/api/v1/sales/history?search=&beforeId=` | `Cashier`, `Admin` | Historial paginado keyset filtrado por el cajero autenticado | `200`, `401` |
| `GET` | `/api/v1/sales/{id}` | `Cashier`, `Admin` | Detalle fiscal y líneas de una orden confirmada | `200`, `401`, `404` |
| GET | /api/v1/customers?search=&limit= | Cashier, Admin | Selección de consulta por nombre o referencia. No se asocia a la venta | 200, 400, 401, 502 |
| `GET` | `/api/v1/reports/sales?from=&to=` | **`Admin`** | Reporte agregado por caja, empleado POS y método de pago, en la compañía autorizada | `200`, `401`, `403` |
| `GET` | `/openapi/v1.json` / `/swagger` | Público en Development | Documentación OpenAPI interactiva con soporte Bearer JWT | `200` en Development, `404` fuera de Development |

---

## 5. Resumen de Calidad y Pruebas Automatizadas

La siguiente tabla conserva el registro histórico de pruebas en la base de la entrega. Las comprobaciones de defensa se registran en el [seguimiento SDD](docs/sdd/semana3/PROGRESS.md).

```powershell
# 1. Pruebas Unitarias y de Componentes Frontend (156 pruebas en 14 archivos)
npm --prefix frontend test

# 2. Compilación de Producción Frontend (0 errores)
npm --prefix frontend run build

# 3. Pruebas Unitarias y de Contrato Backend .NET 10 (139 pruebas)
$artifacts = Join-Path ([System.IO.Path]::GetTempPath()) ('pos-test-' + [guid]::NewGuid().ToString('N'))
dotnet test backend/tests/Pos.UnitTests --artifacts-path $artifacts

# 4. Pruebas Automatizadas Python (11 pruebas)
py -B scripts/test_run_week3.py
py -B scripts/test_lan_scripts.py
```

### Tabla de Resultados de Verificación

| Suite de Pruebas | Entorno / Motor | Pruebas | Estado |
|---|---|---|---|
| Pos.UnitTests (Dominio, Aplicación, Infraestructura) | .NET 10 SDK / xUnit | 111 | **100% Aprobadas** |
| [ApiContractTests](backend/tests/Pos.UnitTests/Contract/ApiContractTests.cs) (Contratos HTTP, Versionamiento, E2E) | WebApplicationFactory / xUnit | 28 | **100% Aprobadas** |
| frontend/src (Dominio, Aplicación, MVP UI, Flujo Odoo POS) | Vitest / Testing Library | 156 | **100% Aprobadas** |
| [test_run_week3.py](scripts/test_run_week3.py) (Precedencia de configuración) | Python unittest | 6 | **100% Aprobadas** |
| [test_lan_scripts.py](scripts/test_lan_scripts.py) (Diagnóstico y verificación LAN) | Python unittest | 5 | **100% Aprobadas** |
| **Total de Pruebas Automatizadas** | | **306** | **100% Aprobadas** |
| Pos.IntegrationTests (Integración real con Odoo) | .NET 10 / xUnit | 5 | Omitidas (sin Odoo activo) |
| [semana3-p09.json](docs/evidencias/semana3-p09.json) (Venta real en Odoo) | Integración Real | 1 | Histórica Verificada |

---

## 6. Patrones de Diseño Aplicados y Verificados

1. **Adapter / Anti-Corruption Layer (GoF Estructural):** Aísla el dominio de los formatos RPC y esquemas relacionales heterogéneos de Odoo 20 (`OdooSaleGateway`, `OdooSalesReportGateway`).
2. **Strategy (GoF Comportamiento):** Extensibilidad desacoplada de promociones y descuentos (`IDiscountPolicy`, `Promo10DiscountPolicy`, `Bulk15DiscountPolicy`).
3. **Idempotent Operation Journal / Durable Claim (Integración Empresarial):** Garantiza atomicidad y no duplicación ante fallos de red y concurrencia mediante claims con huella SHA-256 (`FileSaleOperationStore`).
4. **Model-View-Presenter (MVP) y Reactive Observer:** Desacopla la lógica de presentación del renderizado React (`salesPresenter`, `catalogPresenter`, `salesErrors`).
5. **Keyset Pagination (Patrón de Datos):** La paginación por cursor evita descartar todas las filas anteriores con un OFFSET. La latencia depende de los índices, los filtros y el adaptador consultado.
6. **Policy-Based Authorization:** Control de acceso declarativo basado en claims de rol (`RequireAdminRole`, `RequireCashierRole`) sin hardcodeo en controladores.
