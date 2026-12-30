# Benchmarks

    dotnet run -c Release --project lightning_test_runner -- --benchmarks
    dotnet run -c Release --project lightning_test_runner -- --benchmarks fib --vezes 10
    dotnet run -c Release --project lightning_test_runner -- --benchmarks --salvar

Cada arquivo roda em um processo novo e devolve 0 quando o resultado está certo.
O tempo inclui iniciar o .NET (uns 150 ms), por isso cada benchmark leva
algumas centenas de milissegundos. Compare a mediana; a variação entre
execuções nesta máquina é de 10 a 20%.

`--salvar` junta uma linha por benchmark em `resultados.tsv` (data, branch,
commit, melhor e mediana), para comparar commits.

Para comparar com outro build: `--interpretador <caminho do .dll>`.
