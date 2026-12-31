using System;
using System.Collections.Generic;
using System.Text;

using lightningChunk;
using lightningPrelude;
using lightningUnit;
using lightningVM;

namespace lightningCompiler
{
    // A WebAssembly backend: turns the functions of a program that work with
    // numbers into a .wasm module, which the browser (or any wasm engine)
    // compiles to machine code.
    //
    // Each function is compiled once for every mix of integer and float
    // arguments that works (a variant; up to 3 parameters, so at most 8
    // variants): the parameter types are fixed, and the types of everything
    // else follow from them, as Celeste never mixes integers and floats in an
    // operation. A variant whose code would need a mix (where the VM raises
    // an error) is left out, and so is one that uses anything else: strings,
    // tables, closures, globals other than the module's functions, the math
    // table, to_float and to_integer, or a path that ends without returning
    // a value. A function
    // with no variant left is reported as left out.
    //
    // math.sqroot is wasm's own f64.sqrt (exact, as in .NET). The other math
    // functions (sin, pow, mod, ...) are calls to two functions the module
    // imports, celeste.math (number, a, b) -> f64 and celeste.mathi (number,
    // a, b) -> i64, which the host answers with LightningMath.Apply and
    // ApplyInteger, so a value is the same digit for digit as in the VM.
    //
    // Values carry no type tag: the caller picks the variant by the types of
    // the arguments it has (VM.TryNative). The variant with integer
    // parameters and an integer result is exported under the function's own
    // name, with i64 parameters and result. Every other variant is exported as
    // name$<parameters>_<result>, one letter per type (i for an integer, f
    // for a float), also with i64 parameters and result: a float travels as
    // its bits (f64.reinterpret), so callers need only one kind of call.
    //
    // What the code may use: number constants, its parameters and local
    // variables (integers, floats or booleans), + - * / (integer division
    // traps on zero, where the VM raises an error) and their immediate forms,
    // comparisons, not, and, or, if/while/for (any jumps), and calls to
    // other functions of the module by their global name.
    //
    // Control flow goes through a dispatch loop over the function's basic
    // blocks (block i's code follows the i-th nested `block`, a `br_table`
    // jumps to the block in $pc), so any jumps the IR has work, with the
    // straight runs compiled as plain wasm code.
    public static class WasmBackend
    {
        public class Variant
        {
            public string Function;
            public string Parameters; // one letter per parameter, i or f
            public char Result;       // i, f
            public string Export;
        }

        public class Result
        {
            public byte[] Module;
            // the exported names, every variant's
            public List<string> Exported = new List<string>();
            public List<Variant> Variants = new List<Variant>();
            // functions with no variant, and why the all-integer one failed
            public Dictionary<string, string> Skipped = new Dictionary<string, string>();
            // whether the module imports celeste.math and celeste.mathi
            public bool Imports;
        }

        enum T { I64, I32, F64, Callee }

        const int MaxTypedArity = 3;

        class Candidate
        {
            public string Name;
            public FunctionUnit Function;
            public int Mask; // bit a set: parameter a is a float
            public T Result = T.I64;
            public string Key => Name + "#" + Mask;
            public string Parameters
            {
                get
                {
                    StringBuilder s = new StringBuilder();
                    for (int a = 0; a < Function.Arity; a++)
                        s.Append((Mask & (1 << a)) != 0 ? 'f' : 'i');
                    return s.ToString();
                }
            }
        }

        // what a variant's code turned out to return, when it differs from
        // the guess it was compiled with
        class Outcome
        {
            public byte[] Body;
            public string Reason;
            public T? Returns; // set when the body returns another type
        }

