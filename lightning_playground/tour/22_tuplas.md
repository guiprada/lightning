# Tuplas e nuplas
<!-- grupo: A biblioteca -->

Além das tabelas, há dois tipos pequenos e rápidos. Uma `tuple` guarda dois
valores, `x` e `y`. Uma `nuple` guarda um número fixo de valores, por índice.

```celeste
var p = tuple.New(3, 4)
write_line(p:get_x() .. ", " .. p:get_y())
p:set_x(10)

var notas = nuple.NewInit(3, 0)
notas:set(0, 7)
notas:set(2, 9)
write_line(notas:get(0) .. " " .. notas:get(1) .. " " .. notas:get(2))

var dias = nuple.FromList(["seg", "ter", "qua"])
write_line(dias:size() .. " dias, o último é " .. dias:get(2))
return p:get_x() + p:get_y()
```
