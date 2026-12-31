// Entry points the browser playground calls through JSExport.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;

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
    // FunctionUnit.Native). Off with SetNative(false).
    static bool native = true;

    [JSExport]
    public static void SetNative(bool p_on) { native = p_on; }

    // what the last run compiled to wasm, for the page to show
    static string lastNative = "";
    [JSExport]
    public static string LastNative() { return lastNative; }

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
        List<string> attached = new List<string>();
        foreach (Unit d in p_chunk.GetData)
        {
            if (d.UnitType != UnitType.Function) continue;
            FunctionUnit f = (FunctionUnit)d.heapUnitValue;
            if (!compiled.Exported.Contains(f.Name)) continue;
            string name = f.Name;
            Func<long[], long> call;
            switch (f.Arity)
            {
                case 0: call = a => Call0(name); break;
                case 1: call = a => Call1(name, a[0]); break;
                case 2: call = a => Call2(name, a[0], a[1]); break;
                case 3: call = a => Call3(name, a[0], a[1], a[2]); break;
                default: continue;
            }
            f.Native = a =>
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
            if (!attached.Contains(name))
                attached.Add(name);
        }
        lastNative = string.Join(", ", attached);
    }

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

    // The IDE: runs p_snippet over an image (see lightningCompiler.Image).
    // p_state is a JSON object, name -> Celeste literal. Returns JSON:
    // {ok, saida, valor, erro, estado: {name: literal}, nomes: [[name, kind]], wasm}.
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
            if (!string.IsNullOrWhiteSpace(p_state))
                using (JsonDocument doc = JsonDocument.Parse(p_state))
                    foreach (JsonProperty p in doc.RootElement.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String)
                            state[p.Name] = p.Value.GetString();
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
        using MemoryStream buffer = new MemoryStream();
        using (Utf8JsonWriter w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", result.Ok);
            w.WriteString("saida", output.ToString());
            w.WriteString("valor", result.Value);
            w.WriteString("erro", result.Error);
            w.WriteString("wasm", lastNative);
            w.WriteStartObject("estado");
            foreach (KeyValuePair<string, string> e in result.State)
                w.WriteString(e.Key, e.Value);
            w.WriteEndObject();
            w.WriteStartArray("nomes");
            foreach (KeyValuePair<string, string> n in result.Names)
            {
                w.WriteStartArray();
                w.WriteStringValue(n.Key);
                w.WriteStringValue(n.Value);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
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
