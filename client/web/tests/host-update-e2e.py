#!/usr/bin/env python3
"""End-to-end run of the host update flow (owner, 12 Dec 2026) on this computer, with test keys and stubs only.

  py -3 client/web/tests/host-update-e2e.py [--keep]     (Windows; python3 elsewhere)

Starts, all on 127.0.0.1:
  - a stub download storage on 18411 serving latest.json + latest.json.sig, signed by a throwaway key made here
    (tools/write-latest-file.py), trusted by the Debug launcher through HNMO_TEST_LATEST_KEY_FILE;
  - a stub updater/hub on 18412 (HNMO_TEST_HOST_UPDATE_UPDATER): /prepare answers 200 ok (download + check before the
    10-minute countdown) and /install answers 403 licence_withdrawn (and counts the calls);
  - a demo game server (server/src/Startup/bin/Debug/HNMO.Startup.dll -demo) with its admin panel on 18495;
  - the Debug launcher (client/web/bridge/bin/Debug/net10.0/HNMO.dll, launcher off) on 18480, its host update clock
    starting at 01:50 Sydney time on 14 Dec 2026 and running 30 times faster, the quiet time 03:00, a step every second.

Checks: the latest file is found (banner, popup once, 03:00 schedule with the deadline), /prepare runs before the
countdown notices reach the admin panel (10, 5, 1 and 0 minutes), /install runs at the quiet time and its refusal is
shown (phase refused, the reason) and nothing loops afterwards; every step is in save/logs/update.log. Every process this
script starts is stopped by its PID (unless --keep: then the PIDs are printed and left running). Build first:
  dotnet build client/web/bridge/HNMO.Web.csproj ; dotnet build server/src/Startup/HNMO.Startup.csproj
"""
from __future__ import annotations

import http.server
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
WEB = REPO / 'client' / 'web'
BRIDGE_DLL = WEB / 'bridge' / 'bin' / 'Debug' / 'net10.0' / 'HNMO.dll'
SERVER_DLL = REPO / 'server' / 'src' / 'Startup' / 'bin' / 'Debug' / 'HNMO.Startup.dll'
LATEST_PORT, HUB_PORT, ADMIN_PORT, WEB_PORT = 18411, 18412, 18495, 18480
TOKEN = 'e2e' + '0' * 61
CLOCK = '2026-12-14T01:50:00+11:00'
# The id the host settings' timezone list stores: the Windows id on Windows (the launcher has no ICU there), IANA elsewhere.
ZONE = 'AUS Eastern Standard Time' if os.name == 'nt' else 'Australia/Sydney'
results: list[tuple[str, bool, str]] = []


def check(name: str, ok: bool, detail: str = '') -> None:
    results.append((name, ok, detail))
    print(('PASS ' if ok else 'FAIL ') + name + (f'  ({detail})' if detail and not ok else ''), flush=True)


