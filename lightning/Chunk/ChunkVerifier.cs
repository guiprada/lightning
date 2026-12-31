using System;
using System.Collections.Generic;

using lightningUnit;
using lightningPrelude;

namespace lightningChunk
{
    // Checks a chunk that did not come from the compiler (a .ltna IR file or a
    // .ltnc file) before the VM runs it, so a wrong generator or a damaged file
    // fails with a message instead of misbehaving in the middle of a run.
    //
    // For every body (main and each function) it follows the control flow and
    // checks:
    //   - jumps land inside the body;
    //   - OPEN_ENV / CLOSE_ENV are balanced the same way on every path, never
    //     close more than they opened, and LOAD_VARIABLE / ASSIGN_VARIABLE only
    //     reach blocks that are open;
    //   - a function starts with OPEN_ENV, RETURN_SET, its RETURN_SET points at
    //     its last instruction, which is CLOSE_FUNCTION (CLOSE_CLOSURE for a
    //     closure); main ends with EXIT; no path runs off the end;
    //   - data, global, intrinsic and upvalue numbers exist, and assignment
    //     modes are 0..4.
    //
    // The stack depth is not checked: CALL takes as many arguments as the
    // called function's arity, which is only known when it runs.
    public static class ChunkVerifier
    {
        private const int MaxModes = 4; // ASSIGN .. DIVISION_ASSIGN

        public static List<string> Verify(Chunk p_chunk)
        {
            List<string> errors = new List<string>();
            List<Unit> data = p_chunk.GetData;
            Library prelude = p_chunk.Prelude;

            int prelude_slots = prelude.intrinsics.Count + prelude.tables.Count;
            int global_slots = prelude_slots;
            foreach (KeyValuePair<string, Operand> entry in p_chunk.GlobalVariablesAddresses)
                global_slots = Math.Max(global_slots, entry.Value + 1);
            // Globals are created at run time by DECLARE_GLOBAL and by
            // DECLARE_FUNCTION into the global env; count those too.
            int declared = CountGlobalDeclarations(p_chunk.Body);
            foreach (Unit unit in data)
            {
                FunctionUnit f = FunctionOf(unit);
                if (f != null) declared += CountGlobalDeclarations(f.Body);
            }
            global_slots = Math.Max(global_slots, prelude_slots + declared);

            Context context = new Context
            {
                data = data,
                globalSlots = global_slots,
                intrinsics = prelude.intrinsics.Count,
                errors = errors,
            };

            VerifyBody(context, p_chunk.Body, "main", BodyKind.Main, 0);
            foreach (Unit unit in data)
            {
                if (unit.UnitType == UnitType.Function)
                {
                    FunctionUnit f = (FunctionUnit)unit.heapUnitValue;
                    VerifyBody(context, f.Body, "function " + f.Name, BodyKind.Function, 0);
                }
                else if (unit.UnitType == UnitType.Closure)
                {
                    ClosureUnit c = (ClosureUnit)unit.heapUnitValue;
                    VerifyBody(context, c.Function.Body, "closure " + c.Function.Name, BodyKind.Closure, c.UpValues.Count);
                }
            }
            return errors;
        }

        private static FunctionUnit FunctionOf(Unit p_unit)
        {
            if (p_unit.UnitType == UnitType.Function) return (FunctionUnit)p_unit.heapUnitValue;
            if (p_unit.UnitType == UnitType.Closure) return ((ClosureUnit)p_unit.heapUnitValue).Function;
            return null;
        }

        private static int CountGlobalDeclarations(List<Instruction> p_body)
        {
            int count = 0;
            foreach (Instruction i in p_body)
                if (i.opCode == OpCode.DECLARE_GLOBAL
                    || (i.opCode == OpCode.DECLARE_FUNCTION && i.opA == 0 && i.opB == 0))
                    count++;
            return count;
        }

        private enum BodyKind { Main, Function, Closure }

