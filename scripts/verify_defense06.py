"""Comprobaciones HTTP de solo lectura con credenciales existentes y evidencia sin datos personales."""
import argparse
from collections import Counter
from datetime import datetime, timezone
from hashlib import sha256
import json
import math
import os
from pathlib import Path
from statistics import median
import subprocess
import tempfile
from urllib.parse import urlencode
from uuid import UUID

from benchmark_odoo_http import ROOT, call, verifier

REPETITIONS = 5
PROBE = "pos-no-match-d06-537883"


def odoo_read(config, model, method, **body):
    base = config["odoo:baseurl"]
    status, result, _, _ = call(
        f"{base}/json/2/{model}/{method}", config["odoo:apikey"], body,
        {"X-Odoo-Database": config["odoo:database"]},
    )
    if status != 200:
        raise RuntimeError(f"{model}.{method}: HTTP {status}")
    return result


def catalog_scope(config):
    def read(model, method, **body):
        return odoo_read(config, model, method, **body)

    context = {"active_test": False}
    anchor = read("pos.config", "search_read", domain=[["id", "=", int(config["odoo:posconfigid"])]],
                  fields=["company_id"], limit=1, context=context)
    company = anchor[0]["company_id"][0]
    boxes = read("pos.config", "search_read", domain=[["company_id", "=", company]],
                 fields=["id"], limit=501, context=context)
    box_ids = [box["id"] for box in boxes]
    if len(box_ids) > 500:
        raise RuntimeError("El alcance excede 500 cajas.")
    products = [["sale_ok", "=", True], ["available_in_pos", "=", True], ["default_code", "!=", "FEE"]]
    customers = [["active", "=", True], ["customer_rank", ">", 0], ["type", "=", "contact"],
                 "|", ["company_id", "=", company], ["company_id", "=", False]]
    orders = [["config_id", "in", box_ids], ["state", "in", ["done", "paid", "invoiced"]]]
    pay = [[f"pos_order_id.{field}", op, value] for field, op, value in orders]
    lines = [[f"order_id.{field}", op, value] for field, op, value in orders]
    domains = {
        "product.product": products, "res.partner": customers, "pos.order": orders,
        "pos.order.line": lines, "pos.payment": pay,
    }
    counts = {model: read(model, "search_count", domain=domain) for model, domain in domains.items()}
    counts["product.product_con_barcode"] = read("product.product", "search_count",
                                                domain=products + [["barcode", "!=", False]])
    counts["res.partner_con_referencia"] = read("res.partner", "search_count",
                                                domain=customers + [["ref", "!=", False]])
    return counts, box_ids, domains


def sample_fixture(config, model, domain, fields):
    return next(iter(odoo_read(config, model, "search_read", domain=domain, fields=fields,
                               limit=1, order="id")), None)


def close_amount(a, b):
    return abs(a - b) < 0.0001


def report_check(config, boxes, domains, counts):
    if max(counts["pos.order"], counts["pos.payment"]) > 100:
        return None
    orders = odoo_read(config, "pos.order", "search_read", domain=domains["pos.order"],
                       fields=["config_id", "amount_total"], limit=101)
    payments = odoo_read(config, "pos.payment", "search_read", domain=domains["pos.payment"],
                         fields=["payment_method_id", "amount"], limit=101)
    if len(orders) != counts["pos.order"] or len(payments) != counts["pos.payment"]:
        raise RuntimeError("Cambió el conjunto de órdenes o pagos durante el cotejo independiente.")

    def valid(report):
        by_box = {box["id"]: box for box in report["byBox"]}
        by_method = {method["method"]: method for method in report["byPaymentMethod"]}
        expected_methods = Counter(row["payment_method_id"][1] for row in payments)
        return (
            set(by_box) == set(boxes) and report["totalOrders"] == len(orders)
            and close_amount(report["grandTotal"], sum(row["amount_total"] for row in orders))
            and all(by_box[box_id]["orderCount"] == sum(row["config_id"][0] == box_id for row in orders)
                    and close_amount(by_box[box_id]["total"], sum(row["amount_total"] for row in orders
                                                                 if row["config_id"][0] == box_id))
                    for box_id in boxes)
            and set(by_method) == set(expected_methods)
            and all(by_method[name]["count"] == count
                    and close_amount(by_method[name]["total"], sum(row["amount"] for row in payments
                                                                   if row["payment_method_id"][1] == name))
                    for name, count in expected_methods.items())
        )

    return valid


