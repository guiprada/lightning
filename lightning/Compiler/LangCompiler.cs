using System;
using System.Collections.Generic;
using System.IO;

using lightningAST;
using lightningChunk;
using lightningPrelude;
using lightningUnit;
using lightningVM;

namespace lightningCompiler
{
    // A source that starts with "#lang name" is compiled by the compiler
    // written in Celeste (lightning_programs/compilador), which hands it to
    // the reader registered for that language and returns the IR.
    public static class LangCompiler
    {
        public static bool IsLang(string p_source)
        {
            return p_source != null && p_source.StartsWith("#lang ");
        }

        // The compiler written in Celeste, loaded once per home folder: a VM
        // that ran the driver below and the function it returned. Loading it
        // (compiling its modules and running their top level) costs more than
        // compiling a small program with it, so later #lang sources reuse it.
        // Forget() drops it, for when the modules change.
        static readonly object loaded_lock = new object();
        static string loaded_home;
        static VM loaded_vm;
        static Unit loaded_compile;

        public static void Forget()
        {
            lock (loaded_lock)
            {
                loaded_home = null;
                loaded_vm = null;
            }
        }

        const string Driver =
            "var compilador = require(\"compilador/compilador.ltn\")\n" +
            "return function(fonte, nome) {\n" +
            "    var r = compilador.compilar(fonte, nome)\n" +
            "    if (r:is_error()) { return \"!\" .. r:get_error() }\n" +
            "    return r:unwrap()\n" +
            "}\n";

        // p_home is the folder that holds compilador/compilador.ltn. Returns
        // null and sets p_error when the source does not compile.
        public static Chunk Compile(string p_source_path, string p_name, string p_home, out string p_error)
        {
            p_error = null;
            string source;
            try
            {
                source = File.ReadAllText(p_source_path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                p_error = e.Message;
                return null;
            }
            return CompileSource(source, p_name, p_home, out p_error);
        }

        public static Chunk CompileSource(string p_source, string p_name, string p_home, out string p_error)
        {
            p_error = null;
            string home = Path.GetFullPath(p_home);
            Unit result;
            lock (loaded_lock)
            {
                string old = Directory.GetCurrentDirectory();
                try
                {
                    Directory.SetCurrentDirectory(home);
                    if (loaded_vm == null || loaded_home != home)
                    {
                        loaded_vm = null;
                        Scanner scanner = new Scanner(Driver, "lang");
                        Parser parser = new Parser(scanner.Tokens, "lang");
                        Compiler chunker = new Compiler(parser.ParsedTree, "lang", Prelude.GetPrelude());
                        Chunk driver_chunk = chunker.Chunk;
                        if (driver_chunk == null || !chunker.HasChunked)
                        {
                            p_error = "could not build the #lang driver";
                            return null;
                        }
                        VM vm = new VM(driver_chunk);
                        ResultUnit loaded = vm.ProtectedRun();
                        if (!loaded.HasValue || (loaded.Value.UnitType != UnitType.Closure && loaded.Value.UnitType != UnitType.Function))
                        {
                            p_error = loaded.E != null ? loaded.E.Message : "could not load the compiler written in Celeste";
                            return null;
                        }
                        loaded_vm = vm;
                        loaded_home = home;
                        loaded_compile = loaded.Value;
                    }
                    try
                    {
                        result = loaded_vm.CallFunction(loaded_compile, new List<Unit> { new Unit(p_source), new Unit(p_name) });
                    }
                    catch (Exception e)
                    {
                        // a failure inside may leave the VM in any state: load it again next time
                        loaded_vm = null;
                        p_error = e.Message;
                        return null;
                    }
                }
                finally
                {
                    Directory.SetCurrentDirectory(old);
                }
            }
            if (result.UnitType != UnitType.String)
            {
                p_error = "the compiler returned no IR";
                return null;
            }
            string ir = ((StringUnit)result.heapUnitValue).content;
            if (ir.StartsWith("!"))
            {
                p_error = ir.Substring(1);
                if (p_error.StartsWith("System.Exception: "))
                    p_error = p_error.Substring("System.Exception: ".Length);
                return null;
            }
            try
            {
                return ChunkText.Read(ir, Prelude.GetPrelude());
            }
            catch (FormatException e)
            {
                p_error = "IR: " + e.Message;
                return null;
            }
        }

        // LIGHTNING_HOME, or the first folder holding compilador/compilador.ltn
        // found going up from each start folder (also looking into
        // lightning_programs/).
        public static string FindHome(params string[] p_starts)
        {
            string marker = Path.Combine("compilador", "compilador.ltn");
            string env = Environment.GetEnvironmentVariable("LIGHTNING_HOME");
            if (env != null && File.Exists(Path.Combine(env, marker)))
                return Path.GetFullPath(env);
            foreach (string start in p_starts)
            {
                if (string.IsNullOrEmpty(start))
                    continue;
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
    }
}
