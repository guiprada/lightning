// Confere a aba IDE: carrega a página montada no jsdom, com um Worker de mentira
// que chama o RunImage de verdade, e usa a IDE como uma pessoa usaria.
// Antes: python3 lightning_playground/build.py /tmp/site; precisa do jsdom
// (npm install jsdom) na pasta de onde roda.
import { JSDOM } from 'jsdom';
import fs from 'fs';
import { dotnet } from '/tmp/site/framework/dotnet.js';
const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.withApplicationArguments().create();
let native = null;
setModuleImports('celeste-wasm', {
  load: (b) => { try { native = new WebAssembly.Instance(new WebAssembly.Module(b), {}); return true; } catch (e) { return false; } },
  call0: (n) => native.exports[n](), call1: (n, a) => native.exports[n](a), call2: (n, a, b) => native.exports[n](a, b), call3: (n, a, b, c) => native.exports[n](a, b, c),
});
const P = (await getAssemblyExports(getConfig().mainAssemblyName)).Playground;

const html = fs.readFileSync('/tmp/site/index.html', 'utf8').replace(/<script src="[^"]+"><\/script>/g, '');
const dom = new JSDOM(html, { runScripts: 'outside-only', url: 'https://example.test/celeste/' });
const w = dom.window;
w.confirm = () => true;
class FakeWorker {
  constructor() { this.onmessage = null; }
  postMessage(m) {
    setTimeout(() => {
      if (m.imagem) {
        P.SetNative(m.nativo !== false);
        const t = Date.now();
        const estado = Object.entries(m.imagem.estado || {}).filter(([n, v]) => /^[A-Za-z_]\w*$/.test(n) && typeof v === 'string' && !/[\n\r\t]/.test(v)).map(([n, v]) => n + '\t' + v).join('\n');
        const r = JSON.parse(P.RunImage(m.imagem.definicoes, estado, m.imagem.codigo || ''));
        r.ms = Date.now() - t;
        this.onmessage({ data: { id: m.id, kind: 'imagem', result: r } });
      }
    }, 0);
  }
  terminate() {}
}
w.Worker = FakeWorker;
w.eval(fs.readFileSync('/tmp/site/app.js', 'utf8'));
w.eval(fs.readFileSync('/tmp/site/ide.js', 'utf8'));
const $ = (s) => w.document.querySelector(s);
const tick = () => new Promise((r) => setTimeout(r, 30));
let fails = 0;
const check = (c, what) => { if (!c) { fails++; console.log('FAIL', what); } else console.log('ok  ', what); };
const ide = w.celesteIde;

$('nav button[data-tab="ide"]').click();
check(!$('#ide').hidden, 'a aba IDE abre');
check($('#ide-defs').children.length === 4, 'quatro definições');

await ide.run(false); await tick();
check($('#ide-out').textContent.includes('Olá, Bia! Você é a visita 2'), 'rodar a área de trabalho');
check(ide.image.estado.contador === '2', 'contador guardado = 2: ' + ide.image.estado.contador);
check(ide.image.estado.visitas === '["Ana", "Bia"]', 'lista guardada');

await ide.run(false); await tick();
check(ide.image.estado.contador === '4', 'segunda rodada continua do estado: ' + ide.image.estado.contador);

// Mostrar on the last line: fib(20)
const sn = $('#ide-snippet');
sn.selectionStart = sn.selectionEnd = sn.value.length;
await ide.run(true); await tick();
check($('#ide-out').textContent.includes('→ 6765'), 'Mostrar fib(20) → 6765: ' + $('#ide-out').textContent);
check(/wasm: fib/.test($('#ide-status').textContent), 'fib roda como wasm: ' + $('#ide-status').textContent);
check(ide.image.estado.contador === '4', 'Mostrar não roda a área toda');

// edit a definition: select visita, change it, accept
$('#ide-defs').children[2].click();
const code = $('#ide-code');
code.value = code.value.replace('Olá', 'Oi');
await ide.accept(); await tick();
check($('#ide-msg').textContent === 'aceita', 'aceitar a mudança');
check(ide.image.estado.contador === '4', 'aceitar mantém o estado');
sn.value = 'visita("Caio")';
await ide.run(false); await tick();
check($('#ide-out').textContent.includes('Oi, Caio! Você é a visita 5'), 'a nova versão roda com o estado: ' + $('#ide-out').textContent);

// a broken definition is refused and the image keeps the old one
code.value = 'function visita(nome) { return nome + }';
await ide.accept(); await tick();
check($('#ide-msg').textContent === 'não aceita', 'definição com erro não é aceita');
check(ide.image.definicoes[2].codigo.includes('Oi'), 'a imagem fica com a versão boa');

// duplicate name
code.value = 'var contador = 7';
await ide.accept(); await tick();
check(/já existe/.test($('#ide-msg').textContent), 'nome repetido é recusado');
code.value = ide.image.definicoes[2].codigo;

// workspace error with the line relative to the workspace
sn.value = 'var a = 1\nreturn nao_existe';
await ide.run(false); await tick();
check(/linha 2/.test($('#ide-out').textContent), 'erro aponta a linha da área de trabalho: ' + $('#ide-out').textContent);

// new definition
$('#ide-new').click();
check(ide.image.definicoes.length === 5, 'nova definição');
code.value = 'var agenda = [:]';
await ide.accept(); await tick();
sn.value = 'agenda["ana"] = "11 9999-0000"\nagenda["bia"] = 3.5';
await ide.run(false); await tick();
check(ide.image.estado.agenda && ide.image.estado.agenda.includes('"ana": "11 9999-0000"'), 'tabela guardada: ' + ide.image.estado.agenda);

// saved in localStorage and reloaded into a fresh page
const saved = JSON.parse(w.localStorage.getItem('celeste-imagem'));
check(saved.definicoes.length === 5 && saved.estado.contador === '5', 'imagem salva no navegador');

// open an image from an object, as a file would
ide.open({ formato: 'celeste-imagem', versao: 1, definicoes: [{ codigo: 'var n = 0' }, { codigo: 'function mais() { n = n + 1\n return n }' }], estado: { n: '41' }, area: 'return mais()' });
await tick();
sn.selectionStart = sn.selectionEnd = 0;
await ide.run(false); await tick();
check($('#ide-out').textContent.includes('→ 42'), 'imagem aberta continua de onde parou: ' + $('#ide-out').textContent);

// a kept value that no longer fits (the variable became a function) is dropped quietly
ide.open({ formato: 'celeste-imagem', versao: 1, definicoes: [{ codigo: 'function n() { return 1 }' }], estado: { n: '41' }, area: 'return n()' });
await ide.run(false); await tick();
check($('#ide-out').textContent.includes('→ 1'), 'estado velho de uma função é ignorado');

ide.open({ formato: 'celeste-imagem', versao: 1, definicoes: [{ codigo: 'var t = ""' }], estado: {}, area: 't = "a\\"b\\\\c\\nd\\té"' });
await ide.run(false); await tick();
ide.open({ formato: 'celeste-imagem', versao: 1, definicoes: [{ codigo: 'var t = ""' }], estado: ide.image.estado, area: 'return t' });
await ide.run(false); await tick();
check($('#ide-out').textContent === '→ a"b\\c\nd\té', 'texto com aspas, barra e quebra de linha vai e volta: ' + JSON.stringify($('#ide-out').textContent));

console.log(fails ? fails + ' FALHAS' : 'tudo certo');
process.exit(fails ? 1 : 0);
