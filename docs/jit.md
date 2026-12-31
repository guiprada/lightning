# JIT

Primeira versão, desligada por padrão. Para ligar:

    LIGHTNING_JIT=1 lightning_interpreter programa.ltn

Uma função que é chamada duas vezes é compilada para código .NET
(`lightning/VM/Jit.cs`): o IR vira uma árvore de `System.Linq.Expressions`, que o
JIT do .NET transforma em código de máquina. A compilação roda numa thread do
pool enquanto o interpretador continua executando a função; na próxima chamada
depois de pronta, ela já roda compilada.

O código compilado:

- guarda as variáveis da função em variáveis .NET, em vez dos envs da VM;
- guarda a pilha de operandos em temporárias .NET dentro de um trecho reto, e
  só passa para a pilha da VM antes de uma chamada, de um salto ou de uma
  instrução que mexe na pilha (GET, SET, NEW_TABLE...), então quem é chamado
  encontra os argumentos onde o interpretador põe;
- faz cada operação como a VM (`JitOps` repete as fases rápidas e os fallbacks
  de `VM.Run`), então o resultado é o mesmo; só a posição nos erros se perde.

Closures também são compiladas: a chamada abre o env de upvalues como o
interpretador abre, e o código compilado lê e escreve os upvalues por ele
(`VM.JitUpvalue`, `VM.JitAssignUpvalue`, com lock na VM paralela). Ficam com o
interpretador as funções que criam closures (`DECLARE_FUNCTION`), as que leem
variáveis fora dos próprios envs e o corpo principal do programa. Uma chamada compilada roda no máximo 200 níveis de
profundidade na pilha do .NET; mais fundo, volta para o interpretador, que tem
pilha própria. Quando um módulo é realocado e o corpo de uma função muda, a
versão compilada é descartada.

Laços também são compilados onde rodam, no corpo principal ou numa função
que ainda está no interpretador: depois de 200 voltas, o trecho do laço (do
alvo do `JUMP_BACK` até ele) vira código .NET, e a próxima volta já entra nele
(`Jit.WarmLoop`, `Jit.CompileLoop`). Esse código usa os envs da própria VM
(variáveis, `OPEN_ENV`, `CLOSE_ENV`), então pode começar e parar em qualquer
volta: um salto para fora do laço, ou uma instrução que ele deixa para o
interpretador (`RETURN`, `EXIT`...), devolve o pc onde o interpretador
continua. Um laço que cria closures (`DECLARE_FUNCTION`) fica com o
interpretador.

As variáveis de envs que já estavam abertos quando o laço começa ficam em
variáveis .NET enquanto ele roda, e voltam para a VM quando ele sai. Se uma
closure tem um upvalue aberto numa delas (o laço confere ao entrar), elas
também voltam para a VM antes de cada chamada e são lidas de novo depois, para
a closure ver e mudar o valor certo.

Inteiros sem caixa, com a ideia da LuaJIT (especializar pelo tipo que o
valor tem quando o laço fica quente, com guardas): quando um laço fica quente,
o JIT olha o que as variáveis de fora guardam naquele momento. As que guardam
inteiros, sem upvalue aberto, e as constantes inteiras que o laço carrega
viram `long` .NET, com soma, subtração, multiplicação e comparações de
inteiros direto (dando a volta no estouro, como a VM). Ao entrar, o laço
confere que elas ainda guardam inteiros; se não, devolve o primeiro pc do
laço e o interpretador segue, e depois de 3 recusas o laço é refeito sem a
especialização (`Jit.LoopGuardFailed`). Uma atribuição que dá outro tipo a uma
dessas variáveis no meio do laço sai dele ali mesmo: os valores voltam para a
VM, o valor novo vai para a variável e para a pilha, e o interpretador
continua na instrução seguinte (a "saída lateral" da LuaJIT, sem precisar de
snapshot, porque o laço já trabalha sobre os envs da VM). O que a VM guarda
quando o laço fica quente é lido na thread do programa (`TakeSnapshot`); o
laço é montado e compilado no pool.

Nas funções compiladas inteiras a especialização é estática, porque uma
função compilada não tem como voltar para o interpretador no meio: quando a
função fica quente, o JIT anota quais argumentos daquela chamada são
inteiros (funções de 1 a 3 parâmetros) e quais constantes inteiras ela
carrega. Monta o código com todas as variáveis como `long` e tira desse grupo
cada variável que recebe algo que não é inteiro com certeza, montando de novo
até nenhuma sair (algumas rodadas; montar é barato perto do `Compile()`). Na
entrada, a função confere os argumentos e as constantes; uma chamada com
outros tipos roda no interpretador, e a função é refeita só com `Unit`s
(`Jit.FunctionGuardFailed`). Closures ficam sem especialização.

Uma comparação seguida de `JUMP_IF_NOT_TRUE` vira um único teste num `bool`
.NET, sem criar o `Bool` da Celeste. Com o JIT ligado, o compilador de
expressões é carregado numa thread do pool logo no início, enquanto o
programa começa no interpretador.

Variáveis de ambiente:

