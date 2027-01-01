// Entry points the browser playground calls through JSExport.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Text;

using lightningAST;
using lightningChunk;
using lightningCompiler;
using lightningPrelude;
using lightningUnit;
using lightningVM;

public static partial class Playground
{
    public static void Main() { }

    // The functions of a program that use only integers are compiled to a
    // wasm module (WasmBackend), which the page's JavaScript instantiates;
    // the VM calls them there when all arguments are integers (see
    // FunctionUnit.Natives). Off with SetNative(false).
    static bool native = true;

    [JSExport]
    public static void SetNative(bool p_on) { native = p_on; }

    // what the last run compiled to wasm, for the page to show
    static string lastNative = "";
    [JSExport]
    public static string LastNative() { return lastNative; }

    // The wasm module's imports celeste.math and celeste.mathi (see
    // WasmBackend): the same LightningMath code the VM's math table runs.
    [JSExport]
    public static double MathOp(int p_function, double p_a, double p_b) { return LightningMath.Apply(p_function, p_a, p_b); }
    [JSExport]
    [return: JSMarshalAs<JSType.BigInt>]
    public static long MathOpInteger(int p_function, double p_a, double p_b) { return LightningMath.ApplyInteger(p_function, p_a, p_b); }

    [JSImport("load", "celeste-wasm")]
    internal static partial bool LoadWasm(byte[] p_module);
    [JSImport("call0", "celeste-wasm")]
    [return: JSMarshalAs<JSType.BigInt>]
    internal static partial long Call0(string p_name);
    [JSImport("call1", "celeste-wasm")]
    [return: JSMarshalAs<JSType.BigInt>]
    internal static partial long Call1(string p_name, [JSMarshalAs<JSType.BigInt>] long p_a);
    [JSImport("call2", "celeste-wasm")]
    [return: JSMarshalAs<JSType.BigInt>]
    internal static partial long Call2(string p_name, [JSMarshalAs<JSType.BigInt>] long p_a, [JSMarshalAs<JSType.BigInt>] long p_b);
    [JSImport("call3", "celeste-wasm")]
    [return: JSMarshalAs<JSType.BigInt>]
    internal static partial long Call3(string p_name, [JSMarshalAs<JSType.BigInt>] long p_a, [JSMarshalAs<JSType.BigInt>] long p_b, [JSMarshalAs<JSType.BigInt>] long p_c);

    static void AttachNative(Chunk p_chunk)
    {
        lastNative = "";
        if (!native)
            return;
        WasmBackend.Result compiled;
        try
        {
            compiled = WasmBackend.Compile(p_chunk);
        }
        catch (Exception)
        {
            return; // the VM runs everything
        }
        if (compiled.Exported.Count == 0)
            return;
        try
        {
            if (!LoadWasm(compiled.Module))
                return;
        }
        catch (Exception)
        {
            return; // no wasm loader on this page
        }
        Dictionary<string, List<WasmBackend.Variant>> variants = new Dictionary<string, List<WasmBackend.Variant>>();
        foreach (WasmBackend.Variant v in compiled.Variants)
        {
            if (!variants.TryGetValue(v.Function, out List<WasmBackend.Variant> list))
                variants[v.Function] = list = new List<WasmBackend.Variant>();
            list.Add(v);
        }
        List<string> attached = new List<string>();
        foreach (Unit d in p_chunk.GetData)
        {
            if (d.UnitType != UnitType.Function) continue;
            FunctionUnit f = (FunctionUnit)d.heapUnitValue;
            if (f.Arity > 3 || !variants.TryGetValue(f.Name, out List<WasmBackend.Variant> list)) continue;
            NativeCall[] natives = new NativeCall[1 << f.Arity];
            foreach (WasmBackend.Variant v in list)
            {
                int mask = 0;
                for (int a = 0; a < v.Parameters.Length; a++)
                    if (v.Parameters[a] == 'f') mask |= 1 << a;
                natives[mask] = new NativeCall { Call = Wrap(v.Export, f.Arity), FloatResult = v.Result == 'f' };
            }
            f.Natives = natives;
            if (!attached.Contains(f.Name))
                attached.Add(f.Name);
        }
        lastNative = string.Join(", ", attached);
    }

