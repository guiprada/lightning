# Backend WebAssembly

Primeiro passo. A Celeste gera um módulo `.wasm` com as funções de um
programa que só usam inteiros, e o motor de WebAssembly (o navegador, o Node)
compila esse módulo para código de máquina:

    lightning_interpreter -w programa.ltn -o programa.wasm

O comando diz quais funções foram para o módulo e por que as outras ficaram de
fora. Cada função vira uma função exportada com o mesmo nome, com parâmetros e
resultado `i64` (no JavaScript, `BigInt`):

```js
const { instance } = await WebAssembly.instantiate(bytes);
instance.exports.fib(30n); // 832040n
```

O código está em `lightning/Compiler/WasmBackend.cs`.

## O que entra

Uma função entra quando usa só:

- constantes inteiras, os parâmetros e variáveis locais;
- `+ - * /` (divisão inteira; dividir por zero para o wasm com um erro, como a
  VM) e as formas imediatas, `-x`, comparações, `!`, `and`, `or`;
- `if`, `while`, `for`, qualquer salto que o IR tenha;
- chamadas a outras funções do mesmo módulo, pelo nome global (uma global que
  o programa atribui não conta, porque pode não guardar mais a função);
- `return` de um inteiro.

Uma função que usa outra coisa (string, float, tabela, closure, outra global,
um caminho que termina sem `return`) fica de fora, e também toda função que
chama uma que ficou de fora. As contas dão a volta no estouro, como na VM.

Os valores não levam etiqueta de tipo: o módulo confia que só chegam
inteiros. Quem chama de fora precisa saber os tipos.

## Como os saltos viram wasm

O WebAssembly só tem controle estruturado (blocos, laços, `br`). O IR da
Celeste tem saltos para qualquer lugar. A função vira um laço de despacho
sobre os seus blocos básicos: um `block` aninhado por bloco básico, e um
`br_table` que pula para o bloco cujo número está em `$pc`. Cada bloco básico é
código wasm direto; um salto guarda o número do bloco de destino em `$pc` e
volta para o despacho; um bloco que segue para o próximo só continua. Um valor
que passa de um bloco para outro (o resultado de `a and b`, que o IR deixa na
pilha para o salto seguinte) vai por uma variável local de passagem.

## Medidas (31/12)

`fib(30)`, na mesma máquina:

| | ms |
| --- | --- |
| Celeste, VM | 332 |
| Celeste, JIT | 157 a 166 |
| Celeste, wasm no Node | 8,7 a 9,4 |
| JavaScript no Node | 7,3 |

O laço do benchmark `laco` (3 milhões de voltas) leva 11 ms no wasm.

## Testes

`python3 lightning_programs/wasm/check.py` compila cada `.ltn` de
`lightning_programs/wasm/`, roda cada chamada das linhas `// confere: f(args)`
no interpretador e no módulo (pelo Node) e compara. Linhas `// fora: nome`
dizem funções que precisam ficar de fora. O CI roda esse passo.

## No playground

Antes de rodar um programa, o playground compila as funções que entram para um
módulo wasm (`lightning_wasm/Program.cs`, `AttachNative`), que o worker
instancia (`lightning_playground/worker.js`, `celeste-wasm`). Cada função que
entrou ganha `FunctionUnit.Native`, e a VM chama o wasm em vez de interpretar
quando todos os argumentos da chamada são inteiros (`VM.TryNative`); com outros
tipos, a função roda na VM. Essas funções não mexem em nada fora delas, então
quando a pilha do navegador acaba antes da da VM (recursão funda), a chamada
roda de novo na VM, e as seguintes dessa função também. Dividir por zero dá o
mesmo erro da VM.

No runtime do playground (o .NET em WebAssembly, que interpreta a VM),
`fib(25)` cai de uns 700 ms para uns 15 ms. A barra diz quais funções foram
para o wasm, e a caixa **wasm** desliga. `check_wasm_runtime.mjs` roda
programas e as lições do tour com e sem o wasm e compara.

## Próximos passos

- valores com etiqueta (o `Unit` da VM em wasm, com strings e tabelas na
  memória do módulo ou no GC do WebAssembly), para funções com outros tipos;
- floats (`f64`) e booleanos como resultado.