        public static Result Compile(Chunk p_chunk)
        {
            Result result = new Result();
            Dictionary<string, FunctionUnit> functions = new Dictionary<string, FunctionUnit>();
            List<FunctionUnit> every_function = new List<FunctionUnit>();
            foreach (Unit d in p_chunk.GetData)
                if (d.UnitType == UnitType.Function)
                {
                    FunctionUnit f = (FunctionUnit)d.heapUnitValue;
                    every_function.Add(f);
                    if (!functions.ContainsKey(f.Name))
                        functions[f.Name] = f;
                }
            Dictionary<int, string> global_names = new Dictionary<int, string>();
            foreach (KeyValuePair<string, Operand> g in p_chunk.GlobalVariablesAddresses)
                global_names[g.Value] = g.Key;

            // a global that is assigned somewhere may not hold the function
            HashSet<int> assigned = new HashSet<int>();
            List<List<Instruction>> bodies_all = new List<List<Instruction>> { p_chunk.Body };
            foreach (FunctionUnit f in every_function) bodies_all.Add(f.Body);
            foreach (List<Instruction> body in bodies_all)
                foreach (Instruction ins in body)
                    if (ins.opCode == OpCode.ASSIGN_GLOBAL)
                        assigned.Add(ins.opA);

            // math.pi, math.e and math.sqroot are known only if the math
            // table can not change: every use reads a field by its name right
            // away, and no code that comes later (eval, require) runs
            bool floats = typeof(Float) == typeof(double);
            bool math = floats;
            foreach (List<Instruction> body in bodies_all)
                for (int pc = 0; pc < body.Count && math; pc++)
                {
                    Instruction ins = body[pc];
                    if (ins.opCode != OpCode.LOAD_GLOBAL || !global_names.TryGetValue(ins.opA, out string g))
                        continue;
                    if (g == "eval" || g == "require")
                        math = false;
                    else if (g == "math")
                    {
                        if (assigned.Contains(ins.opA) || pc + 2 >= body.Count ||
                            body[pc + 1].opCode != OpCode.LOAD_DATA || p_chunk.GetData[body[pc + 1].opA].UnitType != UnitType.String ||
                            body[pc + 2].opCode != OpCode.GET || body[pc + 2].opA != 1)
                            math = false;
                    }
                }

            // the math functions that go through the imports
            bool imports = false;
            if (math)
                foreach (List<Instruction> body in bodies_all)
                    for (int pc = 0; pc + 1 < body.Count; pc++)
                        if (body[pc].opCode == OpCode.LOAD_GLOBAL && global_names.TryGetValue(body[pc].opA, out string tg) && tg == "to_integer")
                            imports = true;
                        else if (body[pc].opCode == OpCode.LOAD_GLOBAL && global_names.TryGetValue(body[pc].opA, out string g) && g == "math")
                        {
                            string field = p_chunk.GetData[body[pc + 1].opA].ToString();
                            if (field != "sqroot" && (Array.IndexOf(LightningMath.FloatFunctions, field) >= 0 || Array.IndexOf(LightningMath.IntegerFunctions, field) >= 0))
                                imports = true;
                        }
            int offset = imports ? 2 : 0; // imported functions come first

            // the candidates: every mix of parameter types
            List<string> names = new List<string>(functions.Keys);
            names.Sort(StringComparer.Ordinal);
            List<Candidate> alive = new List<Candidate>();
            foreach (string n in names)
            {
                FunctionUnit f = functions[n];
                int masks = f.Arity <= MaxTypedArity && floats ? 1 << f.Arity : 1;
                for (int m = 0; m < masks; m++)
                    alive.Add(new Candidate { Name = n, Function = f, Mask = m });
            }

            // drop candidates (and fix result types) until every one left compiles
            Dictionary<string, byte[]> bodies = new Dictionary<string, byte[]>();
            Dictionary<string, string> first_reason = new Dictionary<string, string>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                bodies.Clear();
                Dictionary<string, Candidate> by_key = new Dictionary<string, Candidate>();
                Dictionary<string, int> index = new Dictionary<string, int>();
                for (int i = 0; i < alive.Count; i++) { by_key[alive[i].Key] = alive[i]; index[alive[i].Key] = i; }
                foreach (Candidate c in alive)
                {
                    Outcome o = Function(c, p_chunk.GetData, global_names, assigned, index, by_key, floats, math, offset);
                    if (o.Body != null)
                    {
                        bodies[c.Key] = o.Body;
                        continue;
                    }
                    if (o.Returns != null && c.Result == T.I64 && o.Returns == T.F64)
                        c.Result = T.F64; // compile it again, and its callers
                    else
                    {
                        alive.Remove(c);
                        if (c.Mask == 0 && !first_reason.ContainsKey(c.Name))
                            first_reason[c.Name] = o.Reason;
                    }
                    changed = true;
                    break;
                }
            }

            HashSet<string> with_variant = new HashSet<string>();
            foreach (Candidate c in alive)
            {
                with_variant.Add(c.Name);
                char r = c.Result == T.F64 ? 'f' : 'i';
                string export = c.Mask == 0 && r == 'i' ? c.Name : c.Name + "$" + c.Parameters + "_" + r;
                result.Variants.Add(new Variant { Function = c.Name, Parameters = c.Parameters, Result = r, Export = export });
                result.Exported.Add(export);
            }
            foreach (string n in names)
                if (!with_variant.Contains(n))
                    result.Skipped[n] = first_reason.TryGetValue(n, out string why) ? why : "no variant";
            result.Module = Module(alive, bodies, imports);
            result.Imports = imports;
            return result;
        }

        // ---- one variant

