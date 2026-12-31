# Mapas
<!-- grupo: Tabelas -->

Com chaves, a tabela vira um mapa: `[nome: "Ana"]`. `[:]` é um mapa vazio.
Leia e escreva com ponto (`t.nome`) ou com colchetes (`t["nome"]`), que
aceita uma chave calculada.

Ler uma chave que não existe é erro, não um valor vazio. Para saber se a
chave existe, use `try` (adiante) ou percorra a tabela.

```celeste
var cidade = [nome: "Curitiba", estado: "PR"]
cidade.habitantes = 1963726
cidade["fundada"] = 1693

var campo = "estado"
write_line("com ponto: " .. cidade.nome .. ", com colchetes: " .. cidade[campo])
write_line("fundada em " .. cidade.fundada)

var contagem = [:]
var palavras = ["sol", "lua", "sol", "mar", "sol"]
for (var i = 0; i < palavras:size(); i++) {
	var p = palavras[i]
	var anterior = try(\{ return contagem[p] }, [])
	if (anterior:is_error())
		contagem[p] = 1
	else
		contagem[p] = anterior:unwrap() + 1
}
write_line("sol aparece " .. contagem.sol .. " vezes, lua " .. contagem.lua)
return contagem.sol
```
