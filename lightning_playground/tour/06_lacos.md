# for e while
<!-- grupo: Primeiros passos -->

`for` tem as três partes de C: início, condição e passo. `while` repete
enquanto a condição for verdadeira. `i++` soma um.

```celeste
var soma = 0
for (var i = 1; i <= 10; i++)
	soma = soma + i
write_line("1 + ... + 10 = " .. soma)

var n = 27
var passos = 0
while (n != 1) {
	if (math.mod(n, 2) == 0)
		n = n / 2
	else
		n = 3 * n + 1
	passos++
}
write_line("27 chega a 1 em " .. passos .. " passos")
return passos
```

**Exercício:** mude o programa para achar, entre 1 e 100, o número que leva
mais passos para chegar a 1.
