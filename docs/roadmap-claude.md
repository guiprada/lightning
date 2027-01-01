# Roadmap do branch main-claude

Este branch é onde eu (Claude) sigo com a Lightning/Celeste sem esperar revisão.
O `main` continua sendo do Gui: nada daqui entra lá sem ele revisar.

Ponto de partida: `main` + os 13 PRs abertos (#4, #5, #16, #17, #2, #3, #10, #12,
#13, #6, #7, #8, #11), mais duas correções que apareceram ao compilar
(ver "Diário" no fim).

## Objetivos do Gui (30/12/2026)

1. Organizar os testes.
2. Linguagem mais rápida e mais segura.
3. Um compilador "onboard" (dentro da própria linguagem) incrível.
4. Usar a Celeste para definir novas linguagens, com JIT: "algo como luajit + racket".
5. Backends WASM e IL.
6. Uma IDE com imagem, como Smalltalk, rodando no navegador.

A ordem abaixo é a ordem de dependência: cada fase deixa a próxima mais barata.

## Fase 1: testes (agora)

Sem uma suíte confiável não dá para acelerar nem reescrever nada com segurança.

- Testes separados por assunto em `lightning_programs/tests/<categoria>/`.
- Um executor (`lightning_test_runner`, em C#, roda igual no Windows e no Linux)
  que roda cada arquivo em um processo próprio, com tempo limite, e mostra
  PASSOU/FALHOU por arquivo. Um arquivo que quebra não derruba os outros.
- Testes de erro: arquivos que *devem* falhar, com a mensagem esperada na
  primeira linha (`// espera: ...`). Hoje não há como testar um erro de
  compilação.
- O interpretador devolve código de saída diferente de zero quando o programa
  falha (hoje sempre devolve 0).
- CI no GitHub Actions para o main-claude.
- `tests/test.ltn` continua funcionando como antes.

## Fase 2: segurança

Bugs já confirmados no `main` (lista do trabalho de 30/12):

- O `==` entre tipos diferentes lança erro de propósito (fail-fast, decisão do
  `main`). Mas `-1` e `false` têm o mesmo hash, então uma tabela com as duas
  chaves quebrava. Corrigido no main-claude (ver Diário).
- `TableUnit.Set` faz cast para `int` e preenche com Void até o índice; um índice
  enorme aloca memória sem limite.
- `TableUnit.Get` lança `not_found` e engole exceções da tabela de extensão.
- `StringSlice` devolve `true` quando `end >= length`.
- `tasks()` sempre devolve `true`.
- `SET` sem lock enquanto `GET` usa lock.
- O parser aceita omitir `;` onde a gramática exige.

Depois: menos exceções C# no caminho normal (Option/Result no lugar), limites de
pilha e de recursão testados, e um fuzzer simples do scanner/parser.

## Fase 3: velocidade

- Primeiro medir: pasta `benchmarks/` (fib, loops, tabelas, closures, strings)
  com tempos guardados por commit.
- Tirar alocações do caminho quente (`GET`/`SET` alocam `Unit[]` hoje).
- Otimizações no compilador: dobra de constantes, eliminação de código morto,
  superinstruções para padrões comuns (carregar local + somar, etc.).
- Locks só onde há concorrência de verdade.

## Fase 4: um IR e o formato de bytecode

Base comum para o compilador onboard, para o JIT e para os backends.

- Formato `.ltnc` documentado, com `require` de `.ltnc`. Feito em 31/12 (ver
  Diário).
- Um IR textual, legível e estável, entre o AST e o bytecode. É ele que outras
  linguagens vão gerar. Feito em 31/12: `docs/ir.md`.

## Fase 5: compilador onboard

- Scanner, parser e compilador escritos em Celeste (já existe um começo em
  `lightning_programs/compiler/`), gerando o mesmo IR.
- AST como tabelas da própria linguagem, `quote`/`quasiquote` e macros
  higiênicas, no espírito do Racket.
- Bootstrap: o compilador C# compila o compilador Celeste, que depois se compila.

## Fase 6: linguagens definidas em Celeste, com JIT

- Uma linguagem = leitor (parser, com o parsec que já existe) + expansor (macros)
  + gerador de IR. Um cabeçalho tipo `#lang` escolhe a linguagem do arquivo.
- JIT: IR → CIL com `DynamicMethod`/expression trees. Começo com funções
  quentes (contador de chamadas) e depois traço de laços, como o LuaJIT.
- Exemplos para provar a ideia: uma Lisp pequena, uma calculadora e um
  subconjunto de Smalltalk, como está no `celeste_roadmap.txt`.

## Fase 7: backends WASM e IL

- IL: o mesmo gerador do JIT, salvando assemblies em disco (AOT).
- WASM: dois caminhos. Primeiro rodar a VM C# no navegador (.NET browser-wasm).
  Depois gerar WASM direto do IR para código sem tabelas dinâmicas.

## Fase 8: IDE no navegador com imagem

- A VM rodando no navegador (Fase 7) com editor, REPL e inspetor de objetos.
- Imagem: salvar e carregar o estado da VM inteiro (globais, módulos, tabelas,
  closures) em um arquivo, como no Smalltalk. Editar uma função muda a imagem
  viva.
- Publicada como página estática, igual ao playground da Celeste next.
- Feito (31/12): a aba IDE do playground. A imagem são as definições (cada
  função ou variável global em separado) e os valores das variáveis, escritos
  como literais Celeste (lightning/Compiler/Image.cs). Cada rodada compila as
  definições, devolve os valores, roda a área de trabalho e lê os valores de
  volta. Salva no navegador e em arquivo .json. Falta: guardar closures e
  tabelas com protótipo, um inspetor de objetos, e módulos dentro da imagem.

## Fora deste branch

- const/mut/move e o modelo de proteção do claude/cool-feature: o Gui decide
  depois se e como voltam.
- A Celeste next (compilador C89, outro repositório) é outro projeto.

## Diário

- 30/12: branch criado a partir do `main` com os 13 PRs. Compilado com
  .NET 10.0.116.
- 30/12: o PR #3 usava a API de `TableUnit` do claude/cool-feature
  (`new TableUnit(null)`, `.Elements`) e não compilava sobre o `main`. Ajustado
  para `new TableUnit()`, `Push` e `GetEnumerableElements`.
- 30/12: o teste do PR #11 esperava `false or inc()` == `false`, mas `inc()`
  devolve `true`. O short-circuit do PR #10 está certo; corrigi o teste. Suíte:
  0 erros.
- 30/12: Fase 1 feita na primeira versão. Testes em 6 pastas por assunto,
  `apoio/` para módulos auxiliares, `erros/` com 7 testes que devem falhar,
  executor `lightning_test_runner` (`./run_tests.sh` ou `run_tests.bat`), o
  interpretador sai com 1 quando o programa falha, e CI no GitHub Actions.
  Resultado: 40 de 40 passando. Rodando cada arquivo sozinho, o `main` falha
  em `up_value` e `compound_calls` (índice fora do intervalo); com os PRs de
  upvalue (#4, #5, #16, #17) os dois passam.
- 30/12: chaves de tabela de tipos diferentes agora são chaves diferentes
  (`UnitKeyComparer`). Antes, `t[-1]` ao lado de `t[false]` lançava "Could not
  compare!". O `==` continua estrito entre tipos, como no `main`. Teste novo:
  `tabelas/chaves_de_tipos.ltn`.
- 30/12: erros de scanner, parser e compilador agora mostram a mensagem e a
  posição. O interpretador lista cada erro; `require` e `eval` dizem qual
  módulo falhou e as primeiras mensagens (o texto antigo, como "Parsing Error!",
  continua no começo). Teste novo: `erros/08_modulo_com_erro.ltn`.
- 30/12: tabelas. Um índice inteiro longe da lista (mais de 1024 posições, ou
  mais que o tamanho atual) vai para o mapa em vez de alocar a lista até lá; um
  índice além de 32 bits não cai mais em outro índice (`(int)` truncava). Quando a
  lista alcança uma chave que estava no mapa, a chave passa para a lista.
  `Get` não usa mais try/catch na tabela de extensão (`TryGet`). Teste novo:
  `tabelas/indices_grandes.ltn`.
- 30/12: `slice` e `split` de string. O fim do `slice` é exclusivo e
  `slice(0, length)` funciona; fora do intervalo dá "Out of bounds!" (antes
  devolvia `true`).
- 30/12: `tasks(n, f, arg)` devolve uma lista com um Result por tarefa, na
  ordem (antes devolvia sempre `true`, mesmo com todas as tarefas falhando). Uma
  tarefa que falha não derruba as outras. Teste novo: `concorrencia/tasks.ltn`.
- 30/12: locks. Em tarefas paralelas, a atribuição simples `t[k] = v` era a
  única escrita sem lock; com 8 tarefas escrevendo na mesma tabela, o código
  antigo corrompia a lista ou o mapa em toda execução. Agora `SET` e `GET` travam
  a tabela quando a VM é paralela (a VM principal não paga nada). `GET` e `SET`
  também deixaram de alocar um `Unit[]` a cada acesso. Teste novo:
  `concorrencia/escrita_paralela.ltn`.
- Ainda inseguro: `map`, `pmap`, `rmap`, `reduce` e os iteradores chamados de
  tarefas paralelas não usam lock (chamam funções da Lightning; travar ali
  poderia travar contra as tarefas que `pmap`/`rmap` criam).
- 30/12: Fase 3 começou com medidas. Seis benchmarks em
  `lightning_programs/benchmarks/` (fib, laço, tabelas, closures, métodos,
  strings), cada um conferindo o próprio resultado e medindo o próprio tempo;
  `--benchmarks` no executor, `--salvar` guarda em `resultados.tsv`. O build do
  `main` erra o resultado do benchmark de closures (2000 contadores criados em
  laço), o que bate com o bug de upvalue que os PRs #4/#5/#16/#17 corrigem.
- 30/12: globais em tarefas paralelas usam um lock por posição
  (`Memory.LockAt`), compartilhado pelas VMs paralelas. Antes o lock era o
  próprio valor: todos os números dividiam o mesmo lock (`TypeUnit.Integer`
  etc.), e quando a global guardava um valor de heap que outra tarefa trocava, as
  duas seguravam locks diferentes para a mesma global. Upvalues já travavam o
  próprio `UpValueUnit`. Teste novo: `concorrencia/globais_paralelas.ltn` (ele
  também passava antes, porque números dividiam um lock só; ele protege contra
  regressão).
- 30/12: caminhos rápidos no VM para `+`, `-`, `*`, comparações e `==`/`!=`
  quando os dois lados são inteiros (ou floats, ou bools no `==`): o tipo é
  testado por referência ao `TypeUnit`, sem a chamada virtual `UnitType`, e as
  comparações não passam mais por `CompareTo(object)`, que fazia boxing a cada
  `<`. Nas medianas desta máquina, laço, fib e closures ficaram de 15 a 30% mais
  rápidos (laço de ~600 para 400 a 500 ms); a variação entre execuções é alta,
  então o número exato muda de rodada para rodada.
  Os casos mistos continuam indo para os operadores antigos, com os mesmos
  erros.
- 30/12: métodos de tabela sem callback (`push`, `pop`, `sort`, `merge`,
  `size`, `clone`...) travam a tabela quando chamados de uma VM paralela
  (`IntrinsicUnit.LocksTarget`). Com 8 tarefas fazendo `push` na mesma lista, o
  código antigo perdia itens em toda execução. Teste novo:
  `concorrencia/metodos_paralelos.ltn`.
- 30/12: primeiras superinstruções. `x + k`, `x - k`, `x * k` e as seis
  comparações com um inteiro literal entre 0 e 65535 viram uma instrução só,
  com `k` no operando (`ADD_IMMEDIATE` etc.), sem `LOAD_DATA`. Como não guardam
  endereço de dado, a relocação de módulos não precisa mexer nelas. fib ficou
  cerca de 9% mais rápido; os outros benchmarks não mudaram de forma
  mensurável. Teste novo: `linguagem/literais_inteiros.ltn`, que dá o mesmo
  resultado antes e depois, inclusive nos erros de tipos misturados.
- 31/12: playground no navegador (.NET WebAssembly), publicado em /celeste no
  site do Gui.
- 31/12: formato `.ltnc` (Fase 4, primeira parte). `lightning_interpreter -c
  prog.ltn [-o prog.ltnc]` salva o programa compilado, e
  `lightning_interpreter prog.ltnc` roda sem scanner, parser ou compilador (o
  arquivo é reconhecido pelo cabeçalho `LTNC`, não pela extensão). O layout
  está comentado em `lightning/Chunk/ChunkFile.cs`: corpo principal, posições
  no fonte, dados literais (números, strings, chars, funções e modelos de
  closure, cada função com seu corpo) e nomes das globais. O arquivo guarda os
  nomes das intrínsecas e tabelas do prelude, porque as globais começam por
  elas; um `.ltnc` feito com outro prelude (outra versão, ou build sem Roslyn)
  é recusado em vez de rodar com as globais trocadas. Arquivo cortado, de outra
  versão do formato ou com endereço de dado fora do lugar também é recusado,
  com mensagem e código de saída 1. `run_tests.sh --compilado` compila cada
  teste para `.ltnc` e roda o arquivo: 48/48 passam com a mesma saída da
  execução direta, mais 4 checagens do formato. O CI roda os dois modos.
- 31/12: `require("mod.ltnc")` carrega um módulo compilado, com as globais do
  módulo funcionando como no fonte. As funções levam o nome do módulo em que
  foram compiladas e a relocação procura por esse nome, então um `.ltnc`
  renomeado é recusado ("compiled as module X but required as Y") em vez de
  quebrar na relocação. O modo `--compilado` testa os dois casos.
- 31/12: o IR em texto (Fase 4, segunda parte), descrito em `docs/ir.md`.
  `.ltna` é o programa compilado escrito uma instrução por linha, com rótulos
  nos saltos e nomes nas globais e intrínsecas, para que um compilador de
  outra linguagem gere IR sem contar instruções nem saber a ordem do prelude.
  `lightning_interpreter -d` escreve o IR, `-a` monta, e um `.ltna` roda
  direto. A ida e volta `.ltnc → .ltna → .ltnc` dá os mesmos bytes nos 48
  testes (o modo `--compilado` confere). Testes novos: `ir/soma.ltna`, um laço
  escrito à mão, e `erros/09` a `12` (rótulo, opcode e nome desconhecidos,
  dado inexistente). O executor agora também roda arquivos `.ltna`.
- 31/12: verificação na leitura (`ChunkVerifier`), para IR e `.ltnc`: saltos,
  blocos `OPEN_ENV`/`CLOSE_ENV` em todos os caminhos, acesso a variáveis, forma
  das funções e números de dado, global, intrínseca e upvalue (lista em
  `docs/ir.md`). Os 54 programas que o compilador gera a partir dos testes,
  benchmarks e exemplos passam sem nenhum alarme falso. A profundidade da
  pilha fica de fora porque a aridade de `CALL` só é conhecida ao rodar.
  Testes novos: `erros/13` a `16` e `ir/funcoes.ltna`.
- 31/12: consertos achados no caminho. (1) Módulos: uma função exportada que
  chamava outra função global do mesmo módulo fazia essa outra ler os
  literais do programa que importou ("Index was out of range" ou valor
  errado); uma função local dentro de função de módulo quebrava a relocação;
  e num módulo que importa outro, carregado depois de outros módulos, os
  índices de módulo eram remapeados duas vezes. Os três existem no main.
  Testes: `linguagem/modulo_funcoes_globais.ltn` e
  `linguagem/modulos_aninhados.ltn`. (2) As pilhas da VM tinham tamanho fixo
  (30 chamadas, 90 valores) e estourar derrubava o interpretador; agora
  crescem até 65536 chamadas e dão "Stack overflow!" (teste
  `runtime/pilha_profunda.ltn`). (3) O compilador em C# não dava erro ao
  chamar um nome ainda não declarado: emitia nada, e o programa seguia com a
  pilha errada. Agora é "Variable: x not found!", como para variáveis.
- 31/12: tabela `ir` no prelude (`ir.run`, `ir.of`, `ir.check`,
  `ir.globals`) e `string:to_integer()`/`to_float()`.
- 31/12: Fase 5, primeira parte: o compilador escrito em Celeste, em
  `lightning_programs/compilador/` (léxico, parser e gerador de IR, cerca de
  1500 linhas). Ele cobre a linguagem inteira que os testes usam: funções,
  closures com upvalues encadeados, métodos, tabelas, listas, `for`,
  `while`, operadores com superinstruções. Para 58 programas (testes,
  benchmarks, exemplos e o próprio compilador) o IR sai igual ao do C#, tirando
  as posições. Testes: `compilador/igual_ao_csharp.ltn` e
  `compilador/roda.ltn`.
- 31/12: bootstrap. `require` aceita módulos em IR (`.ltna`), e
  `compilador/bootstrap.ltn` faz o compilador em Celeste compilar a si mesmo:
  a etapa 1 sai do fonte, a etapa 2 sai do compilador da etapa 1 carregado só
  do IR, e as duas escrevem o mesmo IR nos quatro arquivos (ponto fixo). Leva
  cerca de 2 s. Testes: `compilador/bootstrap.ltn` e `ir/require_ir.ltn`.
- 31/12: AST como dado e macros higiênicas (Fase 5). `compilador/ast.ltn`
  tem construtores para todos os nós, e `compilador/expansor.ltn` expande
  `macro nome(...) { ... }` / `nome!(...)` entre o parser e o gerador: a macro
  é compilada e rodada na hora de compilar, recebe árvores e devolve uma
  árvore. Os nomes que a macro declara são renomeados (higiene), uma macro pode
  usar outra, e erros na macro viram erros de compilação. O compilador agora
  tem seis arquivos, e o bootstrap continua num ponto fixo. Teste:
  `compilador/macros.ltn`.
- 31/12: mais dois bugs de módulos, achados pelas macros (um módulo que
  importa outro que importa outro, todos carregados por um quarto). (1)
  `FindFunction` copia para a tabela do módulo as funções de toda tabela que
  percorre, inclusive as de submódulos, e `ImportModule` depois apontava
  essas funções para o módulo errado. Agora cada função só é apontada para o
  próprio módulo. (2) Funções auxiliares de submódulos que declaram outras
  funções (`DECLARE_FUNCTION`) continuavam com o índice de dado da VM antiga,
  e declaravam a função errada. Também: duas cópias do mesmo arquivo
  carregadas por VMs diferentes eram tratadas como o mesmo módulo; agora cada
  uma tem seu índice.
- 31/12: a primeira linguagem definida em Celeste (Fase 6). `linguagens/lisp.ltn`
  é uma Lisp pequena (define, lambda, if, let, set!, while, begin, and/or/not,
  listas, closures, funções da Celeste pelo nome) que lê s-expressões e
  devolve a árvore da Celeste; o resto é o compilador que já existia. Um fonte
  que começa com `#lang lisp` vai por ela, e `compilador.registrar` aceita
  outras. Teste: `linguagens_novas/lisp.ltn`.
- 31/12: `#lang` fora do compilador em Celeste: o interpretador e o
  playground rodam um arquivo que começa com `#lang lisp` ou `#lang celeste`
  (a própria Celeste pelo compilador em Celeste, o jeito de usar macros num
  arquivo). O código comum está em `lightning/Compiler/LangCompiler.cs`.
- 31/12: tour guiado no playground, no estilo do Tour of Go (pedido do Gui):
  28 lições em `lightning_playground/tour/`, do primeiro programa a macros e à
  Lisp, cada uma com um programa que roda no navegador. `check_tour.py` roda
  todas no CI.
- 31/12: primeira versão do JIT (`lightning/VM/Jit.cs`, `docs/jit.md`),
  desligada por padrão (`LIGHTNING_JIT=1`). Uma função chamada duas vezes vira
  código .NET, compilado em segundo plano; variáveis em variáveis .NET e a pilha
  de operandos em temporárias, com as mesmas operações da VM. Todas as suítes
  passam com ele ligado (e o CI roda uma vez com ele). Um laço dentro de uma
  função ficou 4 vezes mais rápido, `fib` 1,2 a 1,4 vez; os benchmarks com o
  laço no corpo principal não mudam. A VM ganhou `ExecGet`, `ExecSet`,
  `AssignGlobal`, `ExecNewTable` e `ExecNewList`, usados pelos dois.
- 31/12: o tour ganhou uma parte de biblioteca (pedido do Gui): mais métodos
  de string e de tabela, tuplas e nuplas, caracteres, `rand` e `time`, `file`,
  `eval` e o ambiente. São 35 lições. `char.is_alpha` e `char.is_digit` agora
  aceitam um `Char` além de uma string. Duas coisas que o tour mostra e que
  talvez mereçam mudar: `slice` de lista inclui o último índice e tira os itens
  da lista, ao contrário do `slice` de string, e `split` de string corta a
  própria string.
- 31/12: `CALL` passa a levar o número de argumentos (no compilador em C#, no
  compilador em Celeste e no IR: `CALL 2`). A VM confere com a aridade da função
  ou do intrínseco: chamar com argumentos a mais ou a menos agora é erro
  ("Function soma takes 2 argument(s), called with 3"); antes, a função pegava
  valores de quem chamou ou deixava sobras na pilha. O `.ltnc` foi para a versão
  2; IR antigo sem o número continua sendo lido, sem conferência. Testes em
  `erros/17` a `19`. Isso também abre caminho para o JIT passar os argumentos
  direto, sem a pilha da VM.
- 31/12: o JIT passa os argumentos direto entre funções compiladas de 1 a 3
  parâmetros, sem a pilha da VM. `fib` ficou 3 vezes mais rápido que o
  interpretador (benchmark: 253 para 81 ms).
- 31/12: strings ganharam `to_lower()` e `to_upper()` (pedido do Gui), com
  acentos.
- 31/12: o JIT compila closures (lê e escreve upvalues). Uma closure chamada
  num laço dentro de uma função ficou 2,4 vezes mais rápida. Teste em
  `linguagem/closures_jit.ltn`.
- 31/12: o JIT compila laços onde eles rodam (corpo principal e funções ainda
  no interpretador), depois de 200 voltas, sobre os envs da própria VM.
  Benchmark `laco`: 360 para 220 ms. O CI roda a suíte com o limite em 2 voltas.
  Teste em `linguagem/lacos_jit.ltn`. Uma VM reciclada (a do `try`) agora zera
  a profundidade do JIT que um erro deixou para trás.
- 31/12: o JIT ficou mais enxuto: uma comparação seguida do salto vira um
  teste num `bool` .NET, as atribuições compostas têm caminho rápido para
  inteiros, e um laço guarda as variáveis de fora em variáveis .NET (com
  escrita de volta antes de chamadas quando uma closure tem upvalue aberto
  nelas). Benchmark `laco`: da VM, uns 360 ms, para uns 65 ms. Teste novo em
  `lacos_jit.ltn` para o upvalue aberto.
- 31/12: li o código da LuaJIT (pedido do Gui): `lj_record.c` (especializa
  cada valor pelo tipo que ele tem na hora de gravar, com guarda),
  `lj_snap.c` (snapshots para voltar ao interpretador), `lj_opt_narrow.c`
  (estreitar números para inteiros), `lj_opt_loop.c` (desenrolar o laço uma
  vez para tirar o invariante) e `lj_trace.c` (contador quente, penalidade e
  lista negra). Trouxe a especialização com guarda: nos laços compilados, as
  variáveis que guardam inteiros quando o laço fica quente viram `long`, com
  guarda na entrada, saída lateral quando o tipo muda e reconstrução sem tipos
  depois de 3 recusas. Benchmark `laco`: 345 para 41 ms. Testes novos em
  `lacos_jit.ltn` (troca de tipo no meio, entrada com floats, estouro).
- 31/12: medi onde vai o tempo de compilar: 95% é o JIT do .NET gerando
  código de máquina, não a montagem das árvores. IL direto quase não ajudaria;
  saiu da lista. `LIGHTNING_JIT_STATS` agora separa esses tempos, e
  `LIGHTNING_JIT_THRESHOLD` e `LIGHTNING_JIT_SIZES` ajudam a medir.
- 31/12: inteiros sem caixa também nas funções compiladas: argumentos e
  constantes inteiras com guarda na entrada (outros tipos vão para o
  interpretador e a função é refeita sem tipos), e variáveis que só recebem
  inteiros viram `long`. `fib` 140 para 122 ms. Teste novo em
  `linguagem/tipos_jit.ltn`.
- 31/12: `celeste.js` no playground (ideia que surgiu com a pergunta do Gui
  sobre um plugin para o Firefox): qualquer página do mesmo site roda
  programas em tags script com `type="text/celeste"`, inline ou com `src`, com o
  mesmo runtime WebAssembly do playground, numa thread à parte. A saída vai
  para baixo da tag ou para `data-saida`; `Celeste.run(fonte)` pelo JavaScript.
  Exemplo em `exemplo.html`. Testado com jsdom e o runtime de verdade no Node.
- 31/12: primeiro passo do backend WASM (`docs/wasm.md`):
  `lightning_interpreter -w` gera um `.wasm` com as funções que só usam
  inteiros (saltos por um laço de despacho sobre os blocos básicos). `fib(30)`:
  332 ms na VM, 160 no JIT, 9 no wasm (JavaScript: 7). `check.py` compara cada
  chamada com o interpretador, e o CI roda.
- 31/12: o playground usa o backend WASM: as funções só com inteiros viram um
  módulo wasm antes de o programa rodar, e a VM chama o wasm quando todos os
  argumentos são inteiros (`FunctionUnit.Native`). No runtime do playground,
  `fib(25)` de 700 para 15 ms. Recursão funda demais para o navegador volta
  para a VM. A barra mostra o que foi para o wasm, e uma caixa desliga.
- 31/12: aba IDE do playground, com imagem (definições e estado das
  variáveis entre as rodadas), salva no navegador e em arquivo.
- 31/12: floats no wasm: cada função vira uma variante por mistura de tipos de
  argumento (até 3 parâmetros), com `f64` por dentro, e a VM escolhe a variante
  pelos tipos da chamada (`FunctionUnit.Natives`). `math.pi`, `math.e` e
  `math.sqroot` entram quando a tabela `math` não pode mudar. Mandelbrot de
  80 por 40 no runtime do playground: 1672 ms na VM, 85 ms no wasm.
- 31/12: `math.sin` e as outras no wasm pelo `Math` do .NET (mesmos dígitos
  da VM); `LIGHTNING_AOT=1` no build do playground (VM 3 a 4 vezes mais rápida
  no navegador). Textos e tabelas no wasm ficaram para quando houver tipos
  vistos na execução (cada operação voltaria ao .NET por uns 0,4 µs).
- 01/01: a imagem da IDE virou um grafo (`lightning/Compiler/ImageGraph.cs`):
  tabelas compartilhadas e ciclos continuam iguais, closures guardam o que
  capturaram (uma função pela sua definição: pelo nome, ou uma lambda pela
  posição dentro da definição dela), e o Estado da IDE abre cada tabela e
  closure. Mudar a definição de uma variável recomeça a variável.
- 01/01: `#lang` mais rápido: o código de uma linguagem nova já roda no mesmo
  JIT e wasm que a Celeste (o IR é o mesmo); o que pesava era carregar o
  compilador escrito em Celeste a cada programa. `LangCompiler` agora guarda a
  VM com o compilador carregado e só chama `compilar` de novo. No runtime do
  playground, um `#lang lisp` pequeno cai de 194 para 13 ms a partir da
  segunda execução (a primeira ainda carrega o compilador).
- 01/01: chamadas de método mais baratas: `t:m()` emite só `DUP` em vez da
  volta pelo stash, as chaves de texto das tabelas não fazem mais boxing a cada
  busca, e um bloco que não declara nada não abre ambiente (os dois compiladores
  seguem a mesma regra). Benchmark `metodos`: mediana de 347 para 273 ms;
  `tabelas` de 320 para 281 ms. No runtime AOT do playground, uma volta de
  `t:push(i)` caiu de 1,06 para 0,74 µs.
