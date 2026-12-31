# Celeste IR (`.ltna`)

O IR é o programa compilado escrito como texto, uma instrução por linha. É o
alvo para outras linguagens: um compilador de outra linguagem (escrito em
Celeste, em C# ou por um agente) gera `.ltna`, e a VM da Celeste roda.

    lightning_interpreter prog.ltna              roda o IR direto
    lightning_interpreter -d prog.ltn            mostra o IR de um programa (.ltn ou .ltnc)
    lightning_interpreter -d prog.ltn -o p.ltna  grava o IR
    lightning_interpreter -a p.ltna -o p.ltnc    monta o IR em bytecode (o mesmo que -c)

Dentro de um programa, `require("mod.ltna")` carrega um módulo escrito em IR
(o `.module` tem que ser o nome que o caminho dá, como em `.ltnc`), e a tabela
`ir` do prelude tem `ir.run(texto)`, `ir.check(texto)`, `ir.of(fonte)` e
`ir.globals()`.

A ida e volta é exata: `.ltnc → -d → .ltna → -a → .ltnc` devolve os mesmos
bytes. O modo `./run_tests.sh --compilado` confere isso em todos os testes.
O leitor e o escritor estão em `lightning/Chunk/ChunkText.cs`.

## Arquivo

    .celeste-ir 1
    .module "nome.do.modulo"
    .global "total"                ; globais do programa, na ordem de DECLARE_GLOBAL
    .data 0 int 42
    .data 1 float 1.5              ; também nan, inf, -inf
    .data 2 string "ola\n"         ; escapes: \n \r \t \0 \\ \" \uXXXX
    .data 3 char "a"
    .function 4 "soma" arity 2 module "nome.do.modulo"
        ...instruções...
    .end
    .closure 5 "conta" arity 0 module "nome.do.modulo"
        .upvalue local 0 1         ; endereço e ambiente da variável capturada
        .upvalue chained 0         ; ou: índice no closure que envolve este
        ...instruções...
    .end
    .main
        ...instruções...
        EXIT
    .end

- `;` começa um comentário. Linhas em branco não contam.
- As entradas `.data`, `.function` e `.closure` são numeradas a partir de 0,
  em ordem; `LOAD_DATA n` e `DECLARE_FUNCTION ... n` usam esse número.
- Uma instrução é `OPCODE operandos [@linha:coluna]`. A posição é opcional e
  aparece nas mensagens de erro.
- Rótulos ficam numa linha própria, `nome:`. Os quatro saltos relativos
  (`JUMP`, `JUMP_IF_NOT_TRUE`, `JUMP_BACK`, `RETURN_SET`) recebem o nome do
  rótulo em vez de uma distância. `JUMP_BACK` só volta, os outros só avançam.
- `LOAD_GLOBAL`, `ASSIGN_GLOBAL` e `LOAD_INTRINSIC` aceitam um nome (uma
  `.global`, uma função do prelude como `write_line`, ou uma tabela do prelude
  como `math`) ou um número. Com nomes, o IR não depende da ordem do prelude.
- As globais do prelude vêm primeiro e não são escritas; as do programa
  continuam depois, na ordem de `.global`. Um número depois do nome fixa a
  posição: `.global "x" 45`.

## Convenção de chamada

Quem chama empilha os argumentos do último para o primeiro, depois a função,
e usa `CALL`. A função abre um ambiente, guarda onde voltar e tira os
parâmetros da pilha na ordem (o arquivo inteiro, que devolve 5):

    .celeste-ir 1
    .module "m"
    .global "sub"
    .function 0 "sub" arity 2 module "m"
        OPEN_ENV
        RETURN_SET fim             ; RETURN volta para "fim"
        DECLARE_VARIABLE           ; a
        DECLARE_VARIABLE           ; b
        LOAD_VARIABLE 0 0          ; a  (endereço 0, ambiente 0 = o atual)
        LOAD_VARIABLE 1 0          ; b
        SUBTRACT
        RETURN                     ; o resultado fica no topo da pilha
    fim:
        CLOSE_FUNCTION
    .end
    .data 1 int 2
    .data 2 int 7
    .main
        DECLARE_FUNCTION 0 0 0     ; declara "sub" como global
        LOAD_DATA 1                ; 2   (b)
        LOAD_DATA 2                ; 7   (a)
        LOAD_GLOBAL sub
        CALL 2                     ; sub(7, 2)
        RETURN                     ; valor de retorno do programa
        EXIT
    .end

Um closure usa `CLOSE_CLOSURE` no lugar de `CLOSE_FUNCTION`.

## Instruções

Pilha: o que a instrução tira → o que põe. Atribuições: o operando de modo é
0 `=`, 1 `+=`, 2 `-=`, 3 `*=`, 4 `/=`, e o valor atribuído fica na pilha
(normalmente seguido de `POP`).

| Instrução | Operandos | Pilha |
|---|---|---|
| `LOAD_DATA d` | dado | → valor |
| `LOAD_TRUE`, `LOAD_FALSE`, `LOAD_VOID` | | → valor |
| `LOAD_VARIABLE a e` | endereço, ambiente (0 = atual) | → valor |
| `LOAD_GLOBAL g` | global ou nome | → valor |
| `LOAD_UPVALUE u` | upvalue do closure | → valor |
| `LOAD_INTRINSIC i` | função do prelude ou nome | → função |
| `LOAD_IMPORTED_GLOBAL g m`, `LOAD_IMPORTED_DATA d m` | índice, módulo | → valor |
| `DECLARE_VARIABLE` | | valor → (nova variável local) |
| `DECLARE_GLOBAL` | | valor → (nova global) |
| `DECLARE_FUNCTION e x d` | e 0 global / 1 local, x 1 = expressão (fica na pilha), dado | |
| `ASSIGN_VARIABLE a e modo` | | valor → valor |
| `ASSIGN_GLOBAL g modo` | | valor → valor |
| `ASSIGN_UPVALUE u modo` | | valor → valor |
| `ASSIGN_IMPORTED_GLOBAL g m modo` | | valor → valor |
| `GET n` | número de índices | tabela, i₁..iₙ → valor |
| `SET n modo` | número de índices | valor, tabela, i₁..iₙ → valor |
| `NEW_TABLE n` | pares | k₁, v₁ .. kₙ, vₙ → tabela |
| `NEW_LIST n` | itens | vₙ .. v₁ → lista |
| `POP`, `DUP` | | descarta / duplica o topo |
| `PUSH_STASH` | | valor → (guardado numa pilha à parte) |
| `POP_STASH` | | → o último valor guardado |
| `ADD`, `SUBTRACT`, `MULTIPLY`, `DIVIDE`, `APPEND` | | a, b → a op b (`APPEND` junta strings, `..`) |
| `NEGATE`, `NOT` | | a → resultado |
| `AND`, `OR`, `XOR` | | a, b → bool |
| `EQUALS`, `NOT_EQUALS`, `LESS`, `LESS_EQUALS`, `GREATER`, `GREATER_EQUALS` | | a, b → bool |
| `ADD_IMMEDIATE k` ... `NOT_EQUALS_IMMEDIATE k` | inteiro 0..65535 | a → a op k |
| `JUMP r`, `JUMP_BACK r` | rótulo | |
| `JUMP_IF_NOT_TRUE r` | rótulo | cond → |
| `OPEN_ENV`, `CLOSE_ENV` | | abre / fecha um bloco de variáveis |
| `CALL` | n | n args (do último ao primeiro), função → resultado. `n` é o número de argumentos (numa chamada de método conta o objeto); se não bater com a aridade da função, é erro. Um `CALL` sem número, de IR antigo, não é conferido. |
| `RETURN_SET r` | rótulo do fim da função | |
| `RETURN` | | volta ao rótulo de `RETURN_SET` |
| `CLOSE_FUNCTION`, `CLOSE_CLOSURE` | | sai da função |
| `EXIT` | | fim do programa (última instrução de `.main`) |

## Erros

O leitor recusa, com o número da linha, opcode ou nome desconhecido, rótulo
que não existe ou na direção errada, número fora de 0..65535 e `.data` fora de
ordem. Depois de ler, `ChunkVerifier` (em `lightning/Chunk/ChunkVerifier.cs`)
segue o fluxo de cada corpo e recusa:

- salto para fora do corpo;
- `OPEN_ENV`/`CLOSE_ENV` desequilibrados: fechar mais do que abriu, ou chegar
  ao mesmo ponto com um número diferente de blocos abertos por dois caminhos;
- `LOAD_VARIABLE`/`ASSIGN_VARIABLE` subindo mais blocos do que os abertos, e
  `DECLARE_VARIABLE` fora de bloco;
- função que não começa com `OPEN_ENV`, `RETURN_SET`, cujo `RETURN_SET` não
  aponta para a última instrução, ou que não termina em `CLOSE_FUNCTION`
  (`CLOSE_CLOSURE` num closure); `.main` que não termina em `EXIT`; caminho
  que passa do fim;
- dado, global, intrínseca ou upvalue que não existe, `DECLARE_FUNCTION` de
  algo que não é função, e modo de atribuição fora de 0..4.

A mesma verificação vale para arquivos `.ltnc`. Tudo o que o compilador gera
passa (os testes, benchmarks e exemplos).

A profundidade da pilha não é verificada: `CALL` consome tantos argumentos
quanto a aridade da função chamada, e isso só se sabe ao rodar. Uma pilha
desequilibrada ainda aparece como erro durante a execução.

Os testes `tests/erros/09` a `16` cobrem os erros, e `tests/ir/soma.ltna` e
`tests/ir/funcoes.ltna` são programas escritos à mão.
