# Acaso e tempo
<!-- grupo: A biblioteca -->

`rand.int(n)` sorteia um inteiro de 0 até n - 1, e `rand.float()` um `Float`
de 0 até antes de 1. `time.now()` marca um instante; `elapsed()` diz quantos
milissegundos passaram desde ele, e `reset()` zera a marca.

```celeste
var dado = [0, 0, 0, 0, 0, 0]
for (var i = 0; i < 6000; i++) {
	var face = rand.int(6)
	dado[face] = dado[face] + 1
}
write_line("6000 jogadas, cada face saiu umas mil vezes: " .. dado:elements_to_string())

var inicio = time.now()
var soma = 0
for (var i = 0; i < 100000; i++)
	soma = soma + i
write_line("o laço de 100 mil passos levou " .. inicio:elapsed() .. " ms")
var sorteio = rand.float()
write_line("rand.float() sorteou " .. sorteio)
return sorteio < 1.0
```
