# Closures
<!-- grupo: Funções -->

Uma função lembra as variáveis do lugar onde nasceu, mesmo depois que esse
lugar terminou. Cada chamada de `contador` cria um `n` novo, e cada função
devolvida tem o seu.

```celeste
function contador() {
	var n = 0
	return \{
		n = n + 1
		return n
	}
}

var a = contador()
var b = contador()
a()
a()
write_line("a, chamado pela 3ª vez: " .. a())
write_line("b, chamado pela 1ª vez: " .. b())
return a()
```

**Exercício:** escreva `fibonacci()`, que devolve uma função que, a cada
chamada, dá o próximo número de Fibonacci (0, 1, 1, 2, 3, 5...).
