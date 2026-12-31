using System;
using System.Collections.Generic;
using System.IO;

using lightningTools;
using lightningVM;
using lightningCompiler;
using lightningAST;
using lightningChunk;
using lightningPrelude;
using lightningUnit;
namespace interpreter
{
    class Program
    {
        static void Main(string[] args)
        {
            if (args.Length == 1 && !args[0].StartsWith("-"))
                Environment.Exit(RunFile(args[0]));

            if (args.Length != 2 && args.Length != 4)
                Usage();
            string output = null;
            if (args.Length == 4)
            {
                if (args[2] != "-o") Usage();
                output = args[3];
            }
            switch (args[0])
            {
                case "-c":
                case "--compilar":
                    Environment.Exit(CompileFile(args[1], output));
                    break;
                case "-d":
                case "--desmontar":
                    Environment.Exit(DisassembleFile(args[1], output));
                    break;
                case "-a":
                case "--montar":
                    Environment.Exit(AssembleFile(args[1], output));
                    break;
                default:
                    Usage();
                    break;
            }
        }

        static void Usage()
        {
            Console.WriteLine("Usage: lightning_interpreter <file>          run a .ltn script, a .ltnc program or a .ltna IR file");
            Console.WriteLine("       lightning_interpreter -c <file.ltn|.ltna> [-o out.ltnc]   compile to bytecode");
            Console.WriteLine("       lightning_interpreter -d <file.ltn|.ltnc> [-o out.ltna]   write the IR (to the screen without -o)");
            Console.WriteLine("       lightning_interpreter -a <file.ltna> [-o out.ltnc]        same as -c for an IR file");
            Environment.Exit(64);
        }

        // Any of the three kinds of file, as a Chunk. Prints the error and
        // returns null when it can not be read.
        static Chunk LoadAny(string path)
        {
            if (ChunkFile.IsCompiledFile(path))
            {
                try
                {
                    return ChunkFile.Load(path, Prelude.GetPrelude());
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine("Load Error!");
                    Console.WriteLine("  - " + e.Message);
                    return null;
                }
            }
            string input = ReadSource(path);
            if (ChunkText.LooksLikeIR(input))
            {
                try
                {
                    return ChunkText.Read(input, Prelude.GetPrelude());
                }
                catch (FormatException e)
                {
                    Console.WriteLine("IR Error!");
                    Console.WriteLine("  - " + e.Message);
                    return null;
                }
            }
            if (input.StartsWith("#lang "))
                return CompileLang(path, lightningPath.ModuleName(path));
            return Compile(input, lightningPath.ModuleName(path));
        }

        // A source that starts with "#lang name" is compiled by the compiler
        // written in Celeste (lightning_programs/compilador), which hands it
        // to the reader registered for that language and returns the IR.
        static Chunk CompileLang(string path, string name)
        {
            string home = FindCompilerHome(path);
            if (home == null)
            {
                Console.WriteLine("Compiler Error!");
                Console.WriteLine("  - #lang needs compilador/compilador.ltn: run from lightning_programs or set LIGHTNING_HOME to it");
                return null;
            }
            string full = Path.GetFullPath(path).Replace('\\', '/');
            string driver =
                "var compilador = require(\"compilador/compilador.ltn\")\n" +
                "var r = compilador.compilar(file.load(" + ChunkText.Quote(full) + "):unwrap(), " + ChunkText.Quote(name) + ")\n" +
                "if (r:is_error()) { return \"!\" .. r:get_error() }\n" +
                "return r:unwrap()\n";
            string old = Directory.GetCurrentDirectory();
            ResultUnit result;
            try
            {
                Directory.SetCurrentDirectory(home);
                Chunk driver_chunk = Compile(driver, "lang");
                if (driver_chunk == null)
                    return null;
                result = new VM(driver_chunk).ProtectedRun();
            }
            finally
            {
                Directory.SetCurrentDirectory(old);
            }
            if (!result.HasValue || result.Value.UnitType != UnitType.String)
            {
                Console.WriteLine("Compiler Error!");
                Console.WriteLine("  - " + (result.E != null ? result.E.Message : "the compiler returned no IR"));
                return null;
            }
            string ir = ((StringUnit)result.Value.heapUnitValue).content;
            if (ir.StartsWith("!"))
            {
                Console.WriteLine("Compiler Error!");
                Console.WriteLine("  - " + ir.Substring(1));
                return null;
            }
            try
            {
                return ChunkText.Read(ir, Prelude.GetPrelude());
            }
            catch (FormatException e)
            {
                Console.WriteLine("IR Error!");
                Console.WriteLine("  - " + e.Message);
                return null;
            }
        }

