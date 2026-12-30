#!/bin/sh
# Compila o interpretador e roda a suíte de testes, um arquivo por processo.
# Exemplos: ./run_tests.sh            (todos)
#           ./run_tests.sh tipos      (só uma categoria)
set -e
cd "$(dirname "$0")"
dotnet build --nologo -v q -c Release lightning_interpreter/lightning_interpreter.csproj
dotnet run --project lightning_test_runner -c Release -- "$@"