        static Outcome Function(Candidate p_candidate, List<Unit> p_data, Dictionary<int, string> p_globals,
            HashSet<int> p_assigned, Dictionary<string, int> p_index, Dictionary<string, Candidate> p_candidates, bool p_floats, bool p_math, int p_offset)
        {
            Outcome outcome = new Outcome();
            FunctionUnit function = p_candidate.Function;
            List<Instruction> body = function.Body;
            Outcome Fail(string p_why) { outcome.Body = null; outcome.Reason = p_why; return outcome; }
            foreach (Instruction i in body)
                if (i.opCode == OpCode.CLOSE_CLOSURE) return Fail("closure");
            string why = null;
            Jit.Scope[][] states = Jit.Analyse(body, ref why);
            if (states == null) return Fail(why ?? "control flow");
            int n = body.Count;
            int arity = function.Arity;
            T result_type = p_candidate.Result;
            T? returned_other = null;

            // basic blocks: a block starts at 0, at every jump target and after
            // every jump or return
            bool[] start = new bool[n + 1];
            start[0] = true;
            for (int pc = 0; pc < n; pc++)
            {
                if (states[pc] == null) continue;
                Instruction ins = body[pc];
                switch (ins.opCode)
                {
                    case OpCode.JUMP: start[pc + ins.opA] = true; start[pc + 1] = true; break;
                    case OpCode.JUMP_IF_NOT_TRUE: start[pc + ins.opA] = true; start[pc + 1] = true; break;
                    case OpCode.JUMP_BACK: start[pc - ins.opA] = true; start[pc + 1] = true; break;
                    case OpCode.RETURN: start[pc + 1] = true; break;
                }
            }
            List<int> block_starts = new List<int>();
            int[] block_of = new int[n + 1];
            for (int pc = 0; pc < n; pc++)
            {
                if (start[pc]) block_starts.Add(pc);
                block_of[pc] = block_starts.Count - 1;
            }
            int k = block_starts.Count;

            // locals: the parameters, then the variables (numbered as they are
            // declared), then the scratch ones, which are numbered at the end
            // and written as fixed 5-byte LEBs to be patched
            Dictionary<long, int> locals = new Dictionary<long, int>();
            List<T> local_types = new List<T>();
            for (int a = 0; a < arity; a++)
                local_types.Add((p_candidate.Mask & (1 << a)) != 0 ? T.F64 : T.I64);
            long Key(Jit.Scope[] p_state, int p_index, int p_shift)
            {
                int id = p_state[p_state.Length - 1 - p_shift].id;
                return ((long)id << 16) | (uint)p_index;
            }
            int declared_params = 0;

            List<byte> code = new List<byte>();
            List<T> stack = new List<T>();
            List<string> slot_names = new List<string>();
            List<T> slot_types = new List<T>();
            List<(int at, int slot)> patches = new List<(int, int)>();
            void SlotRef(byte p_op, string p_name, T p_type)
            {
                int s = slot_names.IndexOf(p_name);
                if (s < 0) { s = slot_names.Count; slot_names.Add(p_name); slot_types.Add(p_type); }
                code.Add(p_op);
                patches.Add((code.Count, s));
                code.AddRange(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x00 });
            }
            void Pc(byte p_op) => SlotRef(p_op, "pc", T.I32);
            void Cond(byte p_op) => SlotRef(p_op, "cond", T.I32);
            void Scratch(byte p_op, T p_type, int p_i) => SlotRef(p_op, "s" + p_type + ":" + p_i, p_type);
            void CarryRef(byte p_op, int p_depth, T p_type) => SlotRef(p_op, "c" + p_type + ":" + p_depth, p_type);

            // a value that crosses into another block (as `a and b` leaves its
            // result for the jump after it) goes through a carry local: one per
            // stack depth and type
            List<T>[] entry = new List<T>[k];
            bool Carry(params int[] p_blocks)
            {
                foreach (T t in stack)
                    if (t == T.Callee) return false;
                foreach (int target in p_blocks)
                {
                    if (entry[target] == null)
                        entry[target] = new List<T>(stack);
                    else if (!Same(entry[target], stack))
                        return false;
                }
                for (int d = stack.Count - 1; d >= 0; d--)
                    CarryRef(0x21, d, stack[d]);
                stack.Clear();
                return true;
            }
            bool Same(List<T> a, List<T> b)
            {
                if (a.Count != b.Count) return false;
                for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
                return true;
            }
            T Top() => stack.Count == 0 ? T.Callee : stack[stack.Count - 1];
            bool Pop(T p_type)
            {
                if (stack.Count == 0 || stack[stack.Count - 1] != p_type) return false;
                stack.RemoveAt(stack.Count - 1);
                return true;
            }
            bool PopNumber(out T p_type)
            {
                p_type = Top();
                if (p_type != T.I64 && p_type != T.F64) return false;
                stack.RemoveAt(stack.Count - 1);
                return true;
            }
            List<string> callees = new List<string>(); // pending callees: a function's name, or math.<field>

            code.Add(0x03); code.Add(0x40); // loop $dispatch
            for (int b = k - 1; b >= 0; b--) { code.Add(0x02); code.Add(0x40); } // block x k
            Pc(0x20); // local.get $pc
            code.Add(0x0E); Leb(code, (uint)k); // br_table
            for (int b = 0; b < k; b++) Leb(code, (uint)b);
            Leb(code, (uint)(k - 1));

