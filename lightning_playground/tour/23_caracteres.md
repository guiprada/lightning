# Caracteres
<!-- grupo: A biblioteca -->

Um caractere (`'a'`) é do tipo `Char`. A tabela `char` diz o que ele é:
`char.is_alpha(c)` para letra e `char.is_digit(c)` para algarismo. As duas
também aceitam uma string e olham a primeira letra.

```celeste
function conta(s) {
	var letras = 0
	var digitos = 0
	var cs = s:to_list()
	for (var i = 0; i < cs:size(); i++) {
		if (char.is_alpha(cs[i])) letras++
		if (char.is_digit(cs[i])) digitos++
	}
	return letras .. " letras e " .. digitos .. " algarismos"
}
write_line("\"Rua das Flores, 123\" tem " .. conta("Rua das Flores, 123"))
write_line("'7' é algarismo: " .. char.is_digit('7'))
return char.is_digit('7')
```
