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
                case "-w":
                case "--wasm":
                    Environment.Exit(WasmFile(args[1], output));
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
            Console.WriteLine("       lightning_interpreter -w <file.ltn|.ltnc|.ltna> [-o out.wasm] the integer functions as a WebAssembly module");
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
            if (LangCompiler.IsLang(input))
                return CompileLang(path, lightningPath.ModuleName(path));
            return Compile(input, lightningPath.ModuleName(path));
        }

        static Chunk CompileLang(string path, string name)
        {
            string home = LangCompiler.FindHome(Directory.GetCurrentDirectory(),
                Path.GetDirectoryName(Path.GetFullPath(path)), AppContext.BaseDirectory);
            if (home == null)
            {
                Console.WriteLine("Compiler Error!");
                Console.WriteLine("  - #lang needs compilador/compilador.ltn: run from lightning_programs or set LIGHTNING_HOME to it");
                return null;
            }
            Chunk chunk = LangCompiler.Compile(path, name, home, out string error);
            if (chunk == null)
            {
                Console.WriteLine("Compiler Error!");
                Console.WriteLine("  - " + error);
            }
            return chunk;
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

        // The functions that use only integers, as a .wasm module (see
        // lightning/Compiler/WasmBackend.cs); says which were left out and why.
        static int WasmFile(string path, string output)
        {
            Chunk chunk = LoadAny(path);
            if (chunk == null)
                return 1;
            WasmBackend.Result result = WasmBackend.Compile(chunk);
            output ??= Path.ChangeExtension(path, ".wasm");
            try
            {
                File.WriteAllBytes(output, result.Module);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Console.WriteLine("Could not write " + output + ": " + e.Message);
                return 1;
            }
            Console.WriteLine("wasm: " + output + " (" + result.Module.Length + " bytes), exports: " +
                (result.Exported.Count == 0 ? "none" : string.Join(", ", result.Exported)));
            foreach (KeyValuePair<string, string> skipped in result.Skipped)
                Console.WriteLine("  left out: " + skipped.Key + " (" + skipped.Value + ")");
            return 0;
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

            if (Environment.GetEnvironmentVariable("LIGHTNING_JIT_STATS") == "1")
                Console.WriteLine(Jit.Stats());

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
