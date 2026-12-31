using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using lightningChunk;
using lightningUnit;
using lightningVM;

namespace lightningCompiler
{
    // First step of a WebAssembly backend: turns the functions of a program
    // that work only with integers into a .wasm module, one exported wasm
    // function per Celeste function, with i64 parameters and result. The
    // browser (or any wasm engine) then compiles them to machine code.
    //
    // What a function may use for now: integer constants, its parameters and
    // local variables, + - * / (integer division, which traps on zero, where
    // the VM raises an error) and the immediate forms, comparisons, not, and,
    // or, if/while/for (any jumps), calls to other functions of the module by
    // their global name, and return of an integer. Anything else (strings,
    // floats, tables, closures, globals other than the module's functions, a
    // function that can end without returning a value) leaves that function
    // out, and also every function that calls it. Values carry no type tag:
    // the module trusts that only integers come in, which is what a caller
    // that knows the types (the playground, a typed front end) passes.
    //
    // Control flow goes through a dispatch loop over the function's basic
    // blocks (block i's code follows the i-th nested `block`, a `br_table`
    // jumps to the block in $pc), so any jumps the IR has work, with the
    // straight runs compiled as plain wasm code.
    public static class WasmBackend
    {
        public class Result
        {
            public byte[] Module;
            public List<string> Exported = new List<string>();
            public Dictionary<string, string> Skipped = new Dictionary<string, string>();
        }

        enum T { I64, I32, Callee }

        public static Result Compile(Chunk p_chunk)
        {
            Result result = new Result();
            // the program's functions, by the global name they are declared to
            Dictionary<string, FunctionUnit> functions = new Dictionary<string, FunctionUnit>();
            foreach (Unit d in p_chunk.GetData)
                if (d.UnitType == UnitType.Function)
                {
                    FunctionUnit f = (FunctionUnit)d.heapUnitValue;
                    if (!functions.ContainsKey(f.Name))
                        functions[f.Name] = f;
                }
            Dictionary<int, string> global_names = new Dictionary<int, string>();
            foreach (KeyValuePair<string, Operand> g in p_chunk.GlobalVariablesAddresses)
                global_names[g.Value] = g.Key;

            // a global that is assigned somewhere may not hold the function
            HashSet<int> assigned = new HashSet<int>();
            void Assigned(List<Instruction> p_body)
            {
                foreach (Instruction ins in p_body)
                    if (ins.opCode == OpCode.ASSIGN_GLOBAL)
                        assigned.Add(ins.opA);
            }
            Assigned(p_chunk.Body);
            foreach (FunctionUnit f in functions.Values)
                Assigned(f.Body);

            // drop functions until every one left compiles
            List<string> names = new List<string>(functions.Keys);
            names.Sort(StringComparer.Ordinal);
            HashSet<string> ok = new HashSet<string>(names);
            Dictionary<string, byte[]> bodies = new Dictionary<string, byte[]>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                bodies.Clear();
                List<string> order = new List<string>();
                foreach (string n in names)
                    if (ok.Contains(n)) order.Add(n);
                Dictionary<string, int> index = new Dictionary<string, int>();
                for (int i = 0; i < order.Count; i++) index[order[i]] = i;
                foreach (string n in order)
                {
                    string reason;
                    byte[] body = Function(functions[n], p_chunk.GetData, global_names, assigned, index, functions, out reason);
                    if (body == null)
                    {
                        ok.Remove(n);
                        result.Skipped[n] = reason;
                        changed = true;
                        break;
                    }
                    bodies[n] = body;
                }
            }
            List<string> final_order = new List<string>();
            foreach (string n in names)
                if (ok.Contains(n)) final_order.Add(n);
            result.Exported = final_order;
            result.Module = Module(final_order, functions, bodies);
            return result;
        }

        // ---- one function

