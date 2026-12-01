"""Verify an existing local POS. Sale registration requires explicit --write."""
import argparse
from contextlib import contextmanager
import importlib.util
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import uuid

root = Path(__file__).resolve().parents[1]
api_project = root / "backend/src/Pos.Api"
spec = importlib.util.spec_from_file_location("week3_launcher", root / "scripts/run-week3.py")
launcher = importlib.util.module_from_spec(spec)
spec.loader.exec_module(launcher)


def flatten(value, prefix=""):
    if isinstance(value, (dict, list)):
        items = value.items() if isinstance(value, dict) else enumerate(value)
        return {key: leaf for name, child in items
                for key, leaf in flatten(child, f"{prefix}:{name}" if prefix else str(name)).items()}
    return {prefix.replace("__", ":").lower(): value}


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else {}


def configuration(parent):
    local = read_json(root / "infra/backend.env.local")
    environment = parent.get("DOTNET_ENVIRONMENT", parent.get("ASPNETCORE_ENVIRONMENT", "Development"))
    secrets = launcher.read_user_secrets(parent) if environment.lower() == "development" else {}
    env = launcher.build_environment(local, parent, secrets)
    effective = flatten(read_json(api_project / "appsettings.json"))
    effective.update(flatten(read_json(api_project / f"appsettings.{environment}.json")))
    effective.update(flatten(secrets))
    effective.update(flatten(env))
    if (effective.get("odoo:baseurl") not in ("http://localhost:8069", "http://127.0.0.1:8069")
            or effective.get("odoo:database") != "pos_db"):
        raise RuntimeError("El verificador requiere Odoo local en loopback:8069 y pos_db.")
    if not all(effective.get(key) for key in ("odoo:apikey", "jwt:key", "odoo:posconfigid")):
        raise RuntimeError("Falta configuración efectiva de Odoo, POS o JWT.")
    return env, effective


def operator_credentials(effective):
    indices = {tuple(key.split(":")[:3]) for key in effective if key.startswith("auth:operators:")
               and len(key.split(":")) == 4 and key.split(":")[2].isdigit()}
    for prefix in sorted(indices, key=lambda key: int(key[2])):
        name = ":".join(prefix)
        username, password = (effective.get(f"{name}:{field}") for field in ("username", "password"))
        if username and password:
            yield {"username": username, "password": password}


def port_url(port):
    if not 49152 <= port <= 65535:
        # 5049 is the existing verification port. Only alternate ephemeral ports are accepted.
        if port != 5049:
            raise RuntimeError("Use 5049 o un puerto temporal entre 49152 y 65535.")
    with socket.socket() as probe:
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            probe.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        try:
            probe.bind(("127.0.0.1", port))
        except OSError:
            raise RuntimeError(f"Puerto {port} ocupado. Identifique el PID y elija otro con --port.") from None
    return f"http://127.0.0.1:{port}"


def child_environment(env, effective, url):
    endpoint = "kestrel:endpoints:http:url"
    if any(key.startswith("kestrel:endpoints:") and key != endpoint for key in effective):
        raise RuntimeError("Hay un endpoint adicional de Kestrel. Verifique con un entorno local sin enlaces adicionales.")
    override_keys = {endpoint, "sales:journalpath"}
    child = {key: value for key, value in env.items() if key.replace("__", ":").lower() not in override_keys}
    child["Kestrel__Endpoints__Http__Url"] = url
    # Preserve the normal debug launch journal when running a DLL from temporary artifacts.
    child["Sales__JournalPath"] = str(
        Path(effective.get("sales:journalpath") or api_project / "bin/Debug/net10.0/.pos-operations")
    )
    return child


def stop_process(process):
    if process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


