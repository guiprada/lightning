# Benchmarks

    dotnet run -c Release --project lightning_test_runner -- --benchmarks
    dotnet run -c Release --project lightning_test_runner -- --benchmarks fib --vezes 10
    dotnet run -c Release --project lightning_test_runner -- --benchmarks --salvar

Cada arquivo roda em um processo novo, devolve 0 quando o resultado está certo e
imprime `tempo_ms: <n>`, medido por ele mesmo com `time.now()`, sem contar a
partida do .NET. Compare a mediana; a variação entre execuções pode passar de
20% numa máquina compartilhada.

`--salvar` junta uma linha por benchmark em `resultados.tsv` (data, branch,
commit, melhor e mediana), para comparar commits.

Para comparar com outro build: `--interpretador <caminho do .dll>`.
