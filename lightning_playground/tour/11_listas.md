# Listas
<!-- grupo: Tabelas -->

A Celeste tem uma única estrutura de dados, a tabela, que serve de lista e de
mapa ao mesmo tempo. Como lista, os itens têm índices a partir de 0.

`push` põe no fim, `size` conta e `pop` tira o último. `pop` devolve um
`Option`, porque a lista pode estar vazia (mais sobre isso adiante).
`elements_to_string` mostra os itens.

```celeste
var frutas = ["maçã", "banana"]
frutas:push("caju")
frutas[0] = "pitanga"
write_line(frutas:size())
write_line(frutas:elements_to_string())

var ultima = frutas:pop()
write_line("tirei " .. ultima:unwrap())

for (var i = 0; i < frutas:size(); i++)
	write_line(i .. ": " .. frutas[i])

var zeros = ListInit(5, 0)
return zeros:size()
```
