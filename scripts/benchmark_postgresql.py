"""Benchmark SQL de datos sintéticos. No usa credenciales ni se conecta a Odoo."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import subprocess
import time
from datetime import datetime, timezone

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "patrones-defensa05-sql"
DB = "pos_defense05_perf"
USER = "defense05_perf"
TABLES = ("product", "customer", "sale", "line", "payment")

QUERIES = {
    "producto_exacto": "SELECT id FROM perf.product WHERE sellable AND code='SKU-020000' ORDER BY id LIMIT 20",
    "producto_parcial": "SELECT id FROM perf.product WHERE sellable AND name ILIKE '%articulo 02000%' ORDER BY name,id LIMIT 20",
    "producto_vacio": "SELECT id FROM perf.product WHERE sellable AND name ILIKE '%sin coincidencia 5792%' ORDER BY name,id LIMIT 20",
    "cliente_exacto": "SELECT id FROM perf.customer WHERE active AND code='CLI-020001' ORDER BY id LIMIT 20",
    "cliente_parcial": "SELECT id FROM perf.customer WHERE active AND name ILIKE '%cliente 02000%' ORDER BY name,id LIMIT 20",
    "cliente_vacio": "SELECT id FROM perf.customer WHERE active AND name ILIKE '%sin coincidencia 5792%' ORDER BY name,id LIMIT 20",
    "historial_cursor": """SELECT s.id,b.name,c.name,u.name,s.total FROM perf.sale s
        JOIN perf.box b ON b.id=s.box JOIN perf.cashier c ON c.id=s.cashier
        JOIN perf.customer u ON u.id=s.customer WHERE s.box=1 AND s.id<20000 ORDER BY s.id DESC LIMIT 20""",
    "detalle": """SELECT s.id,u.name,p.name,l.amount FROM perf.sale s JOIN perf.customer u ON u.id=s.customer
        JOIN perf.line l ON l.sale=s.id JOIN perf.product p ON p.id=l.product WHERE s.id=20001""",
    "reporte_global": """SELECT b.name,c.name,count(*),sum(s.total) FROM perf.sale s
        JOIN perf.box b ON b.id=s.box JOIN perf.cashier c ON c.id=s.cashier
        WHERE s.state='paid' AND s.sold_at BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
        GROUP BY b.id,c.id ORDER BY b.id,c.id""",
    "reporte_pagos": """SELECT b.name,p.method,count(*),sum(p.amount) FROM perf.payment p
        JOIN perf.sale s ON s.id=p.sale JOIN perf.box b ON b.id=s.box
        WHERE s.state='paid' AND s.sold_at BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
        GROUP BY b.id,p.method ORDER BY b.id,p.method""",
}

INDEXES = """
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE INDEX IF NOT EXISTS product_exact ON perf.product(code) WHERE sellable;
CREATE INDEX IF NOT EXISTS product_name ON perf.product USING gin(name gin_trgm_ops) WHERE sellable;
CREATE INDEX IF NOT EXISTS customer_exact ON perf.customer(code) WHERE active;
CREATE INDEX IF NOT EXISTS customer_name ON perf.customer USING gin(name gin_trgm_ops) WHERE active;
CREATE INDEX IF NOT EXISTS sale_cursor ON perf.sale(box,id DESC);
CREATE INDEX IF NOT EXISTS line_sale ON perf.line(sale);
CREATE INDEX IF NOT EXISTS sale_report ON perf.sale(sold_at,box,cashier) INCLUDE(total) WHERE state='paid';
CREATE INDEX IF NOT EXISTS payment_sale ON perf.payment(sale) INCLUDE(method,amount);
ANALYZE;
"""


def container():
    ids = subprocess.check_output(["docker", "ps", "-q", "--filter", f"label=com.docker.compose.project={PROJECT}",
                                   "--filter", "label=com.docker.compose.service=db-perf"], text=True).splitlines()
    if len(ids) != 1:
        raise RuntimeError("Se requiere el único contenedor del proyecto sintético.")
    raw = subprocess.check_output(["docker", "inspect", ids[0]], text=True)
    info = json.loads(raw)[0]
    if (info["Config"]["Image"] != "postgres:16" or info["HostConfig"]["PortBindings"]
        or {m["Name"] for m in info["Mounts"] if m["Type"] == "volume"} != {f"{PROJECT}_defense05-db-data"}
        or set(info["NetworkSettings"]["Networks"]) != {f"{PROJECT}_perf"}):
        raise RuntimeError("El contenedor no cumple el aislamiento esperado.")
    return ids[0]


def sql(target, command):
    start = time.perf_counter()
    result = subprocess.run(["docker", "exec", "-i", target, "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
                             "-U", USER, "-d", DB], input=command, text=True, capture_output=True, check=True)
    return result.stdout.strip(), round((time.perf_counter()-start)*1000, 3)


def seed(target, first, last):
    sequence = f"generate_series({first},{last}) g"
    return sql(target, f"""
BEGIN;
INSERT INTO perf.product SELECT g, 'Articulo '||lpad(g::text,6,'0'), 'SKU-'||lpad(g::text,6,'0'), g%11<>0, 10+g%90 FROM {sequence};
INSERT INTO perf.customer SELECT g, 'Cliente '||lpad(g::text,6,'0'), 'CLI-'||lpad(g::text,6,'0'), g%13<>0 FROM {sequence};
INSERT INTO perf.sale SELECT g, g%4+1,g%10+1,g,DATE '2026-01-01'+(g%365),
    CASE WHEN g%5=0 THEN 'draft' ELSE 'paid' END,10+g%90 FROM {sequence};