def serve(port: int, handler) -> http.server.ThreadingHTTPServer:
    server = http.server.ThreadingHTTPServer(('127.0.0.1', port), handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def request(url: str, method: str = 'GET', body: dict | None = None, token: str | None = TOKEN) -> tuple[int, object]:
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(url, data=data, method=method, headers={'Content-Type': 'application/json'})
    if token:
        req.add_header('X-HNMO-Host-Token', token)
    try:
        with urllib.request.urlopen(req, timeout=15) as r:
            raw = r.read()
            return r.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        return e.code, None
    except (urllib.error.URLError, OSError, ValueError):
        return 0, None


def wait_for(what: str, test, timeout: float):
    end = time.time() + timeout
    last = None
    while time.time() < end:
        last = test()
        if last:
            return last
        time.sleep(1)
    print(f'timed out waiting for {what}', flush=True)
    return last


def main() -> int:
    keep = '--keep' in sys.argv
    for dll in (BRIDGE_DLL, SERVER_DLL):
        if not dll.is_file():
            print(f'missing {dll}: build it first', file=sys.stderr)
            return 2
    tmp = Path(tempfile.mkdtemp(prefix='hnmo-hostupdate-e2e-'))
    save = tmp / 'save'
    (save / 'logs').mkdir(parents=True)
    (save / 'hnmo-settings.json').write_text(json.dumps({'TimeZoneId': ZONE, 'HostUpdateQuietTime': '03:00',
                                                         'AdminPort': ADMIN_PORT, 'WebPort': WEB_PORT}), encoding='utf-8')
    procs: list[subprocess.Popen] = []
    servers = []
    hub_calls: list[str] = []
    try:
        # The test key and the latest file (tools/write-latest-file.py, the release tool itself).
        openssl = shutil.which('openssl') or 'openssl'
        key, pub = tmp / 'test-key.pem', tmp / 'test-key.pub.pem'
        subprocess.run([openssl, 'genpkey', '-algorithm', 'ed25519', '-out', str(key)], check=True, capture_output=True)
        subprocess.run([openssl, 'pkey', '-in', str(key), '-pubout', '-out', str(pub)], check=True, capture_output=True)
        version = (REPO / 'VERSION').read_text(encoding='utf-8').strip()
        major, minor, patch = (int(p) for p in version.split('.'))
        latest = f'{major}.{minor}.{patch + 1}'
        (tmp / 'notes.json').write_text(json.dumps({'version': latest, 'en': 'End-to-end test release.', 'vi': 'Bản thử đầu cuối.'}), encoding='utf-8')
        env = {k: v for k, v in os.environ.items() if not k.startswith('HNMO_')}
        made = subprocess.run([sys.executable, str(WEB / 'tools' / 'write-latest-file.py'), '--version', latest, '--release-date', '2026-12-14',
                               '--notes', str(tmp / 'notes.json'), '--out', str(tmp / 'storage'), '--trusted-public-key', str(pub)],
                              env=dict(env, HNMO_SIGNING_KEY_FILE=str(key)), capture_output=True, text=True)
        check('write-latest-file.py signs the test latest file', made.returncode == 0, made.stdout + made.stderr)

        storage = tmp / 'storage'

        class Latest(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                f = storage / self.path.lstrip('/')
                if f.is_file():
                    self.send_response(200); self.send_header('Content-Type', 'application/json'); self.end_headers()
                    self.wfile.write(f.read_bytes())
                else:
                    self.send_response(404); self.end_headers()

            def log_message(self, *a):
                pass

        class Hub(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers.get('Content-Length') or 0))
                hub_calls.append(self.path)
                if self.path == '/prepare':
                    code, body = 200, b'ok'
                elif self.path == '/install':
                    code, body = 403, b'licence_withdrawn'
                elif self.path == '/api/update-check':
                    code, body = 403, b'{"error":"licence_withdrawn"}'
                else:
                    code, body = 404, b'{}'
                self.send_response(code); self.send_header('Content-Type', 'application/json'); self.end_headers(); self.wfile.write(body)

            do_GET = do_POST

            def log_message(self, *a):
                pass

        servers += [serve(LATEST_PORT, Latest), serve(HUB_PORT, Hub)]

        # The demo game server with its admin panel (no database).
        server_env = dict(env, HNMO_DEVELOPER_HUB='off', HNMO_PORT_OFFSET='4300', ASPNETCORE_URLS=f'http://127.0.0.1:{ADMIN_PORT}',
                          HNMO_HOST_SETUP_TOKEN=TOKEN, HNMO_LAUNCHER_WEB_PORT=str(WEB_PORT))
        server_log = open(tmp / 'server.out', 'wb')
        procs.append(subprocess.Popen(['dotnet', str(SERVER_DLL), '-demo', '-autostart', '-resolveIP:loopback', '-deamon'],
                                      cwd=str(SERVER_DLL.parent), env=server_env, stdout=server_log, stderr=subprocess.STDOUT))
        admin_up = wait_for('the demo admin panel', lambda: request(f'http://127.0.0.1:{ADMIN_PORT}/api/host-setup/update-notice', 'POST', {'log': 'e2e: admin panel reachable'})[0] == 200, 240)
        check('the demo admin panel answers the update notice with the host secret', bool(admin_up))
        code, _ = request(f'http://127.0.0.1:{ADMIN_PORT}/api/host-setup/update-notice', 'POST', {'minutesLeft': 10}, token='wrong')
        check('the update notice refuses a wrong secret (negative control)', code == 403, str(code))

        # The Debug launcher.
        bridge_env = dict(env, HNMO_HOST_SETUP_TOKEN=TOKEN, HNMO_DEVELOPER_HUB=f'http://127.0.0.1:{HUB_PORT}',
                          HNMO_LATEST_URL=f'http://127.0.0.1:{LATEST_PORT}/latest.json', HNMO_TEST_LATEST_KEY_FILE=str(pub),
                          HNMO_TEST_HOST_UPDATE_UPDATER=f'http://127.0.0.1:{HUB_PORT}',
                          HNMO_TEST_HOST_UPDATE_CLOCK=CLOCK, HNMO_TEST_HOST_UPDATE_SPEED='30', HNMO_TEST_HOST_UPDATE_STEP_SECONDS='1')
        bridge_log = open(tmp / 'bridge.out', 'wb')
        procs.append(subprocess.Popen(['dotnet', str(BRIDGE_DLL), f'--urls=http://127.0.0.1:{WEB_PORT}', f'--HNMO:WebRoot={WEB / "public"}',
                                       f'--Launcher:SavePath={save}', '--Launcher:Enabled=false', f'--Launcher:WebPort={WEB_PORT}',
                                       f'--Launcher:AdminUrl=http://127.0.0.1:{ADMIN_PORT}'],
                                      cwd=str(WEB / 'bridge'), env=bridge_env, stdout=bridge_log, stderr=subprocess.STDOUT))
        base = f'http://127.0.0.1:{WEB_PORT}'
        view = wait_for('the latest file to be found', lambda: (lambda r: r[1] if r[0] == 200 and r[1] and r[1].get('latest') else None)(request(base + '/api/control/host-update')), 90)
        check('the launcher found the newer version in the latest file', bool(view) and view.get('latest') == latest, json.dumps(view))
        if not view:
            return 1
        check('the banner shows', view.get('banner') is True)
        check('the popup is due once', view.get('popup') is True)
        check('the schedule is the quiet time 03:00 Sydney', view.get('scheduledLocal') == '2026-12-14 03:00' and 'Sydney' in (view.get('timeZone') or ''), json.dumps(view))
        check('the deadline is three days after detection', (view.get('deadlineLocal') or '').startswith('2026-12-17 01:5'), view.get('deadlineLocal') or '')
        check('the control endpoint refuses no secret (negative control)', request(base + '/api/control/host-update', token=None)[0] == 403)
        code, shown = request(base + '/api/control/host-update/popup-shown', 'POST', {'version': latest})
        check('the popup is noted as shown', code == 200 and shown == {'noted': True}, f'{code} {shown}')
        check('the popup is not due again', request(base + '/api/control/host-update')[1].get('popup') is False)
        state = json.loads((save / 'updates' / 'host-update.json').read_text(encoding='utf-8'))
        check('the state is saved under save/updates', state.get('LatestVersion') == latest and state.get('Phase') in ('scheduled', 'countdown'), json.dumps(state)[:300])

        final = wait_for('the update check at the quiet time', lambda: (lambda r: r[1] if r[1] and r[1].get('phase') in ('refused', 'failed', 'installing') else None)(request(base + '/api/control/host-update')), 360)
        check('the refused update is shown (phase refused)', bool(final) and final.get('phase') == 'refused', json.dumps(final))
        check('the reason names the hub refusal', bool(final) and '403' in (final.get('lastError') or '') and 'licence_withdrawn' in (final.get('lastError') or ''), json.dumps(final))
        prepares_at_end = hub_calls.count('/prepare')
        installs_at_end = hub_calls.count('/install')
        check('the update was prepared once before the countdown', prepares_at_end == 1, str(hub_calls))
        check('the install was attempted once at the quiet time', installs_at_end == 1, str(hub_calls))
        time.sleep(20)  # 10 more test minutes
        check('nothing loops after the refusal',
              hub_calls.count('/prepare') == prepares_at_end
              and hub_calls.count('/install') == installs_at_end
              and request(base + '/api/control/host-update')[1].get('phase') == 'refused',
              str(hub_calls))

        log = (save / 'logs' / 'update.log').read_text(encoding='utf-8')
        for minutes in (10, 5, 1):
            check(f'the {minutes}-minute notice is logged', f'restarts for the update in {minutes} minute(s)' in log)
        check('the detection is logged', f'HNMO {latest} is available' in log)
        check('prepare/download is logged before the 10-minute notice',
              'downloaded and checked' in log and log.index('downloaded and checked') < log.index('restarts for the update in 10 minute(s)'))
        check('the refusal is logged', 'refused the update' in log)
        launcher_log = '\n'.join(p.read_text(encoding='utf-8', errors='replace') for p in (save / 'logs').glob('launcher*.log'))
        launcher_log += (tmp / 'bridge.out').read_text(encoding='utf-8', errors='replace')
        reached = [m for m in (10, 5, 1, 0) if f'notice ({m} min) sent to' in launcher_log and f'127.0.0.1:{ADMIN_PORT}' in launcher_log]
        check('every notice reached the admin panel (10, 5, 1, 0)', reached == [10, 5, 1, 0], str(reached))
        print('\nupdate.log:\n' + log, flush=True)
    finally:
        if keep:
            print(f'--keep: running PIDs {[p.pid for p in procs]}; folder {tmp}', flush=True)
        else:
            for p in procs:
                p.terminate()  # by PID
                try:
                    p.wait(20)
                except subprocess.TimeoutExpired:
                    p.kill()
            for s in servers:
                s.shutdown()
            shutil.rmtree(tmp, ignore_errors=True)
    failed = [r for r in results if not r[1]]
    print(f'\n{len(results) - len(failed)} passed, {len(failed)} failed', flush=True)
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
