using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using lightningUnit;
using lightningPrelude;

namespace lightningChunk
{
    // Celeste IR: a text form of a compiled program (.ltna), one instruction per
    // line. It is what other languages can generate to run on the Celeste VM,
    // and what `lightning_interpreter -d` prints. Reading it back gives the same
    // Chunk the compiler would build, and `-a` turns it into a .ltnc file.
    //
    //   .celeste-ir 1
    //   .module "exemplo"
    //   .global "total"                   ; slot after the prelude's, in order
    //   .data 0 int 42
    //   .data 1 float 1.5
    //   .data 2 string "ola\n"
    //   .data 3 char "a"
    //   .function 4 "soma" arity 2 module "exemplo"
    //       OPEN_ENV
    //       RETURN_SET L9
    //       ...
    //   L9:
    //       CLOSE_FUNCTION
    //   .end
    //   .closure 5 "conta" arity 0 module "exemplo"
    //       .upvalue local 0 1            ; address, env
    //       .upvalue chained 0            ; index in the enclosing closure
    //       ...
    //   .end
    //   .main
    //       LOAD_DATA 0        @1:9
    //       LOAD_GLOBAL write_line
    //       CALL 1                 (the number of arguments)
    //       EXIT
    //   .end
    //
    // Data entries are numbered from 0 in order. Instructions name their opcode
    // and its operands; `@line:column` is the source position and `;` starts a
    // comment. The four relative jumps (JUMP, JUMP_IF_NOT_TRUE, JUMP_BACK,
    // RETURN_SET) take a label, written on its own line as `Lname:`, so code can
    // be written without counting instructions. `.global "name"` lists the
    // program's own globals in the order DECLARE_GLOBAL creates them (a number
    // after the name gives the slot explicitly); the prelude's slots come
    // first and are not written. LOAD_GLOBAL, ASSIGN_GLOBAL and
    // LOAD_INTRINSIC take a name (a .global, an intrinsic or a prelude table) or
    // a number, so generated code does not depend on the order of the prelude.
    public static class ChunkText
    {
        public const string Extension = ".ltna";
        public const int Version = 1;

        // ---------------------------------------------------------------- write

        public static string Write(Chunk p_chunk)
        {
            Names names = new Names(p_chunk.Prelude, p_chunk.GlobalVariablesAddresses);
            StringBuilder s = new StringBuilder();
            s.Append(".celeste-ir ").Append(Version).Append('\n');
            s.Append(".module ").Append(Quote(p_chunk.ModuleName)).Append('\n');

            // The prelude's names come first and are implied; only the
            // program's own globals are written.
            Dictionary<string, Operand> prelude_globals = PreludeGlobals(p_chunk.Prelude);
            List<KeyValuePair<string, Operand>> globals = new List<KeyValuePair<string, Operand>>();
            foreach (KeyValuePair<string, Operand> entry in p_chunk.GlobalVariablesAddresses)
            {
                Operand prelude_address;
                if (!(prelude_globals.TryGetValue(entry.Key, out prelude_address) && prelude_address == entry.Value))
                    globals.Add(entry);
            }
            globals.Sort((a, b) => a.Value.CompareTo(b.Value));
            int next = prelude_globals.Count;
            foreach (KeyValuePair<string, Operand> entry in globals)
            {
                s.Append(".global ").Append(Quote(entry.Key));
                if (entry.Value != next)
                    s.Append(' ').Append(entry.Value);
                s.Append('\n');
                next = entry.Value + 1;
            }

            List<Unit> data = p_chunk.GetData;
            for (int i = 0; i < data.Count; i++)
                WriteData(s, i, data[i], names);

            s.Append(".main\n");
            WriteBody(s, p_chunk.Body, p_chunk.ChunkPosition, names);
            s.Append(".end\n");
            return s.ToString();
        }

