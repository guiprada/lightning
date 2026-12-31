# Variáveis
<!-- grupo: Primeiros passos -->

`var` declara uma variável. Ela vale do ponto em que foi declarada até o fim
do bloco `{ ... }` onde está. Um nome tem que ser declarado antes de ser
usado: usar um nome que não existe é erro de compilação, não um valor vazio.

```celeste
var nome = "Ana"
var idade = 30
{
	var idade = 31   // outra variável, só dentro deste bloco
	write_line("dentro: " .. idade)
}
write_line(nome .. " tem " .. idade .. " anos")

idade = idade + 1
idade += 1           // o mesmo que idade = idade + 1
return idade
```
