# Recuperación de la versión anterior a la defensa

## Corte recuperado

Se reconstruyó el cierre del Bloque 11 de la rama local `release/defensa-2026-11-24`. La base Git es `1a3e96f897b41937d897ef42ab8650a0d0aca544`. El reflog registra la creación de esa rama el 23 de noviembre de 2026, hora de Ecuador.

El inventario local `bloque11-gyc8tz3k/inventario.json`, fechado el 23 de noviembre a las 23:03 de Ecuador, registra 75 archivos modificados o nuevos respecto de la base. El inventario de resultado añade dos rutas al aplicar los cambios del bloque dentro del repositorio. Se cotejaron los 77 SHA-256 resultantes y se heredaron 120 rutas del commit base. Los archivos externos del piloto quedaron fuera. La instrucción del Bloque 12 documenta que la reparación del UUID se pidió durante la defensa y describe el generador anterior. El archivo recuperado coincide con ese estado.

## Comparación con las versiones posteriores

La consolidación `22f64da1fa8cb68fa9758a5747cd2277ccaf1334` y la copia privada `ece8b1f945ebb7ab8f2e8b4cf90db97148e4ee6a` tienen el mismo árbol. Son instantáneas del 25 de noviembre. El registro de Defensa 15 asociado a esa publicación describe React y la API en el mismo servicio Windows. El corte recuperado conserva ASP.NET Core/Kestrel y React/Vite con arranque separado. También conserva el generador original `crypto.randomUUID()`, por lo que el fallo histórico en HTTP LAN sigue siendo una limitación de esta versión.

Se excluyen el fallback de UUID del Bloque 12, los cambios de filtros y paginación de catálogo del 13, el servicio Windows del 14 y el empaquetado integrado del 15. El código operativo posterior de multicaja y activación por horario queda fuera del corte. Se conservan las funcionalidades de caja única, roles, reportes e historial del inventario verificado.

## Saneamiento de la publicación

- Se omiten las ocho trazas crudas anteriores bajo `docs/evidencias/`, incluido el archivo `20261025-145140-02-sync_from_ui-response.txt` que contenía un token histórico. También se omiten `semana2-cambios.zip` y `docs/Informe_Semana1_POS_Odoo20.docx`. Estos archivos permanecen en su ubicación histórica.
- Se omiten UUID de operaciones, direcciones privadas de ensayos y rutas locales en la documentación y evidencias que las incluían. Las referencias a los archivos retirados se presentan como evidencia histórica. Se conservan las métricas.
- Se dejaron vacías las contraseñas de ejemplo PostgreSQL en `infra/.env.example` y `infra/.env.perf.example` y se quitó la contraseña sintética de la cadena de rendimiento en `backend/src/Pos.Api/appsettings.Performance.json`. Se conserva el resto de esas configuraciones. Se incorporaron las exclusiones de seguridad de `.gitignore`.
- La entrega usa un solo commit raíz. El historial grupal y el repositorio privado conservan sus referencias. Esta separación evita incorporar el historial con el token a la rama publicada.

## Verificación del código recuperado

El SDK resolvió C# 14.0 para la API con destino .NET 10. El build .NET Release finalizó sin advertencias ni errores. Aprobaron 153 pruebas .NET y 170 pruebas React. La compilación de producción Vite terminó correctamente. Se omitieron siete integraciones que requieren Odoo real. La verificación se realizó en una copia aislada, sin levantar servicios ni tocar datos de ejecución.

La revisión del índice contra un historial vacío señaló 75 líneas con espacios finales presentes en el corte recuperado. Se conservaron. La comprobación de cambios sin preparar con git diff --check terminó con código 0.