@contextmanager
def temporary_api(dll, env, url):
    process = subprocess.Popen(["dotnet", str(dll)], cwd=api_project, env=env,
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for _ in range(40):
            if process.poll() is not None:
                raise RuntimeError("La API temporal terminó antes del arranque.")
            try:
                status, _ = request(url, "/api/v1/discounts", timeout=1)
                if status == 401 and process.poll() is None:
                    break
            except OSError:
                pass
            time.sleep(0.25)
        else:
            raise RuntimeError("La API temporal no respondió en el puerto esperado.")
        yield
    finally:
        stop_process(process)


def request(url, route, token=None, body=None, timeout=60):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(url + route, headers=headers,
                                 data=None if body is None else json.dumps(body).encode())
    # The verification is strictly local.
    http = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with http.open(req, timeout=timeout) as response:
            payload = response.read()
            return response.status, json.loads(payload) if payload else None
    except urllib.error.HTTPError as error:
        with error:
            return error.code, None


def require(url, path, token=None, body=None):
    status, result = request(url, path, token, body)
    if status != 200:
        raise RuntimeError(f"Verificación HTTP {status} en {path.split('?')[0]}.")
    return result


def build_and_test(artifacts, env, effective):
    subprocess.run(["dotnet", "build", "backend/PosOdoo.slnx", "--artifacts-path", str(artifacts)],
                   cwd=root, check=True)
    # The integration fixture binds environment variables only, including the exact API-key name.
    test_env = {key: value for key, value in env.items() if not key.replace("__", ":").lower().startswith("odoo:")}
    for name in ("BaseUrl", "Database", "ApiKey", "PosConfigId", "TimeoutSeconds"):
        value = effective.get(f"odoo:{name.lower()}")
        if value is not None:
            test_env[f"Odoo__{name}"] = str(value)
    subprocess.run(["dotnet", "test", "backend/PosOdoo.slnx", "--artifacts-path", str(artifacts),
                    "--no-build", "--no-restore"], cwd=root, env=test_env, check=True)


def verify_quote(url, effective):
    credentials = next(operator_credentials(effective), None)
    if credentials is None:
        raise RuntimeError("Falta un operador POS configurado para la verificación.")
    token = require(url, "/api/v1/auth/login", body=credentials)["token"]
    session = require(url, "/api/v1/pos/sessions/active", token)
    if session["configId"] != int(effective["odoo:posconfigid"]):
        raise RuntimeError("La sesión activa no pertenece al POS configurado.")
    products = require(url, "/api/v1/products", token)
    if len(products) < 2:
        raise RuntimeError("El catálogo requiere al menos dos productos para la comprobación.")
    sale = {"sessionId": session["id"], "lines": [{"productId": product["id"], "quantity": 1}
            for product in products[:2]], "discountCode": "none"}
    quote = require(url, "/api/v1/sales/quote", token, sale)
    if not quote["methods"]:
        raise RuntimeError("La sesión no devolvió un método de pago para cotizar.")
    print(f"Cotización de solo lectura: {quote['total']} {quote['currency']}.")
    return token, sale, quote


def verify_write(url, token, request, quote, effective, after_rollback):
    # Historical, explicitly authorized P09 workflow. The default never enters this path.
    secrets = {key: effective[name] for key, name in (
        ("Odoo__BaseUrl", "odoo:baseurl"), ("Odoo__ApiKey", "odoo:apikey"))}

    def call(path, body=None):
        return require(url, path, token, body)

    evidence=root/'docs/evidencias/semana3-p09.json'
    if evidence.exists() and after_rollback:
     old=json.loads(evidence.read_text())
     req=urllib.request.Request(secrets['Odoo__BaseUrl']+'/json/2/pos.order/search_count',data=json.dumps({'domain':[['uuid','=',old['request']['operationId']]]}).encode(),headers={'Content-Type':'application/json','X-Odoo-Database':'pos_db','Authorization':'bearer '+secrets['Odoo__ApiKey']})
     with urllib.request.urlopen(req) as response: assert json.load(response)==0
     assert old.get('definitiveRejectionHttp')==422, 'Requires observed definitive rejection, not merely absent UUID.'
     evidence.rename(evidence.with_name('semana3-p09-rejected.json'))
    if evidence.exists():
     data=json.loads(evidence.read_text());payload=data['request']
     result=call('/api/sales/operations/'+payload['operationId'])
    else:
     payload={'operationId':str(uuid.uuid4()),'sale':request,'paymentMethodId':quote['methods'][0]['id'],'expectedTotal':quote['total']}
     data={'host':secrets['Odoo__BaseUrl'],'database':'pos_db','sessionId':request['sessionId'],'request':payload}
     evidence.write_text(json.dumps(data,indent=2),encoding='utf-8')
     result=call('/api/sales',payload)
    data['result']=result;evidence.write_text(json.dumps(data,indent=2),encoding='utf-8')
    assert result['status']=='confirmed', 'Uncertain; preserve operation and reconcile. Never send a new UUID.'
    repeated=call('/api/sales',payload);assert repeated==result
    detail=call('/api/sales/'+str(result['sale']['id']));assert detail==result['sale']
    history=call('/api/sales');assert any(s['id']==detail['id'] for s in history)
    req=urllib.request.Request(secrets['Odoo__BaseUrl']+'/json/2/pos.order/search_count',data=json.dumps({'domain':[['uuid','=',payload['operationId']]]}).encode(),headers={'Content-Type':'application/json','X-Odoo-Database':'pos_db','Authorization':'bearer '+secrets['Odoo__ApiKey']})
    with urllib.request.urlopen(req) as response:count=json.load(response)
    assert count==1
    raw={}
    for model,domain,fields in [
     ('pos.order',[['uuid','=',payload['operationId']]],['id','uuid','state','amount_total','amount_tax','amount_paid','session_id','lines','payment_ids']),
     ('pos.order.line',[['order_id','=',detail['id']]],['product_id','qty','price_unit','discount','price_subtotal','price_subtotal_incl']),
     ('pos.payment',[['pos_order_id','=',detail['id']]],['payment_method_id','amount'])]:
     req=urllib.request.Request(secrets['Odoo__BaseUrl']+'/json/2/'+model+'/search_read',data=json.dumps({'domain':domain,'fields':fields}).encode(),headers={'Content-Type':'application/json','X-Odoo-Database':'pos_db','Authorization':'bearer '+secrets['Odoo__ApiKey']})
     with urllib.request.urlopen(req) as response:raw[model]=json.load(response)
    assert len(raw['pos.order'])==1 and len(raw['pos.order.line'])==2 and len(raw['pos.payment'])==1
    data['odooReadback']=raw
    data.update({'repeatResult':repeated,'detail':detail,'uuidCount':count,'historyContainsSale':True,'verifiedUtc':time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime())})
    evidence.write_text(json.dumps(data,indent=2),encoding='utf-8')
    print('P09: comprobación histórica completada.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=5049)
    parser.add_argument("--write", action="store_true", help="Registra/repite P09 solo con autorización explícita.")
    parser.add_argument("--after-verified-rollback", action="store_true")
    args = parser.parse_args()
    if args.after_verified_rollback and not args.write:
        parser.error("--after-verified-rollback requiere --write.")
    try:
        url = port_url(args.port)
        env, effective = configuration(os.environ)
        child = child_environment(env, effective, url)
        with tempfile.TemporaryDirectory(prefix="pos-verify-") as directory:
            artifacts = Path(directory)
            build_and_test(artifacts, env, effective)
            dll = artifacts / "bin/Pos.Api/debug/Pos.Api.dll"
            port_url(args.port)
            with temporary_api(dll, child, url):
                token, sale, quote = verify_quote(url, effective)
                if args.write:
                    verify_write(url, token, sale, quote, effective, args.after_verified_rollback)
        return 0
    except RuntimeError as error:
        print(str(error), file=sys.stderr)
    except subprocess.CalledProcessError as error:
        print(f"Falló dotnet (salida {error.returncode}).", file=sys.stderr)
    except (AssertionError, OSError, ValueError, KeyError) as error:
        print(f"No se pudo verificar la configuración o la respuesta local ({type(error).__name__}).", file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
