"""Despliega Asistente_Negocios al VPS Contabo (Docker en jarvis_net + Nginx HTTPS /asistente-api/)."""

import io
import pathlib
import secrets
import tarfile
import time

import paramiko
from dotenv import dotenv_values

ROOT = pathlib.Path(__file__).resolve().parent.parent
MI_ASISTENTE_ENV = pathlib.Path(r"C:\Users\Usuario\source\repos\Mi Asistente\.env")
EXCLUDE_PARTS = {"node_modules", "dist", ".git", "bin", "obj", ".vs", ".vercel"}

NGINX_BLOCK = """    location /asistente-api/ {
        proxy_pass http://127.0.0.1:5080/;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_read_timeout 120s;
    }

"""


def _build_archive() -> io.BytesIO:
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz") as tar:
        for item in ROOT.rglob("*"):
            rel = item.relative_to(ROOT)
            if any(p in EXCLUDE_PARTS for p in rel.parts):
                continue
            if item.name == ".env":
                continue
            if item.is_file():
                tar.add(item, arcname=str(rel).replace("\\", "/"))
    buf.seek(0)
    return buf


def main() -> None:
    v = dotenv_values(MI_ASISTENTE_ENV)
    host = v["VPS_HOST"] or ""
    port = int(v.get("VPS_PORT") or 22)
    user = v.get("VPS_USER") or "root"
    key_path = v.get("VPS_KEY_PATH") or ""
    gemini_key = v.get("GEMINI_API_KEY") or ""
    evo_key = v.get("EVOLUTION_API_KEY") or ""

    client = paramiko.SSHClient()
    client.set_missing_host_key_policy(paramiko.AutoAddPolicy())
    client.connect(host, port=port, username=user, key_filename=key_path, timeout=15)

    def run(cmd: str) -> str:
        _, out, err = client.exec_command(cmd)
        rc = out.channel.recv_exit_status()
        o = out.read().decode("utf-8", errors="replace").strip()
        e = err.read().decode("utf-8", errors="replace").strip()
        if rc != 0:
            raise RuntimeError(f"Command failed ({rc}): {cmd}\nSTDOUT: {o}\nSTDERR: {e}")
        return o

    # Leer contraseña SA real desde sql_instancia sin hardcodearla
    sa_pass = run("docker exec sql_instancia sh -c 'printf %s \"$MSSQL_SA_PASSWORD\"'")
    if not evo_key:
        evo_key = run("docker exec evolution_api sh -c 'printf %s \"$AUTHENTICATION_API_KEY\"'")

    run("mkdir -p /opt/asistente-negocios")

    # Conservar JWT_SECRET_KEY / ENCRYPTION_MASTER_KEY si ya existía .env en el VPS
    existing_env = run("cat /opt/asistente-negocios/.env 2>/dev/null || true")
    existing_map = {}
    for ln in existing_env.splitlines():
        if "=" in ln and not ln.strip().startswith("#"):
            k, val = ln.split("=", 1)
            existing_map[k.strip()] = val.strip()

    jwt_secret = existing_map.get("JWT_SECRET_KEY") or secrets.token_hex(32)
    enc_secret = existing_map.get("ENCRYPTION_MASTER_KEY") or secrets.token_hex(32)

    vps_env = "\n".join([
        f"SQL_CONNECTION_STRING=Server=sql_instancia,1433;Database=AsistenteNegociosDb;User Id=sa;Password={sa_pass};TrustServerCertificate=True;",
        f"JWT_SECRET_KEY={jwt_secret}",
        f"ENCRYPTION_MASTER_KEY={enc_secret}",
        "SUPERADMIN_EMAIL=admin@asistentenegocios.com",
        "SUPERADMIN_PASSWORD=Admin2026!",
        "PUBLIC_BASE_URL=http://asistente_negocios_api:8080",
        "EVOLUTION_API_URL=http://evolution_api:8080",
        f"EVOLUTION_API_KEY={evo_key}",
        f"GEMINI_API_KEY={gemini_key}",
        "GEMINI_MODEL=gemini-3.5-flash-lite",
    ]) + "\n"

    tar_buf = _build_archive()
    sftp = client.open_sftp()
    with sftp.open("/opt/asistente-negocios/src.tar.gz", "wb") as f:
        f.write(tar_buf.getvalue())
    with sftp.open("/opt/asistente-negocios/.env", "w") as f:
        f.write(vps_env)
    sftp.close()

    run("cd /opt/asistente-negocios && tar -xzf src.tar.gz && rm -f src.tar.gz")
    print("BUILD_AND_UP:", run("cd /opt/asistente-negocios && docker compose up -d --build 2>&1 | tail -n 25"))

    # Esperar health local
    for i in range(1, 15):
        time.sleep(2)
        try:
            h = run("curl -fsS http://127.0.0.1:5080/health")
            print(f"HEALTH_LOCAL (intento {i}): {h}")
            break
        except Exception:
            if i == 14:
                logs = run("docker logs asistente_negocios_api --tail 40 2>&1 || true")
                raise RuntimeError(f"Health check failed.\nLOGS:\n{logs}")

    # Configurar Nginx /asistente-api/ si no existe
    nginx_conf = run("cat /etc/nginx/sites-available/api_transporte")
    if "location /asistente-api/" not in nginx_conf:
        target = "    location /jarvis/ {"
        if target in nginx_conf:
            new_conf = nginx_conf.replace(target, NGINX_BLOCK + target, 1)
        else:
            new_conf = nginx_conf.replace("location / {", NGINX_BLOCK + "location / {", 1)
        sftp2 = client.open_sftp()
        with sftp2.open("/etc/nginx/sites-available/api_transporte", "w") as f:
            f.write(new_conf)
        sftp2.close()
        run("nginx -t && systemctl reload nginx")
        print("NGINX: configurado /asistente-api/ y recargado")
    else:
        print("NGINX: /asistente-api/ ya existía")

    h_ext = run("curl -fsS https://queseracampoverde.duckdns.org/asistente-api/health")
    print("HEALTH_HTTPS:", h_ext)
    client.close()


if __name__ == "__main__":
    main()
