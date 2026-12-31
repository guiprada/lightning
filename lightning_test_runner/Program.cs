// Executor da suíte de testes da Lightning.
//
// Roda cada arquivo de lightning_programs/tests/<categoria>/*.ltn (e *.ltna, o IR
// em texto) em um processo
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
//   --compilado                compila cada teste para .ltnc (-c), confere que o IR
//                              (.ltna, -d e -a) devolve o mesmo bytecode, roda o .ltnc
//                              e confere que arquivos .ltnc estragados são recusados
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
        public int ExitCode;
    }

    static class Program
    {
        const string ErrorsFolder = "erros";
        const string SupportFolder = "apoio";
        const string ExpectPrefix = "// espera:";
        const string ExpectPrefixIR = "; espera:";   // em arquivos de IR (.ltna)

        static int Main(string[] args)
        {
            string interpreter = null;
            int timeout_seconds = 60;
            bool list_only = false;
            bool verbose = false;
            bool benchmarks = false;
            bool save = false;
            bool compiled = false;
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
                    case "--compilado":
                    case "--compiled":
                        compiled = true;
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
            string compiled_dir = null;
            if (compiled)
            {
                compiled_dir = Path.Combine(Path.GetTempPath(), "lightning_ltnc_" + Environment.ProcessId);
                Directory.CreateDirectory(compiled_dir);
                Console.WriteLine("Modo compilado: cada teste vira .ltnc antes de rodar");
            }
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

                Outcome o = compiled_dir == null
                    ? Run(interpreter, programs_dir, t, timeout_seconds)
                    : RunCompiled(interpreter, programs_dir, t, timeout_seconds, compiled_dir);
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

            int checks = 0;
            if (compiled_dir != null)
            {
                Console.WriteLine("formato .ltnc");
                foreach ((string name, bool passed, string reason) in CheckDamagedFiles(interpreter, programs_dir, compiled_dir, timeout_seconds))
                {
                    checks++;
                    if (passed)
                        Console.WriteLine($"  ok      {name}");
                    else
                    {
                        failed++;
                        Console.WriteLine($"  FALHOU  {name}: {reason}");
                    }
                }
                try { Directory.Delete(compiled_dir, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine($"{tests.Count + checks - failed} passaram, {failed} falharam ({total_ms} ms)");
            return failed == 0 ? 0 : 1;
        }

        // Compiles the test to a .ltnc file, then runs the file. A test in
        // erros/ may stop at compile time: then the compiler's output is what
        // must hold the expected text.
        static Outcome RunCompiled(string interpreter, string programs_dir, TestCase t, int timeout_seconds, string compiled_dir)
        {
            string output_path = Path.Combine(compiled_dir, t.Name.Replace('/', '_') + ".ltnc");
            Outcome c = Run(interpreter, programs_dir, t, timeout_seconds, new[] { "-c", t.Path, "-o", output_path });
            if (c.ExitCode != 0 || !File.Exists(output_path))
            {
                if (t.ExpectsError && !string.IsNullOrEmpty(t.Expected) && c.Output.Contains(t.Expected) && c.ExitCode != 0)
                    return new Outcome { Passed = true, Output = c.Output, Milliseconds = c.Milliseconds };
                return new Outcome { Passed = false, Reason = "não compilou para .ltnc (código " + c.ExitCode + ")", Output = c.Output, Milliseconds = c.Milliseconds };
            }
            // The IR must give back the same bytecode: .ltnc -> .ltna -> .ltnc.
            string ir_path = Path.ChangeExtension(output_path, ".ltna");
            string back_path = output_path + ".2";
            Outcome d = Run(interpreter, programs_dir, t, timeout_seconds, new[] { "-d", output_path, "-o", ir_path });
            Outcome a = d.ExitCode == 0
                ? Run(interpreter, programs_dir, t, timeout_seconds, new[] { "-a", ir_path, "-o", back_path })
                : d;
            if (a.ExitCode != 0 || !File.Exists(back_path))
                return new Outcome { Passed = false, Reason = "a ida e volta pelo IR falhou", Output = a.Output, Milliseconds = c.Milliseconds };
            if (!File.ReadAllBytes(output_path).AsSpan().SequenceEqual(File.ReadAllBytes(back_path)))
                return new Outcome { Passed = false, Reason = "a ida e volta pelo IR mudou o bytecode (" + ir_path + ")", Output = "", Milliseconds = c.Milliseconds };

            TestCase run = new TestCase { Path = output_path, Name = t.Name, ExpectsError = t.ExpectsError, Expected = t.Expected };
            Outcome o = Run(interpreter, programs_dir, run, timeout_seconds);
            o.Milliseconds += c.Milliseconds;
            return o;
        }

        // A .ltnc file that is cut short, from another format version or with
        // a data address out of range must be refused with a message, never run.
        static List<(string, bool, string)> CheckDamagedFiles(string interpreter, string programs_dir, string compiled_dir, int timeout_seconds)
        {
            List<(string, bool, string)> results = new List<(string, bool, string)>();
            string source = Path.Combine(compiled_dir, "formato.ltn");
            File.WriteAllText(source, "var x = \"ola\"\nfunction f(a) { return a + 1 }\nreturn f(1) - 2\n");
            string good = Path.Combine(compiled_dir, "formato.ltnc");
            Outcome c = Run(interpreter, programs_dir, new TestCase { Path = source, Name = "formato" }, timeout_seconds, new[] { "-c", source, "-o", good });
            if (c.ExitCode != 0 || !File.Exists(good))
            {
                results.Add(("compilar o exemplo", false, "o compilador falhou: " + string.Join(" / ", Interesting(c.Output))));
                return results;
            }
            byte[] bytes = File.ReadAllBytes(good);
            results.Add(Expect(interpreter, programs_dir, compiled_dir, timeout_seconds, "arquivo inteiro roda", bytes, null));

            byte[] truncated = bytes.Take(bytes.Length / 2).ToArray();
            results.Add(Expect(interpreter, programs_dir, compiled_dir, timeout_seconds, "arquivo cortado é recusado", truncated, "Compiled file is truncated"));

            byte[] version = (byte[])bytes.Clone();
            version[4] = 0xFF;
            results.Add(Expect(interpreter, programs_dir, compiled_dir, timeout_seconds, "outra versão do formato é recusada", version, "format version"));

            // The main body ends the file: 8 bytes per instruction, then 8 per
            // position. Point the first LOAD_DATA of main past the data.
            results.Add(ExpectBadAddress(interpreter, programs_dir, compiled_dir, timeout_seconds, bytes));

            // require of a compiled module, with a module global its function changes
            string module_source = Path.Combine(compiled_dir, "modulo.ltn");
            string module_compiled = Path.Combine(compiled_dir, "modulo.ltnc");
            File.WriteAllText(module_source,
                "var contador = 10\nvar m = [:]\nm.soma = function(a) { contador = contador + a; return contador }\nreturn m\n");
            Outcome mc = Run(interpreter, programs_dir, new TestCase { Path = module_source, Name = "modulo" }, timeout_seconds, new[] { "-c", module_source, "-o", module_compiled });
            if (mc.ExitCode != 0)
                results.Add(("require de módulo .ltnc", false, "o módulo não compilou: " + string.Join(" / ", Interesting(mc.Output))));
            else
            {
                string main_source = "var m = require(\"" + module_compiled.Replace("\\", "/") + "\")\nvar a = m.soma(5)\nvar b = m.soma(1)\nreturn a + b - 31\n";
                results.Add(ExpectSource(interpreter, programs_dir, compiled_dir, timeout_seconds, "require de módulo .ltnc", main_source, null));

                string renamed = Path.Combine(compiled_dir, "outro_nome.ltnc");
                File.Copy(module_compiled, renamed, true);
                string renamed_source = "var m = require(\"" + renamed.Replace("\\", "/") + "\")\nreturn 0\n";
                results.Add(ExpectSource(interpreter, programs_dir, compiled_dir, timeout_seconds, "módulo .ltnc com outro nome é recusado", renamed_source, "compiled as module"));
            }
            return results;
        }

        static (string, bool, string) ExpectBadAddress(string interpreter, string programs_dir, string compiled_dir, int timeout_seconds, byte[] bytes)
        {
            const string name = "endereço de dado fora do lugar é recusado";
            // Search backwards for the main body's instruction count n such that
            // 4 + 16 n bytes reach exactly the end of the file.
            for (int n = 1; n < 100000; n++)
            {
                int start = bytes.Length - 16 * n - 4;
                if (start < 0) break;
                if (BitConverter.ToUInt32(bytes, start) != (uint)n) continue;
                for (int i = 0; i < n; i++)
                {
                    int at = start + 4 + 8 * i;
                    if (BitConverter.ToUInt16(bytes, at) == 0) // LOAD_DATA
                    {
                        byte[] copy = (byte[])bytes.Clone();
                        copy[at + 2] = 0xFF;
                        copy[at + 3] = 0xFF;
                        return Expect(interpreter, programs_dir, compiled_dir, timeout_seconds, name, copy, "points past the data");
                    }
                }
            }
            return (name, false, "não achei um LOAD_DATA no corpo principal do exemplo");
        }

        static (string, bool, string) ExpectSource(string interpreter, string programs_dir, string compiled_dir, int timeout_seconds, string name, string source, string expected)
        {
            string path = Path.Combine(compiled_dir, "principal.ltn");
            File.WriteAllText(path, source);
            Outcome o = Run(interpreter, programs_dir, new TestCase { Path = path, Name = name }, timeout_seconds);
            if (expected == null)
                return o.Passed ? (name, true, null) : (name, false, o.Reason + ": " + string.Join(" / ", Interesting(o.Output)));
            if (o.ExitCode == 0)
                return (name, false, "devia recusar com \"" + expected + "\", mas rodou");
            if (!o.Output.Contains(expected))
                return (name, false, "devia recusar com \"" + expected + "\": " + string.Join(" / ", Interesting(o.Output)));
            return (name, true, null);
        }

        static (string, bool, string) Expect(string interpreter, string programs_dir, string compiled_dir, int timeout_seconds, string name, byte[] bytes, string expected)
        {
            string path = Path.Combine(compiled_dir, "caso.ltnc");
            File.WriteAllBytes(path, bytes);
            Outcome o = Run(interpreter, programs_dir, new TestCase { Path = path, Name = name }, timeout_seconds);
            if (expected == null)
                return o.Passed ? (name, true, null) : (name, false, o.Reason);
            if (o.ExitCode == 0)
                return (name, false, "devia recusar com \"" + expected + "\", mas rodou");
            if (!o.Output.Contains(expected))
                return (name, false, "devia recusar com \"" + expected + "\": " + string.Join(" / ", Interesting(o.Output)));
            return (name, true, null);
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
                IEnumerable<string> files = Directory.GetFiles(category_dir, "*.ltn")
                    .Concat(Directory.GetFiles(category_dir, "*.ltna"))
                    .Distinct() // no Windows, "*.ltn" também pega .ltna
                    .OrderBy(f => f, StringComparer.Ordinal);
                foreach (string file in files)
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
                        else if (first.StartsWith(ExpectPrefixIR))
                            t.Expected = first.Substring(ExpectPrefixIR.Length).Trim();
                    }
                    tests.Add(t);
                }
            }
            return tests;
        }

        static Outcome Run(string interpreter, string programs_dir, TestCase t, int timeout_seconds, string[] arguments = null)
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
            if (arguments != null)
                foreach (string argument in arguments) info.ArgumentList.Add(argument);
            else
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
                return new Outcome { Passed = false, Reason = $"passou do tempo limite de {timeout_seconds} s", Output = output.ToString(), Milliseconds = watch.ElapsedMilliseconds, ExitCode = -1 };
            }
            p.WaitForExit();
            watch.Stop();

            string text = output.ToString();
            Outcome o = new Outcome { Output = text, Milliseconds = watch.ElapsedMilliseconds, ExitCode = p.ExitCode };
            if (arguments != null)
                return o;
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
