// celeste.js: roda programas Celeste numa página comum, sem plugin.
//
//   <script src="/celeste/celeste.js"></script>
//   <script type="text/celeste">
//       write_line("Olá do navegador!")
//   </script>
//
// Cada <script type="text/celeste"> roda em ordem, quando a página termina de
// carregar, com o mesmo runtime WebAssembly do playground (worker.js, numa
// thread à parte). O programa pode estar dentro da tag ou num arquivo
// (src="programa.ltn"). A saída vai para o elemento que data-saida aponta
// (data-saida="#resultado") ou para um <pre class="celeste-saida"> criado logo
// depois da tag. Cada programa roda numa VM nova: um não vê as variáveis do
// outro.
//
// Pelo JavaScript: Celeste.run(fonte) devolve uma Promise com
// {ok, saida, valor, ms}.
//
// O worker precisa estar no mesmo site que a página (é uma regra do
// navegador para workers): copie a pasta do playground para o seu site, ou use
// a página no próprio site onde ele está.
(function () {
  'use strict';
  var base = (document.currentScript && document.currentScript.src) || location.href;
  var worker = null;
  var nextId = 1;
  var waiting = {};

  function start() {
    if (worker) return worker;
    worker = new Worker(new URL('worker.js', base), { type: 'module' });
    worker.onmessage = function (ev) {
      var m = ev.data, job = waiting[m.id];
      if (!job) return;
      if (m.kind === 'out' || m.kind === 'err') {
        job.saida += m.text;
        if (m.kind === 'err') job.erro += m.text;
        return;
      }
      delete waiting[m.id];
      job.resolve({ ok: m.ok, saida: job.saida, erro: job.erro, valor: m.value, ms: m.ms, wasm: m.wasm || '' });
    };
    worker.onerror = function (e) {
      for (var id in waiting) {
        waiting[id].resolve({ ok: false, saida: waiting[id].saida, erro: 'celeste: o runtime não carregou (' + (e.message || 'erro') + ')\n', valor: '', ms: 0 });
        delete waiting[id];
      }
    };
    return worker;
  }

  function run(src) {
    return new Promise(function (resolve) {
      var id = nextId++;
      waiting[id] = { resolve: resolve, saida: '', erro: '' };
      start().postMessage({ id: id, src: String(src) });
    });
  }

  // Tira o recuo comum das linhas, para um programa escrito dentro do HTML.
  function dedent(text) {
    var lines = text.replace(/^\n+|\s+$/g, '').split('\n');
    var min = Infinity;
    lines.forEach(function (l) {
      if (l.trim()) min = Math.min(min, l.match(/^[ \t]*/)[0].length);
    });
    if (!isFinite(min)) min = 0;
    return lines.map(function (l) { return l.slice(min); }).join('\n') + '\n';
  }

  function target(script) {
    var sel = script.getAttribute('data-saida');
    if (sel) {
      var el = document.querySelector(sel);
      if (el) return el;
    }
    var pre = document.createElement('pre');
    pre.className = 'celeste-saida';
    script.parentNode.insertBefore(pre, script.nextSibling);
    return pre;
  }

  function source(script) {
    var src = script.getAttribute('src');
    if (!src) return Promise.resolve(dedent(script.textContent));
    return fetch(src).then(function (r) {
      if (!r.ok) throw new Error('não consegui ler ' + src + ' (' + r.status + ')');
      return r.text();
    });
  }

  async function runAll() {
    var scripts = document.querySelectorAll('script[type="text/celeste"]');
    for (var i = 0; i < scripts.length; i++) {
      var script = scripts[i], out = target(script);
      out.textContent = '';
      try {
        var result = await run(await source(script));
        out.textContent = result.saida;
        out.classList.toggle('celeste-erro', !result.ok);
        script.dispatchEvent(new CustomEvent('celeste', { detail: result }));
      } catch (e) {
        out.textContent = 'celeste: ' + e.message + '\n';
        out.classList.add('celeste-erro');
      }
    }
  }

  window.Celeste = { run: run, runAll: runAll };
  if (document.readyState === 'loading')
    document.addEventListener('DOMContentLoaded', runAll);
  else
    runAll();
})();
