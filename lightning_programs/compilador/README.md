# Compilador da Celeste escrito em Celeste

Fase 5 do roadmap (`docs/roadmap-claude.md`). Lê código Celeste e gera o IR em
texto (`.ltna`, descrito em `docs/ir.md`), que a VM roda com `ir.run`.

    var compilador = require("compilador/compilador.ltn")
    var r = compilador.compilar(fonte, "nome.do.modulo")   // Result com o IR
    var valor = ir.run(r:unwrap())                          // roda
    compilador.rodar(fonte, "m")                            // as duas coisas

Para o mesmo fonte e o mesmo nome de módulo, o IR sai igual ao do compilador
em C# (`ir.of(fonte)`), tirando as posições `@linha:coluna`. O teste
`tests/compilador/igual_ao_csharp.ltn` confere isso em 58 programas: os testes,
os benchmarks, os exemplos do playground e os quatro arquivos deste compilador.

## Macros

    macro unless(cond, corpo) {
        return ast.se(ast.nao(cond), corpo, false)
    }
    unless!(x > 10, { write_line("pequeno") })

Uma macro é uma função que roda na hora de compilar. Ela recebe os argumentos
como árvores (cada um é uma expressão ou um bloco `{ ... }`) e devolve a árvore
que vai no lugar da chamada `nome!(...)`, com o `!` colado no nome. No corpo,
`ast` são os construtores de `ast.ltn` (`ast.numero`, `ast.nome`,
`ast.chamada`, `ast.binario`, `ast.se`, `ast.enquanto`, `ast.bloco`,
`ast.declara`, `ast.atribui`, `ast.funcao`, `ast.macro`...). Uma macro vale
do ponto em que é declarada até o fim do arquivo, e o que ela devolve é
expandido de novo, então uma macro pode usar outra (`ast.macro("unless",
[...])`). `macro` não é palavra reservada: só abre uma declaração quando vem
seguida de um nome e de `(`.

Higiene: os nomes que a macro declara na árvore que devolve (`var`,
parâmetros, funções) ganham um nome novo (`tmp__3`), então não escondem nem
capturam as variáveis de quem chamou; os argumentos ficam como vieram. Os
nomes livres (como `write_line`) continuam se referindo ao que existir onde a
macro é usada. Exemplos em `tests/compilador/macros.ltn`.

A árvore também é dado fora das macros: `compilador.arvore(fonte)` devolve a
árvore, `compilador.expandir(arvore)` expande as macros e
`compilador.gerar(arvore, modulo)` gera o IR de uma árvore montada à mão.

## Outras linguagens (`#lang`)

Um fonte que começa com `#lang nome` é lido pelo leitor registrado com esse
nome, que devolve a árvore da Celeste; daí em diante é o mesmo caminho
(macros, gerador de IR, VM). A primeira é uma Lisp pequena,
`linguagens/lisp.ltn`:

    var compilador = require("compilador/compilador.ltn")
    compilador.rodar("#lang lisp\n(define (fib n) (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))\n(fib 20)", "fib")

Uma linguagem nova é um módulo com `ler(fonte)` que devolve um Result com a
lista de comandos (montada com `ast.ltn`), registrado com
`compilador.registrar("nome", modulo)`. Testes em `tests/linguagens_novas/`.

## Bootstrap

`bootstrap.ltn` faz o compilador compilar a si mesmo. Na etapa 1, o compilador
(rodando do fonte) compila os seis arquivos para
`compilador/etapa1_*.ltna`, com os `require` entre eles trocados para esses
arquivos. Na etapa 2, o compilador carregado só desse IR
(`require("compilador/etapa1_compilador.ltna")`) compila o fonte de novo. As
duas etapas escrevem o mesmo IR: é um ponto fixo. O teste
`tests/compilador/bootstrap.ltn` confere isso e que o compilador da etapa 1
também gera o mesmo IR que o C#. As duas etapas levam cerca de 2 segundos.

## Arquivos

| Arquivo | O que faz |
|---|---|
| `lexico.ltn` | texto → lista de tokens `[tipo, texto, valor, linha, coluna, quebra]` |
| `sintaxe.ltn` | tokens → árvore (tabelas com `tipo`, `linha`, `coluna`) |
| `expansor.ltn` | expande as macros (entre o parser e o gerador) |
| `gerador.ltn` | árvore → IR, seguindo `lightning/Compiler/Compiler.cs` |
| `ast.ltn` | construtores de nós, para macros e linguagens novas |
| `compilador.ltn` | junta tudo; `compilar`, `rodar`, `arvore`, `expandir`, `gerar`, `sem_posicoes` |
| `bootstrap.ltn` | o compilador compilando a si mesmo, em duas etapas |

## A árvore

Todo nó tem `tipo`, `linha` e `coluna`. Campos que podem faltar guardam
`false` (e o gerador pergunta `type(x) == "Boolean"`, porque comparar uma
tabela com `false` é erro na Celeste).

- Comandos: `var` (nome, valor), `funcao` (nome, parametros, corpo),
  `funcao_membro` (alvo, parametros, corpo), `if` (cond, entao, senao),
  `while` (cond, corpo), `for` (inicial, cond, final, corpo), `return` (expr),
  `bloco` (comandos), `expr` (expr).
- Expressões: `literal` (classe: int, float, string, char, true, false; valor),
  `binario` e `logico` (op, esq, dir), `unario` (op, dir), `grupo` (expr),
  `variavel` (nome, anonima, indices), `chamada` (variavel, chamadas),
  `atribuicao` (alvo, valor, modo 0..4), `tabela` (pares), `lista` (itens),
  `funcao_expr` (parametros, corpo).
- Um índice é `[modo: "ponto"|"colchete"|"metodo", nome, expr]`.

## O que difere do C#

- Quebras de linha: o parser em C# trata `NEW_LINE` como token. Este léxico
  só marca `quebra` no token seguinte, e o parser não junta `(`, `[`, `.` ou
  `:` com a linha de cima, que é onde o C# se importa. Um programa que quebra
  a linha antes de um operador binário (`a` na linha de cima, `+ b` embaixo)
  é aceito aqui e recusado lá.
- As mensagens dos erros de sintaxe são outras (em português); os erros do
  gerador usam as mesmas frases do C# ("Variable: x not found!").

## Como a Celeste obriga a escrever

O compilador em C# só aceita um nome já declarado. Funções que se chamam em
ciclo são declaradas antes como variáveis (`var expressao = false`) e
recebem a função depois (`expressao = function() { ... }`).