        // Global slots the prelude fills before the program runs: its
        // intrinsics, then its tables, in order (as the compiler and the VM do).
        private static Dictionary<string, Operand> PreludeGlobals(Library p_prelude)
        {
            Dictionary<string, Operand> globals = new Dictionary<string, Operand>();
            int index = 0;
            foreach (IntrinsicUnit intrinsic in p_prelude.intrinsics)
                globals.TryAdd(intrinsic.Name, (Operand)index++);
            foreach (KeyValuePair<string, TableUnit> entry in p_prelude.tables)
                globals.TryAdd(entry.Key, (Operand)index++);
            return globals;
        }

        private static void WriteData(StringBuilder s, int p_index, Unit p_unit, Names p_names)
        {
            s.Append(".data ").Append(p_index).Append(' ');
            switch (p_unit.UnitType)
            {
                case UnitType.Integer:
                    s.Append("int ").Append(((long)p_unit.integerValue).ToString(CultureInfo.InvariantCulture)).Append('\n');
                    return;
                case UnitType.Float:
                    s.Append("float ").Append(FloatText((double)p_unit.floatValue)).Append('\n');
                    return;
                case UnitType.String:
                    s.Append("string ").Append(Quote(p_unit.ToString())).Append('\n');
                    return;
                case UnitType.Char:
                    s.Append("char ").Append(Quote(p_unit.charValue.ToString())).Append('\n');
                    return;
            }
            s.Length -= (".data " + p_index + " ").Length;
            if (p_unit.UnitType == UnitType.Function)
            {
                FunctionUnit function = (FunctionUnit)p_unit.heapUnitValue;
                WriteFunctionHeader(s, ".function", p_index, function);
                WriteBody(s, function.Body, function.ChunkPosition, p_names);
                s.Append(".end\n");
            }
            else if (p_unit.UnitType == UnitType.Closure)
            {
                ClosureUnit closure = (ClosureUnit)p_unit.heapUnitValue;
                WriteFunctionHeader(s, ".closure", p_index, closure.Function);
                foreach (UpValueUnit upvalue in closure.UpValues)
                {
                    if (upvalue.IsChained)
                        s.Append("    .upvalue chained ").Append(upvalue.ChainedIndex).Append('\n');
                    else
                        s.Append("    .upvalue local ").Append(upvalue.Address).Append(' ').Append(upvalue.Env).Append('\n');
                }
                WriteBody(s, closure.Function.Body, closure.Function.ChunkPosition, p_names);
                s.Append(".end\n");
            }
            else
                throw new FormatException("Can not write a data literal of type " + p_unit.UnitType);
        }

        private static void WriteFunctionHeader(StringBuilder s, string p_kind, int p_index, FunctionUnit p_function)
        {
            s.Append(p_kind).Append(' ').Append(p_index).Append(' ').Append(Quote(p_function.Name))
                .Append(" arity ").Append(p_function.Arity)
                .Append(" module ").Append(Quote(p_function.Module));
            if (p_function.OriginalPosition != 0)
                s.Append(" origin ").Append(p_function.OriginalPosition);
            s.Append('\n');
        }

        private static void WriteBody(StringBuilder s, List<Instruction> p_body, ChunkPosition p_positions, Names p_names)
        {
            // labels for every jump target
            SortedSet<int> targets = new SortedSet<int>();
            for (int i = 0; i < p_body.Count; i++)
            {
                int target;
                if (JumpTarget(p_body[i], i, out target))
                    targets.Add(target);
            }

            for (int i = 0; i <= p_body.Count; i++)
            {
                if (targets.Contains(i))
                    s.Append('L').Append(i).Append(":\n");
                if (i == p_body.Count)
                    break;

                Instruction instruction = p_body[i];
                StringBuilder line = new StringBuilder("    ");
                line.Append(instruction.opCode.ToString());
                string comment = null;
                int count = OperandCount(instruction.opCode);
                if (instruction.opCode == OpCode.CALL && instruction.opA == CallArgsUnknown)
                    count = 0;
                int jump_target;
                if (JumpTarget(instruction, i, out jump_target))
                    line.Append(" L").Append(jump_target);
                else
                {
                    Operand[] operands = { instruction.opA, instruction.opB, instruction.opC };
                    for (int k = 0; k < count; k++)
                    {
                        line.Append(' ');
                        string name = k == 0 ? p_names.NameFor(instruction.opCode, operands[0]) : null;
                        line.Append(name ?? operands[k].ToString(CultureInfo.InvariantCulture));
                    }
                }

                if (i < p_positions.positions.Count)
                {
                    PositionData position = p_positions.positions[i];
                    if (position.Line != 0 || position.Column != 0)
                    {
                        while (line.Length < 36) line.Append(' ');
                        line.Append(" @").Append(position.Line).Append(':').Append(position.Column);
                    }
                }
                if (comment != null)
                    line.Append("  ; ").Append(comment);
                s.Append(line).Append('\n');
            }
        }

