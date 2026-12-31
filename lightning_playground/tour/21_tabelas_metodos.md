# Mais métodos de tabela
<!-- grupo: A biblioteca -->

Mais algumas operações de tabela:

- `clone()`: uma cópia, para mudar sem mexer na original;
- `reverse()`: inverte a lista no lugar;
- `merge(outra)`: traz as chaves de `outra` que ainda não existem (as que já
  existem ficam como estão);
- `indexes()`: a lista das chaves;
- `size_elem()` e `size_map()`: quantos itens de lista e quantas chaves de mapa;
- `slice(i, j)`: **tira** da lista os itens de `i` até `j`, inclusive, e os
  devolve numa lista nova.

```celeste
var original = [3, 1, 2]
var copia = original:clone()
copia:push(9)
write_line("a original tem " .. original:size() .. " itens, a cópia " .. copia:size())

original:reverse()
write_line("depois do reverse: " .. original:elements_to_string())

var config = [cor: "azul"]
config:merge([cor: "verde", tamanho: 10])
write_line("depois do merge, cor: " .. config.cor .. ", tamanho: " .. config.tamanho)

var numeros = [5, 6, 7, 8]
var meio = numeros:slice(1, 2)
write_line("slice(1, 2) tirou " .. meio:elements_to_string() .. " e sobrou " .. numeros:elements_to_string())
write_line("itens de lista em [1, 2, [a: 1]]: " .. [1, 2, [a: 1]]:size_elem())
return [1, 2, [a: 1]]:size_elem()
```

Repare que `slice` de lista e `split` de string mudam o valor original, e que
`slice` de lista inclui o último índice, ao contrário do `slice` de string.
