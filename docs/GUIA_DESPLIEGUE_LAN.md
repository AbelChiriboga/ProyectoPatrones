# Demostración del POS en dos equipos por LAN

El cliente usa React en 5173 y la API ASP.NET Core en 5038. Odoo se conserva en `127.0.0.1:8069` en la PC servidora. PostgreSQL queda en la red interna de Docker. Las comprobaciones de cierre desde terminal se ejecutaron en la PC servidora. La segunda PC queda a cargo del usuario.

## Servidor Windows

1. Desde la raíz de `ProyectoPatrones`, comprobar los contenedores preparados. Si figuran detenidos, ejecutar `start` con la misma configuración.

   ```powershell
   docker info --format '{{.ServerVersion}}'
   docker compose -p patrones-semana3 --env-file infra/.env -f infra/docker-compose.yml -f infra/compose.env.local ps -a
   docker compose -p patrones-semana3 --env-file infra/.env -f infra/docker-compose.yml -f infra/compose.env.local start db odoo
   curl.exe --noproxy '*' -sS -o NUL -w '%{http_code}' http://127.0.0.1:8069/web/login
   ```

   Esperar HTTP 200 de Odoo. Si el motor Linux no está disponible, habilitarlo y repetir `ps -a`. Si faltan los contenedores o archivos locales preparados, recuperar la configuración de esta instalación antes de continuar. El override local conserva Odoo en loopback. El Compose LAN alternativo corresponde a instalaciones separadas.

2. Obtener la dirección IPv4 actual y comprobar los puertos. Si el detector elige otra interfaz, consultar `Get-NetIPAddress -AddressFamily IPv4` y pasar a `start_lan.ps1` la dirección de la red compartida con la segunda PC.

   ```powershell
   $serverIp = (python -B scripts/detect_lan_ip.py --raw).Trim()
   ./scripts/start_lan.ps1 -ServerIp $serverIp
   Get-NetTCPConnection -LocalPort 5038,5173 -State Listen -ErrorAction SilentlyContinue |
       Select-Object LocalAddress,LocalPort,OwningProcess
   ```

   Si hay un puerto ocupado, verificar de quién es el proceso. Consultar en privado `Get-CimInstance Win32_Process -Filter "ProcessId=PID" | Select-Object Name,ParentProcessId,CommandLine`, sustituyendo `PID` por el valor anterior. Si es el POS de esta ruta y hay que cambiar la IP o la configuración, cerrarlo con Ctrl+C en su terminal y reiniciar solo ese servicio. Si pertenece a otra aplicación o no se identifica, preservar el proceso y resolver el conflicto con su responsable. Si React llama a otro host, revisar `VITE_API_URL` y los archivos locales de Vite.

3. Abrir dos terminales desde la raíz. Sustituir `IP_DEL_SERVIDOR` por la dirección comprobada en ambas. Para el ensayo por roles, preparar primero la terminal de la API con el procedimiento siguiente.

   ```powershell
   # Terminal 1, API
   $serverIp = 'IP_DEL_SERVIDOR'
   $env:DOTNET_ENVIRONMENT = 'Production'
   python -B scripts/run-week3.py --lan-ip $serverIp

   # Terminal 2, React
   $serverIp = 'IP_DEL_SERVIDOR'
   npm --prefix frontend run dev -- --host $serverIp --port 5173 --strictPort
   ```

   El lanzador conserva el acceso por loopback, agrega la escucha LAN para esa IP y permite el origen exacto de React. En Production se cargan las credenciales existentes de conexión a Odoo, JWT y operadores desde el entorno o el archivo privado local. Swagger y OpenAPI devuelven 404.

## Cuentas autorizadas para el ensayo

El orden es entorno explícito, User Secrets en Development, respaldo `infra/backend.env.local` para claves pendientes y JSON de la API. `DOTNET_ENVIRONMENT` prevalece sobre `ASPNETCORE_ENVIRONMENT`. El JSON privado local es plano y está ignorado por Git. En el cierre, la cuenta configurada es `cajero1` en el índice 0 con rol `Cashier`. Conservarla para P09.