        private static bool JumpTarget(Instruction p_instruction, int p_at, out int p_target)
        {
            switch (p_instruction.opCode)
            {
                case OpCode.JUMP:
                case OpCode.JUMP_IF_NOT_TRUE:
                case OpCode.RETURN_SET:
                    p_target = p_at + p_instruction.opA;
                    return true;
                case OpCode.JUMP_BACK:
                    p_target = p_at - p_instruction.opA;
                    return true;
                default:
                    p_target = 0;
                    return false;
            }
        }

        // How many operands each opcode takes, as written in the IR.
        // CALL's operand when the number of arguments is not known (IR from
        // before it was recorded); the VM then does not check it.
        public const Operand CallArgsUnknown = Operand.MaxValue;

        public static int OperandCount(OpCode p_opCode)
        {
            switch (p_opCode)
            {
                case OpCode.LOAD_DATA:
                case OpCode.ADD_IMMEDIATE:
                case OpCode.SUBTRACT_IMMEDIATE:
                case OpCode.MULTIPLY_IMMEDIATE:
                case OpCode.LESS_IMMEDIATE:
                case OpCode.LESS_EQUALS_IMMEDIATE:
                case OpCode.GREATER_IMMEDIATE:
                case OpCode.GREATER_EQUALS_IMMEDIATE:
                case OpCode.EQUALS_IMMEDIATE:
                case OpCode.NOT_EQUALS_IMMEDIATE:
                case OpCode.LOAD_GLOBAL:
                case OpCode.LOAD_UPVALUE:
                case OpCode.LOAD_INTRINSIC:
                case OpCode.JUMP:
                case OpCode.JUMP_IF_NOT_TRUE:
                case OpCode.JUMP_BACK:
                case OpCode.RETURN_SET:
                case OpCode.GET:
                case OpCode.NEW_TABLE:
                case OpCode.NEW_LIST:
                case OpCode.CALL:
                    return 1;
                case OpCode.ASSIGN_GLOBAL:
                case OpCode.ASSIGN_UPVALUE:
                case OpCode.LOAD_VARIABLE:
                case OpCode.LOAD_IMPORTED_GLOBAL:
                case OpCode.LOAD_IMPORTED_DATA:
                case OpCode.SET:
                    return 2;
                case OpCode.ASSIGN_VARIABLE:
                case OpCode.DECLARE_FUNCTION:
                case OpCode.ASSIGN_IMPORTED_GLOBAL:
                    return 3;
                default:
                    return 0;
            }
        }

        private static string FloatText(double p_value)
        {
            if (double.IsNaN(p_value)) return "nan";
            if (double.IsPositiveInfinity(p_value)) return "inf";
            if (double.IsNegativeInfinity(p_value)) return "-inf";
            string text = p_value.ToString("R", CultureInfo.InvariantCulture);
            if (text.IndexOfAny(new[] { '.', 'E', 'e' }) < 0)
                text += ".0";
            return text;
        }

