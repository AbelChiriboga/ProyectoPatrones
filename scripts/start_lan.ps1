[CmdletBinding()]
param(
    [string]$ServerIp,
    [switch]$CheckFirewallOnly
)

if (-not $ServerIp) {
    $ServerIp = (python -B "$PSScriptRoot/detect_lan_ip.py" --raw).Trim()
}
$privateAddress = '^((10\.\d{1,3}|172\.(1[6-9]|2\d|3[01])|192\.168)\.\d{1,3}\.\d{1,3})$'
if ($ServerIp -notmatch $privateAddress -or -not (Get-NetIPAddress -IPAddress $ServerIp -AddressFamily IPv4 -ErrorAction SilentlyContinue)) {
    throw 'Indique con -ServerIp una IPv4 privada configurada en la interfaz del servidor.'
}

Write-Host "Servidor POS en http://${ServerIp}:5173 y API en http://${ServerIp}:5038"
Write-Host 'Odoo se consulta únicamente desde el servidor por 127.0.0.1:8069. PostgreSQL queda dentro de Docker.'
Get-NetTCPConnection -LocalPort 5038,5173 -State Listen -ErrorAction SilentlyContinue |
    Select-Object LocalAddress,LocalPort,OwningProcess

if ($CheckFirewallOnly) {
    Get-NetFirewallRule -DisplayName 'PosApi-5038','PosFrontend-5173' -ErrorAction SilentlyContinue |
        Select-Object DisplayName,Enabled,Profile,Direction,Action
    return
}

Write-Host 'Ejecute estos comandos desde la raíz del repositorio y use solo los servicios que falten:'
Write-Host '  Docker: docker compose -p patrones-semana3 --env-file infra/.env -f infra/docker-compose.yml -f infra/compose.env.local up -d'
Write-Host '  Terminal API, antes del lanzador:'
Write-Host '    $env:DOTNET_ENVIRONMENT = ''Production'''
Write-Host "    python -B scripts/run-week3.py --lan-ip $ServerIp"
Write-Host "  Terminal React: npm --prefix frontend run dev -- --host $ServerIp --port 5173 --strictPort"
Write-Host "  Desde la segunda PC: python -B scripts/verify_lan.py --server-ip $ServerIp"
