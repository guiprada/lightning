# eval e o ambiente
<!-- grupo: A biblioteca -->

`eval(texto)` compila e roda um pedaço de programa na hora, e devolve o que ele
retornar. Algumas funções ajudam a olhar os valores e o ambiente:

- `type(v)`, `to_string(v)` e `is_number(v)`;
- `get_os()`: o sistema em que a VM roda;
- `machine.processor_count()`: quantos núcleos a máquina tem.

Fora do navegador também há `read_line()` e `read_number()`, que leem do
teclado.

```celeste
var conta = "return 6 * 7"
write_line(conta .. " dá " .. eval(conta))

write_line("type(1.5): " .. type(1.5))
write_line("to_string do tamanho de [1, 2]: " .. to_string([1, 2]:size()))
write_line("\"1\" é número: " .. is_number("1"))
write_line("sistema: " .. get_os())
write_line("núcleos: " .. machine.processor_count())
return machine.processor_count() > 0
```
