# Macros higiênicas
<!-- grupo: Metaprogramação -->

Os nomes que uma macro declara não se misturam com os de quem a usa. Aqui a
macro `troca` usa uma variável `tmp`, e o programa também tem uma `tmp`. O
compilador renomeia a da macro, então a troca dá certo.

```celeste
#lang celeste
macro troca(a, b) {
	return ast.bloco([
		ast.declara("tmp", a),
		ast.atribui(a, b),
		ast.atribui(b, ast.nome("tmp", false))
	])
}

var tmp = 1
var y = 2
write_line("antes: tmp = " .. tmp .. ", y = " .. y)
troca!(tmp, y)
write_line("depois de troca!: tmp = " .. tmp .. ", y = " .. y)
return tmp
```

**Exercício:** escreva uma macro `repete!(n, { ... })` que roda o bloco n
vezes. Dica: `ast.enquanto(condicao, corpo)` e `ast.declara`.