Ejecutar este bloque en la terminal que iniciará la API solo si se dispone de dos cuentas autorizadas por el responsable. Las contraseñas se piden con entrada oculta y se mantienen en el entorno de esa terminal y sus procesos hijos. Para persistirlas, el responsable puede añadir esas mismas seis claves al objeto JSON privado `infra/backend.env.local`, conservando las demás entradas.

```powershell
$env:DOTNET_ENVIRONMENT = 'Production'
$local = Get-Content -LiteralPath 'infra/backend.env.local' -Raw | ConvertFrom-Json
$keys = @($local.PSObject.Properties.Name) + @(Get-ChildItem Env: | Select-Object -ExpandProperty Name)
Remove-Variable local
if ($keys -match '^Auth(__|:)Operators(__|:)[12](__|:)') {
    throw 'Los índices 1 o 2 ya están configurados. Conserve los operadores existentes.'
}
$admin = (Read-Host 'Nombre de la cuenta Admin autorizada').Trim()
$cashier = (Read-Host 'Nombre de la cuenta del segundo cajero autorizado').Trim()
if (-not $admin -or -not $cashier -or $admin -eq $cashier -or 'cajero1' -in @($admin,$cashier)) {
    throw 'Indique dos nombres nuevos y distintos de cajero1.'
}
$accounts = @{ 1 = @{ Name = $admin; Role = 'Admin' }; 2 = @{ Name = $cashier; Role = 'Cashier' } }
foreach ($index in 1,2) {
    $account = $accounts[$index]
    $password = Read-Host "Contraseña autorizada para $($account.Name)" -AsSecureString
    try {
        if ($password.Length -eq 0) { throw 'La contraseña es obligatoria.' }
        $prefix = 'Env:Auth__Operators__' + $index + '__'
        Set-Item -LiteralPath ($prefix + 'Username') -Value $account.Name
        Set-Item -LiteralPath ($prefix + 'Role') -Value $account.Role
        Set-Item -LiteralPath ($prefix + 'Password') -Value (
            [pscredential]::new($account.Name, $password).GetNetworkCredential().Password
        )
    } finally {
        $password.Dispose()
    }
}
```

En esa misma terminal, antes de iniciar la API del ensayo, repetir la lectura HTTP con un archivo nuevo. El verificador espera la instalación estable local y termina su API temporal. La operación P09 se consulta solo si ya está confirmada en el diario.

```powershell
$evidence = 'docs/evidencias/defensa07_roles_' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json'
python -B scripts/verify_defense06.py --port 55007 --output $evidence
```

Resultados esperados en v1 y legacy. Admin obtiene 200 y los totales de sus cajas coinciden con lecturas JSON-2 independientes. El propietario obtiene 200 en historial, detalle y operación. Para el segundo cajero, el historial responde 200 sin P09 y el detalle y la operación devuelven 404. Sin JWT, las rutas protegidas devuelven 401. El cajero recibe 403 en reportes. Si hay casos bloqueados, revisar el motivo informado antes del ensayo.

## Segunda PC

Obtener la IPv4 del servidor y ejecutar desde una copia del repositorio el diagnóstico de TCP, HTTP, CORS y versión de API.

```powershell
$serverIp = Read-Host 'IPv4 actual de la PC servidora'
python -B scripts/verify_lan.py --server-ip $serverIp
```

### Sin Python en el cliente