    static Func<long[], long> Wrap(string p_export, int p_arity)
    {
        Func<long[], long> call;
        switch (p_arity)
        {
            case 0: call = a => Call0(p_export); break;
            case 1: call = a => Call1(p_export, a[0]); break;
            case 2: call = a => Call2(p_export, a[0], a[1]); break;
            default: call = a => Call3(p_export, a[0], a[1], a[2]); break;
        }
        return a =>
        {
            try
            {
                return call(a);
            }
            catch (JSException e)
            {
                string message = e.Message.StartsWith("Error: ") ? e.Message.Substring(7) : e.Message;
                // the browser's stack is shorter than the VM's: the call
                // (which changes nothing outside) runs again in the VM
                if (message == "celeste-wasm: stack")
                    throw new VM.NativeUnavailable();
                throw new Exception(message);
            }
        };
    }

    // Puts a module where require() finds it (the in-memory file system).
    [JSExport]
    public static void AddModule(string p_path, string p_source)
    {
        string dir = Path.GetDirectoryName(p_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(p_path, p_source);
        LangCompiler.Forget(); // the compiler written in Celeste may be among them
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

    // The IDE: runs p_snippet over an image (see lightningCompiler.Image).
    // p_state has one "name<TAB>literal" per line (literals never hold a raw
    // newline or tab). Returns JSON:
    // {ok, saida, valor, erro, wasm, estado: {name: literal}, nomes: [[name, kind]]}.
    // The JSON is written by hand so the page doesn't download System.Text.Json.
    [JSExport]
    public static string RunImage(string p_definitions, string p_state, string p_snippet)
    {
        StringWriter output = new StringWriter();
        TextWriter previous = Console.Out;
        Console.SetOut(output);
        Prelude.OutputWriter = output;
        Image.Result result;
        lastNative = "";
        try
        {
            Dictionary<string, string> state = new Dictionary<string, string>();
            foreach (string line in (p_state ?? "").Split('\n'))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0)
                    state[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
            result = Image.Run(p_definitions, state, p_snippet, AttachNative);
        }
        catch (Exception e)
        {
            result = new Image.Result { Error = e.Message };
        }
        finally
        {
            Console.SetOut(previous);
            Prelude.OutputWriter = null;
        }
        StringBuilder w = new StringBuilder("{");
        w.Append("\"ok\":").Append(result.Ok ? "true" : "false");
        w.Append(",\"saida\":"); Json(w, output.ToString());
        w.Append(",\"valor\":"); Json(w, result.Value);
        w.Append(",\"erro\":"); Json(w, result.Error);
        w.Append(",\"wasm\":"); Json(w, lastNative);
        w.Append(",\"estado\":{");
        bool first = true;
        foreach (KeyValuePair<string, string> e in result.State)
        {
            if (!first) w.Append(',');
            Json(w, e.Key); w.Append(':'); Json(w, e.Value);
            first = false;
        }
        w.Append("},\"nomes\":[");
        first = true;
        foreach (KeyValuePair<string, string> n in result.Names)
        {
            if (!first) w.Append(',');
            w.Append('['); Json(w, n.Key); w.Append(','); Json(w, n.Value); w.Append(']');
            first = false;
        }
        return w.Append("]}").ToString();
    }

    static void Json(StringBuilder p_out, string p_text)
    {
        p_out.Append('"');
        foreach (char c in p_text ?? "")
        {
            switch (c)
            {
                case '"': p_out.Append("\\\""); break;
                case '\\': p_out.Append("\\\\"); break;
                case '\n': p_out.Append("\\n"); break;
                case '\r': p_out.Append("\\r"); break;
                case '\t': p_out.Append("\\t"); break;
                default:
                    if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        p_out.Append("\\u").Append(((int)c).ToString("x4"));
                    else
                        p_out.Append(c);
                    break;
            }
        }
        p_out.Append('"');
    }

    static string RunChunk(StringWriter p_output, Chunk p_chunk)
    {
        AttachNative(p_chunk);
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
