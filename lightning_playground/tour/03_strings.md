# Strings e caracteres
<!-- grupo: Primeiros passos -->

Strings ficam entre aspas duplas. O operador `..` junta duas strings e
converte o outro lado em string, então `"n = " .. 3` funciona. Um caractere
(`Char`) fica entre aspas simples.

Métodos de string se chamam com dois-pontos: `s:length()`, `s:slice(i, j)`
(de i até antes de j), `s:char_at(i)` e `s:contains(outra)`.

```celeste
var s = "Celeste"
write_line(s .. " tem " .. s:length() .. " letras")
write_line("As tres primeiras letras sao '" .. s:slice(0, 3) .. "'")
write_line(s:char_at(0))
write_line(s .. " contem 'lest': " .. s:contains("lest"))
write_line('x' .. 'y')

// #...# é uma string crua: as aspas dentro dela não precisam de barra
write_line(#ela disse "oi"#)
return s:slice(3, 7)
```
