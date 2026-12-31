// Entry points the browser playground calls through JSExport.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;

using lightningAST;
using lightningChunk;
using lightningCompiler;
using lightningPrelude;
using lightningUnit;
using lightningVM;

public static partial class Playground
{
    public static void Main() { }

    // Puts a module where require() finds it (the in-memory file system).
    [JSExport]
    public static void AddModule(string p_path, string p_source)
    {
        string dir = Path.GetDirectoryName(p_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(p_path, p_source);
    }

    // Runs a program and returns everything it printed, then one last line
    // that starts with "@@" and says how it ended.
    [JSExport]
    public static string Run(string p_source)
    {
        StringWriter output = new StringWriter();
        TextWriter previous = Console.Out;
        Console.SetOut(output);
        Prelude.OutputWriter = output;
        try
        {
            string name = "playground";
            if (LangCompiler.IsLang(p_source))
            {
                // the compiler written in Celeste is among the modules
                // (compilador/, linguagens/) that the page adds at start
                File.WriteAllText("playground_lang.ltn", p_source);
                Chunk lang_chunk = LangCompiler.Compile("playground_lang.ltn", name, Directory.GetCurrentDirectory(), out string error);
                if (lang_chunk == null)
                    return Finish(output, "@@erro Compiler Error! " + error, null);
                return RunChunk(output, lang_chunk);
            }
            Scanner scanner = new Scanner(p_source, name);
            List<Token> tokens = scanner.Tokens;
            if (!scanner.HasScanned)
                return Finish(output, "@@erro Scanner Error!", scanner.Errors);

            Parser parser = new Parser(tokens, name);
            Node program = parser.ParsedTree;
            if (!parser.HasParsed)
                return Finish(output, "@@erro Parser Error!", parser.Errors);

            Compiler chunker = new Compiler(program, name, Prelude.GetPrelude());
            Chunk chunk = chunker.Chunk;
            if (!chunker.HasChunked)
                return Finish(output, "@@erro Compiler Error!", chunker.Errors);

            return RunChunk(output, chunk);
        }
        catch (Exception e)
        {
            return Finish(output, "@@erro " + e.Message, null);
        }
        finally
        {
            Console.SetOut(previous);
            Prelude.OutputWriter = null;
        }
    }

    static string RunChunk(StringWriter p_output, Chunk p_chunk)
    {
        VM vm = new VM(p_chunk);
        ResultUnit result = vm.ProtectedRun();
        if (result.HasValue)
            return Finish(p_output, "@@ok " + result.Value, null);
        if (result.E != null)
            return Finish(p_output, "@@erro " + result.E.Message, null);
        return Finish(p_output, "@@ok (void)", null);
    }

    static string Finish(StringWriter p_output, string p_status, List<string> p_errors)
    {
        if (p_errors != null)
            foreach (string error in p_errors)
                p_output.WriteLine("  - " + error);
        p_output.Write(p_status);
        return p_output.ToString();
    }
}
