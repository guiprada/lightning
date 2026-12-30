// Executor da suíte de testes da Lightning.
//
// Roda cada arquivo de lightning_programs/tests/<categoria>/*.ltn em um processo
// próprio do interpretador, com tempo limite, e mostra o resultado por arquivo.
//
//   - Testes comuns passam quando o programa termina com "Program returned: 0"
//     (o número de asserts que falharam).
//   - Testes em tests/erros/ devem falhar: a primeira linha diz o que esperar,
//     no formato "// espera: <texto>", e o texto tem que aparecer na saída.
//   - tests/apoio/ guarda módulos usados por outros testes; não é executado.
//
// Uso (a partir da raiz do repositório):
//   dotnet run --project lightning_test_runner -- [opções] [filtros...]
//
// Opções:
//   --interpretador <caminho>  .dll ou executável do interpretador
//   --tempo <segundos>         tempo limite por arquivo (padrão 60)
//   --lista                    só lista os testes
//   --verboso                  mostra a saída de todos os testes
//   --benchmarks               roda lightning_programs/benchmarks/*.ltn e mede o tempo
//   --vezes <n>                quantas vezes rodar cada benchmark (padrão 5)
//   --salvar                   junta o resultado em benchmarks/resultados.tsv
// Filtros: partes do nome, como "tipos" ou "tabelas/map".

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace lightningTestRunner
{
    class TestCase
    {
        public string Path;      // relativo a lightning_programs, com '/'
        public string Name;      // categoria/arquivo, sem extensão
        public bool ExpectsError;
        public string Expected;  // texto esperado na saída, para testes de erro
    }

    class Outcome
    {
        public bool Passed;
        public string Reason;
        public string Output;
        public long Milliseconds;
    }

    static class Program
    {
        const string ErrorsFolder = "erros";
        const string SupportFolder = "apoio";
        const string ExpectPrefix = "// espera:";

        static int Main(string[] args)
        {
            string interpreter = null;
            int timeout_seconds = 60;
            bool list_only = false;
            bool verbose = false;
            bool benchmarks = false;
            bool save = false;
            int times = 5;
            List<string> filters = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--interpretador":
                    case "--interpreter":
                        interpreter = args[++i];
                        break;
                    case "--tempo":
                    case "--timeout":
                        timeout_seconds = int.Parse(args[++i]);
                        break;
                    case "--lista":
                    case "--list":
                        list_only = true;
                        break;
                    case "--verboso":
                    case "--verbose":
                        verbose = true;
                        break;
                    case "--benchmarks":
                        benchmarks = true;
                        break;
                    case "--vezes":
                    case "--times":
                        times = int.Parse(args[++i]);
                        break;
                    case "--salvar":
                    case "--save":
                        save = true;
                        break;
                    default:
                        filters.Add(args[i].Replace('\\', '/'));
                        break;
                }
            }

            string programs_dir = FindProgramsDir();
            if (programs_dir == null)
            {
                Console.WriteLine("Não achei a pasta lightning_programs. Rode a partir da raiz do repositório.");
                return 2;
            }

            if (benchmarks)
            {
                interpreter ??= FindInterpreter(programs_dir);
                if (interpreter == null || !File.Exists(interpreter))
                {
                    Console.WriteLine("Não achei o interpretador. Compile antes ou passe --interpretador <caminho>.");
                    return 2;
                }
                return RunBenchmarks(interpreter, programs_dir, filters, times, timeout_seconds, save);
            }

            List<TestCase> tests = Collect(programs_dir, filters);
            if (tests.Count == 0)
            {
                Console.WriteLine("Nenhum teste encontrado.");
                return 2;
            }

            if (list_only)
            {
                foreach (TestCase t in tests)
                    Console.WriteLine(t.Name + (t.ExpectsError ? "  (espera erro: " + t.Expected + ")" : ""));
                return 0;
            }

            interpreter ??= FindInterpreter(programs_dir);
            if (interpreter == null || !File.Exists(interpreter))
            {
                Console.WriteLine("Não achei o interpretador. Compile antes:");
                Console.WriteLine("  dotnet build -c Release lightning_interpreter/lightning_interpreter.csproj");
                Console.WriteLine("ou passe --interpretador <caminho>.");
                return 2;
            }

            Console.WriteLine("Interpretador: " + interpreter);
            Console.WriteLine(tests.Count + " testes\n");

            int failed = 0;
            long total_ms = 0;
            string current_category = null;
            foreach (TestCase t in tests)
            {
                string category = t.Name.Split('/')[0];
                if (category != current_category)
                {
                    Console.WriteLine(category);
                    current_category = category;
                }

                Outcome o = Run(interpreter, programs_dir, t, timeout_seconds);
                total_ms += o.Milliseconds;
                string short_name = t.Name.Substring(category.Length + 1);
                if (o.Passed)
                {
                    Console.WriteLine($"  ok      {short_name} ({o.Milliseconds} ms)");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"  FALHOU  {short_name}: {o.Reason}");
                }
                if (!o.Passed || verbose)
                    foreach (string line in Interesting(o.Output))
                        Console.WriteLine("          | " + line);
            }

            Console.WriteLine();
            Console.WriteLine($"{tests.Count - failed} passaram, {failed} falharam ({total_ms} ms)");
            return failed == 0 ? 0 : 1;
        }

        static string FindProgramsDir()
        {
            string dir = Directory.GetCurrentDirectory();
            while (dir != null)
            {
                if (Path.GetFileName(dir) == "lightning_programs" && Directory.Exists(Path.Combine(dir, "tests")))
                    return dir;
                string candidate = Path.Combine(dir, "lightning_programs");
                if (Directory.Exists(Path.Combine(candidate, "tests")))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        static string FindInterpreter(string programs_dir)
        {
            string root = Path.GetDirectoryName(programs_dir);
            string[] candidates = {
                Path.Combine(root, "lightning_interpreter", "bin", "Release", "net10.0", "lightning_interpreter.dll"),
                Path.Combine(root, "lightning_interpreter", "bin", "Debug", "net10.0", "lightning_interpreter.dll"),
                Path.Combine(root, "linux_builds", "lightning_interpreter"),
                Path.Combine(root, "win_builds", "lightning_interpreter.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        static List<TestCase> Collect(string programs_dir, List<string> filters)
        {
            string tests_dir = Path.Combine(programs_dir, "tests");
            List<TestCase> tests = new List<TestCase>();
            foreach (string category_dir in Directory.GetDirectories(tests_dir).OrderBy(d => d, StringComparer.Ordinal))
            {
                string category = Path.GetFileName(category_dir);
                if (category == SupportFolder)
                    continue;
                foreach (string file in Directory.GetFiles(category_dir, "*.ltn").OrderBy(f => f, StringComparer.Ordinal))
                {
                    string name = category + "/" + Path.GetFileNameWithoutExtension(file);
                    if (filters.Count > 0 && !filters.Any(f => name.Contains(f)))
                        continue;

                    TestCase t = new TestCase
                    {
                        Path = "tests/" + category + "/" + Path.GetFileName(file),
                        Name = name,
                        ExpectsError = category == ErrorsFolder,
                    };
                    if (t.ExpectsError)
                    {
                        string first = File.ReadLines(file).FirstOrDefault() ?? "";
                        first = first.TrimStart('\uFEFF').Trim();
                        if (first.StartsWith(ExpectPrefix))
                            t.Expected = first.Substring(ExpectPrefix.Length).Trim();
                    }
                    tests.Add(t);
                }
            }
            return tests;
        }

        static Outcome Run(string interpreter, string programs_dir, TestCase t, int timeout_seconds)
        {
            ProcessStartInfo info;
            if (interpreter.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                info = new ProcessStartInfo("dotnet");
                info.ArgumentList.Add(interpreter);
            }
            else
            {
                info = new ProcessStartInfo(interpreter);
            }
            info.ArgumentList.Add(t.Path);
            info.WorkingDirectory = programs_dir;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;

            StringBuilder output = new StringBuilder();
            Stopwatch watch = Stopwatch.StartNew();
            using Process p = new Process { StartInfo = info };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            bool finished = p.WaitForExit(timeout_seconds * 1000);
            if (!finished)
            {
                try { p.Kill(true); } catch { }
                return new Outcome { Passed = false, Reason = $"passou do tempo limite de {timeout_seconds} s", Output = output.ToString(), Milliseconds = watch.ElapsedMilliseconds };
            }
            p.WaitForExit();
            watch.Stop();

            string text = output.ToString();
            Outcome o = new Outcome { Output = text, Milliseconds = watch.ElapsedMilliseconds };
            string returned = text.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.StartsWith("Program returned"));

            if (t.ExpectsError)
            {
                if (string.IsNullOrEmpty(t.Expected))
                {
                    o.Reason = "falta a primeira linha \"" + ExpectPrefix + " <texto>\"";
                }
                else if (returned == "Program returned: 0")
                {
                    o.Reason = "devia falhar com \"" + t.Expected + "\", mas terminou sem erro";
                }
                else if (!text.Contains(t.Expected))
                {
                    o.Reason = "devia falhar com \"" + t.Expected + "\"";
                }
                else if (p.ExitCode == 0)
                {
                    o.Reason = "a mensagem apareceu, mas o código de saída foi 0";
                }
                else
                {
                    o.Passed = true;
                }
                return o;
            }

            if (returned == "Program returned: 0" && p.ExitCode == 0)
            {
                o.Passed = true;
            }
            else if (returned == null)
            {
                o.Reason = "o programa não terminou (código de saída " + p.ExitCode + ")";
            }
            else if (returned.StartsWith("Program returned ERROR"))
            {
                o.Reason = "erro: " + returned.Substring("Program returned ERROR:".Length).Trim();
            }
            else
            {
                string count = returned.Substring("Program returned:".Length).Trim();
                o.Reason = count + " assert(s) falharam";
            }
            return o;
        }

        static int RunBenchmarks(string interpreter, string programs_dir, List<string> filters, int times, int timeout_seconds, bool save)
        {
            string dir = Path.Combine(programs_dir, "benchmarks");
            if (!Directory.Exists(dir))
            {
                Console.WriteLine("Não achei lightning_programs/benchmarks.");
                return 2;
            }
            List<string> files = Directory.GetFiles(dir, "*.ltn").OrderBy(f => f, StringComparer.Ordinal)
                .Where(f => filters.Count == 0 || filters.Any(x => Path.GetFileNameWithoutExtension(f).Contains(x)))
                .ToList();

            string commit = Git(programs_dir, "rev-parse --short HEAD") ?? "?";
            string branch = Git(programs_dir, "rev-parse --abbrev-ref HEAD") ?? "?";
            Console.WriteLine($"Benchmarks em {branch} {commit}, {times} vezes cada.\n");
            Console.WriteLine($"{"benchmark",-14} {"melhor",8} {"mediana",8}");

            int failed = 0;
            List<string> rows = new List<string>();
            foreach (string file in files)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                TestCase t = new TestCase { Path = "benchmarks/" + Path.GetFileName(file), Name = "benchmarks/" + name };
                List<long> ms = new List<long>();
                string error = null;
                for (int k = 0; k < times && error == null; k++)
                {
                    Outcome o = Run(interpreter, programs_dir, t, timeout_seconds);
                    if (!o.Passed) error = o.Reason;
                    else ms.Add(Measured(o));
                }
                if (error != null)
                {
                    failed++;
                    Console.WriteLine($"{name,-14} FALHOU: {error}");
                    continue;
                }
                ms.Sort();
                long best = ms[0];
                long median = ms[ms.Count / 2];
                Console.WriteLine($"{name,-14} {best,6} ms {median,6} ms");
                rows.Add(string.Join("\t", DateTime.Now.ToString("yyyy-MM-dd HH:mm"), branch, commit, name, best, median));
            }

            if (save && rows.Count > 0)
            {
                string results = Path.Combine(dir, "resultados.tsv");
                if (!File.Exists(results))
                    File.WriteAllText(results, "data\tbranch\tcommit\tbenchmark\tmelhor_ms\tmediana_ms\n");
                File.AppendAllLines(results, rows);
                Console.WriteLine("\nSalvo em benchmarks/resultados.tsv");
            }
            return failed == 0 ? 0 : 1;
        }

        // A benchmark that prints "tempo_ms: <n>" measures itself, without the
        // time to start the process; otherwise use the wall time of the process.
        static long Measured(Outcome o)
        {
            foreach (string raw in o.Output.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("tempo_ms:") && double.TryParse(line.Substring(9).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
                    return (long)v;
            }
            return o.Milliseconds;
        }

        static string Git(string dir, string arguments)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo("git", arguments)
                {
                    WorkingDirectory = dir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using Process p = Process.Start(info);
                string output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                return p.ExitCode == 0 ? output : null;
            }
            catch
            {
                return null;
            }
        }

        // Tira da saída as linhas que o interpretador sempre imprime no fim.
        static IEnumerable<string> Interesting(string output)
        {
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (line.StartsWith("Program returned")) continue;
                if (line.StartsWith("table [map [{stack_count")) continue;
                if (line == "Logger has exited :)") continue;
                if (line.StartsWith("assert assert_counter")) continue;
                yield return line;
            }
        }
    }
}
