# Recursão
<!-- grupo: Funções -->

Uma função pode chamar a si mesma. A pilha da VM cresce conforme precisa, e
uma recursão funda demais para com um erro claro, sem derrubar o programa
que a chamou.

```celeste
function fib(n) {
	if (n < 2)
		return n
	return fib(n - 1) + fib(n - 2)
}

function fatorial(n) {
	if (n < 2) return 1
	return n * fatorial(n - 1)
}

write_line("fib(20) = " .. fib(20))
write_line("20! = " .. fatorial(20))
return fatorial(20)
```
