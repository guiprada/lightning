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
// a float travels as its bits in an i64
const f64 = new Float64Array(1), i64 = new BigInt64Array(f64.buffer);
const bits = (x) => { f64[0] = x; return i64[0]; };
const real = (b) => { i64[0] = b; return f64[0]; };
// celeste.math and celeste.mathi: in the playground the .NET answers them
// (LightningMath), here JavaScript's Math, which can differ in the last digit
const F = [Math.sin, Math.cos, Math.tan, (a) => 1 / Math.cos(a), (a) => 1 / Math.sin(a), (a) => 1 / Math.tan(a),
  Math.asin, Math.acos, Math.atan, Math.sinh, Math.cosh, Math.tanh, Math.pow, (a, b) => Math.pow(a, 1 / b), Math.sqrt,
  Math.exp, (a, b) => Math.log(a) / Math.log(b), Math.log, Math.log10];
const imports = { celeste: { math: (f, a, b) => F[f](a, b), mathi: (f, a, b) => { const x = f === 0 ? a % b : f === 1 ? a / b : a; return Number.isFinite(x) ? BigInt.asIntN(64, BigInt(Math.trunc(x))) : 0n; } } };
WebAssembly.instantiate(fs.readFileSync(wasm), imports).then(({ instance }) => {
  const out = { exports: Object.keys(instance.exports), results: [] };
  for (const [name, args] of calls) {
    // the variant for these argument types: a float literal has a dot
    const sig = args.map((a) => (/[.]/.test(a) ? 'f' : 'i')).join('');
    let ex = !sig.includes('f') && instance.exports[name] ? name : null, float = false;
    if (!ex) {
      ex = Object.keys(instance.exports).find((e) => e.startsWith(name + '$' + sig + '_'));
      float = !!ex && ex.endsWith('_f');
    }
    if (!ex) { out.results.push('sem variante ' + name + '$' + sig); continue; }
    try {
      const r = instance.exports[ex](...args.map((a) => (/[.]/.test(a) ? bits(Number(a)) : BigInt(a))));
      out.results.push(float ? 'f:' + real(r) : String(r));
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
            if r.startswith('f:'):
                # a float: the same number (the two print them differently)
                r = r[2:]
                try:
                    ok = float(want) == float(r) or (want == 'NaN' and r == 'NaN')
                    # math_*.ltn goes through JavaScript's Math here (see NODE)
                    if not ok and name.startswith('math_'):
                        ok = abs(float(want) - float(r)) <= 1e-14 * max(1.0, abs(float(want)))
                except ValueError:
                    ok = False
            else:
                ok = want == r
            print(('ok      ' if ok else 'FALHOU  ') + name + ': ' + f + '(' + a + ') = ' + r + ('' if ok else ' (o interpretador dá ' + want + ')'))
            bad += 0 if ok else 1
    print(str(bad) + ' falharam')
    return 1 if bad else 0

sys.exit(main())
