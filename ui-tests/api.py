"""Calls the test server's API (started by ui-dev.sh), reading its address and token from .run/ui-server.log.

As a script: python3 api.py compile <entry .ostw>   prints the diagnostics and the workshop code.
"""
import json
import pathlib
import re
import sys
import urllib.request

HERE = pathlib.Path(__file__).resolve().parent


def address():
    text = (HERE / '.run' / 'ui-server.log').read_text()
    match = re.search(r'(http://127\.0\.0\.1:\d+)/#([0-9a-f]+)', text)
    if not match:
        raise SystemExit('The server has not printed its address: is it running? (sh ui-dev.sh restart <folder>)')
    return match.group(1), match.group(2)


def call(request, body):
    base, token = address()
    message = urllib.request.Request(f'{base}/api/{request}', data=json.dumps(body).encode(),
                                     headers={'X-OSTW-Token': token, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(message, timeout=600) as response:
        return json.loads(response.read())


def compile_file(entry, buffers=None):
    """{ code, diagnostics, ... } for a project entry file."""
    return call('compile', {'entry': str(entry), 'buffers': buffers or {}})


if __name__ == '__main__':
    if len(sys.argv) >= 3 and sys.argv[1] == 'compile':
        result = compile_file(pathlib.Path(sys.argv[2]).resolve())
        for problem in result.get('diagnostics', []):
            print(f"{problem['severity'].upper()} {pathlib.Path(problem['file']).name}:{problem['r'][0] + 1}: {problem['message']}")
        if result.get('crash'):
            print('CRASH', result['crash'][:3000])
        print(result.get('code') or '(no code)')
    else:
        print(__doc__)
