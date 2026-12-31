# Macros
<!-- grupo: Metaprogramação -->

Um arquivo que começa com `#lang celeste` é compilado pelo compilador em
Celeste, que entende macros. Uma macro é uma função que roda na hora de
compilar: recebe pedaços do programa como árvores e devolve a árvore que vai
no lugar. Chame com `nome!(...)`; um argumento pode ser um bloco `{ ... }`.

No corpo da macro, `ast` tem os construtores (`ast.se`, `ast.nao`,
`ast.binario`, `ast.numero`, `ast.nome`, `ast.bloco`...).

```celeste
#lang celeste
macro unless(condicao, corpo) {
	return ast.se(ast.nao(condicao), corpo, false)
}

macro quadrado(x) {
	return ast.binario("*", x, x)
}

var x = 3
unless!(x > 10, { write_line("unless: x não passa de 10") })
write_line("quadrado!(x + 1) = " .. quadrado!(x + 1))
return quadrado!(x + 1)
```
