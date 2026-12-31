# Verdadeiro, falso e comparações
<!-- grupo: Primeiros passos -->

`true` e `false` são do tipo `Boolean`, e aparecem na saída como `True` e
`False`. Para combinar, use `and`, `or`, `xor`
e `!`. `and` e `or` só olham o lado direito quando precisam.

Uma escolha de propósito: `==` entre tipos diferentes é erro, não `false`.
`1 == "1"` ou `1 == 1.0` param o programa, porque quase sempre é um engano.

```celeste
function nada_aqui() { return false }

var x = 5
write_line("x está entre 3 e 10: " .. (x > 3 and x < 10))
write_line("x é 5 ou nada_aqui(): " .. (x == 5 or nada_aqui()))
write_line("true xor true: " .. (true xor true))
write_line("não (x é 5): " .. !(x == 5))

// tire o // para ver o erro de comparar tipos diferentes
// write_line(1 == 1.0)
return x != 4
```

Repare que `nada_aqui` nunca roda: o `or` já sabia a resposta. Ela foi
declarada antes do uso porque na Celeste todo nome, de função também, precisa
existir antes da linha que o usa.
