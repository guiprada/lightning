# Funções são valores
<!-- grupo: Funções -->

Uma função é um valor como outro qualquer: dá para guardar numa variável,
passar como argumento e devolver de outra função. `\(x) { ... }` é uma função
sem nome (lambda); sem parâmetros, escreva `\{ ... }`.

```celeste
function aplica_duas_vezes(f, x) {
	return f(f(x))
}

var dobro = \(x) { return x * 2 }
write_line("dobro duas vezes de 5: " .. aplica_duas_vezes(dobro, 5))
write_line("exclamação duas vezes: " .. aplica_duas_vezes(\(s) { return s .. "!" }, "oi"))

var diga_oi = \{ return "oi" }
write_line("lambda sem parâmetros: " .. diga_oi())
return type(dobro)
```
