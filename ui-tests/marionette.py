"""A small Firefox driver over the raw Marionette protocol (this machine has no geckodriver or selenium).

    with Browser() as browser:
        browser.go('http://127.0.0.1:7600/?test#token')
        browser.js('return document.title')

Firefox runs headless with a fresh profile in the scratch folder, so it never shows on the desktop.
"""

import base64
import json
import os
import shutil
import socket
import subprocess
import tempfile
import time

SCRATCH = os.environ.get('UI_TEST_SCRATCH', '/tmp/claude-1000/s/663304478399/scratchpad')
PREFS = {
    'browser.shell.checkDefaultBrowser': False,
    'browser.startup.homepage_override.mstone': 'ignore',
    'browser.aboutwelcome.enabled': False,
    'datareporting.policy.dataSubmissionEnabled': False,
    'toolkit.telemetry.reportingpolicy.firstRun': False,
    'app.update.disabledForTesting': True,
    'browser.tabs.warnOnClose': False,
    'dom.disable_beforeunload': True,
}


class MarionetteError(Exception):
    pass


def free_port():
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 0))
        return probe.getsockname()[1]


class Browser:
    def __init__(self, width=1500, height=950):
        self.width, self.height = width, height
        self.process = None
        self.sock = None
        self.next_id = 0
        self.profile = None

    # ~ Starting and stopping ~

    def __enter__(self):
        self.start()
        return self

    def __exit__(self, *exc):
        self.stop()

    def start(self):
        os.makedirs(SCRATCH, exist_ok=True)
        self.profile = tempfile.mkdtemp(prefix='ff-profile-', dir=SCRATCH)
        port = free_port()
        prefs = dict(PREFS, **{'marionette.port': port})
        with open(os.path.join(self.profile, 'user.js'), 'w') as out:
            for key, value in prefs.items():
                out.write(f'user_pref({json.dumps(key)}, {json.dumps(value)});\n')
        env = {key: value for key, value in os.environ.items() if key not in ('DISPLAY', 'WAYLAND_DISPLAY')}
        env['MOZ_HEADLESS'] = '1'
        self.log = open(os.path.join(self.profile, 'firefox.log'), 'w')
        self.process = subprocess.Popen(
            ['firefox-esr', '--headless', '--marionette', '--no-remote', '-profile', self.profile],
            env=env, stdout=self.log, stderr=subprocess.STDOUT)
        deadline = time.time() + 40
        while True:
            try:
                self.sock = socket.create_connection(('127.0.0.1', port), timeout=5)
                break
            except OSError:
                if time.time() > deadline or self.process.poll() is not None:
                    raise MarionetteError('Firefox did not open Marionette; see ' + self.log.name)
                time.sleep(0.25)
        self.sock.settimeout(120)
        self.buffer = b''
        self._read()  # the hello
        self.command('WebDriver:NewSession', {'capabilities': {'alwaysMatch': {'acceptInsecureCerts': True}}})
        self.command('WebDriver:SetWindowRect', {'width': self.width, 'height': self.height})

    def stop(self):
        try:
            if self.sock:
                self.command('Marionette:Quit', {'flags': ['eForceQuit']})
        except Exception:
            pass
        if self.process:
            try:
                self.process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                self.process.kill()
        if self.profile:
            shutil.rmtree(self.profile, ignore_errors=True)

    # ~ The protocol: "length:json" messages ~

    def _read(self):
        while b':' not in self.buffer:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise MarionetteError('Marionette closed the connection')
            self.buffer += chunk
        length, rest = self.buffer.split(b':', 1)
        length = int(length)
        while len(rest) < length:
            chunk = self.sock.recv(max(65536, length - len(rest)))
            if not chunk:
                raise MarionetteError('Marionette closed the connection')
            rest += chunk
        message, self.buffer = rest[:length], rest[length:]
        return json.loads(message)

    def command(self, name, params=None):
        self.next_id += 1
        payload = json.dumps([0, self.next_id, name, params or {}]).encode()
        self.sock.sendall(str(len(payload)).encode() + b':' + payload)
        while True:
            reply = self._read()
            if reply[0] == 1 and reply[1] == self.next_id:
                break
        if reply[2]:
            error = reply[2]
            raise MarionetteError(f"{name}: {error.get('error')}: {error.get('message')}\n{error.get('stacktrace', '')[:1500]}")
        return reply[3]

    # ~ What tests use ~

    def go(self, url):
        self.command('WebDriver:Navigate', {'url': url})

    def js(self, script, *args):
        """Runs a function body in the page (use `return`); arguments are arguments[0], arguments[1]..."""
        return self.command('WebDriver:ExecuteScript', {'script': script, 'args': list(args)}).get('value')

    def js_async(self, script, *args, timeout=60):
        """Runs an async function body: `await` works, and what it returns comes back."""
        wrapped = ('const done = arguments[arguments.length - 1];'
                   f'(async () => {{ {script} }})(...Array.from(arguments).slice(0, -1))'
                   '.then(value => done({ ok: value }), error => done({ error: String(error && error.stack || error) }));')
        self.command('WebDriver:SetTimeouts', {'script': timeout * 1000})
        result = self.command('WebDriver:ExecuteAsyncScript', {'script': wrapped, 'args': list(args)}).get('value')
        if result and 'error' in result:
            raise MarionetteError('page script failed: ' + result['error'])
        return result.get('ok') if result else None

    def wait(self, script, *args, timeout=30, message=None):
        """Waits until a function body returns something truthy, and gives it back."""
        deadline = time.time() + timeout
        while True:
            value = self.js(script, *args)
            if value:
                return value
            if time.time() > deadline:
                raise MarionetteError('timed out waiting: ' + (message or script))
            time.sleep(0.1)

    def find(self, css):
        return self.command('WebDriver:FindElement', {'using': 'css selector', 'value': css})['value']

    def click(self, css):
        """A real click (Marionette checks the element can be clicked), not a script's element.click()."""
        element = self.find(css)
        self.command('WebDriver:ElementClick', {'id': element[next(iter(element))]})

    def type(self, css, text):
        element = self.find(css)
        self.command('WebDriver:ElementSendKeys', {'id': element[next(iter(element))], 'text': text})

    def screenshot(self, path):
        data = self.command('WebDriver:TakeScreenshot', {'full': False})['value']
        with open(path, 'wb') as out:
            out.write(base64.b64decode(data))
        return path