        static byte[] Function(FunctionUnit p_function, List<Unit> p_data, Dictionary<int, string> p_globals,
            HashSet<int> p_assigned, Dictionary<string, int> p_index, Dictionary<string, FunctionUnit> p_functions, out string p_reason)
        {
            string reason = null;
            byte[] built = FunctionBody(p_function, p_data, p_globals, p_assigned, p_index, p_functions, ref reason);
            p_reason = reason;
            return built;
        }

        static byte[] FunctionBody(FunctionUnit p_function, List<Unit> p_data, Dictionary<int, string> p_globals,
            HashSet<int> p_assigned, Dictionary<string, int> p_index, Dictionary<string, FunctionUnit> p_functions, ref string p_reason_ref)
        {
            string p_reason = null;
            List<string> callees = new List<string>(); // pending callees, by name
            List<Instruction> body = p_function.Body;
            foreach (Instruction i in body)
                if (i.opCode == OpCode.CLOSE_CLOSURE) { p_reason = "closure"; { p_reason_ref = p_reason; return null; } }
            string why = null;
            Jit.Scope[][] states = Jit.Analyse(body, ref why);
            if (states == null) { p_reason = why ?? "control flow"; { p_reason_ref = p_reason; return null; } }
            int n = body.Count;
            int arity = p_function.Arity;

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

            // locals: params first (i64), then one i64 per variable, then
            // scratch: $pc (i32), a condition (i32), call shuffling (i64)
            Dictionary<long, int> locals = new Dictionary<long, int>();
            int next_local = arity;
            int declared_params = 0;
            int Local(Jit.Scope[] p_state, int p_index, int p_shift)
            {
                int id = p_state[p_state.Length - 1 - p_shift].id;
                long key = ((long)id << 16) | (uint)p_index;
                if (!locals.TryGetValue(key, out int l))
                {
                    l = next_local++;
                    locals[key] = l;
                }
                return l;
            }
            List<byte> code = new List<byte>();
            List<T> stack = new List<T>();
            int pc_local = -1, cond_local = -1;
            List<int> scratch = new List<int>(); // i64 scratch for calls
            // placeholders: the scratch local numbers are known only at the
            // end, so they are written as fixed 5-byte LEBs and patched
            List<(int at, int which)> patches = new List<(int, int)>();
            const int PC = -1, COND = -2;
            void LocalRef(byte p_op, int p_which)
            {
                code.Add(p_op);
                if (p_which >= 0) { Leb(code, (uint)p_which); return; }
                patches.Add((code.Count, p_which));
                code.AddRange(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x00 });
            }
            int Scratch(int p_i)
            {
                while (scratch.Count <= p_i) scratch.Add(-100 - scratch.Count);
                return -100 - p_i;
            }
            void ScratchRef(byte p_op, int p_i)
            {
                code.Add(p_op);
                patches.Add((code.Count, Scratch(p_i)));
                code.AddRange(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x00 });
            }
            // a value that crosses into another block (as `a and b` leaves its
            // result for the jump after it) goes through a carry local: one per
            // stack depth and type
            List<T>[] entry = new List<T>[k];
            int carry64 = 0, carry32 = 0;
            void CarryRef(byte p_op, int p_depth, T p_type)
            {
                code.Add(p_op);
                if (p_type == T.I64) carry64 = Math.Max(carry64, p_depth + 1); else carry32 = Math.Max(carry32, p_depth + 1);
                patches.Add((code.Count, -200 - (p_depth * 2 + (p_type == T.I32 ? 1 : 0))));
                code.AddRange(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x00 });
            }
            // leaves the block towards p_blocks with what is on the stack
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
            bool Pop(T p_type)
            {
                if (stack.Count == 0 || stack[stack.Count - 1] != p_type) return false;
                stack.RemoveAt(stack.Count - 1);
                return true;
            }

            code.Add(0x03); code.Add(0x40); // loop $dispatch
            for (int b = k - 1; b >= 0; b--) { code.Add(0x02); code.Add(0x40); } // block x k
            LocalRef(0x20, PC); // local.get $pc
            code.Add(0x0E); Leb(code, (uint)k); // br_table
            for (int b = 0; b < k; b++) Leb(code, (uint)b);
            Leb(code, (uint)(k - 1));

            for (int b = 0; b < k; b++)
            {
                code.Add(0x0B); // end of block b: its code follows
                int first = block_starts[b];
                int last = b + 1 < k ? block_starts[b + 1] - 1 : n - 1;
                int depth_to_loop = k - 1 - b; // br depth of the dispatch loop from here
                if (stack.Count != 0) { p_reason = "value across a jump"; { p_reason_ref = p_reason; return null; } }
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
                    void Goto(int p_target)
                    {
                        if (p_target >= n) { p_reason = "jump out"; return; }
                        if (!Carry(block_of[p_target])) { p_reason = "values across a jump"; return; }
                        if (block_of[p_target] == b + 1 && pc == last) return; // falls through
                        code.Add(0x41); Sleb(code, block_of[p_target]); // i32.const
                        LocalRef(0x21, PC);
                        code.Add(0x0C); Leb(code, (uint)depth_to_loop); // br $dispatch
                    }
                    switch (ins.opCode)
                    {
                        case OpCode.OPEN_ENV:
                        case OpCode.CLOSE_ENV:
                        case OpCode.RETURN_SET:
                            break;
                        case OpCode.DECLARE_VARIABLE:
                            {
                                Jit.Scope[] after = states[pc + 1];
                                int l = Local(after, after[after.Length - 1].count - 1, 0);
                                if (declared_params < arity && stack.Count == 0)
                                {
                                    // the prologue: the k-th declaration takes the k-th argument
                                    locals.Remove(((long)after[after.Length - 1].id << 16) | (uint)(after[after.Length - 1].count - 1));
                                    next_local--;
                                    locals[((long)after[after.Length - 1].id << 16) | (uint)(after[after.Length - 1].count - 1)] = declared_params;
                                    declared_params++;
                                    break;
                                }
                                if (!Pop(T.I64)) { p_reason = "declared value is not an integer"; { p_reason_ref = p_reason; return null; } }
                                code.Add(0x21); Leb(code, (uint)l); // local.set
                                break;
                            }
                        case OpCode.LOAD_VARIABLE:
                            code.Add(0x20); Leb(code, (uint)Local(states[pc], ins.opA, ins.opB));
                            stack.Add(T.I64);
                            break;
                        case OpCode.ASSIGN_VARIABLE:
                            {
                                int l = Local(states[pc], ins.opA, ins.opB);
                                if (!Pop(T.I64)) { p_reason = "assigned value is not an integer"; { p_reason_ref = p_reason; return null; } }
                                switch (ins.opC)
                                {
                                    case VM.ASSIGN: break;
                                    case VM.ADDITION_ASSIGN: ScratchRef(0x21, 0); code.Add(0x20); Leb(code, (uint)l); ScratchRef(0x20, 0); code.Add(0x7C); break;
                                    case VM.SUBTRACTION_ASSIGN: ScratchRef(0x21, 0); code.Add(0x20); Leb(code, (uint)l); ScratchRef(0x20, 0); code.Add(0x7D); break;
                                    case VM.MULTIPLICATION_ASSIGN: ScratchRef(0x21, 0); code.Add(0x20); Leb(code, (uint)l); ScratchRef(0x20, 0); code.Add(0x7E); break;
                                    case VM.DIVISION_ASSIGN: ScratchRef(0x21, 0); code.Add(0x20); Leb(code, (uint)l); ScratchRef(0x20, 0); code.Add(0x7F); break;
                                    default: p_reason = "assign operator"; { p_reason_ref = p_reason; return null; }
                                }
                                code.Add(0x22); Leb(code, (uint)l); // local.tee
                                stack.Add(T.I64);
                                break;
                            }
                        case OpCode.LOAD_DATA:
                            {
                                Unit v = p_data[ins.opA];
                                if (!v.IsInteger) { p_reason = "constant of type " + v.UnitType; { p_reason_ref = p_reason; return null; } }
                                code.Add(0x42); Sleb(code, v.integerValue); // i64.const
                                stack.Add(T.I64);
                                break;
                            }
                        case OpCode.LOAD_TRUE: code.Add(0x41); Sleb(code, 1); stack.Add(T.I32); break;
                        case OpCode.LOAD_FALSE: code.Add(0x41); Sleb(code, 0); stack.Add(T.I32); break;
                        case OpCode.POP:
                            if (stack.Count == 0) { p_reason = "pop of nothing"; { p_reason_ref = p_reason; return null; } }
                            if (stack[stack.Count - 1] != T.Callee) code.Add(0x1A); // drop
                            stack.RemoveAt(stack.Count - 1);
                            break;
                        case OpCode.DUP:
                            if (!Pop(T.I64)) { p_reason = "dup"; { p_reason_ref = p_reason; return null; } }
                            ScratchRef(0x22, 0); ScratchRef(0x20, 0);
                            stack.Add(T.I64); stack.Add(T.I64);
                            break;
                        case OpCode.ADD: if (!Binary(0x7C)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.SUBTRACT: if (!Binary(0x7D)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.MULTIPLY: if (!Binary(0x7E)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.DIVIDE: if (!Binary(0x7F)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.EQUALS: if (!Compare(0x51)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.NOT_EQUALS: if (!Compare(0x52)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.LESS: if (!Compare(0x53)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.GREATER: if (!Compare(0x55)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.LESS_EQUALS: if (!Compare(0x57)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.GREATER_EQUALS: if (!Compare(0x59)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.ADD_IMMEDIATE: if (!Immediate(0x7C, false)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.SUBTRACT_IMMEDIATE: if (!Immediate(0x7D, false)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.MULTIPLY_IMMEDIATE: if (!Immediate(0x7E, false)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.EQUALS_IMMEDIATE: if (!Immediate(0x51, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.NOT_EQUALS_IMMEDIATE: if (!Immediate(0x52, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.LESS_IMMEDIATE: if (!Immediate(0x53, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.GREATER_IMMEDIATE: if (!Immediate(0x55, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.LESS_EQUALS_IMMEDIATE: if (!Immediate(0x57, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.GREATER_EQUALS_IMMEDIATE: if (!Immediate(0x59, true)) { p_reason_ref = p_reason; return null; } break;
                        case OpCode.NEGATE:
                            if (!Pop(T.I64)) { p_reason = "negate"; { p_reason_ref = p_reason; return null; } }
                            ScratchRef(0x21, 0); code.Add(0x42); Sleb(code, 0); ScratchRef(0x20, 0); code.Add(0x7D);
                            stack.Add(T.I64);
                            break;
                        case OpCode.NOT:
                            if (!Pop(T.I32)) { p_reason = "not of a non-boolean"; { p_reason_ref = p_reason; return null; } }
                            code.Add(0x45); stack.Add(T.I32); // i32.eqz
                            break;
                        case OpCode.AND:
                        case OpCode.OR:
                            if (!Pop(T.I32) || !Pop(T.I32)) { p_reason = "and/or of non-booleans"; { p_reason_ref = p_reason; return null; } }
                            code.Add(ins.opCode == OpCode.AND ? (byte)0x71 : (byte)0x72); stack.Add(T.I32);
                            break;
                        case OpCode.LOAD_GLOBAL:
                            {
                                if (!p_globals.TryGetValue(ins.opA, out string name) || !p_index.ContainsKey(name) || p_assigned.Contains(ins.opA))
                                {
                                    p_reason = "global " + (name ?? ("#" + ins.opA));
                                    { p_reason_ref = p_reason; return null; }
                                }
                                callees.Add(name);
                                stack.Add(T.Callee);
                                break;
                            }
                        case OpCode.CALL:
                            {
                                if (!Pop(T.Callee)) { p_reason = "call of a value"; { p_reason_ref = p_reason; return null; } }
                                string name = callees[callees.Count - 1];
                                callees.RemoveAt(callees.Count - 1);
                                FunctionUnit callee = p_functions[name];
                                int argc = ins.opA == ChunkText.CallArgsUnknown ? callee.Arity : ins.opA;
                                if (argc != callee.Arity) { p_reason = "argument count"; { p_reason_ref = p_reason; return null; } }
                                for (int a = 0; a < argc; a++)
                                    if (!Pop(T.I64)) { p_reason = "argument is not an integer"; { p_reason_ref = p_reason; return null; } }
                                // the VM stack has the first argument on top;
                                // wasm wants it first: through scratch locals
                                if (argc > 1)
                                {
                                    for (int a = 0; a < argc; a++) ScratchRef(0x21, a);
                                    for (int a = 0; a < argc; a++) ScratchRef(0x20, a);
                                }
                                code.Add(0x10); Leb(code, (uint)p_index[name]); // call
                                stack.Add(T.I64);
                                break;
                            }
                        case OpCode.JUMP:
                            Goto(pc + ins.opA); if (p_reason != null) { p_reason_ref = p_reason; return null; }
                            ended = true;
                            break;
                        case OpCode.JUMP_BACK:
                            Goto(pc - ins.opA); if (p_reason != null) { p_reason_ref = p_reason; return null; }
                            ended = true;
                            break;
                        case OpCode.JUMP_IF_NOT_TRUE:
                            {
                                if (!Pop(T.I32)) { p_reason = "condition is not a comparison"; { p_reason_ref = p_reason; return null; } }
                                int target = pc + ins.opA, next = pc + 1;
                                if (target >= n || next >= n) { p_reason = "jump out"; { p_reason_ref = p_reason; return null; } }
                                LocalRef(0x21, COND);
                                if (!Carry(block_of[target], block_of[next])) { p_reason = "values across a jump"; { p_reason_ref = p_reason; return null; } }
                                code.Add(0x41); Sleb(code, block_of[target]);
                                code.Add(0x41); Sleb(code, block_of[next]);
                                LocalRef(0x20, COND);
                                code.Add(0x45); // i32.eqz: not true -> target
                                code.Add(0x1B); // select
                                LocalRef(0x21, PC);
                                code.Add(0x0C); Leb(code, (uint)depth_to_loop);
                                ended = true;
                                break;
                            }
                        case OpCode.RETURN:
                            if (!Pop(T.I64)) { p_reason = "returns a non-integer"; { p_reason_ref = p_reason; return null; } }
                            code.Add(0x0F); // return
                            ended = true;
                            break;
                        case OpCode.CLOSE_FUNCTION:
                            p_reason = "can end without returning a value";
                            { p_reason_ref = p_reason; return null; }
                        default:
                            p_reason = ins.opCode.ToString();
                            { p_reason_ref = p_reason; return null; }
                    }
                    continue;
                    bool Binary(byte p_op)
                    {
                        if (!Pop(T.I64) || !Pop(T.I64)) { p_reason = ins.opCode + " of non-integers"; return false; }
                        code.Add(p_op); stack.Add(T.I64);
                        return true;
                    }
                    bool Compare(byte p_op)
                    {
                        if (!Pop(T.I64) || !Pop(T.I64)) { p_reason = ins.opCode + " of non-integers"; return false; }
                        code.Add(p_op); stack.Add(T.I32);
                        return true;
                    }
                    bool Immediate(byte p_op, bool p_compare)
                    {
                        if (!Pop(T.I64)) { p_reason = ins.opCode + " of a non-integer"; return false; }
                        code.Add(0x42); Sleb(code, ins.opA); code.Add(p_op);
                        stack.Add(p_compare ? T.I32 : T.I64);
                        return true;
                    }
                }
                // a block that does not end in a jump falls into the next one
                if (!ended && b + 1 < k && !Carry(b + 1)) { p_reason = "values across a jump"; { p_reason_ref = p_reason; return null; } }
            }
            code.Add(0x0B); // end loop
            code.Add(0x00); // unreachable: every path returns
            code.Add(0x0B); // end function

            if (declared_params != arity) { p_reason = "parameters"; { p_reason_ref = p_reason; return null; } }
            // number the scratch locals and patch their references
            int vars = next_local - arity;
            pc_local = next_local;
            cond_local = next_local + 1;
            int first_scratch = next_local + 2;
            foreach ((int at, int which) in patches)
            {
                int value;
                if (which == PC) value = pc_local;
                else if (which == COND) value = cond_local;
                else if (which <= -200)
                {
                    int c = -200 - which, depth = c / 2;
                    value = (c % 2 == 0) ? first_scratch + scratch.Count + depth : first_scratch + scratch.Count + carry64 + depth;
                }
                else value = first_scratch + (-100 - which);
                uint v = (uint)value;
                for (int i = 0; i < 5; i++)
                {
                    byte b = (byte)(v & 0x7F);
                    v >>= 7;
                    code[at + i] = (byte)(i < 4 ? b | 0x80 : b);
                }
            }
            List<byte> fn = new List<byte>();
            // locals: vars i64, $pc i32, cond i32, scratch i64
            // locals: vars i64, $pc and cond i32, scratch i64, carries i64, carries i32
            Leb(fn, 5);
            Leb(fn, (uint)vars); fn.Add(0x7E);
            Leb(fn, 2); fn.Add(0x7F);
            Leb(fn, (uint)scratch.Count); fn.Add(0x7E);
            Leb(fn, (uint)carry64); fn.Add(0x7E);
            Leb(fn, (uint)carry32); fn.Add(0x7F);
            fn.AddRange(code);
            return fn.ToArray();
        }


        // ---- the module

        static byte[] Module(List<string> p_order, Dictionary<string, FunctionUnit> p_functions, Dictionary<string, byte[]> p_bodies)
        {
            List<byte> m = new List<byte> { 0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00 };
            // types: one per arity, (i64 x n) -> i64
            List<int> arities = new List<int>();
            foreach (string f in p_order)
                if (!arities.Contains(p_functions[f].Arity)) arities.Add(p_functions[f].Arity);
            List<byte> types = new List<byte>();
            Leb(types, (uint)arities.Count);
            foreach (int a in arities)
            {
                types.Add(0x60);
                Leb(types, (uint)a);
                for (int i = 0; i < a; i++) types.Add(0x7E);
                Leb(types, 1); types.Add(0x7E);
            }
            Section(m, 1, types);
            List<byte> funcs = new List<byte>();
            Leb(funcs, (uint)p_order.Count);
            foreach (string f in p_order) Leb(funcs, (uint)arities.IndexOf(p_functions[f].Arity));
            Section(m, 3, funcs);
            List<byte> exports = new List<byte>();
            Leb(exports, (uint)p_order.Count);
            for (int i = 0; i < p_order.Count; i++)
            {
                byte[] name = Encoding.UTF8.GetBytes(p_order[i]);
                Leb(exports, (uint)name.Length);
                exports.AddRange(name);
                exports.Add(0x00); // function
                Leb(exports, (uint)i);
            }
            Section(m, 7, exports);
            List<byte> codes = new List<byte>();
            Leb(codes, (uint)p_order.Count);
            foreach (string f in p_order)
            {
                byte[] b = p_bodies[f];
                Leb(codes, (uint)b.Length);
                codes.AddRange(b);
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
