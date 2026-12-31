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
	write_line("idade dentro do bloco: " .. idade)
}
write_line("idade fora do bloco: " .. nome .. " tem " .. idade .. " anos")

idade = idade + 1
idade += 1           // o mesmo que idade = idade + 1
write_line("depois de somar 1 duas vezes: " .. idade)
return idade
```
