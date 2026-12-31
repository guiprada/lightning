# Quando o programa para
<!-- grupo: Erros sem surpresa -->
<!-- erro -->

Um erro que ninguém pegou com `try` para o programa, e a mensagem aparece na
saída. Um erro de compilação, como um nome que não existe, mostra também a
linha: no playground, clique nela para ir até lá. Troque `notas[10]` por
`nota[1]` e rode de novo para ver.

```celeste
var notas = [7, 8, 9]
write_line("vou ler a nota 10...")
write_line(notas[10])
write_line("esta linha não roda")
```
