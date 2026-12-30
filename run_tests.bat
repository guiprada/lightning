@echo off
rem Compila o interpretador e roda a suite de testes, um arquivo por processo.
rem Exemplos: run_tests.bat          (todos)
rem           run_tests.bat tipos    (so uma categoria)
cd /d "%~dp0"
dotnet build --nologo -v q -c Release lightning_interpreter\lightning_interpreter.csproj || exit /b 1
dotnet run --project lightning_test_runner -c Release -- %*
