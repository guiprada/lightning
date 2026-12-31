// Confere o wasm no runtime do playground (o .NET compilado para WebAssembly,
// no Node): roda programas e as lições do tour com e sem as funções em wasm e
// compara. Antes: python3 lightning_playground/build.py /tmp/site
//     node lightning_playground/check_wasm_runtime.mjs
// A lição 25 (Acaso e tempo) sorteia números e sempre sai diferente.
import { dotnet } from '/tmp/site/framework/dotnet.js';
import fs from 'fs';
const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.withApplicationArguments().create();
let native = null;
const call = (name, ...args) => {
  try { return native.exports[name](...args); }
  catch (e) {
    if (e instanceof WebAssembly.RuntimeError && /divide by zero|division by zero/i.test(e.message)) throw new Error('Attempted to divide by zero.');
    if (e instanceof RangeError) throw new Error('celeste-wasm: stack');
    throw e;
  }
};
setModuleImports('celeste-wasm', {
  load: (bytes) => { try { native = new WebAssembly.Instance(new WebAssembly.Module(bytes), { celeste: { math: (f, a, b) => P.MathOp(f, a, b), mathi: (f, a, b) => P.MathOpInteger(f, a, b) } }); return true; } catch (e) { console.log('load failed', e.message); native = null; return false; } },
  call0: (n) => call(n), call1: (n, a) => call(n, a), call2: (n, a, b) => call(n, a, b), call3: (n, a, b, c) => call(n, a, b, c),
});
let P = null;
P = (await getAssemblyExports(getConfig().mainAssemblyName)).Playground;
for (const [p, s] of Object.entries(JSON.parse(fs.readFileSync('/tmp/site/modulos.json', 'utf8')))) P.AddModule(p, s);
function run(src, nat) {
  P.SetNative(nat);
  const t = Date.now(); const out = P.Run(src); const ms = Date.now() - t;
  return { out: out.replace(/\n/g, ' | '), ms, wasm: P.LastNative() };
}
const fib = 'function fib(n) { if (n < 2) return n; return fib(n - 1) + fib(n - 2) }\nwrite_line("fib = " .. fib(25))\nreturn fib(20)';
console.log('vm  ', run(fib, false));
console.log('wasm', run(fib, true));
console.log('div0', run('function d(a, b) { return a / b }\nwrite_line(d(7, 2))\nreturn d(1, 0)', true));
console.log('vm div0', run('function d(a, b) { return a / b }\nwrite_line(d(7, 2))\nreturn d(1, 0)', false));
console.log('float', run('function soma(a, b) { return a + b }\nwrite_line(soma(1, 2))\nreturn soma(1.5, 2.5)', true));
console.log('deep', run('function f(n) { if (n == 0) return 0; return 1 + f(n - 1) }\nreturn f(1000000)', true));
console.log('deep vm', run('function f(n) { if (n == 0) return 0; return 1 + f(n - 1) }\nreturn f(1000000)', false));
console.log('mid', run('function f(n) { if (n == 0) return 0; return 1 + f(n - 1) }\nreturn f(60000)', true));
console.log('mid vm', run('function f(n) { if (n == 0) return 0; return 1 + f(n - 1) }\nreturn f(60000)', false));
console.log('float vm', run('function soma(a, b) { return a + b }\nwrite_line(soma(1, 2))\nreturn soma(1.5, 2.5)', false));
console.log('mixed', run('function sq(x) { return x * x }\nfunction txt(n) { return "v" .. sq(n) }\nreturn txt(12)', true));
// floats: a Mandelbrot set in text, with float arguments (mandel$ff_i)
const mandel = `function ponto(cr, ci) {
    var zr = 0.0
    var zi = 0.0
    var i = 0
    while (i < 200 and zr * zr + zi * zi < 4.0) {
        var t = zr * zr - zi * zi + cr
        zi = 2.0 * zr * zi + ci
        zr = t
        i = i + 1
    }
    return i
}
var total = 0
var y = 0
while (y < 40) {
    var linha = ""
    var x = 0
    while (x < 80) {
        var n = ponto(-2.0 + to_float(x) * 0.03125, -1.2 + to_float(y) * 0.06)
        total = total + n
        if (n == 200) { linha = linha .. "#" } else { linha = linha .. " " }
        x = x + 1
    }
    if (y == 20) { write_line(linha) }
    y = y + 1
}
return total`;
const mv = run(mandel, false), mw = run(mandel, true);
console.log('mandel vm  ', mv.ms, 'ms', mv.out.slice(-60));
console.log('mandel wasm', mw.ms, 'ms', mw.out.slice(-60), mw.wasm);
if (mv.out !== mw.out) console.log('DIFF mandel');
const hyp = 'function hyp(x, y) { return math.sqroot(x * x + y * y) }\nwrite_line(hyp(3, 4))\nwrite_line(hyp(1.5, 2.0))\nreturn hyp(0.1, 0.2)';
const hv = run(hyp, false), hw = run(hyp, true);
console.log('hyp', hv.out, '|', hw.out, hw.wasm, hv.out === hw.out ? 'igual' : 'DIFF');
// math.sin and the others through the .NET: the same digits with wasm on or off
const ondas = `function onda(x) { return math.sin(x) * math.cos(x * 0.3) + math.exp(x / 50.0) + math.pow(x, 1.5) }
function digitos(n) { var s = 0
    while (n > 0) { s = s + math.mod(n, 10)
        n = math.idiv(n, 10) }
    return s }
function soma_ondas(n) { var s = 0.0
    var i = 0
    while (i < n) { s = s + onda(to_float(i) * 0.01)
        i = i + 1 }
    return s }
write_line(soma_ondas(200000))
write_line(digitos(9876543210))
function conv(x) { return to_integer(x) }
var grande = 1000000000000.0 * 1000000000000.0 * 1000000000000.0
write_line(conv(-2.7) .. " " .. conv(grande) .. " " .. conv(-grande) .. " " .. conv(0.0 / 0.0) .. " " .. conv(grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande * grande))
return onda(1.234)`;
const ov = run(ondas, false), ow = run(ondas, true);
console.log('ondas vm  ', ov.ms, 'ms', ov.out);
console.log('ondas wasm', ow.ms, 'ms', ow.out, ow.wasm, ov.out === ow.out ? 'igual' : 'DIFF');
// the tour with native on
const html = fs.readFileSync('/tmp/site/index.html', 'utf8');
const tour = JSON.parse(html.match(/<script type="application\/json" id="tour-data">([\s\S]*?)<\/script>/)[1].replace(/<\\\//g, '</'));
let diff = 0, wasmused = [];
for (const [i, l] of tour.entries()) {
  const a = run(l.code, false), b = run(l.code, true);
  if (a.out !== b.out) { diff++; console.log('DIFF lesson', i + 1, l.title, '\n  vm:', a.out.slice(0, 200), '\n  wasm:', b.out.slice(0, 200)); }
  if (b.wasm) wasmused.push((i + 1) + ':' + b.wasm);
}
console.log('tour lessons:', tour.length, 'differ:', diff, 'with wasm:', wasmused.join(' '));
process.exit(0);
