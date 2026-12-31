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

        // p_home is the folder that holds compilador/compilador.ltn. Returns
        // null and sets p_error when the source does not compile.
        public static Chunk Compile(string p_source_path, string p_name, string p_home, out string p_error)
        {
            p_error = null;
            string full = Path.GetFullPath(p_source_path).Replace('\\', '/');
            string driver =
                "var compilador = require(\"compilador/compilador.ltn\")\n" +
                "var r = compilador.compilar(file.load(" + ChunkText.Quote(full) + "):unwrap(), " + ChunkText.Quote(p_name) + ")\n" +
                "if (r:is_error()) { return \"!\" .. r:get_error() }\n" +
                "return r:unwrap()\n";
            string old = Directory.GetCurrentDirectory();
            ResultUnit result;
            try
            {
                Directory.SetCurrentDirectory(p_home);
                Scanner scanner = new Scanner(driver, "lang");
                Parser parser = new Parser(scanner.Tokens, "lang");
                Compiler chunker = new Compiler(parser.ParsedTree, "lang", Prelude.GetPrelude());
                Chunk driver_chunk = chunker.Chunk;
                if (driver_chunk == null || !chunker.HasChunked)
                {
                    p_error = "could not build the #lang driver";
                    return null;
                }
                result = new VM(driver_chunk).ProtectedRun();
            }
            finally
            {
                Directory.SetCurrentDirectory(old);
            }
            if (!result.HasValue || result.Value.UnitType != UnitType.String)
            {
                p_error = result.E != null ? result.E.Message : "the compiler returned no IR";
                return null;
            }
            string ir = ((StringUnit)result.Value.heapUnitValue).content;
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
