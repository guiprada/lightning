// Runs the Celeste (Lightning) VM (.NET compiled to WebAssembly) off the page's thread.
// Messages in:  {id, src}
// Messages out: {id, kind: 'out'|'err', text}  then  {id, kind: 'done', ok, value, ms}
// The IDE sends {id, imagem: {definicoes, estado, codigo}} and gets back one
// {id, kind: 'imagem', result}.
import { dotnet } from './framework/dotnet.js';

let ready = null;
function boot() {
  if (!ready) {
    ready = (async () => {
      const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.withApplicationArguments().create();
      // the wasm module the backend makes from a program's integer functions
      // (lightning/Compiler/WasmBackend.cs); the VM calls into it
      let native = null, P = null;
      const call = (name, ...args) => {
        try {
          return native.exports[name](...args);
        } catch (e) {
          if (e instanceof WebAssembly.RuntimeError && /divide by zero|division by zero/i.test(e.message))
            throw new Error('Attempted to divide by zero.');
          if (e instanceof RangeError)
            throw new Error('celeste-wasm: stack');
          throw e;
        }
      };
      setModuleImports('celeste-wasm', {
        load: (bytes) => {
          // math.sin and the others call back into the .NET (LightningMath),
          // so a value is the same as in the VM
          const imports = { celeste: { math: (f, a, b) => P.MathOp(f, a, b), mathi: (f, a, b) => P.MathOpInteger(f, a, b) } };
          try { native = new WebAssembly.Instance(new WebAssembly.Module(bytes), imports); return true; }
          catch (e) { native = null; return false; }
        },
        call0: (name) => call(name),
        call1: (name, a) => call(name, a),
        call2: (name, a, b) => call(name, a, b),
        call3: (name, a, b, c) => call(name, a, b, c),
      });
      const exports = await getAssemblyExports(getConfig().mainAssemblyName);
      P = exports.Playground;
      // modules that require() can load: assert.ltn, assert_counter.ltn, tests/apoio/...
      const modules = await (await fetch('modulos.json')).json();
      for (const [path, src] of Object.entries(modules)) P.AddModule(path, src);
      return P;
    })();
  }
  return ready;
}

self.onmessage = async (ev) => {
  const { id, src, nativo, imagem } = ev.data;
  try {
    const P = await boot();
    P.SetNative(nativo !== false);
    if (imagem) {
      // the IDE: {definicoes, estado, codigo} -> one 'imagem' message
      const t0 = performance.now();
      // the kept values as "name<TAB>literal" lines
      const estado = Object.entries(imagem.estado || {})
        .filter(([n, v]) => /^[A-Za-z_]\w*$/.test(n) && typeof v === 'string' && !/[\n\r\t]/.test(v))
        .map(([n, v]) => n + '\t' + v).join('\n');
      const r = JSON.parse(P.RunImage(imagem.definicoes, estado, imagem.codigo || ''));
      r.ms = performance.now() - t0;
      postMessage({ id, kind: 'imagem', result: r });
      return;
    }
    const t0 = performance.now();
    const text = P.Run(src);
    const ms = performance.now() - t0;
    const cut = text.lastIndexOf('@@');
    const body = text.slice(0, cut), status = text.slice(cut + 2);
    const ok = status.startsWith('ok ');
    if (body) postMessage({ id, kind: 'out', text: body });
    if (!ok) postMessage({ id, kind: 'err', text: status.replace(/^erro /, '') + '\n' });
    postMessage({ id, kind: 'done', ok, value: ok ? status.slice(3) : '', ms, wasm: P.LastNative() });
  } catch (e) {
    const msg = String(e && e.message || e);
    postMessage({ id, kind: 'err', text: (/call stack|stack overflow|recursion/i.test(msg)
      ? 'celeste: estouro de pilha (recursão funda demais)' : 'celeste: erro interno: ' + msg) + '\n' });
    postMessage({ id, kind: 'done', ok: false, value: '', ms: 0 });
  }
};