```powershell
$serverIp = Read-Host 'IPv4 actual de la PC servidora'
$api = 'http://' + $serverIp + ':5038'
$ui = 'http://' + $serverIp + ':5173'
foreach ($port in 5038,5173,8069,5432) {
    [pscustomobject]@{ Port = $port; Open = (Test-NetConnection $serverIp -Port $port -InformationLevel Quiet) }
}
foreach ($url in "$ui/", "$api/openapi/v1.json", "$api/api/v1/discounts", "$api/api/discounts") {
    curl.exe --noproxy '*' -sS --max-time 5 -o NUL -w "%{http_code} %{url_effective}\n" $url
}
$corsHeaders = @('-H', "Origin: $ui", '-H', 'Access-Control-Request-Method: POST',
                 '-H', 'Access-Control-Request-Headers: content-type,authorization')
curl.exe --noproxy '*' -sS --max-time 5 -o NUL -D - -X OPTIONS "$api/api/v1/auth/login" @corsHeaders
```

Esperar TCP abierto en 5038/5173 y cerrado en 8069 desde la segunda PC, HTTP 200 para React, 404 para OpenAPI, 401 para ambas rutas de descuentos y 204 con `Access-Control-Allow-Origin` igual al origen de React. El resultado de 5432 sirve para diagnóstico. Si responde, ejecutar en el servidor `docker inspect patrones-semana3-db-1 --format '{{json .HostConfig.PortBindings}}'` y comprobar que devuelve `{}`. En el cierre, 5432 tenía una escucha del PostgreSQL del host y los contenedores del POS y del benchmark carecían de publicación. Ante un error CORS, contrastar esquema, host y puerto con la configuración del servidor. Ante un fallo TCP, revisar dirección, interfaz, perfil de red y reglas vigentes con el responsable.

### Recorrido manual

1. El usuario abre `http://IP_DEL_SERVIDOR:5173` en el navegador de la segunda PC. Entra con el cajero propietario, busca un producto por nombre y código interno, cotiza sin confirmar cobro y abre P09 en historial y detalle.
2. Con las cuentas autorizadas preparadas, el segundo cajero comprueba que P09 no aparece. Admin abre el reporte de cajas y coteja totales. El comando HTTP anterior prueba además las rutas directas de detalle y operación en ambos alias.
3. Para las búsquedas positivas, preparar datos en una instancia Odoo de demostración autorizada. Crear un contacto activo de tipo `contact`, compartido o de la compañía de la caja, con nombre, referencia y `customer_rank > 0`. Usar la importación soportada de `res.partner` si expone esos campos o el ORM de la instancia de demostración. En `product.template`, usar nombre, código interno, código de barras único, `sale_ok` y `available_in_pos`. Basta un contacto y un producto. Buscar cliente por nombre parcial y referencia exacta. Buscar producto por nombre, código interno parcial y código de barras exacto. El selector de cliente es de consulta.
4. Una venta nueva requiere autorización explícita. Al terminar, cerrar solo los procesos iniciados para el ensayo y conservar los contenedores preparados con sus volúmenes.