        // LIGHTNING_HOME, or the first folder holding compilador/compilador.ltn
        // found going up from the current folder, the file's folder and the
        // interpreter's folder (also looking into lightning_programs/).
        static string FindCompilerHome(string path)
        {
            string marker = Path.Combine("compilador", "compilador.ltn");
            string env = Environment.GetEnvironmentVariable("LIGHTNING_HOME");
            if (env != null && File.Exists(Path.Combine(env, marker)))
                return Path.GetFullPath(env);
            string[] starts = {
                Directory.GetCurrentDirectory(),
                Path.GetDirectoryName(Path.GetFullPath(path)),
                AppContext.BaseDirectory
            };
            foreach (string start in starts)
            {
                for (DirectoryInfo d = new DirectoryInfo(start); d != null; d = d.Parent)
                {
                    if (File.Exists(Path.Combine(d.FullName, marker)))
                        return d.FullName;
                    string programs = Path.Combine(d.FullName, "lightning_programs");
                    if (File.Exists(Path.Combine(programs, marker)))
                        return programs;
                }
            }
            return null;
        }

        static int RunFile(string path)
        {
            Chunk chunk = LoadAny(path);
            return chunk == null ? 1 : RunChunk(chunk);
        }

        static int CompileFile(string path, string output)
        {
            Chunk chunk = LoadAny(path);
            if (chunk == null)
                return 1;
            output ??= System.IO.Path.ChangeExtension(path, ChunkFile.Extension);
            try
            {
                ChunkFile.Save(chunk, output);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                Console.WriteLine("Could not write " + output + ": " + e.Message);
                return 1;
            }
            Console.WriteLine("Compiled " + path + " -> " + output);
            return 0;
        }

        static int AssembleFile(string path, string output)
        {
            return CompileFile(path, output);
        }

        static int DisassembleFile(string path, string output)
        {
            Chunk chunk = LoadAny(path);
            if (chunk == null)
                return 1;
            string text;
            try
            {
                text = ChunkText.Write(chunk);
            }
            catch (FormatException e)
            {
                Console.WriteLine("Could not write the IR: " + e.Message);
                return 1;
            }
            if (output == null)
            {
                Console.Write(text);
                return 0;
            }
            try
            {
                File.WriteAllText(output, text);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Console.WriteLine("Could not write " + output + ": " + e.Message);
                return 1;
            }
            Console.WriteLine("Wrote " + path + " -> " + output);
            return 0;
        }

        static string ReadSource(string path)
        {
            try
            {
                using (var sr = new StreamReader(path))
                    return sr.ReadToEnd();
            }
            catch (IOException e)
            {
                Console.WriteLine("The file could not be read:");
                Console.WriteLine(e.Message);
                Environment.Exit(65);
                return null;
            }
        }

        static void PrintErrors(List<string> p_errors)
        {
            if (p_errors == null) return;
            foreach (string error in p_errors)
                Console.WriteLine("  - " + error);
        }

        static Chunk Compile(string input, string name)
        {
            Scanner scanner = new Scanner(input, name);
            List<Token> tokens = scanner.Tokens;
            if (scanner.HasScanned == false) {
                Console.WriteLine("Scanner Error!");
                PrintErrors(scanner.Errors);
                return null;
            }

            Parser parser = new Parser(tokens, name);
            Node program = parser.ParsedTree;
            if (parser.HasParsed == false) {
                Console.WriteLine("Parser Error!");
                PrintErrors(parser.Errors);
                return null;
            }

            Compiler chunker = new Compiler(program, name, Prelude.GetPrelude());
            Chunk chunk = chunker.Chunk; // compiles on first access
            if (chunk == null || chunker.HasChunked == false)
            {
                Console.WriteLine("Compiler Error!");
                PrintErrors(chunker.Errors);
                return null;
            }
            return chunk;
        }

        static int RunChunk(Chunk chunk)
        {
            VM vm = new VM(chunk);
            ResultUnit result = vm.ProtectedRun();
            int exit_code = (!result.HasValue && result.E != null) ? 1 : 0;
            if (result.HasValue)
                Console.WriteLine("Program returned: " + result.Value);
            else if (result.E != null)
                Console.WriteLine("Program returned ERROR: " + result.E.Message);
            else
                Console.WriteLine("Program returned: (void)");

            // Print modules
            Unit machine_modules = chunk.GetUnitFromTable("machine", "modules");
            Console.WriteLine(vm.ProtectedCallFunction(machine_modules, null));

            // Print memory_use
            Unit machine_memory_use = chunk.GetUnitFromTable("machine", "memory_use");
            Console.WriteLine(vm.ProtectedCallFunction(machine_memory_use, null));

            return exit_code;
        }
    }
}
