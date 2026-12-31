# Testes da Lightning

Rodar tudo (a partir da raiz do repositório):

    ./run_tests.sh          # Linux/macOS
    run_tests.bat           # Windows

Rodar só uma parte: `./run_tests.sh tipos` ou `./run_tests.sh tabelas/map`.
Listar sem rodar: `dotnet run --project lightning_test_runner -- --lista`.
Rodar pelo bytecode compilado: `./run_tests.sh --compilado` compila cada teste
para `.ltnc`, confere que o IR (`.ltna`) devolve o mesmo bytecode, roda o
arquivo e confere que arquivos `.ltnc` estragados são recusados.

Cada arquivo roda em um processo próprio do interpretador, a partir de
`lightning_programs/`, com tempo limite de 60 s. Um arquivo que quebra não
derruba os outros.

## Pastas

| Pasta          | O que testa                                              |
|----------------|----------------------------------------------------------|
| `linguagem/`   | sintaxe, escopo, closures, upvalues, chamadas, métodos   |
| `tipos/`       | bool, char, números, strings, nuples, Option, Result, igualdade |
| `tabelas/`     | tabelas, mapas, super tabelas, iteradores                |
| `funcional/`   | reduce, rmap                                             |
| `concorrencia/`| lock, pmap                                               |
| `runtime/`     | assert, eval, try, transient, VM, Roslyn                 |
| `ir/`          | programas escritos direto no IR (`.ltna`, ver docs/ir.md) |
| `compilador/`  | o compilador em Celeste: IR igual ao do C#, programas, bootstrap |
| `erros/`       | programas que **devem** falhar                           |
| `apoio/`       | módulos usados por outros testes e o modelo; não rodam   |

## Escrever um teste

Copie `apoio/modelo.ltn` para a pasta certa. O arquivo devolve o número de
asserts que falharam; passa quando devolve 0.

Um teste de erro (em `erros/`) começa com a mensagem esperada:

    // espera: Parser Error!
    var a = (1 + 2

Ele passa quando o programa falha e a mensagem aparece na saída. Num arquivo
de IR (`.ltna`) a primeira linha é `; espera: <texto>`.

`tests/test.ltn` continua funcionando: roda todos os testes comuns em uma VM só.
