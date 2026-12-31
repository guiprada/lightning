# Uma linguagem nova
<!-- grupo: Metaprogramação -->

`#lang` também escolhe outra linguagem. A Lisp de `linguagens/lisp.ltn` é
escrita em Celeste: ela lê s-expressões e devolve a mesma árvore que a
Celeste usa, e daí em diante é o mesmo caminho (macros, IR, VM).

Ela tem `define`, `lambda`, `if`, `let`, `set!`, `while`, `begin`, listas, e
chama as funções da Celeste pelo nome.

```celeste
#lang lisp
; comentários começam com ponto e vírgula
(define (fib n)
  (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))

(define (contador)
  (let ((n 0))
    (lambda () (set! n (+ n 1)) n)))

(define c (contador))
(c)
(c)
(display (.. "fib 20 = " (fib 20)))
(display (.. "contador, na 3ª chamada: " (c)))
(display (.. "raiz de 2: " (math.sqroot 2.0)))
(math.sqroot 2.0)
```

Uma linguagem nova é um módulo com `ler(fonte)`, que devolve a lista de
comandos montada com `ast`, registrado com
`compilador.registrar("nome", modulo)`. Esse é o caminho para a Celeste servir
de base para outras linguagens.