            for (int b = 0; b < k; b++)
            {
                code.Add(0x0B); // end of block b: its code follows
                int first = block_starts[b];
                int last = b + 1 < k ? block_starts[b + 1] - 1 : n - 1;
                int depth_to_loop = k - 1 - b; // br depth of the dispatch loop from here
                if (stack.Count != 0) return Fail("value across a jump");
                if (entry[b] == null) entry[b] = new List<T>();
                for (int d = 0; d < entry[b].Count; d++)
                {
                    CarryRef(0x20, d, entry[b][d]);
                    stack.Add(entry[b][d]);
                }
                bool ended = false;
                for (int pc = first; pc <= last && !ended; pc++)
                {
                    Instruction ins = body[pc];
                    if (states[pc] == null) continue;
                    string reason = null;
                    bool Goto(int p_target)
                    {
                        if (p_target >= n) { reason = "jump out"; return false; }
                        if (!Carry(block_of[p_target])) { reason = "values across a jump"; return false; }
                        if (block_of[p_target] == b + 1 && pc == last) return true; // falls through
                        code.Add(0x41); Sleb(code, block_of[p_target]); // i32.const
                        Pc(0x21);
                        code.Add(0x0C); Leb(code, (uint)depth_to_loop); // br $dispatch
                        return true;
                    }
                    bool Arith(byte p_i64, byte p_f64)
                    {
                        if (!PopNumber(out T b_type) || !Pop(b_type)) { reason = ins.opCode + " of a mix of types"; return false; }
                        code.Add(b_type == T.I64 ? p_i64 : p_f64); stack.Add(b_type);
                        return true;
                    }
                    bool Compare(byte p_i64, byte p_f64, byte p_i32)
                    {
                        T t = Top();
                        if (t == T.I32 && p_i32 != 0)
                        {
                            if (!Pop(T.I32) || !Pop(T.I32)) { reason = ins.opCode + " of a mix of types"; return false; }
                            code.Add(p_i32); stack.Add(T.I32);
                            return true;
                        }
                        if (!PopNumber(out t) || !Pop(t)) { reason = ins.opCode + " of a mix of types"; return false; }
                        code.Add(t == T.I64 ? p_i64 : p_f64); stack.Add(T.I32);
                        return true;
                    }
                    bool Immediate(byte p_op, bool p_compare)
                    {
                        // the immediate is an integer: a float here is a mix
                        if (!Pop(T.I64)) { reason = ins.opCode + " of a non-integer"; return false; }
                        code.Add(0x42); Sleb(code, ins.opA); code.Add(p_op);
                        stack.Add(p_compare ? T.I32 : T.I64);
                        return true;
                    }
                    bool ok = true;
                    switch (ins.opCode)
                    {
                        case OpCode.OPEN_ENV:
                        case OpCode.CLOSE_ENV:
                        case OpCode.RETURN_SET:
                            break;
                        case OpCode.DECLARE_VARIABLE:
                            {
                                Jit.Scope[] after = states[pc + 1];
                                long key = Key(after, after[after.Length - 1].count - 1, 0);
                                if (declared_params < arity && stack.Count == 0)
                                {
                                    // the prologue: the k-th declaration takes the k-th argument
                                    locals[key] = declared_params;
                                    declared_params++;
                                    break;
                                }
                                T t = Top();
                                if (t != T.I64 && t != T.F64 && t != T.I32) { reason = "declared value"; ok = false; break; }
                                stack.RemoveAt(stack.Count - 1);
                                if (!locals.TryGetValue(key, out int l))
                                {
                                    l = local_types.Count;
                                    local_types.Add(t);
                                    locals[key] = l;
                                }
                                else if (local_types[l] != t) { reason = "variable changes type"; ok = false; break; }
                                code.Add(0x21); Leb(code, (uint)l); // local.set
                                break;
                            }
                        case OpCode.LOAD_VARIABLE:
                            {
                                if (!locals.TryGetValue(Key(states[pc], ins.opA, ins.opB), out int l)) { reason = "variable read before its declaration"; ok = false; break; }
                                code.Add(0x20); Leb(code, (uint)l);
                                stack.Add(local_types[l]);
                                break;
                            }
                        case OpCode.ASSIGN_VARIABLE:
                            {
                                if (!locals.TryGetValue(Key(states[pc], ins.opA, ins.opB), out int l)) { reason = "variable assigned before its declaration"; ok = false; break; }
                                T t = local_types[l];
                                if (!Pop(t)) { reason = "variable changes type"; ok = false; break; }
                                if (ins.opC != VM.ASSIGN)
                                {
                                    if (t == T.I32) { reason = "assign operator on a boolean"; ok = false; break; }
                                    byte op;
                                    switch (ins.opC)
                                    {
                                        case VM.ADDITION_ASSIGN: op = t == T.I64 ? (byte)0x7C : (byte)0xA0; break;
                                        case VM.SUBTRACTION_ASSIGN: op = t == T.I64 ? (byte)0x7D : (byte)0xA1; break;
                                        case VM.MULTIPLICATION_ASSIGN: op = t == T.I64 ? (byte)0x7E : (byte)0xA2; break;
                                        case VM.DIVISION_ASSIGN: op = t == T.I64 ? (byte)0x7F : (byte)0xA3; break;
                                        default: reason = "assign operator"; ok = false; op = 0; break;
                                    }
                                    if (!ok) break;
                                    Scratch(0x21, t, 0); code.Add(0x20); Leb(code, (uint)l); Scratch(0x20, t, 0); code.Add(op);
                                }
                                code.Add(0x22); Leb(code, (uint)l); // local.tee
                                stack.Add(t);
                                break;
                            }
                        case OpCode.LOAD_DATA:
                            {
                                Unit v = p_data[ins.opA];
                                if (v.IsInteger) { code.Add(0x42); Sleb(code, v.integerValue); stack.Add(T.I64); }
                                else if (v.IsFloat && p_floats) { code.Add(0x44); F64(code, v.floatValue); stack.Add(T.F64); }
                                else { reason = "constant of type " + v.UnitType; ok = false; }
                                break;
                            }
                        case OpCode.LOAD_TRUE: code.Add(0x41); Sleb(code, 1); stack.Add(T.I32); break;
                        case OpCode.LOAD_FALSE: code.Add(0x41); Sleb(code, 0); stack.Add(T.I32); break;
                        case OpCode.POP:
                            if (stack.Count == 0) { reason = "pop of nothing"; ok = false; break; }
                            if (Top() == T.Callee) { reason = "unused function"; ok = false; break; }
                            code.Add(0x1A); // drop
                            stack.RemoveAt(stack.Count - 1);
                            break;
                        case OpCode.DUP:
                            {
                                T t = Top();
                                if (t != T.I64 && t != T.F64 && t != T.I32) { reason = "dup"; ok = false; break; }
                                Scratch(0x22, t, 0); Scratch(0x20, t, 0);
                                stack.Add(t);
                                break;
                            }
                        case OpCode.ADD: ok = Arith(0x7C, 0xA0); break;
                        case OpCode.SUBTRACT: ok = Arith(0x7D, 0xA1); break;
                        case OpCode.MULTIPLY: ok = Arith(0x7E, 0xA2); break;
                        case OpCode.DIVIDE: ok = Arith(0x7F, 0xA3); break;
                        case OpCode.EQUALS: ok = Compare(0x51, 0x61, 0x46); break;
                        case OpCode.NOT_EQUALS: ok = Compare(0x52, 0x62, 0x47); break;
                        case OpCode.LESS: ok = Compare(0x53, 0x63, 0); break;
                        case OpCode.GREATER: ok = Compare(0x55, 0x64, 0); break;
                        case OpCode.LESS_EQUALS: ok = Compare(0x57, 0x65, 0); break;
                        case OpCode.GREATER_EQUALS: ok = Compare(0x59, 0x66, 0); break;
                        case OpCode.ADD_IMMEDIATE: ok = Immediate(0x7C, false); break;
                        case OpCode.SUBTRACT_IMMEDIATE: ok = Immediate(0x7D, false); break;
                        case OpCode.MULTIPLY_IMMEDIATE: ok = Immediate(0x7E, false); break;
                        case OpCode.EQUALS_IMMEDIATE: ok = Immediate(0x51, true); break;
                        case OpCode.NOT_EQUALS_IMMEDIATE: ok = Immediate(0x52, true); break;
                        case OpCode.LESS_IMMEDIATE: ok = Immediate(0x53, true); break;
                        case OpCode.GREATER_IMMEDIATE: ok = Immediate(0x55, true); break;
                        case OpCode.LESS_EQUALS_IMMEDIATE: ok = Immediate(0x57, true); break;
                        case OpCode.GREATER_EQUALS_IMMEDIATE: ok = Immediate(0x59, true); break;
                        case OpCode.NEGATE:
                            {
                                if (!PopNumber(out T t)) { reason = "negate"; ok = false; break; }
                                if (t == T.I64) { Scratch(0x21, t, 0); code.Add(0x42); Sleb(code, 0); Scratch(0x20, t, 0); code.Add(0x7D); }
                                else code.Add(0x9A); // f64.neg
                                stack.Add(t);
                                break;
                            }
                        case OpCode.NOT:
                            if (!Pop(T.I32)) { reason = "not of a non-boolean"; ok = false; break; }
                            code.Add(0x45); stack.Add(T.I32); // i32.eqz
                            break;
                        case OpCode.AND:
                        case OpCode.OR:
                            if (!Pop(T.I32) || !Pop(T.I32)) { reason = "and/or of non-booleans"; ok = false; break; }
                            code.Add(ins.opCode == OpCode.AND ? (byte)0x71 : (byte)0x72); stack.Add(T.I32);
                            break;
                        case OpCode.LOAD_GLOBAL:
                            {
                                p_globals.TryGetValue(ins.opA, out string name);
                                if (name == "math" && p_math)
                                {
                                    // LOAD_DATA "<field>", GET 1 follow (checked before)
                                    string field = p_data[body[pc + 1].opA].ToString();
                                    if (states[pc + 1] == null || states[pc + 2] == null || block_of[pc + 2] != b) { reason = "math"; ok = false; break; }
                                    pc += 2;
                                    if (field == "pi" || field == "e")
                                    {
                                        code.Add(0x44); F64(code, field == "pi" ? Math.PI : Math.E);
                                        stack.Add(T.F64);
                                    }
                                    else if (field == "sqroot" || Array.IndexOf(LightningMath.FloatFunctions, field) >= 0 || Array.IndexOf(LightningMath.IntegerFunctions, field) >= 0)
                                    {
                                        callees.Add("math." + field);
                                        stack.Add(T.Callee);
                                    }
                                    else { reason = "math." + field; ok = false; }
                                    break;
                                }
                                if ((name == "to_float" || name == "to_integer") && p_math && !p_assigned.Contains(ins.opA))
                                {
                                    callees.Add("prelude." + name);
                                    stack.Add(T.Callee);
                                    break;
                                }
                                if (name == null || p_assigned.Contains(ins.opA) || !HasAny(p_candidates, name))
                                {
                                    reason = "global " + (name ?? ("#" + ins.opA));
                                    ok = false;
                                    break;
                                }
                                callees.Add(name);
                                stack.Add(T.Callee);
                                break;
                            }
                        case OpCode.CALL:
                            {
                                if (!Pop(T.Callee)) { reason = "call of a value"; ok = false; break; }
                                string name = callees[callees.Count - 1];
                                callees.RemoveAt(callees.Count - 1);
                                if (name == "math.sqroot")
                                {
                                    if (ins.opA != 1 && ins.opA != ChunkText.CallArgsUnknown) { reason = "argument count"; ok = false; break; }
                                    if (!PopNumber(out T t)) { reason = "math.sqroot of a non-number"; ok = false; break; }
                                    if (t == T.I64) code.Add(0xB9); // f64.convert_i64_s
                                    code.Add(0x9F); // f64.sqrt
                                    stack.Add(T.F64);
                                    break;
                                }
                                if (name.StartsWith("prelude."))
                                {
                                    // to_float takes an integer and to_integer a float (the VM
                                    // raises an error for the other type)
                                    if (ins.opA != 1 && ins.opA != ChunkText.CallArgsUnknown) { reason = "argument count"; ok = false; break; }
                                    bool to_float = name == "prelude.to_float";
                                    if (!Pop(to_float ? T.I64 : T.F64)) { reason = name.Substring(8) + " of the wrong type"; ok = false; break; }
                                    if (to_float) { code.Add(0xB9); stack.Add(T.F64); break; } // f64.convert_i64_s
                                    // a float that fits truncates here; any other (NaN, huge)
                                    // asks the host, whose cast the VM uses
                                    Scratch(0x21, T.F64, 0);
                                    Scratch(0x20, T.F64, 0); code.Add(0x44); F64(code, -9223372036854775808.0); code.Add(0x66); // f64.ge
                                    Scratch(0x20, T.F64, 0); code.Add(0x44); F64(code, 9223372036854775808.0); code.Add(0x63); // f64.lt
                                    code.Add(0x71); // i32.and
                                    code.Add(0x04); code.Add(0x7E); // if (result i64)
                                    Scratch(0x20, T.F64, 0); code.Add(0xB0); // i64.trunc_f64_s
                                    code.Add(0x05); // else
                                    code.Add(0x41); Sleb(code, LightningMath.ToIntegerFunction);
                                    Scratch(0x20, T.F64, 0); code.Add(0x44); F64(code, 0);
                                    code.Add(0x10); Leb(code, 1); // call celeste.mathi
                                    code.Add(0x0B); // end
                                    stack.Add(T.I64);
                                    break;
                                }
                                if (name.StartsWith("math."))
                                {
                                    string field = name.Substring(5);
                                    int arity_m = LightningMath.Arity(field);
                                    if (ins.opA != arity_m && ins.opA != ChunkText.CallArgsUnknown) { reason = "argument count"; ok = false; break; }
                                    // the first argument is on top: each one to f64, into scratch
                                    for (int a = 0; a < arity_m; a++)
                                    {
                                        if (!PopNumber(out T t)) { reason = name + " of a non-number"; ok = false; break; }
                                        if (t == T.I64) code.Add(0xB9); // f64.convert_i64_s
                                        Scratch(0x21, T.F64, a);
                                    }
                                    if (!ok) break;
                                    int fi = Array.IndexOf(LightningMath.FloatFunctions, field);
                                    bool integer = fi < 0;
                                    code.Add(0x41); Sleb(code, integer ? Array.IndexOf(LightningMath.IntegerFunctions, field) : fi);
                                    Scratch(0x20, T.F64, 0);
                                    if (arity_m == 2) Scratch(0x20, T.F64, 1);
                                    else { code.Add(0x44); F64(code, 0); }
                                    code.Add(0x10); Leb(code, integer ? 1u : 0u); // call celeste.math / celeste.mathi
                                    stack.Add(integer ? T.I64 : T.F64);
                                    break;
                                }
                                FunctionUnit callee = null;
                                foreach (Candidate c in p_candidates.Values)
                                    if (c.Name == name) { callee = c.Function; break; }
                                int argc = ins.opA == ChunkText.CallArgsUnknown ? callee.Arity : ins.opA;
                                if (argc != callee.Arity) { reason = "argument count"; ok = false; break; }
                                if (stack.Count < argc) { reason = "arguments"; ok = false; break; }
                                // the first argument is on top
                                int mask = 0;
                                T[] types = new T[argc];
                                for (int a = 0; a < argc; a++)
                                {
                                    types[a] = stack[stack.Count - 1 - a];
                                    if (types[a] == T.F64) mask |= 1 << a;
                                    else if (types[a] != T.I64) { reason = "argument is not a number"; ok = false; break; }
                                }
                                if (!ok) break;
                                if (!p_candidates.TryGetValue(name + "#" + mask, out Candidate target)) { reason = "no variant of " + name + " for these types"; ok = false; break; }
                                stack.RemoveRange(stack.Count - argc, argc);
                                // wasm wants the first argument first: through scratch locals
                                if (argc > 1)
                                {
                                    for (int a = 0; a < argc; a++) Scratch(0x21, types[a], a);
                                    for (int a = 0; a < argc; a++) Scratch(0x20, types[a], a);
                                }
                                code.Add(0x10); Leb(code, (uint)(p_offset + p_index[target.Key])); // call
                                stack.Add(target.Result);
                                break;
                            }
                        case OpCode.JUMP:
                            ok = Goto(pc + ins.opA);
                            ended = true;
                            break;
                        case OpCode.JUMP_BACK:
                            ok = Goto(pc - ins.opA);
                            ended = true;
                            break;
                        case OpCode.JUMP_IF_NOT_TRUE:
                            {
                                if (!Pop(T.I32)) { reason = "condition is not a boolean"; ok = false; break; }
                                int target = pc + ins.opA, next = pc + 1;
                                if (target >= n || next >= n) { reason = "jump out"; ok = false; break; }
                                Cond(0x21);
                                if (!Carry(block_of[target], block_of[next])) { reason = "values across a jump"; ok = false; break; }
                                code.Add(0x41); Sleb(code, block_of[target]);
                                code.Add(0x41); Sleb(code, block_of[next]);
                                Cond(0x20);
                                code.Add(0x45); // i32.eqz: not true -> target
                                code.Add(0x1B); // select
                                Pc(0x21);
                                code.Add(0x0C); Leb(code, (uint)depth_to_loop);
                                ended = true;
                                break;
                            }
                        case OpCode.RETURN:
                            {
                                T t = Top();
                                if (t != T.I64 && t != T.F64) { reason = "returns a value that is not a number"; ok = false; break; }
                                if (t != result_type)
                                {
                                    // compiled as returning the other type: noted, and the
                                    // code is wrong, so it is compiled again
                                    if (returned_other != null && returned_other != t) { reason = "returns integers and floats"; ok = false; break; }
                                    returned_other = t;
                                    code.Add(0x1A); code.Add(0x00); // drop, unreachable (never run)
                                }
                                else
                                    code.Add(0x0F); // return
                                stack.RemoveAt(stack.Count - 1);
                                ended = true;
                                break;
                            }
                        case OpCode.CLOSE_FUNCTION:
                            reason = "can end without returning a value"; ok = false;
                            break;
                        default:
                            reason = ins.opCode.ToString(); ok = false;
                            break;
                    }
                    if (!ok) return Fail(reason);
                }
                // a block that does not end in a jump falls into the next one
                if (!ended && b + 1 < k && !Carry(b + 1)) return Fail("values across a jump");
            }
            code.Add(0x0B); // end loop
            code.Add(0x00); // unreachable: every path returns
            code.Add(0x0B); // end function

