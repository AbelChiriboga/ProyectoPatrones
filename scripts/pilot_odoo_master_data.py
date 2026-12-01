"""Piloto Odoo ORM sin HTTP, con base, red y volúmenes exclusivos."""
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import secrets
import subprocess
import time

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "patrones-defensa06-odoo"
DATABASE = "pos_defense06_pilot"
USER = "defense06_pilot"
COMPOSE = ["docker", "compose", "-p", PROJECT, "-f", "infra/docker-compose.defense06-pilot.yml"]
MODELS = '''
import json
import time
import odoo.release

if env.cr.dbname != "pos_defense06_pilot":
    raise RuntimeError("Unexpected database")
if not env["ir.module.module"].search_count([("name", "=", "point_of_sale"), ("state", "=", "installed")]):
    raise RuntimeError("Point of Sale is not installed")
partners = env["res.partner"]
templates = env["product.template"]
products = env["product.product"]
customer_domain = [("ref", "like", "D06-C-")]
product_domain = [("default_code", "like", "D06-P-")]
traces = ("pos.order", "pos.order.line", "pos.payment", "pos.session")
before = {model: env[model].search_count([]) for model in traces}
if any(before.values()) or partners.search_count(customer_domain) or products.search_count(product_domain):
    raise RuntimeError("Pilot already contains data")

stages = []
for first, last in ((1, 20), (21, 200)):
    batch = time.perf_counter()
    partners.create([{"name": f"Cliente piloto D06 {i:04d}", "ref": f"D06-C-{i:04d}", "customer_rank": 1}
                     for i in range(first, last + 1)])
    templates.create([{"name": f"Producto piloto D06 {i:04d}", "default_code": f"D06-P-{i:04d}",
                       "barcode": f"990600000{i:04d}", "sale_ok": True, "available_in_pos": True, "list_price": 10.0}
                      for i in range(first, last + 1)])
    env.flush_all()
    stages.append({"from": first, "to": last, "ms": round((time.perf_counter() - batch) * 1000, 3)})

counts = {"res.partner": partners.search_count(customer_domain), "product.product": products.search_count(product_domain)}
checks = {
    "customer_name": partners.search_count([("customer_rank", ">", 0), ("name", "ilike", "piloto D06 0020")]),
    "customer_reference": partners.search_count([("customer_rank", ">", 0), ("ref", "=", "D06-C-0020")]),
    "product_name": products.search_count([("available_in_pos", "=", True), ("name", "ilike", "piloto D06 0020")]),
    "product_code": products.search_count([("available_in_pos", "=", True), ("default_code", "=", "D06-P-0020")]),
    "product_barcode": products.search_count([("available_in_pos", "=", True), ("barcode", "=", "9906000000020")]),
}
after = {model: env[model].search_count([]) for model in traces}
if counts != {"res.partner": 200, "product.product": 200} or not all(count == 1 for count in checks.values()) or before != after:
    raise RuntimeError("Pilot validation failed")
env.cr.commit()
print("DEFENSA06_RESULT " + json.dumps({"odoo": odoo.release.version, "models": counts, "transaction_models": after,
      "checks": checks, "stages": stages}))
'''


def run(args, env=None, input_text=None, timeout=30):
    result = subprocess.run(args, cwd=ROOT, env=env, input=input_text, encoding="utf-8", errors="replace",
                            capture_output=True, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f"Falló {args[0]} (código {result.returncode}).")
    return result.stdout


def pilot_password():
    name = PROJECT + "-db-1"
    saved = json.loads(run(["docker", "inspect", name]))[0]
    labels = saved["Config"]["Labels"]
    networks = saved["NetworkSettings"]["Networks"]
    mounts = saved["Mounts"]
    if (labels.get("com.docker.compose.project") != PROJECT or labels.get("com.docker.compose.service") != "db"
            or saved["HostConfig"]["PortBindings"] or set(networks) != {PROJECT + "_pilot"}
            or any(mount["Type"] != "volume" or not mount["Name"].startswith(PROJECT + "_") for mount in mounts)
            or not saved["State"]["Running"]):
        raise RuntimeError("El contenedor existente no coincide con el piloto activo y aislado.")
    return next(entry.split("=", 1)[1] for entry in saved["Config"]["Env"] if entry.startswith("POSTGRES_PASSWORD="))