        private class Context
        {
            public List<Unit> data;
            public int globalSlots;
            public int intrinsics;
            public List<string> errors;
        }

        private const int MaxErrorsPerBody = 5;

        private static void VerifyBody(Context c, List<Instruction> p_body, string p_where, BodyKind p_kind, int p_upvalues)
        {
            int start_errors = c.errors.Count;
            void Error(int at, string message)
            {
                if (c.errors.Count - start_errors < MaxErrorsPerBody)
                    c.errors.Add(p_where + ", instruction " + at
                        + (at >= 0 && at < p_body.Count ? " (" + p_body[at] + ")" : "") + ": " + message);
            }

            int n = p_body.Count;
            if (n == 0)
            {
                Error(-1, "empty body");
                return;
            }

            // shape of the body
            int return_target = -1;
            if (p_kind == BodyKind.Main)
            {
                if (p_body[n - 1].opCode != OpCode.EXIT)
                    Error(n - 1, "main must end with EXIT");
            }
            else
            {
                OpCode close = p_kind == BodyKind.Closure ? OpCode.CLOSE_CLOSURE : OpCode.CLOSE_FUNCTION;
                if (n < 3 || p_body[0].opCode != OpCode.OPEN_ENV || p_body[1].opCode != OpCode.RETURN_SET)
                    Error(0, "a function starts with OPEN_ENV, RETURN_SET");
                else
                {
                    return_target = 1 + p_body[1].opA;
                    if (return_target != n - 1)
                        Error(1, "RETURN_SET must point at the last instruction (" + (n - 1) + "), not " + return_target);
                }
                if (p_body[n - 1].opCode != close)
                    Error(n - 1, (p_kind == BodyKind.Closure ? "a closure" : "a function") + " must end with " + close);
            }

            // operands that do not depend on the flow
            for (int i = 0; i < n; i++)
            {
                Instruction ins = p_body[i];
                switch (ins.opCode)
                {
                    case OpCode.LOAD_DATA:
                        if (ins.opA >= c.data.Count)
                            Error(i, "data " + ins.opA + " does not exist (" + c.data.Count + " entries)");
                        else if (c.data[ins.opA].UnitType == UnitType.Function || c.data[ins.opA].UnitType == UnitType.Closure)
                            Error(i, "LOAD_DATA of a function; use DECLARE_FUNCTION");
                        break;
                    case OpCode.DECLARE_FUNCTION:
                        if (ins.opC >= c.data.Count)
                            Error(i, "data " + ins.opC + " does not exist (" + c.data.Count + " entries)");
                        else if (FunctionOf(c.data[ins.opC]) == null)
                            Error(i, "data " + ins.opC + " is not a function");
                        if (ins.opA > 1 || ins.opB > 1)
                            Error(i, "the first two operands are 0 or 1");
                        break;
                    case OpCode.LOAD_GLOBAL:
                        if (ins.opA >= c.globalSlots)
                            Error(i, "global " + ins.opA + " does not exist (" + c.globalSlots + " slots)");
                        break;
                    case OpCode.ASSIGN_GLOBAL:
                        if (ins.opA >= c.globalSlots)
                            Error(i, "global " + ins.opA + " does not exist (" + c.globalSlots + " slots)");
                        if (ins.opB > MaxModes)
                            Error(i, "assignment mode " + ins.opB + " (0..4)");
                        break;
                    case OpCode.LOAD_INTRINSIC:
                        if (ins.opA >= c.intrinsics)
                            Error(i, "intrinsic " + ins.opA + " does not exist (" + c.intrinsics + ")");
                        break;
                    case OpCode.LOAD_UPVALUE:
                    case OpCode.ASSIGN_UPVALUE:
                        if (ins.opA >= p_upvalues)
                            Error(i, p_kind == BodyKind.Closure
                                ? "upvalue " + ins.opA + " does not exist (" + p_upvalues + " in this closure)"
                                : "only a closure has upvalues");
                        if (ins.opCode == OpCode.ASSIGN_UPVALUE && ins.opB > MaxModes)
                            Error(i, "assignment mode " + ins.opB + " (0..4)");
                        break;
                    case OpCode.ASSIGN_VARIABLE:
                        if (ins.opC > MaxModes)
                            Error(i, "assignment mode " + ins.opC + " (0..4)");
                        break;
                    case OpCode.SET:
                        if (ins.opB > MaxModes)
                            Error(i, "assignment mode " + ins.opB + " (0..4)");
                        if (ins.opA == 0)
                            Error(i, "SET needs at least one index");
                        break;
                    case OpCode.ASSIGN_IMPORTED_GLOBAL:
                        if (ins.opC > MaxModes)
                            Error(i, "assignment mode " + ins.opC + " (0..4)");
                        break;
                }
            }

            // open blocks along the control flow
            int[] depth = new int[n];
            for (int i = 0; i < n; i++) depth[i] = -1;
            Stack<int> work = new Stack<int>();
            void Reach(int from, int at, int d)
            {
                if (at < 0 || at >= n)
                {
                    Error(from, "jumps to " + at + ", outside the body (0.." + (n - 1) + ")");
                    return;
                }
                if (depth[at] == -1)
                {
                    depth[at] = d;
                    work.Push(at);
                }
                else if (depth[at] != d)
                    Error(at, "reached with " + depth[at] + " and with " + d + " open blocks (OPEN_ENV/CLOSE_ENV unbalanced)");
            }
            Reach(0, 0, 0);
            while (work.Count > 0)
            {
                int i = work.Pop();
                int d = depth[i];
                Instruction ins = p_body[i];
                switch (ins.opCode)
                {
                    case OpCode.OPEN_ENV:
                        Reach(i, i + 1, d + 1);
                        break;
                    case OpCode.CLOSE_ENV:
                        if (d == 0)
                            Error(i, "CLOSE_ENV with no open block");
                        else
                            Reach(i, i + 1, d - 1);
                        break;
                    case OpCode.LOAD_VARIABLE:
                    case OpCode.ASSIGN_VARIABLE:
                        if (ins.opB >= d)
                            Error(i, "reaches block " + ins.opB + " up, but only " + d + " block(s) are open here");
                        Reach(i, i + 1, d);
                        break;
                    case OpCode.DECLARE_VARIABLE:
                        if (d == 0)
                            Error(i, "DECLARE_VARIABLE with no open block (use DECLARE_GLOBAL at the top level)");
                        Reach(i, i + 1, d);
                        break;
                    case OpCode.JUMP:
                        Reach(i, i + ins.opA, d);
                        break;
                    case OpCode.JUMP_BACK:
                        Reach(i, i - ins.opA, d);
                        break;
                    case OpCode.JUMP_IF_NOT_TRUE:
                        Reach(i, i + ins.opA, d);
                        Reach(i, i + 1, d);
                        break;
                    case OpCode.RETURN_SET:
                        // RETURN goes to the target, whose CLOSE_* resets the
                        // blocks, so the target does not inherit this depth.
                        if (p_kind == BodyKind.Main)
                            Error(i, "RETURN_SET belongs at the start of a function");
                        Reach(i, i + 1, d);
                        break;
                    case OpCode.RETURN:
                    case OpCode.EXIT:
                        break;
                    case OpCode.CLOSE_FUNCTION:
                    case OpCode.CLOSE_CLOSURE:
                        if (p_kind == BodyKind.Main)
                            Error(i, ins.opCode + " outside a function");
                        else if (i != n - 1)
                            Error(i, ins.opCode + " before the end of the function");
                        break;
                    default:
                        if (i + 1 >= n)
                            Error(i, "the last instruction falls off the end of the body");
                        else
                            Reach(i, i + 1, d);
                        break;
                }
            }
        }
    }
}
