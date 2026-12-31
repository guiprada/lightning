# Protótipos
<!-- grupo: Tabelas -->

A Celeste é baseada em protótipos, não em classes. Uma tabela pode ter uma
tabela de extensão: quando uma chave não está na tabela, ela é procurada na
extensão. Assim muitos objetos dividem os mesmos métodos.

```celeste
var Ponto = [:]

function novo_ponto(x, y) {
	var p = [x: x, y: y]
	p:set_extension_table(Ponto)
	return p
}

Ponto.soma = function(self, outro) {
	return novo_ponto(self.x + outro.x, self.y + outro.y)
}
Ponto.texto = function(self) {
	return "(" .. self.x .. ", " .. self.y .. ")"
}

var a = novo_ponto(1, 2)
var b = novo_ponto(10, 20)
write_line("a = " .. a:texto() .. ", b = " .. b:texto())
write_line("a + b = " .. a:soma(b):texto())
return a:texto()
```

**Exercício:** dê ao `Ponto` um método `distancia(outro)`. Lembre que a raiz
quadrada (`math.sqroot`) pede um `Float`.
