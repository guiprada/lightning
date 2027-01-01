# A Celeste

A Celeste é uma linguagem de script dinâmica, baseada em protótipos, com tabelas
como estrutura de dados, closures, módulos e paralelismo. Até agora ela se
chamava Lightning, e o repositório ainda tem esse nome. A VM é escrita em C#;
aqui ela roda no seu navegador, compilada para WebAssembly.

Esta página roda o branch `main-claude` de guiprada/lightning. A Celeste next,
a próxima versão com tipos estáticos e posse, tem o próprio playground.

Para aprender, comece pela aba **Tour**: lições curtas, cada uma com um
programa para rodar e mudar, do primeiro `write_line` até macros e uma Lisp
escrita em Celeste.

## Em poucas linhas

| Assunto | Como é |
| --- | --- |
| Variáveis | `var x = 1`, com escopo de bloco `{ ... }` |
| Funções | `function f(a, b) { return a + b }` ou lambda `\(a, b) { return a + b }`; sem parâmetros, `\{ ... }` |
| Números | Inteiros de 64 bits e floats de 64 bits são tipos diferentes: `1 + 1.0` é erro |
| Strings | `"texto"`; juntar com `..`, que converte o outro lado: `"n = " .. 3` |
| Tabelas | `[1, 2, 3]`, `[nome: "Ana", idade: 30]`, vazia `[:]` ou `Table()` |
| Métodos | `t:metodo(x)` chama `t.metodo(t, x)` |
| Igualdade | `==` entre tipos diferentes é erro, de propósito |
| Ausência de valor | `OptionNew(v)`, `OptionEmpty()`, e `try(f, args)` devolve um Result |
| Lógica | `and`, `or` e `xor`; `and` e `or` só avaliam o lado direito quando precisam |
| Laços | `for (var i = 0; i < n; i++)` e `while (cond)` |
| Paralelismo | `tasks(n, f, arg)`, `lista:pmap(f)` e `lista:rmap(n, f)` |
| Módulos | `require("arquivo.ltn")` devolve o que o módulo retornar |

## O que muda no navegador

- **Tarefas paralelas:** `tasks`, `pmap` e `rmap` funcionam, mas rodam numa thread só.
- **Roslyn:** `roslyn.compile` e `roslyn.csharp_eval` (C# em tempo de execução) não existem aqui; `roslyn.enabled` é `false`.
- **Arquivos:** `file` e `require` usam um disco em memória que some ao recarregar a página. Os módulos `assert.ltn` e `assert_counter.ltn` dos testes já estão lá.
- **Saída:** aparece toda de uma vez, quando o programa termina.

## Exemplos e testes

O menu de exemplos traz alguns programas para começar e os testes da suíte do
repositório, por pasta. Um teste passa quando o programa devolve 0, que é o
número de asserts que falharam. Os testes da pasta `erros` devem falhar com a
mensagem da primeira linha. Os testes que usam Roslyn ficaram de fora.

## WebAssembly

As funções de um programa que só fazem contas com inteiros e floats
(comparações, laços, chamadas entre elas, a tabela `math`, `to_float` e
`to_integer`)
viram WebAssembly antes de o programa rodar, e o navegador as transforma em
código de máquina. Cada função vira uma versão para cada mistura de tipos de
argumento que funciona, e a VM chama a versão que serve para os argumentos de
cada chamada; com strings, tabelas ou outros valores, a função roda na VM como
sempre. `math.sin` e as outras funções voltam para o .NET a cada chamada, então
o resultado tem os mesmos dígitos com o wasm ligado ou desligado. `fib(25)` cai
de uns 700 ms para uns 15 ms, e um Mandelbrot de 80 por 40 pontos, de 1,7 s
para 85 ms. A barra mostra quais funções foram para o wasm,
e a caixa **wasm** desliga isso.

## Celeste em outras páginas

Uma página qualquer do mesmo site pode rodar Celeste sem o playground: carregue
`celeste.js` e escreva o programa numa tag `script` com `type="text/celeste"`.
Cada programa roda quando a página abre, e a saída aparece logo abaixo dele (ou
no elemento que `data-saida` aponta). Pelo JavaScript, `Celeste.run(fonte)`
devolve uma Promise com `{ok, saida, valor, ms}`. A página `exemplo.html`, ao
lado do playground, mostra os três jeitos.

## A IDE e a imagem

A aba **IDE** guarda um programa como uma imagem, no jeito do Smalltalk: cada
função ou variável global é uma definição que você edita sozinha, e os valores
das variáveis ficam guardados entre uma rodada e outra. À esquerda ficam as
definições e o estado; no meio, a definição escolhida; à direita, a área de
trabalho.

- **Aceitar** (Ctrl+S) troca a definição na imagem, mas só se o programa todo
  ainda compilar e rodar. Uma definição com erro fica de fora e a imagem
  continua com a versão anterior.
- **Rodar** (Ctrl+Enter) roda a área de trabalho sobre a imagem. O que ela
  muda nas variáveis fica guardado; se a rodada der erro, o estado não muda.
- **Mostrar** (Ctrl+Shift+Enter) avalia só a linha do cursor, ou o trecho
  selecionado, e mostra o valor.
- A imagem fica guardada neste navegador. **Salvar imagem** baixa um arquivo
  `.json`, e **Abrir imagem** carrega um de volta.

A imagem guarda os valores como um grafo: uma tabela que duas variáveis
compartilham continua sendo uma só, uma tabela pode conter a si mesma, e uma
closure guarda o que capturou, então um contador feito por uma função que
devolve uma closure continua contando na rodada seguinte. Clique numa tabela
ou numa closure no Estado para abrir o que ela guarda.

Mudar a definição de uma variável, como trocar `var contador = 0` por
`var contador = 100`, recomeça a variável pelo valor novo. Mudar uma função
deixa as closures feitas com o texto antigo de lado, e a variável que as
guardava volta ao que as definições dão. Option, Result, tarefas e objetos do
.NET não ficam guardados.
