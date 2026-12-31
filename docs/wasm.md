# Backend WebAssembly

A Celeste gera um módulo `.wasm` com as funções de um programa que fazem
contas com inteiros e floats, e o motor de WebAssembly (o navegador, o Node)
compila esse módulo para código de máquina:

    lightning_interpreter -w programa.ltn -o programa.wasm

O comando diz o que foi para o módulo e por que o resto ficou de fora. O código
está em `lightning/Compiler/WasmBackend.cs`.

## Uma variante por tipo de argumento

A Celeste não mistura inteiro com float numa conta (`1 + 0.5` é um erro), então
os tipos dos argumentos decidem o tipo de todo o resto. O backend compila cada
função uma vez para cada mistura de argumentos inteiros e floats que funciona
(até 3 parâmetros, então até 8 variantes) e descobre o tipo do resultado. Uma
variante que precisaria misturar tipos, onde a VM daria erro, fica de fora;
`fib` com um float, por exemplo, não existe, porque `n < 2` compara float com
inteiro.

Os nomes exportados:

- a variante com parâmetros e resultado inteiros tem o nome da função:
  `fib(30n)` dá `832040n`;
- as outras levam os tipos no nome, uma letra por tipo (`i` inteiro, `f`
  float): `mandel$ff_i` recebe dois floats e devolve um inteiro, `hyp$ii_f`
  recebe dois inteiros e devolve um float.

Todas as exportadas recebem e devolvem `i64` (no JavaScript, `BigInt`); um
float vai e volta como os seus bits (`f64.reinterpret_i64`). Por dentro, cada
variante usa `f64` de verdade.

```js
const f64 = new Float64Array(1), bits = new BigInt64Array(f64.buffer);
f64[0] = -0.75; const cr = bits[0];
f64[0] = 0.1;   const ci = bits[0];
instance.exports['mandel$ff_i'](cr, ci); // 33n
```

## O que entra

Uma variante entra quando usa só:

- constantes inteiras e floats, os parâmetros e variáveis locais (inteiros,
  floats ou booleanos; uma variável que muda de tipo deixa a variante de fora);
- `+ - * /` (a divisão de inteiros para o wasm com um erro quando o divisor é
  zero, como a VM; a de floats dá infinito, também como a VM) e as formas
  imediatas, `-x`, comparações, `!`, `and`, `or`;
- `math.pi`, `math.e` e `math.sqroot`, quando a tabela `math` não pode mudar:
  o programa só lê campos dela pelo nome e não usa `eval` nem `require`;
- `if`, `while`, `for`, qualquer salto que o IR tenha;
- chamadas a outras funções do mesmo módulo, pelo nome global (uma global que
  o programa atribui não conta, porque pode não guardar mais a função), com a
  variante que serve para os tipos dos argumentos;
- `return` de um número, sempre do mesmo tipo.

Uma função sem nenhuma variante (porque usa string, tabela, closure, outra
global, `math.sin`, um caminho que termina sem `return`) fica de fora, e também
as variantes que chamam uma variante que não existe. As contas de inteiros dão
a volta no estouro, como na VM.

`math.sin`, `math.exp` e as outras ficam de fora de propósito: o .NET e o
navegador podem errar o último dígito de jeitos diferentes, e o programa
mudaria de resultado ao ligar o wasm. `sqroot`, a soma e as outras contas do
IEEE são exatas nos dois.

Por que isso importa (pergunta do Gui, 31/12): a diferença é de um dígito na
17ª casa, mas a Celeste escreve os floats com todos os dígitos, então a saída
muda; um `==` entre floats pode virar; e uma simulação caótica (como a do
Primordial) aumenta a diferença a cada passo até virar outro resultado. O
mesmo programa tem que dar a mesma saída com o wasm ligado ou desligado. O
plano: o wasm chama o `Math.Sin` do próprio .NET por um import (a mesma
chamada de volta que textos e tabelas vão usar, uns 0,4 µs), e o valor fica
idêntico ao da VM.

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

O laço do benchmark `laco` (3 milhões de voltas) leva 11 ms no wasm. No runtime
do playground, um conjunto de Mandelbrot de 80 por 40 pontos (até 200 voltas
cada) leva 1672 ms na VM e 85 ms com o wasm.

## Testes

`python3 lightning_programs/wasm/check.py` compila cada `.ltn` de
`lightning_programs/wasm/`, roda cada chamada das linhas `// confere: f(args)`
no interpretador e no módulo (pelo Node, com a variante dos tipos dos
argumentos: um argumento com ponto é float) e compara. Linhas `// fora: nome`
dizem funções que não podem estar no módulo com o nome inteiro. O CI roda esse
passo. `lightning_playground/check_wasm_runtime.mjs` roda programas e as lições
do tour no runtime do playground com e sem o wasm e compara as saídas.

## No playground

Antes de rodar um programa, o playground compila as funções que entram para um
módulo wasm (`lightning_wasm/Program.cs`, `AttachNative`), que o worker
instancia (`lightning_playground/worker.js`, `celeste-wasm`). Cada função que
entrou ganha `FunctionUnit.Natives`, uma entrada por mistura de tipos, e a VM
chama o wasm em vez de interpretar quando há uma variante para os tipos dos
argumentos da chamada (`VM.TryNative`); com outros tipos, a função roda na VM.
Essas funções não mexem em nada fora delas, então quando a pilha do navegador
acaba antes da da VM (recursão funda), a chamada roda de novo na VM, e as
seguintes dessa função também. Dividir por zero dá o mesmo erro da VM.

## Depois

Textos e tabelas: o wasm chamaria a VM por imports para criar e ler valores
com etiqueta, o que deixa entrar funções que montam strings ou percorrem
listas.
