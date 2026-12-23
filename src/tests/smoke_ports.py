"""Test default 8080 and a manually selected --listen-port with a busy original port.

Linux, Python 3.10+ and mitmweb 12.3.2. Only synthetic loopback HTTP.
python3 smoke_ports.py --mitmweb /path/to/mitmweb
"""
import argparse
from contextlib import contextmanager
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import queue
import re
import shutil
import signal
import socket
import subprocess
import tempfile
import threading
import time

HOST = '127.0.0.1'
DEFAULT_PROXY = 8080


class Fixture(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        self.server.seen.append(self.path)
        data = self.server.body
        self.send_response(200)
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)


@contextmanager
def server(port, body):
    with ThreadingHTTPServer((HOST, port), Fixture) as srv:
        srv.seen, srv.body = [], body
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        try:
            yield srv
        finally:
            srv.shutdown()
            t.join(3)


def default_available():
    with socket.socket() as s:
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            s.bind((HOST, DEFAULT_PROXY))
            s.listen()
        except OSError:
            return False
        return True


def get(port, path, auth=None):
    c = HTTPConnection(HOST, port, timeout=4)
    try:
        headers = {'Connection': 'close'}
        if auth:
            headers['Authorization'] = 'Bearer ' + auth
        c.request('GET', path, headers=headers)
        response = c.getresponse()
        return response.status, response.read()
    finally:
        c.close()


def check(test, message):
    if not test:
        raise AssertionError(message)


def run(executable, root, original, origin, requested_port):
    with socket.socket() as a, socket.socket() as b:
        a.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        a.bind((HOST, requested_port))
        a.listen()
        b.bind((HOST, 0))
        proxy, web = a.getsockname()[1], b.getsockname()[1]
    old = original.server_port
    check(get(old, '/before') == (200, b'original'), 'old listener failed before test')
    conf = root / 'conf'
    conf.mkdir()
    config = conf / 'config.yaml'
    config.write_text(f'mode:\n  - regular\nlisten_host: {HOST}\nlisten_port: {old}\n', encoding='utf-8')
    content = config.read_bytes()
    script = root / 'mock local.py'
    script.write_text("""from mitmproxy import http

def request(flow):
    if flow.request.host == '127.0.0.1' and flow.request.path == '/mock':
        flow.response = http.Response.make(201, b'local mock')
""", encoding='utf-8')
    cmd = [executable, '--ssl-insecure', '--no-web-open-browser', '--web-host', HOST,
           '--listen-port', str(proxy), '--web-port', str(web), '-s', str(script),
           '--set', 'confdir=' + str(conf)]
    env = dict(os.environ, HOME=str(root), NO_PROXY='*', PYTHONUNBUFFERED='1')
    proc = subprocess.Popen(cmd, cwd=root, env=env, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                            text=True, encoding='utf-8', errors='replace')
    ready = queue.Queue()

    def monitor():
        pattern = re.compile(r'Web server listening at http://127\.0\.0\.1:' + str(web) +
                             r'/\?token=([0-9a-f]{32})')
        proxy_ready, token = False, None
        for line in proc.stdout:
            if f'HTTP(S) proxy listening at {HOST}:{proxy}.' in line:
                proxy_ready = True
            match = pattern.search(line)
            if match:
                token = match[1]
            # Only contact the port once this process has confirmed its bind.
            if proxy_ready and token:
                ready.put(token)
                token = None
        ready.put(None)

    t = threading.Thread(target=monitor, daemon=True)
    t.start()
    try:
        auth = ready.get(timeout=25)
        check(auth, 'failed to start mitmweb')
        status, result = get(web, '/options', auth)
        check(status == 200, 'unable to read runtime options')
        options = json.loads(result)
        for key, expected in [('mode', ['regular']), ('listen_host', HOST), ('listen_port', proxy),
                              ('web_host', HOST), ('web_port', web), ('web_open_browser', False),
                              ('ssl_insecure', True), ('scripts', [str(script)])]:
            check(options[key]['value'] == expected, 'incorrect option ' + key)
        check(get(old, '/during') == (200, b'original'), 'original listener not available')
        print(f'PASS configured and occupied {old} -> CLI proxy {proxy} with distinct UI {web}')
        url = f'http://{HOST}:{origin.server_port}'
        check(get(proxy, url + '/live') == (200, b'live'), 'local request failed')
        check(get(proxy, url + '/mock') == (201, b'local mock'), 'local mock failed')
        check(origin.seen == ['/live'], 'mock reached upstream')
        captures = set()
        for _ in range(25):
            status, result = get(web, '/flows', auth)
            check(status == 200, 'unable to inspect captured flows')
            captures = {(f['request']['path'], f['response']['status_code'])
                        for f in json.loads(result) if f.get('response')}
            if captures == {('/live', 200), ('/mock', 201)}:
                break
            time.sleep(.1)
        check(captures == {('/live', 200), ('/mock', 201)}, 'incorrect captured flows')
        print('PASS local forwarding, script mock, and both flows captured in /flows')
    finally:
        if proc.poll() is None:
            proc.send_signal(signal.SIGINT)
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()
            raise
        t.join(3)
        proc.stdout.close()
    check(proc.returncode == 0, 'nonzero exit')
    check(config.read_bytes() == content, 'config changed unexpectedly')
    for port in (proxy, web):
        with socket.socket() as s:
            s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            s.bind((HOST, port))
            s.listen()
    check(get(old, '/after') == (200, b'original'), 'original listener failed after shutdown')
    check(original.seen == ['/before', '/during', '/after'], 'original listener received other traffic')
    print(f'PASS clean shutdown, both new ports released, config unchanged, {old} unaffected')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mitmweb', default=shutil.which('mitmweb'))
    args = parser.parse_args()
    if not args.mitmweb:
        parser.error('set --mitmweb to the executable')
    for requested_port in (0, DEFAULT_PROXY):
        available = default_available()
        if requested_port and not available:
            print('SKIP default port 8080 unavailable, existing listener left untouched')
            continue
        occupied_port = DEFAULT_PROXY if not requested_port and available else 0
        with tempfile.TemporaryDirectory(dir=Path(__file__).resolve().parent) as temp:
            with server(occupied_port, b'original') as original, server(0, b'live') as origin:
                run(str(Path(args.mitmweb).resolve()), Path(temp), original, origin, requested_port)


if __name__ == '__main__':
    main()
