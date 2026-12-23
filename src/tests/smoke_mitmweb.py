"""Local Linux integration smoke test for the mitmweb startup contract.

Requirements: Python 3.10+, Playwright (Python), Chromium, mitmweb 12.x.
Run: python3 smoke_mitmweb.py --mitmweb /path/to/mitmweb
No production traffic, browser profile or mitmproxy config is used.
"""
import argparse
import contextlib
import http.client
import http.server
import json
import os
from pathlib import Path
import queue
import re
import secrets
import shutil
import signal
import socket
import subprocess
import tempfile
import threading
from urllib.parse import urlsplit

from playwright.sync_api import sync_playwright

HOST = '127.0.0.1'
LIVE_PATH = '/desktop-local-fixture'
MOCK_PATH = '/desktop-local-mock'


class Origin(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        self.server.seen.append(self.path)
        data = b'fixture upstream'
        self.send_response(200)
        self.send_header('Content-Type', 'text/plain')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)


def ports():
    with socket.socket() as s1, socket.socket() as s2:
        s1.bind((HOST, 0))
        s2.bind((HOST, 0))
        return s1.getsockname()[1], s2.getsockname()[1]


def check(value, detail):
    if not value:
        raise AssertionError(detail)


def check_released(*numbers):
    for number in numbers:
        with socket.socket() as sock:
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            sock.bind((HOST, number))


@contextlib.contextmanager
def backend(executable, root, password=None):
    proxy, web = ports()
    conf = root / 'conf'
    conf.mkdir()
    addon = root / 'demo.py'
    addon.write_text(f"""from mitmproxy import http

def request(flow):
    if flow.request.host == '{HOST}' and flow.request.path == '{MOCK_PATH}':
        flow.response = http.Response.make(201, b'local mock', {{'Content-Type': 'text/plain'}})
""", encoding='utf-8')
    options = dict(scripts=[str(addon)], listen_host=HOST, listen_port=proxy, web_port=web)
    if password is not None:
        options['web_password'] = password
    config = conf / 'config.yaml'
    # JSON is valid YAML and makes paths containing spaces unambiguous.
    config.write_text(json.dumps(options), encoding='utf-8')
    original = config.read_bytes()
    command = [executable, '--ssl-insecure', '--no-web-open-browser', '--web-host', HOST,
               '--set', 'confdir=' + str(conf)]
    env = dict(os.environ, HOME=str(root), PYTHONUNBUFFERED='1', NO_PROXY='*')
    proc = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            stdin=subprocess.DEVNULL, cwd=root, env=env, text=True,
                            encoding='utf-8', errors='replace')
    events = queue.Queue()

    def watch():
        for line in proc.stdout:
            match = re.search(r'Web server listening at (http://127\.0\.0\.1:\d+/\S*)', line)
            if match:
                events.put(match[1])
        events.put(None)

    thread = threading.Thread(target=watch, daemon=True)
    thread.start()
    try:
        url = events.get(timeout=25)
        check(url is not None, 'mitmweb exited before announcing a URL')
        base = f'http://{HOST}:{web}/'
        if password is None:
            check(re.fullmatch(re.escape(base) + r'\?token=[0-9a-f]{32}', url),
                  'missing or unexpected random URL token')
        else:
            check(url == base, 'URL for a configured password should contain no token')
        yield url, proxy, web
    finally:
        if proc.poll() is None:
            proc.send_signal(signal.SIGINT)
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()
            raise
        thread.join(2)
        proc.stdout.close()
    check(proc.returncode == 0, 'nonzero exit after SIGINT')
    check(config.read_bytes() == original, 'unexpected config changes')
    check_released(proxy, web)


def proxy_request(proxy, origin, path, status, content):
    conn = http.client.HTTPConnection(HOST, proxy, timeout=5)
    try:
        conn.request('GET', f'http://{HOST}:{origin}{path}', headers={'Connection': 'close'})
        response = conn.getresponse()
        check((response.status, response.read()) == (status, content), 'unexpected local response')
    finally:
        conn.close()


def open_page(context, url, password):
    page = context.new_page()
    page.set_default_timeout(12000)
    page.route('**/*', lambda route: route.continue_() if
               urlsplit(route.request.url).hostname == HOST else route.abort())
    if password is not None:
        response = page.goto(url)
        check(response.status == 403, 'password prompt was expected')
        page.locator('input[type=password]').fill(password)
    with page.expect_websocket(predicate=lambda ws: urlsplit(ws.url).path == '/updates') as event:
        if password is None:
            response = page.goto(url)
            check(response.status == 200, 'token login failed')
        else:
            page.locator('input[type=submit]').click()
    ws = event.value
    page.wait_for_function("document.body.innerText.includes('Capture') || document.body.innerText.includes('Flows')")
    check(not ws.is_closed(), 'WebSocket closed prematurely')
    check(page.locator('input[type=password]').count() == 0, 'login failed')
    return page, ws


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mitmweb', default=shutil.which('mitmweb'))
    parser.add_argument('--chromium', default=shutil.which('chromium'))
    opts = parser.parse_args()
    if not opts.mitmweb:
        parser.error('set --mitmweb to the mitmweb executable')
    executable = str(Path(opts.mitmweb).resolve())
    with http.server.ThreadingHTTPServer((HOST, 0), Origin) as origin, sync_playwright() as runner:
        origin.seen = []
        server = threading.Thread(target=origin.serve_forever, daemon=True)
        server.start()
        browser = runner.chromium.launch(executable_path=opts.chromium, headless=True,
                                         args=['--disable-background-networking', '--no-proxy-server'])
        try:
            for pw in (None, secrets.token_hex(16)):
                name = 'random token' if pw is None else 'configured password'
                with tempfile.TemporaryDirectory(prefix='mitmweb qa ') as root:
                    with backend(executable, Path(root), pw) as (url, proxy, web):
                        context = browser.new_context()
                        try:
                            page, ws = open_page(context, url, pw)
                            print(f'PASS {name}: login and /updates WebSocket')
                            origin.seen.clear()
                            for path, code, content in ((LIVE_PATH, 200, b'fixture upstream'),
                                                        (MOCK_PATH, 201, b'local mock')):
                                proxy_request(proxy, origin.server_port, path, code, content)
                                page.get_by_text(path, exact=False).first.wait_for(state='visible')
                            check(origin.seen == [LIVE_PATH], 'mock reached real origin')
                            check(not ws.is_closed(), 'WebSocket disconnected during test')
                            print(f'PASS {name}: local HTTP and config.yaml mock visible in original UI')
                        finally:
                            context.close()
                    print(f'PASS {name}: clean SIGINT shutdown, config unchanged, both ports released')
        finally:
            browser.close()
            origin.shutdown()
            server.join(3)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        # Never print a URL from a browser exception, which could include a login token.
        msg = str(exc) if isinstance(exc, AssertionError) else type(exc).__name__
        raise SystemExit('FAIL ' + msg) from None
