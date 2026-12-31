// Runs the Celeste (Lightning) VM (.NET compiled to WebAssembly) off the page's thread.
// Messages in:  {id, src}
// Messages out: {id, kind: 'out'|'err', text}  then  {id, kind: 'done', ok, value, ms}
import { dotnet } from './framework/dotnet.js';

let ready = null;
function boot() {
  if (!ready) {
    ready = (async () => {
      const { getAssemblyExports, getConfig } = await dotnet.withApplicationArguments().create();
      const exports = await getAssemblyExports(getConfig().mainAssemblyName);
      const P = exports.Playground;
      // modules that require() can load: assert.ltn, assert_counter.ltn, tests/apoio/...
      const modules = await (await fetch('modulos.json')).json();
      for (const [path, src] of Object.entries(modules)) P.AddModule(path, src);
      return P;
    })();
  }
  return ready;
}

self.onmessage = async (ev) => {
  const { id, src } = ev.data;
  try {
    const P = await boot();
    const t0 = performance.now();
    const text = P.Run(src);
    const ms = performance.now() - t0;
    const cut = text.lastIndexOf('@@');
    const body = text.slice(0, cut), status = text.slice(cut + 2);
    const ok = status.startsWith('ok ');
    if (body) postMessage({ id, kind: 'out', text: body });
    if (!ok) postMessage({ id, kind: 'err', text: status.replace(/^erro /, '') + '\n' });
    postMessage({ id, kind: 'done', ok, value: ok ? status.slice(3) : '', ms });
  } catch (e) {
    const msg = String(e && e.message || e);
    postMessage({ id, kind: 'err', text: (/call stack|stack overflow|recursion/i.test(msg)
      ? 'celeste: estouro de pilha (recursão funda demais)' : 'celeste: erro interno: ' + msg) + '\n' });
    postMessage({ id, kind: 'done', ok: false, value: '', ms: 0 });
  }
};
