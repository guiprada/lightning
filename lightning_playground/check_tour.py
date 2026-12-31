#!/usr/bin/env python3
"""Runs every lesson of the tour with the interpreter. A lesson passes when its
program ends without an error, or with one when the lesson says <!-- erro -->.

    python3 lightning_playground/check_tour.py   (after building the interpreter)
"""
import os, re, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
EXE = os.path.join(ROOT, 'lightning_interpreter', 'bin', 'Release', 'net10.0', 'lightning_interpreter')

def lessons():
    d = os.path.join(HERE, 'tour')
    for f in sorted(os.listdir(d)):
        if f.endswith('.md'):
            text = open(os.path.join(d, f), encoding='utf-8').read()
            code = re.search(r'```celeste\n(.*?)\n```', text, re.S).group(1)
            yield f, code, '<!-- erro -->' in text

failed = 0
with tempfile.TemporaryDirectory() as tmp:
    for f, code, erro in lessons():
        path = os.path.join(tmp, f[:-3] + '.ltn')
        open(path, 'w', encoding='utf-8').write(code + '\n')
        r = subprocess.run([EXE, path], capture_output=True, text=True, cwd=os.path.join(ROOT, 'lightning_programs'))
        out = r.stdout
        bad = ('Program returned ERROR' in out or 'Error!' in out or r.returncode != 0)
        ok = bad if erro else not bad
        if not ok:
            failed += 1
            print('FALHOU', f)
            print(out[-1500:])
        else:
            last = [l for l in out.splitlines() if l.startswith('Program returned')]
            print('ok    ', f, '|', last[0] if last else '')
print(failed, 'falharam')
sys.exit(1 if failed else 0)
