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
            if (args.Length == 1 && args[0] != "-c" && args[0] != "--compilar")
            {
                Environment.Exit(RunFile(args[0]));
            }
            else if ((args.Length == 2 || args.Length == 4) && (args[0] == "-c" || args[0] == "--compilar"))
            {
                string output = null;
                if (args.Length == 4)
                {
                    if (args[2] != "-o") Usage();
                    output = args[3];
                }
                Environment.Exit(CompileFile(args[1], output));
            }
            else
                Usage();
        }

        static void Usage()
        {
            Console.WriteLine("Usage: lightning_interpreter [script.ltn | program.ltnc]");
            Console.WriteLine("       lightning_interpreter -c script.ltn [-o program.ltnc]");
            Environment.Exit(64);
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

        static int RunFile(string path)
        {
            if (ChunkFile.IsCompiledFile(path))
            {
                Chunk compiled;
                try
                {
                    compiled = ChunkFile.Load(path, Prelude.GetPrelude());
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine("Load Error!");
                    Console.WriteLine("  - " + e.Message);
                    return 1;
                }
                return RunChunk(compiled);
            }
            string input = ReadSource(path);
            string name = lightningPath.ModuleName(path);
            Chunk chunk = Compile(input, name);
            if (chunk == null)
                return 1;
            return RunChunk(chunk);
        }

        static int CompileFile(string path, string output)
        {
            string input = ReadSource(path);
            string name = lightningPath.ModuleName(path);
            Chunk chunk = Compile(input, name);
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
