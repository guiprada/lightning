# Result e try
<!-- grupo: Erros sem surpresa -->

Um `Result` guarda um valor ou um erro. `try(f, args)` roda `f` com a lista de
argumentos e devolve um `Result` em vez de parar o programa. `is_error()`
pergunta, `unwrap()` tira o valor e `get_error()` dá a mensagem.

Suas funções também podem devolver `ResultValue(v)` ou `ResultError("motivo")`.

```celeste
function divide(a, b) {
	if (b == 0)
		return ResultError("divisão por zero")
	return ResultValue(a / b)
}

var r = divide(10, 2)
write_line("10 / 2 = " .. r:unwrap())
var ruim = divide(1, 0)
write_line("1 / 0 deu erro: " .. ruim:is_error())
write_line("o erro fala de zero: " .. ruim:get_error():contains("zero"))

var lista = [1, 2, 3]
var fora = try(\(i) { return lista[i] }, [99])
write_line("ler o item 99 deu erro: " .. fora:is_error())
return try(\(i) { return lista[i] }, [2]):unwrap()
```