def journal_snapshot(path):
    return {file.name: sha256(file.read_bytes()).digest()
            for file in path.iterdir() if file.is_file()} if path.is_dir() else {}


def durable_p09(journal, p09):
    operation_id = str(UUID(p09["result"]["operationId"]))
    claim = verifier.read_json(journal / f"{operation_id}.claim")
    result = verifier.read_json(journal / f"{operation_id}.result")
    detail = p09["detail"]
    saved = result.get("Sale") or {}
    if (claim.get("Owner") and claim.get("Id") == operation_id
            and result.get("OperationId") == operation_id and result.get("Status") == "confirmed"
            and saved.get("Id") == detail["id"] and saved.get("Uuid") == detail["uuid"]
            and saved.get("SessionId") == detail["sessionId"]):
        return claim["Owner"].casefold(), operation_id
    return None, operation_id


def run(base, config, journal):
    counts, boxes, domains = catalog_scope(config)
    evidence = {
        "utc": datetime.now(timezone.utc).isoformat(), "scope": "POS estable, Odoo 20 / pos_db, HTTP loopback",
        "odoo_cardinality_scoped": counts, "boxes": len(boxes), "threshold_ms": 1000,
        "method": "Cliente HTTP hasta leer el cuerpo completo. Un calentamiento independiente por caso. "
                  "P50 mediana y P95 nearest-rank sobre cinco solicitudes secuenciales. Sin tráfico LAN.",
        "cases": {}, "blocked": {},
    }

    def verify(label, route, token, *, expected=200, valid=None, rows=len, body=None, public_route=None):
        def request_sample():
            try:
                status, payload, elapsed, size = call(base + route, token, body)
                passed = status == expected and (valid is None or valid(payload))
                return {"status": status, "ms": elapsed, "bytes": size,
                        "rows": rows(payload) if passed and valid is not None else None, "ok": passed}
            except (OSError, ValueError, TypeError, KeyError) as error:
                return {"ok": False, "error": type(error).__name__}

        warmup = request_sample()
        samples = [request_sample() for _ in range(REPETITIONS)]
        times = sorted(sample["ms"] for sample in samples if "ms" in sample)
        evidence["cases"][label] = {
            "route": public_route or route, "method": "GET" if body is None else "POST",
            "expected_http": expected, "warmup": warmup, "samples": samples,
            "p50_ms": median(times) if times else None,
            "p95_ms": times[math.ceil(.95 * len(times)) - 1] if times else None,
            "max_ms": times[-1] if times else None,
            "errors": sum(not sample["ok"] for sample in [warmup, *samples]),
        }

    def contains(identifier):
        return lambda rows: any(row["id"] == identifier for row in rows)

    def search(label, collection, term, identifier, limit):
        path = "/api/v1/" + collection
        verify(label, path + "?" + urlencode({"search": term, "limit": limit}), cashier,
               valid=contains(identifier) if identifier is not None else lambda rows: rows == [],
               public_route=f"{path}?search=<criterio>&limit={limit}")

    actors = []
    for credentials in verifier.operator_credentials(config):
        status, login, _, _ = call(base + "/api/v1/auth/login", None, credentials)
        if status == 200 and login.get("role") in ("Admin", "Cashier"):
            actors.append((credentials["username"].casefold(), login["role"], login["token"]))
    evidence["authenticated_roles"] = dict(Counter(role for _, role, _ in actors))
    p09 = verifier.read_json(ROOT / "docs/evidencias/semana3-p09.json")
    owner, operation = durable_p09(journal, p09)
    owner_token = next((token for name, role, token in actors if role == "Cashier" and name == owner), None)
    cashier = owner_token or next((token for _, role, token in actors if role == "Cashier"), None)
    if cashier is None:
        raise RuntimeError("Se requiere un cajero autorizado para las pruebas HTTP.")

    for model, collection, maximum in (("product.product", "products", 200), ("res.partner", "customers", 20)):
        domain = domains[model]
        fixture = sample_fixture(config, model, domain, ["id", "name"])
        if fixture:
            search(collection + "_nombre", collection, fixture["name"][:50], fixture["id"], maximum)
        else:
            evidence["blocked"][collection + "_nombre"] = "Sin registros elegibles."
        field = "default_code" if collection == "products" else "ref"
        reference = sample_fixture(config, model, domain + [[field, "!=", False]], ["id", field])
        if reference:
            search(collection + "_referencia", collection, reference[field], reference["id"], maximum)
        else:
            evidence["blocked"][collection + "_referencia"] = "Sin referencias elegibles."
        search(collection + "_sin_coincidencias", collection, PROBE, None, maximum)
        query = "?limit=1" if collection == "products" else "?search=" + PROBE + "&limit=1"
        if collection == "customers" and fixture:
            query = "?" + urlencode({"search": fixture["name"][:50], "limit": 1})
        verify(collection + "_pagina_uno", f"/api/v1/{collection}{query}", cashier,
               valid=lambda rows, found=bool(fixture): len(rows) == int(found),
               public_route=f"/api/v1/{collection}?limit=1" + ("&search=<criterio>" if collection == "customers" else ""))
        verify(collection + "_limite_invalido", f"/api/v1/{collection}?limit={maximum + 1}", cashier, expected=400)
    barcode = sample_fixture(config, "product.product",
                             domains["product.product"] + [["barcode", "!=", False]], ["id", "barcode"])
    if barcode:
        search("producto_barcode", "products", barcode["barcode"], barcode["id"], 200)
    else:
        evidence["blocked"]["producto_barcode"] = "Sin productos POS elegibles con código de barras."

    admin = next((token for _, role, token in actors if role == "Admin"), None)
    other = next((token for name, role, token in actors if role == "Cashier" and name != owner), None) if owner else None
    order = p09["detail"]
    identifier = order["id"]
    detail_route = f"/sales/{identifier}"
    operation_route = f"/sales/operations/{operation}"
    history_route = "/sales/history?" + urlencode({"search": order["reference"], "limit": 1})
    for alias, prefix in (("v1", "/api/v1"), ("legacy", "/api")):
        verify(f"reporte_sin_jwt_{alias}", prefix + "/reports/sales", None, expected=401)
        verify(f"historial_sin_jwt_{alias}", prefix + "/sales/history", None, expected=401)
        verify(f"cliente_sin_jwt_{alias}", prefix + "/customers", None, expected=401)
        verify(f"reporte_cajero_{alias}", prefix + "/reports/sales", cashier, expected=403)
        if admin:
            valid_report = report_check(config, boxes, domains, counts)
            if valid_report:
                verify(f"reporte_admin_{alias}", prefix + "/reports/sales", admin,
                       valid=valid_report, rows=lambda report: len(report["byBox"]))
            else:
                evidence["blocked"]["reporte_admin"] = "Más de 100 órdenes o pagos para el cotejo acotado."
        if owner_token:
            verify(f"p09_historial_propietario_{alias}", prefix + history_route, owner_token,
                   valid=lambda page: [entry["id"] for entry in page["items"]] == [identifier],
                   rows=lambda page: len(page["items"]), public_route=prefix + "/sales/history?search=<P09>&limit=1")
            verify(f"p09_detalle_propietario_{alias}", prefix + detail_route, owner_token,
                   valid=lambda detail: detail["uuid"] == order["uuid"] and detail["total"] == order["total"],
                   rows=lambda detail: 1, public_route=prefix + "/sales/<P09>")
            verify(f"p09_operacion_propietario_{alias}", prefix + operation_route, owner_token,
                   valid=lambda result: (result["status"] == "confirmed" and result["sale"]["id"] == identifier),
                   rows=lambda result: 1, public_route=prefix + "/sales/operations/<P09>")
        if owner_token and other:
            verify(f"p09_historial_otro_cajero_{alias}", prefix + history_route, other,
                   valid=lambda page: all(entry["id"] != identifier for entry in page["items"]),
                   rows=lambda page: len(page["items"]), public_route=prefix + "/sales/history?search=<P09>&limit=1")
            verify(f"p09_detalle_otro_cajero_{alias}", prefix + detail_route, other,
                   expected=404, public_route=prefix + "/sales/<P09>")
            verify(f"p09_operacion_otro_cajero_{alias}", prefix + operation_route, other,
                   expected=404, public_route=prefix + "/sales/operations/<P09>")
    if not admin:
        evidence["blocked"]["reporte_admin"] = "Cuenta Admin autorizada no autenticada."
    if not owner_token:
        evidence["blocked"]["p09_propietario"] = "Falta acreditar propietario y resultado durable confirmado."
    if not (owner_token and other):
        evidence["blocked"]["p09_otro_cajero"] = "Requiere autenticar al propietario y a otro cajero autorizado."
    verify("historial_cursor", f"/api/v1/sales/history?beforeId={identifier}&limit=1", cashier,
           valid=lambda page: len(page["items"]) <= 1 and all(entry["id"] < identifier for entry in page["items"]),
           rows=lambda page: len(page["items"]), public_route="/api/v1/sales/history?beforeId=<P09>&limit=1")
    verify("historial_limite_invalido", "/api/v1/sales/history?limit=101", cashier, expected=400)
    session = verifier.require(base, "/api/v1/pos/sessions/active", cashier)
    products = verifier.require(base, "/api/v1/products?limit=2", cashier)
    quote = {"sessionId": session["id"], "lines": [{"productId": product["id"], "quantity": 1}
                                                  for product in products], "discountCode": "none"}
    verify("cotizacion", "/api/v1/sales/quote", cashier, body=quote,
           valid=lambda result: (result["sessionId"] == session["id"] and len(result["lines"]) == 2
                                 and close_amount(result["total"], sum(line["net"] + line["tax"] for line in result["lines"]))),
           rows=lambda result: len(result["lines"]))
    return evidence


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=55006)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise RuntimeError("Seleccione un archivo de evidencia nuevo.")
    base = verifier.port_url(args.port)
    env, effective = verifier.configuration(os.environ)
    child = verifier.child_environment(env, effective, base)
    journal = verifier.api_project / Path(child["Sales__JournalPath"])
    before = journal_snapshot(journal)
    with tempfile.TemporaryDirectory(prefix="pos-defense06-") as artifact:
        subprocess.run(["dotnet", "build", "backend/src/Pos.Api", "--artifacts-path", artifact,
                        "--verbosity", "quiet"], cwd=ROOT, check=True)
        verifier.port_url(args.port)
        with verifier.temporary_api(Path(artifact) / "bin/Pos.Api/debug/Pos.Api.dll", child, base):
            evidence = run(base, effective, journal)
    evidence["journal_unchanged"] = before == journal_snapshot(journal)
    with args.output.open("x", encoding="utf-8") as output:
        json.dump(evidence, output, ensure_ascii=False, indent=2)
        output.write("\n")
    for label, case in evidence["cases"].items():
        print(f"{label}: HTTP {case['expected_http']}, max {case['max_ms']} ms, errores {case['errors']}")
    print("Bloqueadas:", ", ".join(evidence["blocked"]) or "ninguna")
    if (not evidence["journal_unchanged"]
            or any(case["errors"] or case["max_ms"] > 1000 for case in evidence["cases"].values())):
        raise SystemExit(1)


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, ValueError, OSError, subprocess.CalledProcessError, IndexError, KeyError) as error:
        print(f"Verificación interrumpida ({type(error).__name__}).")
        if isinstance(error, RuntimeError):
            print(error)
        raise SystemExit(1) from None
