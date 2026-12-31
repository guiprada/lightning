using System;
using System.Collections.Generic;

using lightningUnit;
using lightningVM;
using lightningChunk;
using lightningCompiler;
using lightningAST;
using lightningTools;
using lightningExceptions;

namespace lightningPrelude
{
    // The `ir` table: Celeste programs that generate Celeste IR (a compiler
    // written in Celeste, or a new language) run it with ir.run, and can ask
    // the C# compiler for its IR of the same source with ir.of to compare.
    //
    //   ir.run(text)    reads the IR, checks it and runs it; returns what its
    //                   main returns (a table or function becomes a module,
    //                   as with eval)
    //   ir.of(source)   the IR the built-in compiler makes for a source string
    //   ir.check(text)  "" when the IR reads and checks fine, else the error
    //   ir.globals()    names of the prelude's global slots, in order
    public class LightningIR
    {
        public static TableUnit GetTableUnit()
        {
            TableUnit ir = new TableUnit();

            Unit Run(VM p_vm)
            {
                string text = p_vm.GetString(0);
                Chunk chunk;
                try
                {
                    chunk = ChunkText.Read(text, p_vm.Prelude);
                }
                catch (FormatException e)
                {
                    throw new Exception("IR Error! " + e.Message);
                }
                VM imported_vm = new VM(chunk);
                ResultUnit result = imported_vm.ProtectedRun();
                if (result.HasValue)
                {
                    if (result.Value.UnitType == UnitType.Table || result.Value.UnitType == UnitType.Function)
                        Prelude.MakeModule(result.Value, chunk.ModuleName, p_vm, imported_vm);
                    return result.Value;
                }
                if (result.E != null)
                    throw new Exception("Code execution was not OK! (ir " + chunk.ModuleName + "): " + result.E.Message);
                throw Exceptions.code_execution_error;
            }
            ir.Set("run", new IntrinsicUnit("ir_run", Run, 1));

            Unit Check(VM p_vm)
            {
                try
                {
                    ChunkText.Read(p_vm.GetString(0), p_vm.Prelude);
                    return new Unit("");
                }
                catch (FormatException e)
                {
                    return new Unit(e.Message);
                }
            }
            ir.Set("check", new IntrinsicUnit("ir_check", Check, 1));

            Unit Of(VM p_vm)
            {
                string source = p_vm.GetString(0);
                string name = "ir_of";
                Scanner scanner = new Scanner(source, name);
                List<Token> tokens = scanner.Tokens;
                if (scanner.HasScanned == false)
                    throw Exceptions.Detailed(Exceptions.scanner_error, "ir.of", scanner.Errors);
                Parser parser = new Parser(tokens, name);
                Node program = parser.ParsedTree;
                if (parser.HasParsed == false)
                    throw Exceptions.Detailed(Exceptions.parser_error, "ir.of", parser.Errors);
                Compiler compiler = new Compiler(program, name, p_vm.Prelude);
                Chunk chunk = compiler.Chunk;
                if (chunk == null || compiler.HasChunked == false)
                    throw Exceptions.Detailed(Exceptions.compiler_error, "ir.of", compiler.Errors);
                return new Unit(ChunkText.Write(chunk));
            }
            ir.Set("of", new IntrinsicUnit("ir_of", Of, 1));

            // Names of the global slots the prelude fills, in order: a
            // compiler written in Celeste uses them to tell a prelude global
            // (write_line, math...) from an undeclared variable.
            Unit Globals(VM p_vm)
            {
                TableUnit names = new TableUnit();
                foreach (IntrinsicUnit intrinsic in p_vm.Prelude.intrinsics)
                    names.Push(new Unit(intrinsic.Name));
                foreach (KeyValuePair<string, TableUnit> entry in p_vm.Prelude.tables)
                    names.Push(new Unit(entry.Key));
                return new Unit(names);
            }
            ir.Set("globals", new IntrinsicUnit("ir_globals", Globals, 0));

            return ir;
        }
    }
}