            if (declared_params != arity) return Fail("parameters");
            if (returned_other != null)
            {
                // every return of the right type would have made it compile;
                // a variant that returns both kinds is dropped by the caller
                outcome.Reason = "returns integers and floats";
                outcome.Returns = returned_other;
                return outcome;
            }
            // number the scratch locals and patch their references
            int first_slot = local_types.Count;
            foreach ((int at, int slot) in patches)
            {
                uint v = (uint)(first_slot + slot);
                for (int i = 0; i < 5; i++)
                {
                    byte bb = (byte)(v & 0x7F);
                    v >>= 7;
                    code[at + i] = (byte)(i < 4 ? bb | 0x80 : bb);
                }
            }
            List<T> all = new List<T>();
            for (int i = arity; i < local_types.Count; i++) all.Add(local_types[i]);
            all.AddRange(slot_types);
            List<(int count, T type)> runs = new List<(int, T)>();
            foreach (T t in all)
            {
                if (runs.Count > 0 && runs[runs.Count - 1].type == t) runs[runs.Count - 1] = (runs[runs.Count - 1].count + 1, t);
                else runs.Add((1, t));
            }
            List<byte> fn = new List<byte>();
            Leb(fn, (uint)runs.Count);
            foreach ((int count, T type) in runs) { Leb(fn, (uint)count); fn.Add(ValType(type)); }
            fn.AddRange(code);
            outcome.Body = fn.ToArray();
            return outcome;
        }

        static bool HasAny(Dictionary<string, Candidate> p_candidates, string p_name)
        {
            foreach (Candidate c in p_candidates.Values)
                if (c.Name == p_name) return true;
            return false;
        }

        static byte ValType(T p_type) => p_type == T.F64 ? (byte)0x7C : p_type == T.I32 ? (byte)0x7F : (byte)0x7E;

        // ---- the module

        static byte[] Module(List<Candidate> p_order, Dictionary<string, byte[]> p_bodies, bool p_imports)
        {
            int offset = p_imports ? 2 : 0;
            List<byte> m = new List<byte> { 0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00 };
            // the functions: one per variant, with its own types, then a
            // wrapper with i64 parameters and result for each variant that
            // has a float in its signature
            List<string> signatures = new List<string>();
            int Type(string p_signature)
            {
                int i = signatures.IndexOf(p_signature);
                if (i < 0) { i = signatures.Count; signatures.Add(p_signature); }
                return i;
            }
            if (p_imports) { Type("nff>f"); Type("nff>i"); } // types 0 and 1: the imports
            List<int> func_types = new List<int>();
            List<int> wrapped = new List<int>(); // variant index of each wrapper
            foreach (Candidate c in p_order)
                func_types.Add(Type(c.Parameters + ">" + (c.Result == T.F64 ? 'f' : 'i')));
            for (int i = 0; i < p_order.Count; i++)
                if (p_order[i].Mask != 0 || p_order[i].Result != T.I64)
                {
                    wrapped.Add(i);
                    func_types.Add(Type(new string('i', p_order[i].Function.Arity) + ">i"));
                }
            List<byte> types = new List<byte>();
            Leb(types, (uint)signatures.Count);
            foreach (string s in signatures)
            {
                string[] parts = s.Split('>');
                types.Add(0x60);
                Leb(types, (uint)parts[0].Length);
                foreach (char c in parts[0]) types.Add(c == 'f' ? (byte)0x7C : c == 'n' ? (byte)0x7F : (byte)0x7E);
                Leb(types, 1); types.Add(parts[1] == "f" ? (byte)0x7C : (byte)0x7E);
            }
            Section(m, 1, types);
            if (p_imports)
            {
                List<byte> imp = new List<byte>();
                Leb(imp, 2);
                foreach ((string name, int type) in new[] { ("math", 0), ("mathi", 1) })
                {
                    byte[] module = Encoding.UTF8.GetBytes("celeste"), field = Encoding.UTF8.GetBytes(name);
                    Leb(imp, (uint)module.Length); imp.AddRange(module);
                    Leb(imp, (uint)field.Length); imp.AddRange(field);
                    imp.Add(0x00); Leb(imp, (uint)type);
                }
                Section(m, 2, imp);
            }
            List<byte> funcs = new List<byte>();
            Leb(funcs, (uint)func_types.Count);
            foreach (int t in func_types) Leb(funcs, (uint)t);
            Section(m, 3, funcs);

            List<byte> exports = new List<byte>();
            Leb(exports, (uint)p_order.Count);
            void Export(string p_name, int p_function)
            {
                byte[] name = Encoding.UTF8.GetBytes(p_name);
                Leb(exports, (uint)name.Length);
                exports.AddRange(name);
                exports.Add(0x00); // function
                Leb(exports, (uint)p_function);
            }
            int next_wrapper = offset + p_order.Count;
            for (int i = 0; i < p_order.Count; i++)
            {
                Candidate c = p_order[i];
                if (c.Mask == 0 && c.Result == T.I64) Export(c.Name, offset + i);
                else Export(c.Name + "$" + c.Parameters + "_" + (c.Result == T.F64 ? 'f' : 'i'), next_wrapper++);
            }
            Section(m, 7, exports);

            List<byte> codes = new List<byte>();
            Leb(codes, (uint)func_types.Count);
            foreach (Candidate c in p_order)
            {
                byte[] b = p_bodies[c.Key];
                Leb(codes, (uint)b.Length);
                codes.AddRange(b);
            }
            foreach (int i in wrapped)
            {
                Candidate c = p_order[i];
                List<byte> w = new List<byte>();
                Leb(w, 0); // no locals
                for (int a = 0; a < c.Function.Arity; a++)
                {
                    w.Add(0x20); Leb(w, (uint)a);
                    if ((c.Mask & (1 << a)) != 0) w.Add(0xBF); // f64.reinterpret_i64
                }
                w.Add(0x10); Leb(w, (uint)(offset + i));
                if (c.Result == T.F64) w.Add(0xBD); // i64.reinterpret_f64
                w.Add(0x0B);
                Leb(codes, (uint)w.Count);
                codes.AddRange(w);
            }
            Section(m, 10, codes);
            return m.ToArray();
        }

        static void Section(List<byte> p_module, byte p_id, List<byte> p_content)
        {
            p_module.Add(p_id);
            Leb(p_module, (uint)p_content.Count);
            p_module.AddRange(p_content);
        }

        static void F64(List<byte> p_out, double p_value)
        {
            byte[] bytes = BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(p_value));
            if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
            p_out.AddRange(bytes); // f64.const takes the little-endian bytes
        }

        static void Leb(List<byte> p_out, uint p_value)
        {
            do
            {
                byte b = (byte)(p_value & 0x7F);
                p_value >>= 7;
                if (p_value != 0) b |= 0x80;
                p_out.Add(b);
            } while (p_value != 0);
        }

        static void Sleb(List<byte> p_out, long p_value)
        {
            bool more = true;
            while (more)
            {
                byte b = (byte)(p_value & 0x7F);
                p_value >>= 7;
                if ((p_value == 0 && (b & 0x40) == 0) || (p_value == -1 && (b & 0x40) != 0))
                    more = false;
                else
                    b |= 0x80;
                p_out.Add(b);
            }
        }
    }
}
