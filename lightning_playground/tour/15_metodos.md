# Métodos
<!-- grupo: Tabelas -->

Um método é uma função guardada na tabela. `t:metodo(x)` é o mesmo que
`t.metodo(t, x)`: a tabela vai como primeiro argumento, que por costume se
chama `self`.

```celeste
var conta = [dono: "Ana", saldo: 0]
conta.deposita = function(self, valor) {
	self.saldo = self.saldo + valor
	return self.saldo
}
conta.extrato = function(self) {
	return self.dono .. ": " .. self.saldo
}

write_line("saldo depois de depositar 100: " .. conta:deposita(100))
write_line("saldo depois de depositar 50: " .. conta:deposita(50))
write_line("extrato: " .. conta:extrato())
return conta.saldo
```
