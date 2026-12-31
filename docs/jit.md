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

Variáveis de ambiente:

| Variável | Efeito |
| --- | --- |
| `LIGHTNING_JIT=1` | liga o JIT |
| `LIGHTNING_JIT_SYNC=1` | compila na hora, na thread do programa (o CI usa) |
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

Laços compilados onde rodam (31/12, máquina carregada, 3 rodadas):

| Benchmark | VM | JIT |
| --- | --- | --- |
| `laco` | 343 a 385 ms | 215 a 228 ms |
| `fib` | 255 a 262 ms | 146 a 152 ms |
| `metodos` | 393 a 480 ms | 351 a 416 ms |
| `closures`, `tabelas`, `strings` | sem diferença | (o tempo vai em tabelas e strings, não no laço) |

## Próximos passos

- emitir IL direto em vez de árvores de expressão: compilar uma função leva
  cerca de 14 ms hoje, o que pesa em programas com muitas funções;
- especializar tipos: quando uma variável só recebe inteiros, guardar um `long`
  em vez de um `Unit`.
