"""Run: python3 compare_zombies.py. Compiles a copy of the zombies mode with the installed binary (bin/linux-x64) and with the new Release build, and
checks the workshop code and the problems are the same. Never touches the real zombies folder."""
import json, os, pathlib, re, shutil, subprocess, time, urllib.request

S = pathlib.Path(os.environ.get('UI_TEST_SCRATCH', '/tmp/claude-1000/s/663304478399/scratchpad'))
FORK = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded')
REAL = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/zombies/Zombies collection/PvE 3.0 OSTW all maps')
COPY = S / 'zombies-copy'

if COPY.exists():
    shutil.rmtree(COPY)
shutil.copytree(REAL, COPY)
entry = COPY / 'antarctic peninsula' / 'Main' / 'index.ostw'


def compile_with(binary, port, log):
    server = subprocess.Popen([str(binary), '--ui', str(COPY), '--no-browser', '--port', str(port)], stdout=open(log, 'w'),
                              stderr=subprocess.STDOUT, env=dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet')), start_new_session=True)
    try:
        match = None
        for _ in range(240):
            match = re.search(r'(http://127\.0\.0\.1:\d+)/#([0-9a-f]+)', log.read_text())
            if match:
                break
            time.sleep(0.25)
        request = urllib.request.Request(f'{match.group(1)}/api/compile', data=json.dumps({'entry': str(entry), 'buffers': {}}).encode(),
                                         headers={'X-OSTW-Token': match.group(2), 'Content-Type': 'application/json'})
        with urllib.request.urlopen(request, timeout=900) as response:
            return json.loads(response.read())
    finally:
        server.terminate()
        server.wait()


old = compile_with(FORK / 'bin' / 'linux-x64' / 'Deltinteger', 7701, S / 'old-server.log')
new = compile_with(FORK / 'Deltinteger' / 'Deltinteger' / 'bin' / 'Release' / 'net8.0' / 'Deltinteger', 7702, S / 'new-server.log')
problems = lambda result: sorted((d['severity'], d['message'], d['uri'] if 'uri' in d else '', tuple(d['r'])) for d in result['diagnostics'])
same_code = old.get('code') == new.get('code')
same_problems = problems(old) == problems(new)
print('old:', len(old.get('code') or ''), 'chars,', len(old['diagnostics']), 'problems', 'CRASH' if old.get('crash') else '')
print('new:', len(new.get('code') or ''), 'chars,', len(new['diagnostics']), 'problems', 'CRASH' if new.get('crash') else '')
print('IDENTICAL' if same_code and same_problems else f'DIFFERENT (code same: {same_code}, problems same: {same_problems})')
if not same_problems:
    for item in sorted(set(problems(new)) - set(problems(old)))[:20]: print('  new only:', item)
    for item in sorted(set(problems(old)) - set(problems(new)))[:20]: print('  old only:', item)
