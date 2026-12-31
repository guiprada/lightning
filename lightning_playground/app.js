// Celeste (Lightning) playground: editor, examples, run. The VM runs in a worker.
(function () {
  const EXAMPLES = JSON.parse(document.getElementById('examples-data').textContent);
  const $ = (s) => document.querySelector(s);
  const ta = $('#code'), hl = $('#hl'), gutter = $('#gutter'), out = $('#out'), status = $('#status');
  // the integer functions as WebAssembly (on unless turned off here)
  const nativo = $('#nativo');
  try { if (localStorage.getItem('celeste-nativo') === '0') nativo.checked = false; } catch (e) {}
  nativo.addEventListener('change', () => { try { localStorage.setItem('celeste-nativo', nativo.checked ? '1' : '0'); } catch (e) {} });
  const sel = $('#examples'), runBtn = $('#run'), stopBtn = $('#stop'), shareBtn = $('#share');
  let errorLine = 0;
  let storeKey = 'celeste-vm-src';

  // ---------- highlighting
  const KW = new Set('var function if else for while return and or xor macro'.split(' '));
  const LIT = new Set(['true', 'false', 'null']);
  const TY = new Set(['Table', 'OptionNew', 'OptionEmpty', 'ListInit']);
  const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const TOK = /(\/\/[^\n]*|\/\*[\s\S]*?(?:\*\/|$))|("(?:\\.|[^"\\\n])*"?|'(?:\\.|[^'\\\n])')|(\b\d[\d_]*(?:\.\d[\d_]*)?\b)|([A-Za-z_]\w*)/g;
  function highlight(src) {
    let html = '', last = 0, m;
    TOK.lastIndex = 0;
    while ((m = TOK.exec(src))) {
      html += esc(src.slice(last, m.index));
      const t = m[0];
      let cls = '';
      if (m[1]) cls = 'c';
      else if (m[2]) cls = 's';
      else if (m[3]) cls = 'n';
      else if (KW.has(t)) cls = 'k';
      else if (LIT.has(t)) cls = 'l';
      else if (TY.has(t) || /^[A-Z]/.test(t)) cls = 't';
      else if (src[TOK.lastIndex] === '(') cls = 'f';
      html += cls ? `<span class="${cls}">${esc(t)}</span>` : esc(t);
      last = TOK.lastIndex;
    }
    html += esc(src.slice(last));
    return html + '\n';
  }
  function refresh() {
    hl.innerHTML = highlight(ta.value);
    const n = ta.value.split('\n').length;
    let g = '';
    for (let i = 1; i <= n; i++) g += i === errorLine ? `<span class="errline">${i}</span>\n` : i + '\n';
    gutter.innerHTML = g;
    syncScroll();
    try { localStorage.setItem(storeKey, ta.value); } catch (e) { /* private mode */ }
  }
  function syncScroll() {
    hl.scrollTop = ta.scrollTop; hl.scrollLeft = ta.scrollLeft;
    gutter.scrollTop = ta.scrollTop;
  }
  ta.addEventListener('input', () => { errorLine = 0; refresh(); });
  ta.addEventListener('scroll', syncScroll);
  ta.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); go('run'); return; }
    if (e.key === 'Tab' && !e.shiftKey) { e.preventDefault(); insert('    '); return; }
    if (e.key === 'Enter' && !e.ctrlKey && !e.metaKey) {
      const before = ta.value.slice(0, ta.selectionStart);
      const line = before.slice(before.lastIndexOf('\n') + 1);
      let indent = line.match(/^\s*/)[0];
      if (/\{\s*$/.test(line)) indent += '    ';
      e.preventDefault();
      insert('\n' + indent);
    }
  });
  function insert(text) {
    // execCommand keeps the browser's undo history; fall back to a direct edit
    if (!document.execCommand || !document.execCommand('insertText', false, text)) {
      const s = ta.selectionStart, en = ta.selectionEnd;
      ta.value = ta.value.slice(0, s) + text + ta.value.slice(en);
      ta.selectionStart = ta.selectionEnd = s + text.length;
      refresh();
    }
  }
  function setCode(src) { ta.value = src; errorLine = 0; refresh(); ta.scrollTop = 0; }
  function gotoLine(n) {
    const lines = ta.value.split('\n');
    let pos = 0;
    for (let i = 0; i < n - 1 && i < lines.length; i++) pos += lines[i].length + 1;
    ta.focus();
    ta.setSelectionRange(pos, pos + (lines[n - 1] || '').length);
    const lh = parseFloat(getComputedStyle(ta).lineHeight) || 20;
    ta.scrollTop = Math.max(0, (n - 4) * lh);
  }

  // ---------- examples
  let group = null;
  EXAMPLES.forEach((ex, i) => {
    if (!group || group.label !== ex.group) { group = document.createElement('optgroup'); group.label = ex.group; sel.appendChild(group); }
    const o = document.createElement('option');
    o.value = i; o.textContent = ex.title + (ex.kind === 'reject' ? '  (erro esperado)' : ex.kind === 'trap' ? '  (para ao rodar)' : '');
    group.appendChild(o);
  });
  sel.addEventListener('change', () => { setCode(EXAMPLES[sel.value].src); clearOut(); });

  // ---------- running
  let worker = null, current = 0, busy = false, t0 = 0, timer = 0, booted = false;
  function newWorker() {
    if (worker) worker.terminate();
    worker = new Worker('worker.js', { type: 'module' });
    worker.onmessage = onMsg;
    worker.onerror = (e) => { append('err', 'erro no worker: ' + (e.message || e) + '\n'); finish(); };
  }
  function clearOut() { out.innerHTML = ''; status.textContent = ''; status.className = ''; }
  function append(kind, text) {
    if (kind === 'err') {
      const re = /position: \((\d+),-?\d+\)/g;
      let html = '', last = 0, m;
      while ((m = re.exec(text))) {
        html += esc(text.slice(last, m.index));
        html += `<a href="#" class="jump" data-line="${m[1]}">linha ${m[1]}</a>`;
        last = re.lastIndex;
        errorLine = +m[1];
      }
      html += esc(text.slice(last));
      const span = document.createElement('span');
      span.className = 'err';
      span.innerHTML = html;
      out.appendChild(span);
      if (errorLine) refresh();
    } else {
      out.appendChild(document.createTextNode(text));
    }
    out.scrollTop = out.scrollHeight;
  }
  out.addEventListener('click', (e) => {
    const a = e.target.closest('a.jump');
    if (a) { e.preventDefault(); gotoLine(+a.dataset.line); }
  });
  function setBusy(b) {
    busy = b;
    runBtn.disabled = b; stopBtn.hidden = !b;
    tourRun.disabled = b; tourStop.hidden = !b;
  }
  function finish() { setBusy(false); clearInterval(timer); }
  let mode = 'run';
  function go(m) {
    if (busy) return;
    mode = m;
    clearOut();
    errorLine = 0; refresh();
    current++;
    setBusy(true);
    t0 = performance.now();
    status.textContent = booted ? 'rodando…' : 'carregando a VM…';
    clearInterval(timer);
    timer = setInterval(() => { status.textContent = (booted ? 'rodando… ' : 'carregando a VM… ') + ((performance.now() - t0) / 1000).toFixed(1) + ' s'; }, 250);
    worker.postMessage({ id: current, src: ta.value, nativo: nativo.checked });
  }
  function onMsg(ev) {
    const d = ev.data;
    if (d.id !== current) return;
    if (d.kind === 'done') {
      booted = true;
      finish();
      const ms = d.ms < 1000 ? Math.round(d.ms) + ' ms' : (d.ms / 1000).toFixed(2) + ' s';
      if (d.ok) {
        if (d.value && d.value !== '(void)') { const r = document.createElement('span'); r.className = 'ret'; r.textContent = '\n→ ' + d.value + '\n'; out.appendChild(r); }
        status.textContent = 'terminou · ' + ms + (d.wasm ? ' · wasm: ' + d.wasm : ''); status.className = 'ok';
      }
      else if (errorLine) { status.textContent = 'não compilou'; status.className = 'bad'; }
      else { status.textContent = 'parou com erro · ' + ms; status.className = 'bad'; }
      return;
    }
    append(d.kind, d.text);
  }
  runBtn.addEventListener('click', () => go('run'));
  function stop() {
    current++; booted = false; newWorker(); finish();
    append('err', '\n[parado]\n'); status.textContent = 'parado'; status.className = 'bad';
  }
  stopBtn.addEventListener('click', stop);

  // ---------- share by link
  const b64e = (s) => {
    const b = new TextEncoder().encode(s);
    let bin = '';
    for (let i = 0; i < b.length; i += 8192) bin += String.fromCharCode.apply(null, b.subarray(i, i + 8192));
    return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  };
  const b64d = (s) => new TextDecoder().decode(Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), (c) => c.charCodeAt(0)));
  shareBtn.addEventListener('click', async () => {
    const url = location.href.split('#')[0] + '#code=' + b64e(ta.value);
    history.replaceState(null, '', url);
    try { await navigator.clipboard.writeText(url); shareBtn.textContent = 'Link copiado'; }
    catch (e) { shareBtn.textContent = 'Link na barra de endereço'; }
    setTimeout(() => { shareBtn.textContent = 'Copiar link'; }, 2000);
  });

  // ---------- tour: lessons on the left, the same editor and output on the right
  const TOUR = JSON.parse(document.getElementById('tour-data').textContent);
  const tourRun = $('#tour-run'), tourStop = $('#tour-stop');
  const tidx = $('#tour-index'), ttext = $('#tour-text'), tpos = $('#tour-pos');
  const editorEl = document.querySelector('.editor'), outputEl = document.querySelector('.output');
  let lesson = 0, playSrc = null;
  {
    let g = null;
    TOUR.forEach((l, i) => {
      if (!g || g.label !== l.group) { g = document.createElement('optgroup'); g.label = l.group; tidx.appendChild(g); }
      const o = document.createElement('option'); o.value = i; o.textContent = (i + 1) + '. ' + l.title; g.appendChild(o);
    });
  }
  const lessonKey = (i) => 'celeste-tour-' + i;
  function showLesson(i) {
    lesson = Math.max(0, Math.min(TOUR.length - 1, i));
    const l = TOUR[lesson];
    ttext.innerHTML = `<p class="grupo">${esc(l.group)}</p><h2>${esc(l.title)}</h2>` + l.html;
    ttext.scrollTop = 0;
    tidx.value = lesson;
    tpos.textContent = (lesson + 1) + ' de ' + TOUR.length;
    $('#tour-prev').disabled = lesson === 0;
    $('#tour-next').disabled = lesson === TOUR.length - 1;
    storeKey = lessonKey(lesson);
    let src = l.code;
    try { src = localStorage.getItem(storeKey) || src; } catch (e) { /* private mode */ }
    setCode(src); clearOut();
    history.replaceState(null, '', location.href.split('#')[0] + '#tour/' + (lesson + 1));
    try { localStorage.setItem('celeste-tour-pos', String(lesson)); } catch (e) { /* private mode */ }
  }
  tidx.addEventListener('change', () => showLesson(+tidx.value));
  $('#tour-prev').addEventListener('click', () => showLesson(lesson - 1));
  $('#tour-next').addEventListener('click', () => showLesson(lesson + 1));
  tourRun.addEventListener('click', () => go('run'));
  tourStop.addEventListener('click', stop);
  $('#tour-reset').addEventListener('click', () => {
    try { localStorage.removeItem(lessonKey(lesson)); } catch (e) { /* private mode */ }
    setCode(TOUR[lesson].code); clearOut();
  });
  document.addEventListener('keydown', (e) => {
    if ($('#tour').hidden || e.target === ta || e.target.tagName === 'SELECT') return;
    if (e.key === 'PageDown') { e.preventDefault(); showLesson(lesson + 1); }
    if (e.key === 'PageUp') { e.preventDefault(); showLesson(lesson - 1); }
  });

  // ---------- tabs
  let tab = 'play';
  function showTab(name) {
    if (name === tab) return;
    if (busy) stop();
    document.querySelectorAll('nav button').forEach((x) => x.classList.toggle('on', x.dataset.tab === name));
    document.querySelectorAll('main > section').forEach((s) => { s.hidden = s.id !== name; });
    if (name === 'tour') {
      if (tab === 'play') playSrc = ta.value;
      const work = document.querySelector('#tour .work');
      work.appendChild(editorEl); work.appendChild(outputEl);
      let pos = 0;
      try { pos = +(localStorage.getItem('celeste-tour-pos') || 0); } catch (e) { /* private mode */ }
      const h = location.hash.match(/^#tour\/(\d+)/);
      if (h) pos = +h[1] - 1;
      showLesson(pos);
    } else if (tab === 'tour') {
      const play = $('#play');
      play.appendChild(editorEl); play.appendChild(outputEl);
      storeKey = 'celeste-vm-src';
      if (playSrc !== null) setCode(playSrc);
      clearOut();
      history.replaceState(null, '', location.href.split('#')[0]);
    }
    tab = name;
    try { localStorage.setItem('celeste-tab', name); } catch (e) { /* private mode */ }
  }
  document.querySelectorAll('nav button').forEach((b) => b.addEventListener('click', () => showTab(b.dataset.tab)));

  // ---------- start: a shared link opens the playground, #tour/N a lesson;
  // otherwise the tab of the last visit, and the tour on the first one
  let start = EXAMPLES[0].src;
  const m = location.hash.match(/^#code=([\w-]+)/);
  if (m) { try { start = b64d(m[1]); } catch (e) { /* bad link */ } }
  else { try { start = localStorage.getItem('celeste-vm-src') || start; } catch (e) { /* private mode */ } }
  setCode(start);
  newWorker();
  $('#reset').addEventListener('click', () => { sel.value = 0; setCode(EXAMPLES[0].src); clearOut(); });
  let first = 'tour';
  try { first = localStorage.getItem('celeste-tab') || 'tour'; } catch (e) { /* private mode */ }
  if (m) first = 'play';
  if (/^#tour/.test(location.hash)) first = 'tour';
  if (first !== 'play') showTab(first);
})();
