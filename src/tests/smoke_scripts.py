"""Local integration test of mitmweb 12.3.2 native -s behavior.

Run on Linux with Python 3.10+ and an installed mitmweb:
    python3 smoke_scripts.py --mitmweb /path/to/mitmweb
Add --isolation-dir /path/to/exported-fixtures to test the three trusted
service isolation templates exported by the C# checks for demo007.
Creates temporary script/config files next to this test. No external requests.
"""
import argparse
import contextlib
import http.client
import http.server
import json
import os
from pathlib import Path
import queue
import shutil
import signal
import socket
import subprocess
import tempfile
import threading
import time

HOST = '127.0.0.1'
HEADER = 'x-router-isolate'


class Echo(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        content = json.dumps(self.headers.get_all(HEADER, [])).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(content)))
        self.end_headers()
        self.wfile.write(content)


def ports():
    with socket.socket() as a, socket.socket() as b:
        a.bind((HOST, 0))
        b.bind((HOST, 0))
        return a.getsockname()[1], b.getsockname()[1]


def check(condition, reason):
    if not condition:
        raise AssertionError(reason)


def script(path, value, replace=False):
    if replace:
        action = f'flow.request.headers[{HEADER!r}] = {value!r}'
    else:
        action = f'flow.request.headers.add({HEADER!r}, {value!r})'
    tmp = path.with_suffix('.tmp')
    tmp.write_text('def request(flow):\n    ' + action + '\n', encoding='utf-8')
    tmp.replace(path)


@contextlib.contextmanager
def backend(executable, root, config, paths):
    proxy, web = ports()
    original = config.read_bytes()
    command = [executable, '--ssl-insecure', '--no-web-open-browser', '--web-host', HOST,
               '--listen-host', HOST, '--listen-port', str(proxy), '--web-port', str(web),
               '--set', 'confdir=' + str(config.parent)]
    for path in paths:
        command.extend(['-s', str(path)])
    env = dict(os.environ, HOME=str(root), PYTHONUNBUFFERED='1', NO_PROXY='*')
    proc = subprocess.Popen(command, cwd=root, env=env, stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, encoding='utf-8', errors='replace')
    ready = queue.Queue()

    def monitor():
        for line in proc.stdout:
            if f'Web server listening at http://{HOST}:{web}/' in line:
                ready.put(True)
        ready.put(False)

    thread = threading.Thread(target=monitor, daemon=True)
    thread.start()
    try:
        check(ready.get(timeout=20), 'mitmweb failed on startup')
        yield proxy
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
    check(proc.returncode == 0, 'mitmweb did not exit cleanly')
    check(config.read_bytes() == original, 'mitmweb rewrote config.yaml')


def request(proxy, port, existing=()):
    conn = http.client.HTTPConnection(HOST, proxy, timeout=4)
    try:
        conn.putrequest('GET', f'http://{HOST}:{port}/fixture')
        for value in existing:
            conn.putheader('X-Router-Isolate', value)
        conn.putheader('Connection', 'close')
        conn.endheaders()
        response = conn.getresponse()
        check(response.status == 200, 'unexpected response from local echo server')
        return json.loads(response.read())
    finally:
        conn.close()


def check_isolation(executable, root, config, port, directory):
    for name, expected in [('service_isolation.py', ['demo007']),
                           ('local.py', ['demo007']), ('other.py', [])]:
        path = root / name
        shutil.copyfile(directory / name, path)
        with backend(executable, root, config, [path]) as proxy:
            seen = request(proxy, port)
            check(seen == expected, f'{name} returned {seen!r}, expected {expected!r}')
            if name == 'service_isolation.py':
                check(request(proxy, port, ['original']) == ['original', 'demo007'],
                      'service isolation must append without overwriting existing values')
        print(f'PASS {name} isolation header on local echo server')


def run(executable, root, port, isolation_dir=None):
    conf = root / 'conf'
    conf.mkdir()
    config = conf / 'config.yaml'
    a, b, c = root / 'a.py', root / '第二 脚本.py', root / 'from config.py'
    script(a, 'fixture-A')
    script(b, 'fixture-B')
    script(c, 'fixture-config')
    config.write_text('{}', encoding='utf-8')
    if isolation_dir is not None:
        check_isolation(executable, root, config, port, isolation_dir)
    with backend(executable, root, config, [a]) as proxy:
        check(request(proxy, port) == ['fixture-A'], 'single -s did not append the header')
        check(request(proxy, port, ['original']) == ['original', 'fixture-A'],
              '.add should leave the existing field intact')
        print('PASS single -s: add creates a field or appends a second value')
        start = time.monotonic()
        script(a, 'fixture-updated', replace=True)
        while time.monotonic() - start < 8:
            seen = request(proxy, port, ['original', 'second'])
            if seen == ['fixture-updated']:
                break
            time.sleep(.15)
        else:
            raise AssertionError('hot reload or replacement of duplicate fields failed')
        print('PASS live reload and replacement of both existing values in %.2fs' %
              (time.monotonic() - start))
    script(a, 'fixture-A')
    with backend(executable, root, config, [a, b]) as proxy:
        check(request(proxy, port) == ['fixture-A', 'fixture-B'],
              'multiple -s scripts did not run in CLI order')
        print('PASS multiple -s in CLI order with spaces and Unicode paths')
    config.write_text(json.dumps({'scripts': [str(c)]}), encoding='utf-8')
    with backend(executable, root, config, [a, b]) as proxy:
        seen = request(proxy, port)
        check(seen == ['fixture-A', 'fixture-B'], f'CLI and YAML outcome was {seen!r}')
        print('PASS CLI -s replaces the YAML script list for the current process')
    with backend(executable, root, config, []) as proxy:
        check(request(proxy, port) == ['fixture-config'], 'YAML scripts were not retained')
        print('PASS without -s the original config.yaml scripts run, config bytes unchanged')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mitmweb', default=shutil.which('mitmweb'))
    parser.add_argument('--isolation-dir', type=Path, help='trusted C# template fixture directory')
    opts = parser.parse_args()
    if not opts.mitmweb:
        parser.error('supply the --mitmweb path')
    executable = str(Path(opts.mitmweb).resolve())
    with tempfile.TemporaryDirectory(prefix='测试 scripts ', dir=Path(__file__).resolve().parent) as tmp:
        with http.server.ThreadingHTTPServer((HOST, 0), Echo) as origin:
            worker = threading.Thread(target=origin.serve_forever, daemon=True)
            worker.start()
            try:
                run(executable, Path(tmp), origin.server_port, opts.isolation_dir)
            finally:
                origin.shutdown()
                worker.join(3)


if __name__ == '__main__':
    main()