| Variável | Efeito |
| --- | --- |
| `LIGHTNING_JIT=1` | liga o JIT |
| `LIGHTNING_JIT_SYNC=1` | compila na hora, na thread do programa (o CI usa) |
| `LIGHTNING_JIT_THRESHOLD=n` | compila uma função depois de n chamadas (padrão 2) |
| `LIGHTNING_JIT_SIZES=1` | mostra o tamanho de cada função ou laço compilado |
| `LIGHTNING_JIT_LOOP_THRESHOLD=n` | compila um laço depois de n voltas (padrão 200; o CI usa 2) |
| `LIGHTNING_JIT_STATS=1` | no fim, quantas funções foram compiladas, o tempo de compilação e o que ficou com o interpretador |

Uma função de 1 a 3 parâmetros também ganha uma entrada direta
(`FunctionUnit.Direct1` a `Direct3`): quando o código compilado chama outra
função compilada com os argumentos já em temporárias .NET, eles passam como
argumentos .NET, sem a pilha da VM (`VM.JitCall1` a `JitCall3`; o número de
argumentos vem do `CALL n`).

## Medidas (31/12, 4 núcleos, mediana de 5)

Com a entrada direta (segunda rodada, máquina mais carregada):

| Programa | VM | JIT |
| --- | --- | --- |
| benchmark `fib` (fib 29) | 253 ms | 81 ms |
| `fib(30)` | 362 ms | 112 ms |
| outros benchmarks | sem diferença | (o laço está no corpo principal) |

Para comparar, `fib(30)` em Go levou 5 ms, em C# 6 ms, em Node 28 ms e em
Python 104 ms na mesma máquina.

Primeira versão, sem a entrada direta:

| Programa | VM | JIT |
| --- | --- | --- |
| `soma(100000)` 20 vezes, laço dentro de função | 150 ms | 36 ms |
| `fib(30)` | 246 ms | 194 a 219 ms |
| benchmark `fib` (fib 29) | 176 ms | 128 a 146 ms |
| benchmark `metodos` | 272 ms | 302 ms |
| benchmarks `laco`, `tabelas`, `closures`, `strings` | sem diferença | (o laço está no corpo principal) |

O ganho aparece quando o trabalho está dentro de funções. Os benchmarks de laço
rodam no corpo principal, que não é compilado. Em `metodos`, o método roda
compilado, mas fica mais lento num programa curto: as chamadas ao resto da VM
(GET, SET) ainda não estão otimizadas pelo .NET quando o programa acaba.

Uma closure chamada 2 milhões de vezes de dentro de uma função compilada
(`total = total + f(1)`): 527 ms no interpretador, 219 ms com o JIT. O
benchmark `closures` não muda, porque o laço que chama está no corpo principal.
Com a compilação de laços, o mesmo programa com a chamada longa ainda no
interpretador cai de 477 para 310 ms.

Com os inteiros sem caixa (31/12, 5 rodadas):

| Benchmark | VM | JIT |
| --- | --- | --- |
| `laco` | 339 a 352 ms | 40 a 43 ms |
| `fib` | 251 a 254 ms | 138 a 140 ms |
| `metodos` | 370 a 377 ms | 330 a 335 ms |
| `tabelas` | 358 a 381 ms | 276 a 341 ms |
| `closures` | 238 a 246 ms | 224 a 230 ms |
| `strings` | 119 a 128 ms | 129 a 136 ms |

Com os tipos também dentro das funções: `fib` 140 para 122 ms, e o laço de
`laco` dentro de uma função 54 para 40 ms (VM: 350 ms).

O mesmo laço de `laco` (3 milhões de voltas) em outras linguagens, na mesma
máquina: Python 298 ms, Node 21 ms, Go 2 ms. Na Celeste, uns 30 dos 41 ms
ainda são a compilação, que roda enquanto o interpretador começa o laço.

O mesmo laço de `laco` dentro de uma função compilada: 351 para 54 ms.
`closures` faz 1 milhão de chamadas em 2.000 laços curtos e ainda paga as
compilações (uns 20 ms cada) dentro dos seus 250 ms; com 5 milhões de chamadas
num laço só, a VM leva 1.300 ms e o JIT 435 ms.

## Onde vai o tempo de compilar

Medido no bootstrap do compilador (171 funções e 10 laços, compilação na hora):
montar as árvores de expressão leva uns 14 ms no total; o `Compile()` leva uns
150 ms nos laços, e 95% disso é o JIT do próprio .NET gerando código de
máquina (`System.Runtime.JitInfo`). Por isso emitir IL direto quase não
encurtaria a compilação: o que custa é a quantidade de código que o .NET
compila (uns 10 a 20 ms para uma função de 500 a 800 instruções). Tirar os
caminhos lentos de linha (`JitOps.Slow*`) e deixar o .NET decidir o que
inlinar também não mudou o tempo. `LIGHTNING_JIT_SIZES=1` mostra o tamanho de
cada coisa compilada.

## Próximos passos

- compilar menos: esperar mais chamadas antes de compilar uma função
  (`LIGHTNING_JIT_THRESHOLD`, hoje 2) ou compilar só os trechos quentes de uma
  função grande;
- especializar floats também, e argumentos de funções com mais de 3
  parâmetros.
