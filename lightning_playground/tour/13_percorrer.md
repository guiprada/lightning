# Percorrer uma tabela
<!-- grupo: Tabelas -->

`t:iterator()` devolve um iterador: cada `it.next()` avança e diz se ainda
há item, e `it.key` e `it.value` dão a chave e o valor. Numa lista as chaves
são os índices. A ordem das chaves de um mapa não é garantida.

```celeste
var pessoa = [nome: "Ana", idade: 30, cidade: "Recife"]
var it = pessoa:iterator()
while (it.next())
	write_line("chave " .. it.key .. " = " .. it.value)

var notas = [7, 9, 10]
var soma = 0
var it2 = notas:iterator()
while (it2.next())
	soma = soma + it2.value
write_line("soma das notas: " .. soma)
return soma
```
