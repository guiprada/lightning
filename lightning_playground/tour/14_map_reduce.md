# map, reduce e sort
<!-- grupo: Tabelas -->

`lista:map(f)` troca cada item pelo que `f(item, indice)` devolve, na própria
lista. `reduce(f, acc)` chama `f(item, indice, acc)` para cada item, com uma
tabela `acc` onde você guarda o resultado. `sort()` ordena.

```celeste
var numeros = [5, 3, 8, 1]
numeros:map(\(x, i) { return x * x })
write_line(numeros:elements_to_string())

numeros:sort()
write_line(numeros:elements_to_string())

var total = [soma: 0]
numeros:reduce(\(x, i, acc) { acc.soma = acc.soma + x }, total)
return total.soma
```