def pilot(output, resume=False):
    if output.exists():
        raise RuntimeError("La evidencia ya existe.")
    if not resume and (run(["docker", "ps", "-aq", "--filter", f"label=com.docker.compose.project={PROJECT}"]).strip()
                       or run(["docker", "volume", "ls", "-q", "--filter", f"name={PROJECT}"]).strip()
                       or run(["docker", "network", "ls", "-q", "--filter", f"name={PROJECT}"]).strip()):
        raise RuntimeError("El proyecto piloto ya existe. Conserve sus contenedores y volúmenes.")

    for image in ("postgres:16", "odoo:20.0"):
        run(["docker", "image", "inspect", "--format", "{{.Id}}", image])
    env = dict(os.environ, DEFENSE06_PILOT_PASSWORD=pilot_password() if resume else secrets.token_urlsafe(32))
    configured = json.loads(run(COMPOSE + ["config", "--format", "json"], env))
    if (set(configured["services"]) != {"db", "odoo"}
            or any(service.get("ports") or service.get("network_mode") for service in configured["services"].values())
            or not configured["networks"]["pilot"]["internal"]
            or any(volume.get("external") or not volume["name"].startswith(PROJECT + "_")
                   for volume in configured["volumes"].values())):
        raise RuntimeError("Aislamiento del piloto no comprobado.")
    common = COMPOSE + ["run", "--rm", "--no-deps", "-T", "--pull", "never", "odoo"]
    initialization_ms = None
    if not resume:
        run(COMPOSE + ["up", "-d", "--wait", "--wait-timeout", "45", "--no-recreate", "--pull", "never", "db"], env, timeout=60)
        start = time.perf_counter()
        run(common + ["-d", DATABASE, "-i", "point_of_sale", "--without-demo=all",
                      "--stop-after-init", "--no-http", "--log-level=error"], env, timeout=240)
        initialization_ms = round((time.perf_counter() - start) * 1000, 3)
    raw = run(common + ["odoo", "shell", "-d", DATABASE, "--no-http", "--log-level=error"], env, MODELS, timeout=90)
    result = next((line.removeprefix("DEFENSA06_RESULT ") for line in raw.splitlines()
                   if line.startswith("DEFENSA06_RESULT ")), None)
    if result is None:
        raise RuntimeError("Odoo shell no devolvió evidencia de la validación ORM.")
    result = json.loads(result)
    database = run(COMPOSE + ["exec", "-T", "db", "psql", "-XqAt", "-U", USER, "-d", DATABASE,
                             "-c", "SELECT current_database(),current_setting('server_version'),inet_server_addr() IS NULL;"], env)
    if not database.startswith(DATABASE + "|16.") or not database.strip().endswith("|t"):
        raise RuntimeError("No se verificó el destino PostgreSQL por socket Unix.")
    result.update({"project": PROJECT, "database": DATABASE, "postgresql": database.split("|")[1],
                   "initialized_ms": initialization_ms, "utc": datetime.now(timezone.utc).isoformat(),
                   "scope": "Piloto ORM de maestros sintéticos. Sin HTTP ni transacciones POS.",
                   "exposed_ports": []})
    with output.open("x", encoding="utf-8") as destination:
        json.dump(result, destination, ensure_ascii=False, indent=2)
        destination.write("\n")
    print("Piloto ORM verificado:", result["models"], result["transaction_models"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--resume", action="store_true", help="Continuar un piloto inicializado y aún sin datos.")
    args = parser.parse_args()
    pilot(args.output, args.resume)
