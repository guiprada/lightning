# Números
<!-- grupo: Primeiros passos -->

A Celeste tem dois tipos de número: `Integer`, de 64 bits, e `Float`, também
de 64 bits. Eles não se misturam sozinhos: `1 + 1.0` é erro. Converta com
`to_float` e `to_integer`.

Divisão entre inteiros dá inteiro. `math.mod` dá o resto e `math.idiv` a
divisão inteira; `math` tem também `sqroot`, `pow`, `sin`, `pi` e outros.

```celeste
write_line(7 / 2) // Divisao inteira
write_line(7.0 / 2.0) // Divisao real
write_line(math.mod(7, 2)) // resto
write_line(to_float(7) / 2.0) // typecast
write_line(to_integer(3.99))
write_line(math.sqroot(2.0))
write_line(type(7) .. " e " .. type(7.0))

var _a = (1 + to_integer(1.0))
// tire o // da linha abaixo para ver o erro
//_a = (1 + 1.0)
write_line(_a)
return math.pi
```
