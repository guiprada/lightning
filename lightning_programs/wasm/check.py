#!/usr/bin/env python3
"""Confere o backend WASM: compila cada .ltn desta pasta com
`lightning_interpreter -w`, roda cada chamada das linhas "// confere: f(args)"
no interpretador e no módulo .wasm (com o Node) e compara os resultados.
Linhas "// fora: nome" dizem funções que não podem estar no módulo.

    python3 lightning_programs/wasm/check.py
"""
import json, os, re, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
# the interpreter writes .ast/.chunk/.tokens beside each file it runs
WORK = tempfile.mkdtemp(prefix='celeste-wasm-')
INTERP = os.path.join(ROOT, 'lightning_interpreter', 'bin', 'Release', 'net10.0', 'lightning_interpreter')

NODE = r'''
const fs = require('fs');
const [wasm, calls] = [process.argv[1], JSON.parse(process.argv[2])];
WebAssembly.instantiate(fs.readFileSync(wasm)).then(({ instance }) => {
  const out = { exports: Object.keys(instance.exports), results: [] };
  for (const [name, args] of calls) {
    try {
      out.results.push(String(instance.exports[name](...args.map(BigInt))));
    } catch (e) { out.results.push('erro: ' + e.message); }
  }
  console.log(JSON.stringify(out));
});
'''

def interpret(src, expr):
    with tempfile.NamedTemporaryFile('w', suffix='.ltn', dir=WORK, delete=False) as f:
        f.write(src + '\nreturn ' + expr + '\n')
        path = f.name
    try:
        out = subprocess.run([INTERP, path], capture_output=True, text=True, cwd=os.path.dirname(HERE), timeout=120).stdout
    finally:
        os.remove(path)
    m = re.search(r'Program returned: (.*)', out)
    return m.group(1).strip() if m else 'erro: ' + out.strip().splitlines()[0] if out.strip() else 'erro'

def main():
    bad = 0
    for name in sorted(os.listdir(HERE)):
        if not name.endswith('.ltn'):
            continue
        path = os.path.join(HERE, name)
        src = open(path, encoding='utf-8').read()
        calls = re.findall(r'^// confere: (\w+)\((.*)\)$', src, re.M)
        outside = re.findall(r'^// fora: (\w+)$', src, re.M)
        wasm = os.path.join(tempfile.gettempdir(), name[:-4] + '.wasm')
        built = subprocess.run([INTERP, '-w', path, '-o', wasm], capture_output=True, text=True)
        print(built.stdout.strip())
        if built.returncode != 0:
            print('FALHOU  ' + name + ': não compilou')
            bad += 1
            continue
        args = [[f, [a.strip() for a in a_.split(',')] if a_.strip() else []] for f, a_ in calls]
        node = subprocess.run(['node', '-e', NODE, wasm, json.dumps(args)], capture_output=True, text=True, timeout=120)
        if node.returncode != 0:
            print('FALHOU  ' + name + ': ' + node.stderr.strip())
            bad += 1
            continue
        got = json.loads(node.stdout)
        for o in outside:
            if o in got['exports']:
                print('FALHOU  ' + name + ': ' + o + ' devia ficar de fora')
                bad += 1
        for (f, a), r in zip(calls, got['results']):
            want = interpret(src, f + '(' + a + ')')
            ok = want == r
            print(('ok      ' if ok else 'FALHOU  ') + name + ': ' + f + '(' + a + ') = ' + r + ('' if ok else ' (o interpretador dá ' + want + ')'))
            bad += 0 if ok else 1
    print(str(bad) + ' falharam')
    return 1 if bad else 0

sys.exit(main())
