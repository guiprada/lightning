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
- a tabela `math` inteira (`math.pi`, `math.sin`, `math.pow`, `math.mod`...),
  `to_float` de um inteiro e `to_integer` de um float, quando o programa não
  pode trocá-los: só lê campos de `math` pelo nome, não atribui a essas
  globais e não usa `eval` nem `require`;
- `if`, `while`, `for`, qualquer salto que o IR tenha;
- chamadas a outras funções do mesmo módulo, pelo nome global (uma global que
  o programa atribui não conta, porque pode não guardar mais a função), com a
  variante que serve para os tipos dos argumentos;
- `return` de um número, sempre do mesmo tipo.

Uma função sem nenhuma variante (porque usa string, tabela, closure, outra
global, um caminho que termina sem `return`) fica de fora, e também as
variantes que chamam uma variante que não existe. As contas de inteiros dão a
volta no estouro, como na VM.

## O mesmo valor com o wasm ligado ou desligado

`math.sqroot` e as contas do IEEE (soma, produto, divisão, raiz) são exatas no
.NET e no wasm. `math.sin`, `math.exp`, `math.pow` e as outras não: o .NET e o
navegador podem errar o último dígito de jeitos diferentes. Por isso o módulo
importa duas funções, `celeste.math (número, a, b) -> f64` e
`celeste.mathi (número, a, b) -> i64`, e o host responde com o mesmo código que
a tabela `math` da VM usa (`LightningMath.Apply` e `ApplyInteger`). O número é
a posição da função em `LightningMath.FloatFunctions` ou `IntegerFunctions`. No
playground, cada chamada volta para o .NET (uns 0,4 µs), ainda bem mais barato
que a VM no navegador.

Por que isso importa (pergunta do Gui, 31/12): a diferença é de um dígito na
17ª casa, mas a Celeste escreve os floats com todos os dígitos, então a saída
mudaria; um `==` entre floats pode virar; e uma simulação caótica (como a do
Primordial) aumenta a diferença a cada passo até virar outro resultado. O
mesmo programa tem que dar a mesma saída com o wasm ligado ou desligado.

`to_integer` de um float que não cabe num inteiro (NaN, infinito, enorme)
também vai para o host: o .NET num PC satura (dá o maior inteiro), o .NET do
navegador dá o menor, e o wasm tem que dar o que a VM daria ali. Um float que
cabe é truncado no próprio wasm.

Fora do playground, quem instancia o módulo precisa dar esses imports quando
o programa usa essas funções; `check.py` usa o `Math` do JavaScript, que pode
errar o último dígito, e compara `math_*.ltn` com uma tolerância.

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
cada) leva 1672 ms na VM e 85 ms com o wasm. Uma soma de 200 mil senos,
cossenos, exponenciais e potências leva 3914 ms na VM e 577 ms com o wasm
chamando o `Math` do .NET, com os mesmos dígitos.

## O runtime compilado antes (AOT)

No playground, a VM é .NET, e o .NET no navegador roda o seu código num
interpretador. Com `LIGHTNING_AOT=1 python3 lightning_playground/build.py`
(precisa de `dotnet workload install wasm-tools`), o .NET compila a VM para wasm
antes, e tudo fica de 3 a 4 vezes mais rápido, também o que o backend não
compila (textos, tabelas, closures). No runtime do playground no Node (31/12):

| | interpretado | AOT |
| --- | --- | --- |
| Mandelbrot, só VM | 1672 ms | 453 ms |
| Mandelbrot, com o backend wasm | 85 ms | 38 ms |
| 200 mil senos, só VM | 3914 ms | 1075 ms |
| laço de 100 mil passos (lição 25) | 253 ms | 59 ms |

O preço é o download: 2,4 MB comprimidos sem AOT, 4,4 MB com.

Textos e tabelas dentro do backend wasm ficaram para depois por um motivo
medido: cada operação com eles teria que voltar ao .NET, e uma volta custa uns
0,4 µs, quase o mesmo que a VM gasta para fazer a operação. O AOT acelera esse
código inteiro de uma vez.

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
com etiqueta. Medido em 01/01 com a VM compilada antes (AOT): uma volta do wasm
ao .NET custa 0,28 µs, e a VM faz uma volta inteira de um laço que soma uma
lista (`s = s + t[i]` com `t:size()` no teste) em 0,32 µs. Com duas voltas ao
.NET por passo (`size` e a leitura), o wasm ficaria mais lento que a VM. Só
compensa se o wasm ler a lista direto da sua memória, o que pede copiar a
lista para lá e saber quando ela muda.

No mesmo teste, montar a lista com `t:push(i)` custava 1,5 µs por item: a
chamada de método da VM é o que pesa em programas com tabelas. Depois de
803ed63 e 6dd3176 (a chamada de método sem a volta pelo stash, as chaves de
texto sem boxing e os corpos de laço sem ambiente próprio), com outro teste
(200 mil voltas, no Node, AOT): uma volta de `t:push(i)` caiu de 1,06 para
0,74 µs, uma de `s = s + t:size()` de 1,10 para 0,79 µs e o laço vazio de 0,38
para 0,27 µs.
