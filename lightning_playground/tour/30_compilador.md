# Um compilador escrito em Celeste
<!-- grupo: Por dentro -->

A Celeste tem um segundo compilador, escrito na própria Celeste, em
`compilador/`. Ele gera o mesmo IR que o compilador em C#, e compila a si
mesmo. Com ele dá para ver e montar a árvore do programa.

```celeste
var compilador = require("compilador/compilador.ltn")

var arvore = compilador.arvore("return 1 + 2 * 3"):unwrap()
var expr = arvore[0].expr
write_line("o return de '1 + 2 * 3' tem um " .. expr.tipo .. " com o operador " .. expr.op)

// uma árvore montada à mão, com os construtores de compilador/ast.ltn
var ast = require("compilador/ast.ltn")
var minha = [ast.retorna(ast.binario("*", ast.numero(6), ast.numero(7)))]
var ir_texto = compilador.gerar(minha, "minha"):unwrap()
write_line("a árvore de 6 * 7, montada à mão, dá " .. ir.run(ir_texto))
return ir.run(ir_texto)
```