INSERT INTO perf.line SELECT g,g,g,1,10+g%90 FROM {sequence};
INSERT INTO perf.payment SELECT g::bigint*2,g,'Efectivo',
    CASE WHEN g%5=1 THEN (10+g%90)/2.0 ELSE 10+g%90 END FROM {sequence} WHERE g%5<>0;
INSERT INTO perf.payment SELECT g::bigint*2+1,g,'Otro', (10+g%90)/2.0 FROM {sequence} WHERE g%5=1;
COMMIT;
""")[1]


def measure(target, query):
    rows, _ = sql(target, query + ";")
    explain = "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + query + ";"
    samples, clients, plan = [], [], None
    for _ in range(5):
        data, elapsed = sql(target, explain)
        plans = json.loads(data)[0]
        if plan is None:
            plan = plans
        samples.append(plans["Execution Time"])
        clients.append(elapsed)
    return {"rows": len(rows.splitlines()), "result_sha256": hashlib.sha256(rows.encode()).hexdigest(),
            "execution_ms": samples, "client_docker_psql_ms": clients, "max_ms": max(samples),
            "p95_nearest_rank_ms": sorted(samples)[math.ceil(.95*len(samples))-1], "explain_first": plan}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rows", type=int, choices=(20_000, 1_000_000), default=1_000_000)
    parser.add_argument("--measure-only", action="store_true")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise RuntimeError("Elija una evidencia nueva para conservar la anterior.")
    target = container()
    database, version, host = sql(target, "SELECT current_database(),current_setting('server_version'),coalesce(inet_server_addr()::text,'unix');")[0].split("|")
    if database != DB or not version.startswith("16.") or host != "unix":
        raise RuntimeError("Destino PostgreSQL inesperado.")
    stages = {}
    if not args.measure_only:
        if sql(target, "SELECT to_regnamespace('perf') IS NULL;")[0] != "t":
            raise RuntimeError("El esquema ya existe. Use --measure-only para conservar sus datos.")
        sql(target, (ROOT/"infra/perf/defense05.sql").read_text(encoding="utf-8-sig"))
        pilot = seed(target, 1, 20_000)
        size = int(sql(target, "SELECT pg_database_size(current_database());")[0])
        estimate = round(pilot/1000*args.rows/20_000, 2)
        stages = {"pilot_ms":pilot,"pilot_database_bytes":size,"linear_estimate_s":estimate}
        print("Piloto 20 000 por tabla:", stages, flush=True)
        if estimate>240 or size*args.rows/20_000>8*1024**3:
            raise RuntimeError("La proyección del piloto excede el presupuesto de tiempo o almacenamiento.")
        if args.rows>20_000:
            stages["increment_ms"] = seed(target, 20_001, args.rows)
        sql(target, "ANALYZE;")
    counts = {table:int(sql(target, f"SELECT count(*) FROM perf.{table};")[0]) for table in TABLES}
    if set(counts.values()) != {args.rows}:
        raise RuntimeError(f"Conteos inesperados: {counts}")
    checked, _ = sql(target, """SELECT count(*),count(DISTINCT s.box),sum(s.total),sum(p.amount)
      FROM perf.sale s LEFT JOIN (SELECT sale,sum(amount) amount FROM perf.payment GROUP BY sale) p ON p.sale=s.id
      WHERE s.state='paid' GROUP BY () HAVING bool_and(s.total=p.amount AND p.amount IS NOT NULL);""")
    if not checked:
        raise RuntimeError("Pagos no cuadran con las ventas sintéticas.")
    out={"engine":"PostgreSQL","version":version,"project":PROJECT,"database":database,"schema":"perf",
         "generated_utc":datetime.now(timezone.utc).isoformat(),"counts":counts,"stages":stages,
         "paid_count_boxes_order_total_payment_total":checked.split("|"),"max_threshold_ms":1000,
         "method":"EXPLAIN ANALYZE BUFFERS; five samples. First after a correctness query (no cold-cache claim). Nearest-rank p95.",
         "scope":"synthetic SQL in container, no HTTP/Odoo/LAN",
         "queries":{name:{"sql":query} for name,query in QUERIES.items()}}
    if not args.measure_only:
        for name,query in QUERIES.items():
            out["queries"][name]["before"] = measure(target,query)
        stages["indexes_ms"] = sql(target, INDEXES)[1]
    for name,query in QUERIES.items():
        result = measure(target,query)
        before = out["queries"][name].get("before")
        if before and result["result_sha256"] != before["result_sha256"]:
            raise RuntimeError("Difieren las consultas antes y después de los índices.")
        out["queries"][name]["after"] = result
        print(name,result["rows"],"max SQL ms",result["max_ms"],flush=True)
    out["indexes"] = sql(target, "SELECT indexdef FROM pg_indexes WHERE schemaname='perf' ORDER BY indexname;")[0].splitlines()
    out["database_bytes"] = int(sql(target,"SELECT pg_database_size(current_database());")[0])
    args.output.write_text(json.dumps(out,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")


if __name__ == "__main__":
    main()
