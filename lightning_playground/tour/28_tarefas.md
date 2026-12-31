# Tarefas em paralelo
<!-- grupo: Módulos e paralelismo -->

`tasks(n, f, arg)` roda `f(arg)` n vezes em paralelo e devolve um `Result` por
tarefa. `lista:pmap(f)` faz o `map` em paralelo. Cada tarefa roda numa VM
própria; no navegador elas rodam uma depois da outra, numa thread só.

```celeste
function soma_ate(n) {
	var s = 0
	for (var i = 1; i <= n; i++)
		s = s + i
	return s
}

var resultados = tasks(4, soma_ate, 1000)
for (var i = 0; i < resultados:size(); i++)
	write_line("tarefa " .. i .. ", soma de 1 a 1000: " .. resultados[i]:unwrap())

var quadrados = ListInit(8, 0)
quadrados:pmap(\(item, indice) { return indice * indice })
write_line("quadrados com pmap: " .. quadrados:elements_to_string())
return quadrados[7]
```