        public static string Quote(string p_text)
        {
            StringBuilder s = new StringBuilder("\"");
            foreach (char c in p_text ?? "")
            {
                switch (c)
                {
                    case '\\': s.Append("\\\\"); break;
                    case '"': s.Append("\\\""); break;
                    case '\n': s.Append("\\n"); break;
                    case '\r': s.Append("\\r"); break;
                    case '\t': s.Append("\\t"); break;
                    case '\0': s.Append("\\0"); break;
                    default:
                        if (c < 0x20 || c == 0x7F || char.IsSurrogate(c))
                            s.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            s.Append(c);
                        break;
                }
            }
            return s.Append('"').ToString();
        }

        // Global, intrinsic and table names, both ways.
        private class Names
        {
            private readonly Dictionary<string, int> globalByName = new Dictionary<string, int>();
            private readonly Dictionary<int, string> globalName = new Dictionary<int, string>();
            private readonly Dictionary<string, int> intrinsicByName = new Dictionary<string, int>();
            private readonly List<string> intrinsicName = new List<string>();

            public Names(Library p_prelude, Dictionary<string, Operand> p_globals)
            {
                int index = 0;
                foreach (IntrinsicUnit intrinsic in p_prelude.intrinsics)
                {
                    intrinsicName.Add(intrinsic.Name);
                    if (!intrinsicByName.ContainsKey(intrinsic.Name))
                        intrinsicByName[intrinsic.Name] = index;
                    AddGlobal(intrinsic.Name, index);
                    index++;
                }
                foreach (KeyValuePair<string, TableUnit> entry in p_prelude.tables)
                {
                    AddGlobal(entry.Key, index);
                    index++;
                }
                if (p_globals != null)
                    foreach (KeyValuePair<string, Operand> entry in p_globals)
                    {
                        globalByName[entry.Key] = entry.Value; // a user global wins
                        globalName[entry.Value] = entry.Key;
                    }
            }

            public void AddUserGlobal(string p_name, int p_address)
            {
                globalByName[p_name] = p_address;
                globalName[p_address] = p_name;
            }

            private void AddGlobal(string p_name, int p_index)
            {
                if (!globalByName.ContainsKey(p_name))
                    globalByName[p_name] = p_index;
                if (!globalName.ContainsKey(p_index))
                    globalName[p_index] = p_name;
            }

            // A name is written only when reading it back gives the same number.
            public string NameFor(OpCode p_opCode, Operand p_operand)
            {
                string name;
                int back;
                switch (p_opCode)
                {
                    case OpCode.LOAD_GLOBAL:
                    case OpCode.ASSIGN_GLOBAL:
                        if (globalName.TryGetValue(p_operand, out name) && IsPlainName(name)
                            && globalByName.TryGetValue(name, out back) && back == p_operand)
                            return name;
                        return null;
                    case OpCode.LOAD_INTRINSIC:
                        if (p_operand < intrinsicName.Count && IsPlainName(intrinsicName[p_operand])
                            && intrinsicByName.TryGetValue(intrinsicName[p_operand], out back) && back == p_operand)
                            return intrinsicName[p_operand];
                        return null;
                    default:
                        return null;
                }
            }

            public bool Resolve(OpCode p_opCode, string p_name, out int p_value)
            {
                if (p_opCode == OpCode.LOAD_INTRINSIC)
                    return intrinsicByName.TryGetValue(p_name, out p_value);
                return globalByName.TryGetValue(p_name, out p_value);
            }
        }

        private static bool IsPlainName(string p_name)
        {
            if (string.IsNullOrEmpty(p_name)) return false;
            if (!(char.IsLetter(p_name[0]) || p_name[0] == '_')) return false;
            foreach (char c in p_name)
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return p_name[0] != 'L' || !IsLabelLike(p_name);
        }

        private static bool IsLabelLike(string p_name)
        {
            return p_name.Length > 1 && char.IsDigit(p_name[1]);
        }

        // ----------------------------------------------------------------- read

