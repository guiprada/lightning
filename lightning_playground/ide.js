// The IDE tab: a Smalltalk-style image for Celeste, in the browser.
//
// An image is the program's definitions (each function or global variable is
// one entry, edited on its own) plus the values its global variables hold.
// Every run compiles the definitions, puts the kept values back, runs the
// workspace's code and keeps what the variables hold afterwards (see
// lightning/Compiler/Image.cs). The image is saved in this browser as it
// changes and can be downloaded and opened again as a .json file.
(function () {
  'use strict';
  const $ = (s) => document.querySelector(s);
  const KEY = 'celeste-imagem';
  const FORMAT = 'celeste-imagem';

  const START = {
    formato: FORMAT, versao: 2,
    definicoes: [
      { codigo: '// Cada definição é uma função ou uma variável global.\n// Aceite (Ctrl+S) para guardar a mudança na imagem.\nvar contador = 0' },
      { codigo: 'var visitas = []' },
      { codigo: 'function visita(nome) {\n    contador = contador + 1\n    visitas:push(nome)\n    write_line("Olá, " .. nome .. "! Você é a visita " .. contador)\n}' },
      { codigo: 'function fib(n) {\n    if (n < 2) { return n }\n    return fib(n - 1) + fib(n - 2)\n}' },
      { codigo: '// Uma closure também fica na imagem, com o que ela capturou\nfunction novo_contador() {\n    var n = 0\n    return function() { n = n + 1\n        return n }\n}' },
      { codigo: 'var proximo = novo_contador()' },
    ],
    estado: { nos: [], globais: {}, mostra: {} },
    area: '// A área de trabalho roda sobre a imagem: o que ela muda nas\n// variáveis fica guardado (veja o Estado à esquerda).\nvisita("Ana")\nvisita("Bia")\n\n// Ponha o cursor numa expressão e use Mostrar:\nfib(20)\nproximo()',
  };

  const defsEl = $('#ide-defs'), stateEl = $('#ide-state'), code = $('#ide-code'), snippet = $('#ide-snippet');
  const outEl = $('#ide-out'), msg = $('#ide-msg'), statusEl = $('#ide-status'), nameEl = $('#ide-name');
  const runBtn = $('#ide-run'), printBtn = $('#ide-print'), stopBtn = $('#ide-stop'), acceptBtn = $('#ide-accept');
  const nativo = $('#nativo');

  let image = load();
  let selected = 0;
  let kinds = {}; // name -> 'função' | 'variável', from the last run

  function load() {
    try {
      const saved = JSON.parse(localStorage.getItem(KEY) || 'null');
      if (valid(saved)) { saved.estado = stateOf(saved.estado); saved.versao = 2; return saved; }
    } catch (e) { /* private mode or a bad copy */ }
    return JSON.parse(JSON.stringify(START));
  }
  function valid(im) {
    return im && im.formato === FORMAT && Array.isArray(im.definicoes) &&
      im.definicoes.every((d) => d && typeof d.codigo === 'string');
  }
  // the state as the .NET side writes it (lightning/Compiler/ImageGraph.cs);
  // an image of the first version kept Celeste literals, which start over
  function stateOf(e) {
    if (e && Array.isArray(e.nos) && e.globais && typeof e.globais === 'object')
      return { nos: e.nos, globais: e.globais, mostra: e.mostra && typeof e.mostra === 'object' ? e.mostra : {} };
    return { nos: [], globais: {}, mostra: {} };
  }
  function forget(name) {
    if (!name) return;
    delete image.estado.globais[name];
    delete image.estado.mostra[name];
  }
  function save() {
    image.area = snippet.value;
    try { localStorage.setItem(KEY, JSON.stringify(image)); } catch (e) { /* private mode */ }
  }

  function nameOf(src) {
    const m = src.replace(/\/\/[^\n]*/g, '').match(/^\s*(?:(?:pure\s+)?function\s+([A-Za-z_]\w*)|var\s+([A-Za-z_]\w*))/m);
    return m ? (m[1] || m[2]) : null;
  }
  const definitions = (list) => list.map((d) => d.codigo);
  const esc = (s) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

  // ---------- drawing
  function drawList() {
    defsEl.innerHTML = '';
    image.definicoes.forEach((d, i) => {
      const li = document.createElement('li');
      const n = nameOf(d.codigo);
      li.innerHTML = esc(n || '(sem nome)') + (n && kinds[n] ? `<span class="kind">${kinds[n] === 'função' ? 'fn' : 'var'}</span>` : '');
      li.className = i === selected ? 'on' : '';
      li.title = d.codigo.split('\n').find((l) => l.trim() && !l.trim().startsWith('//')) || '';
      li.addEventListener('click', () => select(i));
      defsEl.appendChild(li);
    });
  }
  // the state, with an inspector: a table or a closure opens to show what
  // it holds (the graph comes from lightning/Compiler/ImageGraph.cs)
  function drawState() {
    stateEl.innerHTML = '';
    const names = Object.keys(image.estado.globais);
    if (!names.length) {
      stateEl.innerHTML = '<dd class="empty">nada guardado ainda</dd>';
      return;
    }
    for (const n of names) {
      const v = image.estado.globais[n];
      const text = image.estado.mostra[n] !== undefined ? image.estado.mostra[n] : short(v);
      stateEl.appendChild(item(n, v, text, []));
    }
  }
  function node(v) { return v && v.r !== undefined ? image.estado.nos[v.r] : null; }
  function short(v) {
    if (!v) return '?';
    if (v.i !== undefined) return v.i;
    if (v.f !== undefined) return /[.eEN]/.test(v.f) ? v.f : v.f + '.0';
    if (v.b !== undefined) return String(v.b);
    if (v.s !== undefined) return JSON.stringify(v.s);
    if (v.n !== undefined) return 'vazio';
    if (v.fn !== undefined) return 'função ' + fnName(v.fn);
    if (v.p !== undefined) return 'função ' + v.p;
    if (v.pt !== undefined) return 'tabela ' + v.pt;
    const k = node(v);
    if (!k) return '?';
    if (k.t) {
      const l = k.t.l.length, m = k.t.m.length;
      return (m === 0 && l > 0 ? `lista com ${l}` : `tabela com ${l + m}`) + (l + m === 1 ? ' item' : ' itens') + (k.t.x ? ', com protótipo' : '');
    }
    if (k.c) return 'closure de ' + fnName(k.c.fn);
    return '?';
  }
  function fnName(key) { return key.startsWith('f:') ? key.slice(2) : 'função anônima'; }
  function item(label, v, text, path) {
    const k = node(v);
    if (!k || (!k.t && !k.c)) {
      const row = document.createElement('div');
      row.className = 'irow';
      row.innerHTML = `<span class="ik">${esc(label)}</span> <span class="iv">${esc(text)}</span>`;
      return row;
    }
    if (path.includes(v.r)) {
      const row = document.createElement('div');
      row.className = 'irow';
      row.innerHTML = `<span class="ik">${esc(label)}</span> <span class="iv muted">↺ a mesma tabela de mais acima</span>`;
      return row;
    }
    const d = document.createElement('details');
    const sum = document.createElement('summary');
    sum.innerHTML = `<span class="ik">${esc(label)}</span> <span class="iv">${esc(text)}</span>`;
    d.appendChild(sum);
    d.addEventListener('toggle', () => {
      if (!d.open || d.dataset.filled) return;
      d.dataset.filled = '1';
      const inner = document.createElement('div');
      inner.className = 'inest';
      const p = path.concat([v.r]);
      const add = (lab, val) => inner.appendChild(item(lab, val, short(val), p));
      if (k.t) {
        k.t.l.forEach((x, i) => add('[' + i + ']', x));
        for (const [kk, vv] of k.t.m) add(short(kk), vv);
        if (k.t.x) add('protótipo', k.t.x);
        if (!k.t.l.length && !k.t.m.length) inner.innerHTML = '<div class="irow muted">vazia</div>';
      } else {
        k.c.u.forEach((u, i) => {
          const cell = image.estado.nos[u];
          add('capturado ' + (i + 1), cell && cell.u ? cell.u : null);
        });
        if (!k.c.u.length) inner.innerHTML = '<div class="irow muted">não captura nada</div>';
      }
      d.appendChild(inner);
    });
    return d;
  }
  function select(i) {
    if (dirty() && !confirm('A definição atual tem mudanças que não foram aceitas. Descartar?')) return;
    selected = Math.max(0, Math.min(i, image.definicoes.length - 1));
    code.value = image.definicoes.length ? image.definicoes[selected].codigo : '';
    showName();
    setMsg('');
    drawList();
  }
  function showName() {
    nameEl.textContent = (nameOf(code.value) || 'Definição') + (dirty() ? ' ·' : '');
  }
  const dirty = () => image.definicoes.length > 0 && code.value !== image.definicoes[selected].codigo;
  function setMsg(text, cls) { msg.textContent = text; msg.className = cls || ''; }
  function setStatus(text, cls) { statusEl.textContent = text; statusEl.className = cls || ''; }

  // ---------- running, in the playground's worker script (a worker of its own)
  let worker = null, nextId = 0, pending = null;
  function newWorker() {
    if (worker) worker.terminate();
    worker = new Worker('worker.js', { type: 'module' });
    worker.onmessage = (ev) => {
      const m = ev.data;
      if (m.kind !== 'imagem' || !pending || m.id !== pending.id) return;
      const p = pending; pending = null; busy(false);
      p.resolve(m.result);
    };
    worker.onerror = (e) => {
      if (pending) { const p = pending; pending = null; busy(false); p.resolve({ ok: false, erro: 'erro no worker: ' + (e.message || e), saida: '', estado: null }); }
    };
  }
  function busy(b) {
    runBtn.disabled = b; printBtn.disabled = b; acceptBtn.disabled = b;
    stopBtn.hidden = !b;
  }
  function run(defs, area) {
    if (pending) return Promise.resolve(null);
    if (!worker) newWorker();
    const id = ++nextId;
    busy(true);
    return new Promise((resolve) => {
      pending = { id, resolve };
      worker.postMessage({ id, nativo: nativo ? nativo.checked : true, imagem: { definicoes: defs, estado: image.estado, codigo: area } });
    });
  }
  function stop() {
    if (!pending) return;
    const p = pending; pending = null; busy(false);
    newWorker();
    p.resolve({ ok: false, parado: true, erro: 'parado', saida: '', estado: null });
  }
  stopBtn.addEventListener('click', stop);

  function keep(r) {
    if (r.estado) image.estado = stateOf(r.estado);
    kinds = {};
    for (const [n, k] of r.nomes || []) kinds[n] = k;
    save(); drawList(); drawState();
  }
  function show(r, value) {
    outEl.innerHTML = '';
    if (r.saida) outEl.appendChild(document.createTextNode(r.saida));
    if (!r.ok) {
      const s = document.createElement('span'); s.className = 'err';
      s.textContent = (r.saida && !r.saida.endsWith('\n') ? '\n' : '') + r.erro;
      outEl.appendChild(s);
    } else if (value && r.valor !== '') {
      const s = document.createElement('span'); s.className = 'ret';
      s.textContent = '→ ' + r.valor;
      outEl.appendChild(s);
    }
    const t = r.ms != null ? `${Math.round(r.ms)} ms` : '';
    setStatus(r.parado ? 'parado' : (r.ok ? 'terminou' : 'erro') + (t ? ' · ' + t : '') + (r.wasm ? ' · wasm: ' + r.wasm : ''), r.ok ? 'ok' : 'bad');
  }

  // Aceitar: the image with this definition changed has to compile and run
  async function accept() {
    if (!image.definicoes.length) return;
    const src = code.value;
    const name = nameOf(src);
    if (!name) { setMsg('comece com function nome(...) ou var nome = ...', 'bad'); return; }
    const other = image.definicoes.findIndex((d, i) => i !== selected && nameOf(d.codigo) === name);
    if (other >= 0) { setMsg(`já existe uma definição ${name}`, 'bad'); return; }
    const trial = image.definicoes.map((d, i) => (i === selected ? { codigo: src } : d));
    // a variable whose definition changed starts over from it (its old
    // value, and the old name's if it was renamed, are dropped)
    const before = image.definicoes[selected].codigo;
    const saved = JSON.parse(JSON.stringify(image.estado));
    if (before !== src && /^\s*var\b/m.test(src.replace(/\/\/[^\n]*/g, ''))) { forget(name); forget(nameOf(before)); }
    setMsg('compilando…');
    const r = await run(definitions(trial), '');
    if (!r) return;
    if (!r.ok) {
      image.estado = saved;
      setMsg('não aceita', 'bad');
      show(r, false);
      return;
    }
    image.definicoes = trial;
    keep(r);
    showName();
    setMsg('aceita', 'ok');
    if (r.saida) show(r, false);
  }
  acceptBtn.addEventListener('click', accept);

  function current() {
    // the selection, or else the line the cursor is on
    const a = snippet.selectionStart, b = snippet.selectionEnd, v = snippet.value;
    if (b > a) return v.slice(a, b);
    const start = v.lastIndexOf('\n', a - 1) + 1;
    let end = v.indexOf('\n', a); if (end < 0) end = v.length;
    return v.slice(start, end);
  }
  async function doRun(print) {
    let area = snippet.value;
    if (print) {
      const expr = current().trim().replace(/;$/, '');
      if (!expr || expr.startsWith('//')) { setStatus('ponha o cursor numa expressão', 'bad'); return; }
      area = /^return\b/.test(expr) ? expr : 'return ' + expr;
    }
    if (dirty()) setMsg('mudança não aceita: rodando a versão guardada', 'bad');
    setStatus('rodando…');
    const r = await run(definitions(image.definicoes), area);
    if (!r) return;
    if (r.ok) keep(r);
    show(r, print || true);
    save();
  }
  runBtn.addEventListener('click', () => doRun(false));
  printBtn.addEventListener('click', () => doRun(true));

  // ---------- editing the list
  $('#ide-new').addEventListener('click', () => {
    if (dirty() && !confirm('A definição atual tem mudanças que não foram aceitas. Descartar?')) return;
    let n = 1;
    const names = new Set(image.definicoes.map((d) => nameOf(d.codigo)));
    while (names.has('nova' + n)) n++;
    image.definicoes.splice(selected + 1, 0, { codigo: `function nova${n}() {\n    return 0\n}` });
    code.value = image.definicoes[selected].codigo; // nothing to discard now
    save();
    select(selected + 1);
    code.focus();
  });
  function move(by) {
    const j = selected + by;
    if (j < 0 || j >= image.definicoes.length || dirty()) return;
    const d = image.definicoes;
    [d[selected], d[j]] = [d[j], d[selected]];
    selected = j;
    save(); drawList();
  }
  $('#ide-up').addEventListener('click', () => move(-1));
  $('#ide-down').addEventListener('click', () => move(1));
  $('#ide-del').addEventListener('click', () => {
    if (!image.definicoes.length) return;
    const n = nameOf(image.definicoes[selected].codigo) || 'esta definição';
    if (!confirm(`Apagar ${n} da imagem?`)) return;
    image.definicoes.splice(selected, 1);
    forget(n);
    if (!image.definicoes.length) image.definicoes.push({ codigo: 'var x = 0' });
    code.value = image.definicoes[Math.min(selected, image.definicoes.length - 1)].codigo;
    save();
    select(selected);
    drawState();
  });

  // ---------- the image as a file
  $('#ide-save').addEventListener('click', () => {
    save();
    const blob = new Blob([JSON.stringify(image, null, 2) + '\n'], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'imagem.celeste.json';
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  });
  const file = $('#ide-file');
  $('#ide-open').addEventListener('click', () => file.click());
  file.addEventListener('change', async () => {
    const f = file.files[0]; file.value = '';
    if (!f) return;
    let im;
    try { im = JSON.parse(await f.text()); } catch (e) { im = null; }
    if (!valid(im)) { setStatus('esse arquivo não é uma imagem Celeste', 'bad'); return; }
    if (!confirm('Trocar a imagem atual pela do arquivo?')) return;
    open(im);
    setStatus('imagem aberta: ' + f.name, 'ok');
  });
  $('#ide-fresh').addEventListener('click', () => {
    if (!confirm('Começar uma imagem nova? A atual se perde, a não ser que você a salve antes.')) return;
    open(JSON.parse(JSON.stringify(START)));
    setStatus('');
  });
  function open(im) {
    image = {
      formato: FORMAT, versao: 2,
      definicoes: im.definicoes.map((d) => ({ codigo: d.codigo })),
      estado: stateOf(im.estado),
      area: typeof im.area === 'string' ? im.area : '',
    };
    if (!image.definicoes.length) image.definicoes.push({ codigo: 'var x = 0' });
    snippet.value = image.area;
    kinds = {};
    selected = 0;
    code.value = image.definicoes[0].codigo;
    outEl.innerHTML = '';
    save(); select(0); drawState();
  }

  // ---------- keys
  function tabKey(e) {
    if (e.key !== 'Tab' || e.shiftKey) return false;
    e.preventDefault();
    const t = e.target, a = t.selectionStart;
    t.setRangeText('    ', a, t.selectionEnd, 'end');
    return true;
  }
  code.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') { e.preventDefault(); accept(); return; }
    tabKey(e);
  });
  code.addEventListener('input', showName);
  snippet.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); doRun(e.shiftKey); return; }
    tabKey(e);
  });
  snippet.addEventListener('input', () => { clearTimeout(snippet.t); snippet.t = setTimeout(save, 400); });

  // ---------- start
  snippet.value = image.area || '';
  code.value = image.definicoes[0].codigo;
  select(0);
  drawState();
  window.celesteIde = { get image() { return image; }, run: doRun, accept, open }; // for tests
})();
