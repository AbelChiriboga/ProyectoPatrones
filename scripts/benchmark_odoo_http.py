"""Mediciones HTTP autenticadas de lectura sobre el POS local existente."""
import argparse
from datetime import datetime, timezone
import importlib.util
import json
import math
import os
from pathlib import Path
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("week3_verifier", ROOT / "scripts/verify-week3.py")
verifier = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verifier)


def call(url, token, body=None, headers=None):
    request_headers = dict(headers or {}, **{"Content-Type": "application/json"})
    if token:
        request_headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(url, headers=request_headers,
                                 data=None if body is None else json.dumps(body).encode())
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    start = time.perf_counter()
    try:
        with opener.open(req, timeout=20) as response:
            status, raw = response.status, response.read()
    except urllib.error.HTTPError as error:
        with error:
            status, raw = error.code, error.read()
    elapsed = round((time.perf_counter() - start) * 1000, 3)
    return status, json.loads(raw) if status == 200 and raw else None, elapsed, len(raw)


def measure(base, token, route, validate, count, body=None):
    samples = []
    for index in range(5):
        code, payload, elapsed, size = call(base + route, token, body)
        correct = code == 200 and validate(payload)
        samples.append({"run": index + 1, "http_status": code, "ms": elapsed,
                        "rows": count(payload) if correct else None, "bytes": size, "valid": bool(correct)})
    times = [row["ms"] for row in samples]
    return {"samples": samples, "max_ms": max(times),
            "p95_nearest_rank_ms": sorted(times)[math.ceil(.95 * len(times)) - 1],
            "valid_under_1000_ms": all(row["valid"] for row in samples) and max(times) <= 1000}


def run(base, effective):
    operators = []
    for credentials in verifier.operator_credentials(effective):
        _, login, _, _ = call(base + "/api/v1/auth/login", None, credentials)
        if login:
            operators.append(login)
    operator = next((actor for actor in operators if actor["role"] == "Cashier"), None)
    if operator is None:
        raise RuntimeError("La medición requiere un cajero autorizado.")
    token = operator["token"]
    session = verifier.require(base, "/api/v1/pos/sessions/active", token)
    products = verifier.require(base, "/api/v1/products?limit=20", token)
    item = next(product for product in products if product["code"] and len(product["name"]) >= 4)
    oid = item["id"]
    encode = lambda value: urllib.parse.quote(value, safe="")
    search = "/api/v1/products?limit=20&search="
    empty_probe = "pos-no-match-537-883"

    def contains(rows):
        return any(row["id"] == oid for row in rows)

    cases = {
        "producto_codigo_exacto": measure(base, token, search + encode(item["code"]), contains, len),
        "producto_nombre_parcial": measure(base, token, search + encode(item["name"][:len(item["name"])//2]), contains, len),
        "producto_sin_coincidencia": measure(base, token, search + empty_probe, lambda rows: rows == [], len),
        "cliente_sin_coincidencia": measure(base, token, "/api/v1/customers?search=" + empty_probe, lambda rows: rows == [], len),
    }
    order = verifier.read_json(ROOT / "docs/evidencias/semana3-p09.json")["detail"]
    ref = encode(order["reference"])
    identifier = order["id"]
    cases["historial_referencia"] = measure(base, token, f"/api/v1/sales/history?search={ref}&limit=1",
        lambda page: [entry["id"] for entry in page["items"]] == [identifier], lambda page: len(page["items"]))
    cases["historial_cursor_sin_duplicados"] = measure(base, token, f"/api/v1/sales/history?beforeId={identifier}&limit=1",
        lambda page: all(entry["id"] < identifier for entry in page["items"]), lambda page: len(page["items"]))
    cases["detalle_p09"] = measure(base, token, f"/api/v1/sales/{identifier}",
        lambda detail: detail["uuid"] == order["uuid"] and detail["total"] == order["total"], lambda detail: 1)
    draft = {"sessionId": session["id"], "lines": [{"productId": product["id"], "quantity": 1}
             for product in products[:2]], "discountCode": "none"}
    cases["cotizacion"] = measure(base, token, "/api/v1/sales/quote",
        lambda quote: quote["sessionId"] == session["id"] and len(quote["lines"]) == 2 and
        abs(quote["total"] - sum(row["net"] + row["tax"] for row in quote["lines"])) < .001,
        lambda quote: len(quote["lines"]), draft)

    admins = [actor for actor in operators if actor["role"] == "Admin"]
    if admins:
        cases["reporte_admin"] = measure(base, admins[0]["token"], "/api/v1/reports/sales",
            lambda report: bool(report["byBox"]) and sum(box["orderCount"] for box in report["byBox"]) == report["totalOrders"],
            lambda report: len(report["byBox"]))

    out = {"utc": datetime.now(timezone.utc).isoformat(), "scope": "HTTP local sobre Odoo 20, POS estable sin carga masiva",
           "threshold_ms": 1000, "catalog_page_size_observed": len(products),
           "admin_present": bool(admins),
           "method": "Latencia total de cliente por petición, tamaño del JSON sin cabeceras. Primera y cuatro repeticiones; caché fría no controlada. P95 nearest-rank.",
           "limitations": ["No verifica el rendimiento sobre 1M ni sobre LAN.", "Cliente positivo requiere un contacto elegible."],
           "cases": cases}
    return out


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=5049)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise RuntimeError("Seleccione un archivo de evidencia nuevo.")
    base = verifier.port_url(args.port)
    env, effective = verifier.configuration(os.environ)
    child = verifier.child_environment(env, effective, base)
    with tempfile.TemporaryDirectory(prefix="pos-http-measure-") as artifact:
        subprocess.run(["dotnet", "build", "backend/PosOdoo.slnx", "--artifacts-path", artifact, "--verbosity", "quiet"],
                       cwd=ROOT, check=True)
        verifier.port_url(args.port)
        with verifier.temporary_api(Path(artifact)/"bin/Pos.Api/debug/Pos.Api.dll", child, base):
            evidence = run(base, effective)
    args.output.write_text(json.dumps(evidence, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")
    for case, result in evidence["cases"].items():
        print(case, result["max_ms"], "ms", result["valid_under_1000_ms"])


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, ValueError, OSError, subprocess.CalledProcessError) as error:
        print("Medición interrumpida:", type(error).__name__)
        raise SystemExit(1) from None
