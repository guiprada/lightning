# Mais métodos de string
<!-- grupo: A biblioteca -->

Além de `length`, `slice`, `char_at` e `contains`, as strings têm:

- `to_lower()` e `to_upper()`: uma cópia em minúsculas ou maiúsculas
  (acentos também);
- `to_list()`: a lista dos caracteres;
- `to_integer()` e `to_float()`: o número escrito na string;
- `escape()` e `unescape()`: trocam um caractere especial pelo código com barra
  (`\t`, `\n`) e o contrário;
- `contains_char(c)`: se a string tem o caractere `c`;
- `split(i)`: **corta a própria string** na posição `i` e devolve o pedaço do fim.

```celeste
write_line("As tres primeiras letras sao '" .. "Celeste":slice(0, 3):to_lower() .. "'")
write_line("ação":to_upper())

var letras = "sol":to_list()
write_line(letras:elements_to_string())
write_line("41":to_integer() + 1)
write_line("2.5":to_float() * 2.0)
write_line("col1\tcol2":escape())   // mostra a barra e o t, em vez da tabulação
write_line("abc":contains_char('b'))

var s = "Celeste"
var fim = s:split(3)
write_line(s .. " + " .. fim)
return s
```
