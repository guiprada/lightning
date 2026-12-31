# Módulos
<!-- grupo: Módulos e paralelismo -->

`require("arquivo.ltn")` roda o arquivo uma vez e devolve o que ele retornar,
em geral uma tabela com funções. Chamar de novo devolve o mesmo módulo.
Aqui no navegador, `assert.ltn` e o compilador da Celeste já estão no disco.

```celeste
var assert_counter = require("assert_counter.ltn")
var assert = assert_counter.assert

assert(1 + 1, 2, "soma")
assert("a" .. "b", "ab", "junta")
assert(math.mod(10, 3), 1, "resto")

// quantos asserts falharam
write_line("asserts que falharam: " .. assert_counter.get_error_counter())
return assert_counter.get_error_counter()
```

Um módulo também pode ser compilado para bytecode (`.ltnc`) ou escrito no IR
em texto (`.ltna`), e `require` aceita os três.
