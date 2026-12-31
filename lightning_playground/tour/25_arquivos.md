# Arquivos
<!-- grupo: A biblioteca -->

A tabela `file` lê e escreve arquivos: `file.write(caminho, texto)` cria ou
troca o arquivo, `file.append(caminho, texto)` acrescenta no fim e
`file.load(caminho)` lê. As três devolvem um `Result`, então um arquivo que
não existe é um erro que você pode tratar.

No navegador, o disco fica na memória e some quando a página recarrega.

```celeste
file.write("notas.txt", "Ana 9\n")
file.append("notas.txt", "Bia 8\n")

var lido = file.load("notas.txt")
if (lido:is_error())
	return "não consegui ler"
write_line("conteúdo de notas.txt:")
write_line(lido:unwrap())

var nada = file.load("nao_existe.txt")
write_line("ler um arquivo que não existe deu erro: " .. nada:is_error())
return nada:is_error()
```
