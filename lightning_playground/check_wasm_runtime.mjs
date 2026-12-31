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
  load: (bytes) => { try { native = new WebAssembly.Instance(new WebAssembly.Module(bytes), {}); return true; } catch (e) { console.log('load failed', e.message); native = null; return false; } },
  call0: (n) => call(n), call1: (n, a) => call(n, a), call2: (n, a, b) => call(n, a, b), call3: (n, a, b, c) => call(n, a, b, c),
});
const P = (await getAssemblyExports(getConfig().mainAssemblyName)).Playground;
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
