"""Launch the local or LAN API with explicit environment > Development User Secrets > local fallback."""
import argparse
import ipaddress
import json
import os
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def configuration_keys(value, prefix=""):
    """Match .NET's case-insensitive, colon-delimited configuration keys."""
    keys = set()
    items = value.items() if isinstance(value, dict) else enumerate(value) if isinstance(value, list) else None
    if items is None:
        return {prefix.replace("__", ":").lower()}
    for key, child in items:
        path = f"{prefix}:{key}" if prefix else str(key)
        keys.update(configuration_keys(child, path))
    return keys


def build_environment(settings, parent, user_secrets):
    env = dict(parent)
    env.setdefault("ASPNETCORE_ENVIRONMENT", "Development")
    effective_environment = env.get("DOTNET_ENVIRONMENT", env["ASPNETCORE_ENVIRONMENT"])
    secret_keys = configuration_keys(user_secrets) if effective_environment.lower() == "development" else set()
    explicit_keys = {key.replace("__", ":").lower() for key in parent}
    for key, value in settings.items():
        normalized = key.replace("__", ":").lower()
        if key != "DevelopmentAdminPassword" and normalized not in explicit_keys | secret_keys:
            env[key] = str(value)
    return env


def read_user_secrets(parent):
    project = ROOT / "backend/src/Pos.Api/Pos.Api.csproj"
    secrets_id = ET.parse(project).findtext(".//UserSecretsId")
    if not secrets_id:
        return {}
    directory = (Path(parent["APPDATA"]) / "Microsoft/UserSecrets" if parent.get("APPDATA")
                 else Path.home() / ".microsoft/usersecrets")
    path = directory / secrets_id / "secrets.json"
    return json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else {}


def lan_ip(value):
    try:
        address = ipaddress.IPv4Address(value)
    except ValueError:
        raise argparse.ArgumentTypeError("Indique una IPv4 privada del servidor.") from None
    private_networks = ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")
    if not any(address in ipaddress.IPv4Network(network) for network in private_networks):
        raise argparse.ArgumentTypeError("Indique una IPv4 privada del servidor (RFC 1918).")
    return str(address)


def configure_lan(env, address):
    env["Kestrel__Endpoints__Lan__Url"] = f"http://{address}:5038"
    origins = env.get("CORS_ALLOWED_ORIGINS", "")
    env["CORS_ALLOWED_ORIGINS"] = ",".join(filter(None, [origins, f"http://{address}:5173"]))


def main():
    parser = argparse.ArgumentParser(description="Arranque POS con configuración local existente.")
    parser.add_argument("--lan-ip", type=lan_ip, help="IPv4 privada del servidor para habilitar API y origen Vite LAN.")
    args = parser.parse_args()

    local_path = ROOT / "infra/backend.env.local"
    try:
        settings = json.loads(local_path.read_text(encoding="utf-8-sig")) if local_path.exists() else {}
        if not isinstance(settings, dict):
            raise ValueError()
    except (OSError, ValueError):
        print("No se pudo leer la configuración local infra/backend.env.local. Revise permisos y formato JSON.", file=sys.stderr)
        return 1

    effective_environment = os.environ.get("DOTNET_ENVIRONMENT", os.environ.get("ASPNETCORE_ENVIRONMENT", "Development"))
    try:
        secrets = read_user_secrets(os.environ) if effective_environment.lower() == "development" else {}
        if not isinstance(secrets, dict):
            raise ValueError()
    except (OSError, ValueError):
        print("No se pudo leer User Secrets del proyecto API. Revise permisos y formato JSON.", file=sys.stderr)
        return 1

    env = build_environment(settings, os.environ, secrets)
    if args.lan_ip:
        configure_lan(env, args.lan_ip)

    return subprocess.call([
        "dotnet", "run", "--no-launch-profile", "--project", "backend/src/Pos.Api",
    ], cwd=ROOT, env=env)


if __name__ == "__main__":
    raise SystemExit(main())
