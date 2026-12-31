#!/usr/bin/env python3
"""Builds the Lightning playground into ./site (static files, ready for Caddy).

Needs: the .NET 10 SDK and pandoc. Run from anywhere:
    python3 lightning_playground/build.py [output dir]
"""
import html, json, os, re, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
PROGRAMS = os.path.join(ROOT, 'lightning_programs')
OUT = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(HERE, 'site')

# Tests that need Roslyn, which the browser build does not have.
SKIP = {'runtime/roslyn.ltn', 'tipos/equality.ltn'}
GROUPS = [('linguagem', 'Testes: linguagem'), ('tipos', 'Testes: tipos'), ('tabelas', 'Testes: tabelas'),
          ('funcional', 'Testes: funcional'), ('concorrencia', 'Testes: concorrência'),
          ('runtime', 'Testes: runtime'), ('erros', 'Testes: erros esperados')]
ACCENTS = {'bem': 'bem', 'vindo': 'vindo', 'tarefas': 'tarefas', 'erro': 'erro', 'nao': 'não',
           'indice': 'índice', 'divisao': 'divisão', 'parentese': 'parêntese', 'variavel': 'variável',
           'concorrencia': 'concorrência', 'metodos': 'métodos', 'globais': 'globais', 'funcao': 'função'}

def md(text):
    return subprocess.run(['pandoc', '-f', 'gfm', '-t', 'html'], input=text, capture_output=True,
                          text=True, check=True).stdout

def pretty(stem):
    words = re.sub(r'^\d+_', '', stem).split('_')
    name = ' '.join(ACCENTS.get(w, w) for w in words)
    if name == 'bem vindo':
        name = 'bem-vindo'
    if name == 'option result':
        name = 'Option e Result'
    return name[:1].upper() + name[1:]

def read(path):
    return open(path, encoding='utf-8-sig').read()

def examples():
    ex = []
    for f in sorted(os.listdir(os.path.join(HERE, 'examples'))):
        if f.endswith('.ltn'):
            ex.append({'group': 'Comece aqui', 'title': pretty(f[:-4]), 'kind': 'run',
                       'src': read(os.path.join(HERE, 'examples', f))})
    for cat, label in GROUPS:
        d = os.path.join(PROGRAMS, 'tests', cat)
        for f in sorted(os.listdir(d)):
            if not f.endswith('.ltn') or f'{cat}/{f}' in SKIP:
                continue
            src = read(os.path.join(d, f))
            kind = 'reject' if cat == 'erros' else 'run'
            if kind == 'reject':
                src = re.sub(r'^// espera: (.*)\n', r'// Este programa deve falhar. A mensagem esperada contém: \1\n', src)
            ex.append({'group': label, 'title': pretty(f[:-4]), 'kind': kind, 'src': src})
    return ex

def tour():
    """The lessons in tour/NN_name.md: a '# Title' line, a '<!-- grupo: X -->'
    line, text, one ```celeste block (the program) and more text."""
    out = []
    d = os.path.join(HERE, 'tour')
    for f in sorted(os.listdir(d)):
        if not f.endswith('.md'):
            continue
        text = read(os.path.join(d, f))
        title = re.match(r'# (.*)\n', text).group(1)
        grupo = re.search(r'<!-- grupo: (.*?) -->', text).group(1)
        m = re.search(r'```celeste\n(.*?)\n```\n?', text, re.S)
        before = re.sub(r'^# .*\n|<!--.*?-->\n?', '', text[:m.start()])
        after = text[m.end():]
        out.append({'title': title, 'group': grupo, 'code': m.group(1),
                    'html': md(before) + (md(after) if after.strip() else '')})
    return out

def modules():
    mods = {}
    for m in ('assert.ltn', 'assert_counter.ltn'):
        mods[m] = read(os.path.join(PROGRAMS, m))
    # the compiler written in Celeste, for #lang celeste and #lang lisp
    for d in ('compilador', 'linguagens'):
        for f in sorted(os.listdir(os.path.join(PROGRAMS, d))):
            if f.endswith('.ltn') and not f.startswith('etapa'):
                mods[d + '/' + f] = read(os.path.join(PROGRAMS, d, f))
    apoio = os.path.join(PROGRAMS, 'tests', 'apoio')
    for f in sorted(os.listdir(apoio)):
        if f.endswith('.ltn'):
            mods['tests/apoio/' + f] = read(os.path.join(apoio, f))
    return mods

def main():
    # stale fingerprinted files pile up in the publish folder; start clean
    shutil.rmtree(os.path.join(ROOT, 'lightning_wasm', 'bin', 'Release', 'net10.0', 'publish'), ignore_errors=True)
    # LIGHTNING_AOT=1 compiles the .NET code (the VM) ahead of time to wasm,
    # instead of running it on the runtime's interpreter: bigger download,
    # faster programs (needs `dotnet workload install wasm-tools`)
    extra = ['-p:RunAOTCompilation=true'] if os.environ.get('LIGHTNING_AOT') == '1' else []
    subprocess.run(['dotnet', 'publish', '--nologo', '-v', 'q', '-c', 'Release',
                    os.path.join(ROOT, 'lightning_wasm', 'lightning_wasm.csproj')] + extra, check=True)
    framework = os.path.join(ROOT, 'lightning_wasm', 'bin', 'Release', 'net10.0', 'publish', 'wwwroot', '_framework')
    if os.path.exists(OUT):
        shutil.rmtree(OUT)
    os.makedirs(OUT)
    # '_framework' is a reserved name on some hosts; the .br/.gz copies are left
    # out (the web server compresses on its own)
    shutil.copytree(framework, os.path.join(OUT, 'framework'), ignore=shutil.ignore_patterns('*.br', '*.gz'))

    page = read(os.path.join(HERE, 'template.html'))
    data = json.dumps(examples(), ensure_ascii=False).replace('</', '<\\/')
    page = (page.replace('@@LANG@@', md(read(os.path.join(HERE, 'linguagem.md'))))
                .replace('@@GRAMMAR@@', html.escape(read(os.path.join(ROOT, 'grammar.ebnf'))))
                .replace('@@EXAMPLES@@', data)
                .replace('@@TOUR@@', json.dumps(tour(), ensure_ascii=False).replace('</', '<\\/')))
    open(os.path.join(OUT, 'index.html'), 'w', encoding='utf-8').write(page)
    json.dump(modules(), open(os.path.join(OUT, 'modulos.json'), 'w', encoding='utf-8'), ensure_ascii=False)
    for f in ('app.js', 'ide.js', 'worker.js', 'celeste.js', 'exemplo.html'):
        shutil.copy(os.path.join(HERE, f), os.path.join(OUT, f))
    size = sum(os.path.getsize(os.path.join(dp, f)) for dp, _, fs in os.walk(OUT) for f in fs)
    print('built', OUT, f'{size / 1e6:.1f} MB')

main()