        // The first line that is not blank or a comment is ".celeste-ir".
        public static bool LooksLikeIR(string p_text)
        {
            foreach (string raw in p_text.Split('\n'))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0 || line.StartsWith(";")) continue;
                return line.StartsWith(".celeste-ir");
            }
            return false;
        }

        public static Chunk Read(string p_text, Library p_prelude)
        {
            return new Reader(p_text, p_prelude).Read();
        }

        private class Reader
        {
            private readonly string[] lines;
            private readonly Library prelude;
            private int lineIndex;
            private Names names;

            public Reader(string p_text, Library p_prelude)
            {
                lines = p_text.Replace("\r\n", "\n").Split('\n');
                prelude = p_prelude;
            }

            // Next line without its comment, trimmed; null at the end.
            private string Next()
            {
                while (lineIndex < lines.Length)
                {
                    current = lineIndex;
                    string line = StripComment(lines[lineIndex]).Trim();
                    lineIndex++;
                    if (line.Length > 0)
                        return line;
                }
                return null;
            }

            private int current;

            private FormatException ErrorHere(string p_message)
            {
                return new FormatException("IR line " + (current + 1) + ": " + p_message);
            }

            public Chunk Read()
            {
                string line = Next();
                if (line == null || !line.StartsWith(".celeste-ir"))
                    throw ErrorHere("expected .celeste-ir " + Version + " on the first line");
                Tokens header = new Tokens(line, this);
                header.Word();
                int version = header.Int();
                if (version != Version)
                    throw ErrorHere("IR version " + version + ", this interpreter reads version " + Version);

                string module_name = null;
                Dictionary<string, Operand> globals = PreludeGlobals(prelude);
                int prelude_slots = prelude.intrinsics.Count + prelude.tables.Count;
                int next_global = prelude_slots;
                List<Unit> data = new List<Unit>();
                List<Instruction> main_body = null;
                ChunkPosition main_positions = new ChunkPosition(new List<PositionData>());
                names = new Names(prelude, null);

                while ((line = Next()) != null)
                {
                    Tokens t = new Tokens(line, this);
                    string directive = t.Word();
                    switch (directive)
                    {
                        case ".module":
                            module_name = t.Quoted();
                            t.End();
                            break;
                        case ".global":
                            {
                                string name = t.Quoted();
                                int address = t.AtEnd ? next_global : t.Int();
                                if (address < prelude_slots)
                                    throw ErrorHere("global " + name + " at " + address + " would replace a prelude slot (the program's globals start at " + prelude_slots + ")");
                                next_global = address + 1;
                                if (address < 0 || address > Operand.MaxValue)
                                    throw ErrorHere("global address out of range");
                                globals[name] = (Operand)address;
                                names.AddUserGlobal(name, address);
                                t.End();
                                break;
                            }
                        case ".data":
                            {
                                CheckIndex(t.Int(), data.Count);
                                string kind = t.Word();
                                switch (kind)
                                {
                                    case "int":
                                        data.Add(new Unit((Integer)t.Long()));
                                        break;
                                    case "float":
                                        data.Add(new Unit((Float)t.Double()));
                                        break;
                                    case "string":
                                        data.Add(new Unit(t.Quoted()));
                                        break;
                                    case "char":
                                        {
                                            string c = t.Quoted();
                                            if (c.Length != 1) throw ErrorHere("a char holds exactly one character");
                                            data.Add(new Unit(c[0]));
                                            break;
                                        }
                                    default:
                                        throw ErrorHere("unknown data kind " + kind + " (int, float, string or char)");
                                }
                                t.End();
                                break;
                            }
                        case ".function":
                        case ".closure":
                            {
                                CheckIndex(t.Int(), data.Count);
                                string name = t.Quoted();
                                t.Expect("arity");
                                int arity = t.Int();
                                string module = module_name ?? "";
                                int origin = 0;
                                while (!t.AtEnd)
                                {
                                    string key = t.Word();
                                    if (key == "module") module = t.Quoted();
                                    else if (key == "origin") origin = t.Int();
                                    else throw ErrorHere("unknown attribute " + key + " (module or origin)");
                                }
                                if (arity < 0 || arity > Operand.MaxValue || origin < 0 || origin > Operand.MaxValue)
                                    throw ErrorHere("arity or origin out of range");
                                List<UpValueUnit> upvalues = new List<UpValueUnit>();
                                List<Instruction> body;
                                ChunkPosition positions;
                                ReadBody(directive == ".closure" ? upvalues : null, out body, out positions);
                                FunctionUnit function = new FunctionUnit(name, module);
                                function.Set((Operand)arity, body, positions, (Operand)origin);
                                if (directive == ".closure")
                                    data.Add(new Unit(new ClosureUnit(function, upvalues)));
                                else
                                    data.Add(new Unit(function));
                                break;
                            }
                        case ".main":
                            t.End();
                            if (main_body != null) throw ErrorHere(".main appears twice");
                            ReadBody(null, out main_body, out main_positions);
                            break;
                        default:
                            throw ErrorHere("unknown directive " + directive);
                    }
                }
                if (module_name == null) throw ErrorHere("missing .module");
                if (main_body == null) throw ErrorHere("missing .main");

                CheckDataAddresses(main_body, data.Count, "main");
                foreach (Unit unit in data)
                {
                    FunctionUnit f = unit.UnitType == UnitType.Function ? (FunctionUnit)unit.heapUnitValue
                        : unit.UnitType == UnitType.Closure ? ((ClosureUnit)unit.heapUnitValue).Function : null;
                    if (f != null) CheckDataAddresses(f.Body, data.Count, f.Name);
                }
                Chunk chunk = new Chunk(module_name, prelude, main_body, main_positions, data, globals);
                List<string> problems = ChunkVerifier.Verify(chunk);
                if (problems.Count > 0)
                    throw new FormatException("IR: " + string.Join(" | ", problems.GetRange(0, Math.Min(3, problems.Count)))
                        + (problems.Count > 3 ? " | (+" + (problems.Count - 3) + " more)" : ""));
                return chunk;
            }

            private void CheckIndex(int p_index, int p_expected)
            {
                if (p_index != p_expected)
                    throw ErrorHere("data entry " + p_index + " out of order, expected " + p_expected);
            }

            private void CheckDataAddresses(List<Instruction> p_body, int p_dataCount, string p_where)
            {
                foreach (Instruction instruction in p_body)
                {
                    if ((instruction.opCode == OpCode.LOAD_DATA && instruction.opA >= p_dataCount)
                        || (instruction.opCode == OpCode.DECLARE_FUNCTION && instruction.opC >= p_dataCount))
                        throw new FormatException("IR: " + instruction + " in " + p_where + " points past the data (" + p_dataCount + " entries)");
                }
            }

            private struct Pending
            {
                public int at;
                public string label;
                public int line;
            }

            private void ReadBody(List<UpValueUnit> p_upvalues, out List<Instruction> p_body, out ChunkPosition p_positions)
            {
                List<Instruction> body = new List<Instruction>();
                List<PositionData> positions = new List<PositionData>();
                Dictionary<string, int> labels = new Dictionary<string, int>();
                List<Pending> pending = new List<Pending>();
                string line;
                while (true)
                {
                    line = Next();
                    if (line == null) throw ErrorHere("missing .end");
                    if (line == ".end") break;

                    if (line.StartsWith(".upvalue"))
                    {
                        if (p_upvalues == null) throw ErrorHere(".upvalue only goes in a .closure");
                        if (body.Count > 0) throw ErrorHere(".upvalue goes before the first instruction");
                        Tokens u = new Tokens(line, this);
                        u.Word();
                        string kind = u.Word();
                        if (kind == "chained")
                            p_upvalues.Add(new UpValueUnit(u.Operand(), true));
                        else if (kind == "local")
                        {
                            Operand address = u.Operand();
                            p_upvalues.Add(new UpValueUnit(address, u.Operand()));
                        }
                        else throw ErrorHere("upvalue kind is local or chained");
                        u.End();
                        continue;
                    }

                    // labels, possibly before an instruction on the same line
                    while (true)
                    {
                        int colon = line.IndexOf(':');
                        int at = line.IndexOf('@');
                        if (colon <= 0 || (at >= 0 && at < colon)) break;
                        string label = line.Substring(0, colon).Trim();
                        if (label.Contains(' ')) break;
                        if (labels.ContainsKey(label)) throw ErrorHere("label " + label + " defined twice");
                        labels[label] = body.Count;
                        line = line.Substring(colon + 1).Trim();
                    }
                    if (line.Length == 0) continue;

                    PositionData position = new PositionData(0, 0);
                    int at_sign = line.LastIndexOf('@');
                    if (at_sign >= 0)
                    {
                        string[] parts = line.Substring(at_sign + 1).Trim().Split(':');
                        int l, c;
                        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out l)
                            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out c))
                            throw ErrorHere("position is written @line:column");
                        position = new PositionData(l, c);
                        line = line.Substring(0, at_sign).Trim();
                    }

                    Tokens t = new Tokens(line, this);
                    string op_name = t.Word();
                    OpCode op;
                    if (!Enum.TryParse(op_name, false, out op) || !Enum.IsDefined(typeof(OpCode), op) || char.IsDigit(op_name[0]))
                        throw ErrorHere("unknown opcode " + op_name);
                    Operand[] operands = new Operand[3];
                    bool is_jump = op == OpCode.JUMP || op == OpCode.JUMP_IF_NOT_TRUE || op == OpCode.JUMP_BACK || op == OpCode.RETURN_SET;
                    int count = OperandCount(op);
                    if (op == OpCode.CALL && t.AtEnd)
                    {
                        // IR written before CALL carried its argument count
                        count = 0;
                        operands[0] = CallArgsUnknown;
                    }
                    for (int k = 0; k < count; k++)
                    {
                        string word = t.Word();
                        if (word == null) throw ErrorHere(op_name + " takes " + count + " operand(s)");
                        if (is_jump && k == 0 && !IsNumber(word))
                        {
                            pending.Add(new Pending { at = body.Count, label = word, line = current });
                            continue;
                        }
                        int value;
                        if (IsNumber(word))
                            value = int.Parse(word, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        else if (k == 0 && names.Resolve(op, word, out value)) { }
                        else
                            throw ErrorHere("unknown name " + word + " for " + op_name);
                        if (value < 0 || value > Operand.MaxValue)
                            throw ErrorHere("operand " + word + " out of range 0.." + Operand.MaxValue);
                        operands[k] = (Operand)value;
                    }
                    if (!t.AtEnd) throw ErrorHere(op_name + " takes " + count + " operand(s)");
                    body.Add(new Instruction(op, operands[0], operands[1], operands[2]));
                    positions.Add(position);
                }

                foreach (Pending p in pending)
                {
                    int target;
                    if (!labels.TryGetValue(p.label, out target))
                        throw new FormatException("IR line " + (p.line + 1) + ": unknown label " + p.label);
                    Instruction instruction = body[p.at];
                    int distance = instruction.opCode == OpCode.JUMP_BACK ? p.at - target : target - p.at;
                    if (distance < 0 || distance > Operand.MaxValue)
                        throw new FormatException("IR line " + (p.line + 1) + ": label " + p.label + " is "
                            + (instruction.opCode == OpCode.JUMP_BACK ? "after" : "before") + " the jump; "
                            + (instruction.opCode == OpCode.JUMP_BACK ? "JUMP_BACK goes backwards" : instruction.opCode + " goes forwards"));
                    body[p.at] = new Instruction(instruction.opCode, (Operand)distance, instruction.opB, instruction.opC);
                }
                p_body = body;
                p_positions = new ChunkPosition(positions);
            }

            private static bool IsNumber(string p_word)
            {
                if (p_word.Length == 0) return false;
                int start = p_word[0] == '-' ? 1 : 0;
                if (start == p_word.Length) return false;
                for (int i = start; i < p_word.Length; i++)
                    if (!char.IsDigit(p_word[i])) return false;
                return true;
            }

            private static string StripComment(string p_line)
            {
                bool in_string = false;
                for (int i = 0; i < p_line.Length; i++)
                {
                    char c = p_line[i];
                    if (in_string)
                    {
                        if (c == '\\') i++;
                        else if (c == '"') in_string = false;
                    }
                    else if (c == '"') in_string = true;
                    else if (c == ';') return p_line.Substring(0, i);
                }
                return p_line;
            }

            // Words and quoted strings of one line.
            private class Tokens
            {
                private readonly string text;
                private readonly Reader reader;
                private int at;

                public Tokens(string p_text, Reader p_reader)
                {
                    text = p_text;
                    reader = p_reader;
                    at = 0;
                }

                private void Skip()
                {
                    while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
                }

                public bool AtEnd { get { Skip(); return at >= text.Length; } }

                public void End()
                {
                    if (!AtEnd) throw reader.ErrorHere("unexpected " + text.Substring(at));
                }

                public string Word()
                {
                    Skip();
                    if (at >= text.Length) return null;
                    int start = at;
                    while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
                    return text.Substring(start, at - start);
                }

                public void Expect(string p_word)
                {
                    string w = Word();
                    if (w != p_word) throw reader.ErrorHere("expected " + p_word + (w == null ? "" : ", found " + w));
                }

                public int Int()
                {
                    string w = Word();
                    int value;
                    if (w == null || !int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                        throw reader.ErrorHere("expected a number" + (w == null ? "" : ", found " + w));
                    return value;
                }

                public Operand Operand()
                {
                    int value = Int();
                    if (value < 0 || value > global::System.UInt16.MaxValue)
                        throw reader.ErrorHere("operand out of range");
                    return (Operand)value;
                }

                public long Long()
                {
                    string w = Word();
                    long value;
                    if (w == null || !long.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                        throw reader.ErrorHere("expected an integer" + (w == null ? "" : ", found " + w));
                    return value;
                }

                public double Double()
                {
                    string w = Word();
                    if (w == "nan") return double.NaN;
                    if (w == "inf") return double.PositiveInfinity;
                    if (w == "-inf") return double.NegativeInfinity;
                    double value;
                    if (w == null || !double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                        throw reader.ErrorHere("expected a float" + (w == null ? "" : ", found " + w));
                    return value;
                }

                public string Quoted()
                {
                    Skip();
                    if (at >= text.Length || text[at] != '"')
                        throw reader.ErrorHere("expected a quoted string");
                    at++;
                    StringBuilder s = new StringBuilder();
                    while (true)
                    {
                        if (at >= text.Length) throw reader.ErrorHere("unterminated string");
                        char c = text[at++];
                        if (c == '"') break;
                        if (c != '\\') { s.Append(c); continue; }
                        if (at >= text.Length) throw reader.ErrorHere("unterminated string");
                        char e = text[at++];
                        switch (e)
                        {
                            case 'n': s.Append('\n'); break;
                            case 'r': s.Append('\r'); break;
                            case 't': s.Append('\t'); break;
                            case '0': s.Append('\0'); break;
                            case '\\': s.Append('\\'); break;
                            case '"': s.Append('"'); break;
                            case 'u':
                                {
                                    int code;
                                    if (at + 4 > text.Length || !int.TryParse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                        throw reader.ErrorHere("\\u takes four hex digits");
                                    s.Append((char)code);
                                    at += 4;
                                    break;
                                }
                            default:
                                throw reader.ErrorHere("unknown escape \\" + e);
                        }
                    }
                    return s.ToString();
                }
            }
        }
    }
}