En el piloto ya existen `Cliente piloto D06 0020` con referencia `D06-C-0020` y `Producto piloto D06 0020` con código `D06-P-0020` y código de barras `9906000000020`. Sus coincidencias se verificaron por ORM en el piloto aislado. [Medición y alcance](BENCHMARK_1M.md#defensa-07--cierre-operativo-del-23-de-noviembre-de-2026)

## Demostración local con datos del piloto

El piloto `patrones-defensa06-odoo` usa la base `pos_defense06_pilot` y conserva sus 200 clientes, 200 productos y 20 órdenes sintéticas. Ejecutar desde la raíz de `ProyectoPatrones` en la misma PC Windows que tiene los volúmenes preparados. El lanzador local está en `../defensa09-local/ejecutar_piloto.py`. Reutiliza la base del piloto, comprueba las etiquetas Docker y los puertos, emplea una clave JSON-2 temporal, crea los tres operadores solo en memoria y usa el diario exclusivo `../defensa09-local/diario-piloto`. Conservar ese diario si se desea comprobar propiedad de las órdenes.

```powershell
python -B ../defensa09-local/ejecutar_piloto.py --serve --box A
```

El programa solicita con entrada oculta una contraseña privada distinta para cada operador efímero: `piloto-admin` (Admin), `piloto-caja-a` y `piloto-caja-b` (Cashier). Usar únicamente esas cuentas y las contraseñas elegidas para esta ejecución. Puede iniciar sesión el usuario en `http://127.0.0.1:15173` desde la PC servidora. La API apunta a `http://127.0.0.1:15049` con CORS para ese único origen de React. Odoo queda en `127.0.0.1:18069` con el filtro de base exacto y PostgreSQL queda sin publicación. Si alguno de estos puertos está ocupado, identificar el propietario antes de continuar.

1. Con `piloto-caja-a`, buscar el cliente por `Cliente piloto D06 0020` o `D06-C-0020` y el producto por `D06-P-0020` o `9906000000020`. Limpiar cada búsqueda, cotizar el producto y omitir la confirmación del cobro. La selección de cliente es de consulta.
2. Abrir una orden existente del historial de la caja A con su propietario. Entrar como `piloto-caja-b` en ese mismo despliegue y comprobar que la orden de A no aparece. Para comprobar el caso inverso, cerrar el piloto y arrancar con `--serve --box B`.
3. Con `piloto-admin`, abrir el consolidado. Debe incluir las dos cajas autorizadas y los dos métodos de efectivo del lote. Sin fechas, el resultado de referencia es 20 órdenes y USD 437,00. Consultar un rango y usar «Limpiar filtros» para regresar al total general.
4. Pulsar Enter en la terminal del piloto para cerrar .NET y React y revocar la clave Odoo. Vence en una hora si se interrumpe el equipo antes de la revocación. El lanzador conserva volúmenes y diario y devuelve al contenedor PostgreSQL del piloto a su estado inicial. El POS estable utiliza los puertos 5038 y 5173 y la guía de arranque de la primera sección. Si ya está en ejecución desde el repositorio correcto, basta volver a su URL; no reutilizar la URL ni las credenciales efímeras del piloto.

Para repetir solo lecturas y comparar resultados con ambas cajas, usar un nombre de evidencia nuevo:

```powershell
$evidence = 'docs/evidencias/defensa09_piloto_' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json'
python -B ../defensa09-local/ejecutar_piloto.py --verify --output $evidence
```

El modo `--verify` exige que las 20 operaciones ya existan con propiedad comprobable. El modo `--seed` corresponde al lote previamente autorizado y utiliza los mismos UUID para cada caja y posición. Si detecta una operación existente o incierta, consulta su resultado y conserva su UUID. Para una demostración ordinaria usar `--serve` o `--verify`. [Evidencia y límites de escala](BENCHMARK_1M.md#defensa-09--datos-de-demostración-del-23-de-noviembre-de-2026)

## Piloto en la LAN autorizada

**HTTP en LAN no cifra las credenciales.** Usar una red autorizada y solo las cuentas efímeras de demostración, con contraseñas distintas de las del POS estable. El perfil y las reglas del firewall se conservan.

### Arranque y cierre en la PC servidora

Desde la raíz de `ProyectoPatrones`, cerrar primero cualquier ejecución anterior del piloto con Enter en su propia terminal. Detectar la IPv4 actual y comprobar que pertenece a la interfaz de la red compartida con la segunda PC.

```powershell
$serverIp = (python -B scripts/detect_lan_ip.py --raw).Trim()
Get-NetIPAddress -AddressFamily IPv4 -IPAddress $serverIp | Select-Object InterfaceAlias,IPAddress,AddressState
python -B ../defensa09-local/ejecutar_piloto.py --serve --box A --lan-ip $serverIp
```

El lanzador comprueba que la IPv4 sea privada, esté asignada y su interfaz esté conectada. React escucha en `http://IP_ACTUAL:15173` y usa `http://IP_ACTUAL:15049`. La API mantiene además `127.0.0.1:15049` y solo permite el origen React de esta ejecución. Odoo queda en `127.0.0.1:18069`. PostgreSQL del piloto permanece en su red interna. Los tres operadores de la sección local se configuran con entrada oculta al arrancar.

Para cambiar de caja, pulsar **Enter en la terminal del piloto** y esperar la revocación. Volver a ejecutar el mismo comando con `--box B`, usando la IP vigente. Para volver al POS estable, cerrar el piloto y abrir la URL del POS estable en el puerto `5173`. El API estable conserva `5038` y su arranque se describe en «Servidor Windows». Para probar el piloto desde la misma PC, quitar `--lan-ip` y abrir `http://127.0.0.1:15173`.

Para repetir el ensayo de solo lectura desde la PC servidora por su propia IPv4, cerrar antes el modo interactivo y usar un archivo de evidencia nuevo.

```powershell
$evidence = 'docs/evidencias/defensa11_ipv4_' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json'
python -B ../defensa09-local/ejecutar_piloto.py --verify --lan-ip $serverIp --output $evidence
```

### Comprobación en la segunda PC

Con Python y una copia del repositorio, desde su raíz:

```powershell
$serverIp = Read-Host 'IPv4 actual de la PC servidora'
python -B scripts/verify_lan.py --server-ip $serverIp --api-port 15049 --ui-port 15173 --odoo-port 18069
```

Sin Python, usar PowerShell y el curl de Windows:

```powershell
$serverIp = Read-Host 'IPv4 actual de la PC servidora'
$ui = 'http://' + $serverIp + ':15173'
$api = 'http://' + $serverIp + ':15049'
foreach ($port in 15173,15049,18069) {
    [pscustomobject]@{ Port = $port; Open = (Test-NetConnection $serverIp -Port $port -InformationLevel Quiet) }
}
foreach ($url in "$ui/", "$api/api/v1/discounts", "$api/openapi/v1.json") {
    curl.exe --noproxy '*' -sS --max-time 5 -o NUL -w "%{http_code} %{url_effective}\n" $url
}
$cors = @('-H', "Origin: $ui", '-H', 'Access-Control-Request-Method: POST',
          '-H', 'Access-Control-Request-Headers: Content-Type')
curl.exe --noproxy '*' -sS --max-time 5 -o NUL -D - -X OPTIONS "$api/api/v1/auth/login" @cors
```

Esperar TCP abierto en 15173 y 15049, cerrado en 18069, HTTP 200 en React, 401 en la API sin JWT, 404 en OpenAPI y CORS 204 con `Access-Control-Allow-Origin` igual a la URL de React. Confirmar el aislamiento de PostgreSQL por la publicación vacía del contenedor `patrones-defensa06-odoo-db-1`. Otro servicio PostgreSQL del host puede escuchar en 5432.

El usuario abre React en la segunda PC y sigue el recorrido anterior. Probar `D06-C-0020` y `9906000000020`, cotizar **sin confirmar cobro**, revisar las 20 órdenes y USD 437,00 en el reporte Admin y comprobar el historial del propietario y el del otro cajero. Hacer el cambio A/B con cierre normal. Las mediciones de la PC servidora no sustituyen esta prueba física.

### Recuperación ante un cambio de red

Ante `10049/EADDRNOTAVAIL`, la IPv4 ya no está enlazada a una interfaz activa. Cerrar solo el piloto si aún está abierto, ejecutar de nuevo el detector y revisar `Get-NetIPAddress -AddressFamily IPv4`. Si se eligió un adaptador virtual, usar la dirección de la interfaz que realmente comparte red con el cliente. Arrancar con esa IP y actualizar la URL del cliente. Si hay un puerto ocupado, consultar `Get-NetTCPConnection -LocalPort 15049,15173,18069 -State Listen` e identificar el propietario. Si el cliente no conecta aunque el servidor responda por su propia IPv4, revisar la red con el responsable sin cambiar perfiles ni firewall. El modo local y el POS estable son las alternativas.
