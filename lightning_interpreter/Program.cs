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
            if (args.Length != 1)
            {
                Console.WriteLine("Usage: lightning_interpreter [script]");
                Environment.Exit(64);
            }
            else if (args.Length == 1)
            {
                Environment.Exit(RunFile(args[0]));
            }
        }

        static int RunFile(string path)
        {
            string input;
            try
            {
                using (var sr = new StreamReader(path))
                {
                    input = sr.ReadToEnd();
                }
                string name = lightningPath.ModuleName(path);
                return Run(input, name);
            }
            catch (IOException e)
            {
                Console.WriteLine("The file could not be read:");
                Console.WriteLine(e.Message);
                Environment.Exit(65);
                return -1;
            }
        }

        static void PrintErrors(List<string> p_errors)
        {
            if (p_errors == null) return;
            foreach (string error in p_errors)
                Console.WriteLine("  - " + error);
        }

        static int Run(string input, string name)
        {
            Scanner scanner = new Scanner(input, name);
            List<Token> tokens = scanner.Tokens;
            if (scanner.HasScanned == false) {
                Console.WriteLine("Scanner Error!");
                PrintErrors(scanner.Errors);
                return 1;
            }

            Parser parser = new Parser(tokens, name);
            Node program = parser.ParsedTree;
            if (parser.HasParsed == false) {
                Console.WriteLine("Parser Error!");
                PrintErrors(parser.Errors);
                return 1;
            }

            Compiler chunker = new Compiler(program, name, Prelude.GetPrelude());
            Chunk chunk = chunker.Chunk;
            if (chunker.HasChunked == true)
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

                // Print Global variable errors
                // Unit errors_unit = vm.GetGlobal(chunk, "errors");
                // if (errors_unit.Type == UnitType.Integer)
                //     Console.WriteLine("Total errors in test: " + errors_unit.integerValue);
                return exit_code;
            }
            else
            {
                Console.WriteLine("Compiler Error!");
                PrintErrors(chunker.Errors);
                return 1;
            }
            return 0;
        }
    }
}
