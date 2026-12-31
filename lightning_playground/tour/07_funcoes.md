# Funções
<!-- grupo: Funções -->

`function nome(a, b) { ... }` declara uma função. `return` devolve um valor;
sem `return`, ela não devolve nada.

```celeste
function area(largura, altura) {
	return largura * altura
}

function cumprimenta(nome) {
	write_line("Oi, " .. nome)
}

cumprimenta("Bia")
return area(3, 4)
```
