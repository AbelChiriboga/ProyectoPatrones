#!/usr/bin/env python3
"""Comprueba conectividad LAN por HTTP/TCP, sin autenticación ni escrituras comerciales."""

import argparse
import json
import os
import socket
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

# Intentar importar detector de IP local
try:
    from detect_lan_ip import get_lan_ip
except ImportError:
    def get_lan_ip():
        return '127.0.0.1'


def check_tcp_port(host: str, port: int, timeout_sec: float = 3.0) -> dict:
    """Verifica si un puerto TCP está abierto y aceptando conexiones."""
    start = time.perf_counter()
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    s.settimeout(timeout_sec)
    try:
        s.connect((host, port))
        elapsed_ms = (time.perf_counter() - start) * 1000.0
        return {"status": "PASS", "open": True, "latency_ms": round(elapsed_ms, 2), "error": None}
    except Exception as e:
        elapsed_ms = (time.perf_counter() - start) * 1000.0
        return {"status": "FAIL", "open": False, "latency_ms": round(elapsed_ms, 2), "error": str(e)}
    finally:
        s.close()


def check_http_endpoint(url: str, method: str = 'GET', headers: dict = None, timeout_sec: float = 5.0) -> dict:
    """Conserva únicamente código HTTP y encabezados públicos necesarios."""
    start = time.perf_counter()
    request = urllib.request.Request(url, method=method, headers=headers or {})
    public_headers = ("access-control-allow-origin", "x-api-version", "api-supported-versions")
    try:
        with urllib.request.urlopen(request, timeout=timeout_sec) as response:
            status = response.status
            selected = {name: response.headers[name] for name in public_headers if name in response.headers}
    except urllib.error.HTTPError as error:
        with error:
            status = error.code
            selected = {name: error.headers[name] for name in public_headers if name in error.headers}
    except OSError as error:
        return {"status": "FAIL", "http_status": 0, "headers": {},
                "latency_ms": round((time.perf_counter() - start) * 1000, 2),
                "error": type(error).__name__}

    return {"status": "PASS" if 200 <= status < 400 else "FAIL", "http_status": status,
            "headers": selected, "latency_ms": round((time.perf_counter() - start) * 1000, 2),
            "error": None if status < 400 else f"HTTP {status}"}


def check_cors_preflight(base_url: str, client_origin: str) -> dict:
    """Verifica el handshake CORS (OPTIONS preflight) para un origen cliente en la LAN."""
    url = f"{base_url.rstrip('/')}/api/v1/auth/login"
    headers = {
        "Origin": client_origin,
        "Access-Control-Request-Method": "POST",
        "Access-Control-Request-Headers": "Content-Type,Authorization"
    }
    result = check_http_endpoint(url, method='OPTIONS', headers=headers)
    
    allow_origin = result.get("headers", {}).get("access-control-allow-origin", "")
    cors_passed = (
        result["http_status"] in [200, 204] and
        allow_origin == client_origin
    )
    result["cors_passed"] = cors_passed
    result["allow_origin_header"] = allow_origin
    result["status"] = "PASS" if cors_passed else "FAIL"
    return result


def run_lan_verification(server_ip: str, client_ip: str, api_port: int, ui_port: int,
                         odoo_port: int, report_file: str = None, development: bool = False) -> dict:
    api_url = f"http://{server_ip}:{api_port}"
    ui_origin = f"http://{server_ip}:{ui_port}"
    results = {
        "timestamp": datetime.now(timezone.utc).isoformat(),
        "server_ip": server_ip,
        "client_ip": client_ip,
        "ports": {},
        "http_checks": {},
    }

    for name, port, expect_open in [("Backend API", api_port, True), ("Frontend UI", ui_port, True)]:
        result = check_tcp_port(server_ip, port)
        result["status"] = "PASS" if result["open"] == expect_open else "FAIL"
        results["ports"][name] = result
    # Desde otro equipo, Odoo no debe estar expuesto en la IP LAN del host.
    odoo = check_tcp_port(server_ip, odoo_port)
    odoo["status"] = "FAIL" if odoo["open"] else "PASS"
    results["ports"]["Odoo privado"] = odoo

    def expect(name, result, passed):
        result["status"] = "PASS" if passed else "FAIL"
        results["http_checks"][name] = result

    for name, path in [("openapi_spec", "/openapi/v1.json"), ("swagger", "/swagger")]:
        docs = check_http_endpoint(api_url + path)
        expect(name, docs, docs["http_status"] == (200 if development else 404))

    for name, path in [("api_versioning", "/api/v1/discounts"), ("api_legacy", "/api/discounts")]:
        response = check_http_endpoint(api_url + path)
        expect(name, response, response["http_status"] == 401 and response["headers"].get("x-api-version") == "1.0")

    cors = check_cors_preflight(api_url, ui_origin)
    expect("cors_preflight", cors, cors["cors_passed"])
    denied = check_cors_preflight(api_url, "http://pos-origen-no-autorizado.invalid")
    expect("cors_denied", denied, denied["http_status"] in [200, 204] and not denied["allow_origin_header"])

    ui = check_http_endpoint(ui_origin + "/")
    expect("frontend_ui", ui, ui["http_status"] == 200)
    checks = [*results["ports"].values(), *results["http_checks"].values()]
    results["overall_status"] = "PASS" if all(check["status"] == "PASS" for check in checks) else "FAIL"

    print(f"Servidor {server_ip}, cliente indicado {client_ip}, origen CORS {ui_origin}")
    for group in ("ports", "http_checks"):
        for name, check in results[group].items():
            print(f"{name}: {check['status']} ({check.get('http_status', check.get('open'))})")
    print(f"Verificación: {results['overall_status']}")

    if report_file:
        os.makedirs(os.path.dirname(os.path.abspath(report_file)), exist_ok=True)
        with open(report_file, 'w', encoding='utf-8') as file:
            json.dump(results, file, indent=2, ensure_ascii=False)

    return results


def main():
    parser = argparse.ArgumentParser(description="Verificador de despliegue en red local (LAN)")
    detected_ip = get_lan_ip()
    parser.add_argument("--server-ip", default=detected_ip, help=f"IP del Servidor (por defecto: {detected_ip})")
    parser.add_argument("--client-ip", default=detected_ip, help="IP del equipo que ejecuta el diagnóstico, solo informativa")
    parser.add_argument("--api-port", type=int, default=5038, help="Puerto del API .NET (5038)")
    parser.add_argument("--ui-port", type=int, default=5173, help="Puerto del Frontend Vite (5173)")
    parser.add_argument("--odoo-port", type=int, default=8069, help="Puerto de Odoo (8069)")
    parser.add_argument("--development", action="store_true", help="Esperar Swagger y OpenAPI con HTTP 200.")
    parser.add_argument("--report", help="Ruta opcional para guardar la evidencia JSON.")
    args = parser.parse_args()

    results = run_lan_verification(
        server_ip=args.server_ip,
        client_ip=args.client_ip,
        api_port=args.api_port,
        ui_port=args.ui_port,
        odoo_port=args.odoo_port,
        report_file=args.report,
        development=args.development,
    )
    return 0 if results["overall_status"] == "PASS" else 1


if __name__ == '__main__':
    raise SystemExit(main())
