# Option
<!-- grupo: Erros sem surpresa -->

Não existe `null` na Celeste. Um valor que pode faltar é um `Option`:
`OptionNew(v)` tem valor, `OptionEmpty()` não tem. `has_value()` pergunta,
`unwrap()` tira o valor (e é erro se estiver vazio) e `default(v)` devolve
o valor ou `v`.

```celeste
function busca(lista, alvo) {
	for (var i = 0; i < lista:size(); i++)
		if (lista[i] == alvo)
			return OptionNew(i)
	return OptionEmpty()
}

var nomes = ["Ana", "Bia", "Caio"]
var achou = busca(nomes, "Bia")
var nada = busca(nomes, "Davi")
write_line(achou:has_value() .. " " .. achou:unwrap())
write_line(nada:has_value())
return nada:default(-1)
```
