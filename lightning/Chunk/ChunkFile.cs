using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using lightningUnit;
using lightningPrelude;

namespace lightningChunk
{
    // Compiled programs on disk (.ltnc).
    //
    // A .ltnc file holds everything the compiler produced for one module: the
    // main body, its source positions, the data literals (numbers, strings,
    // chars, functions and closure templates, each function with its own body)
    // and the global name table. Loading it gives back a Chunk that runs in the
    // VM exactly like a freshly compiled one, without scanning, parsing or
    // compiling again.
    //
    // Global slots 0..n start with the prelude's intrinsics and tables, in
    // order, so the file records their names. A file compiled against another
    // prelude (an older or newer interpreter, or a build without Roslyn) is
    // refused instead of running with shifted globals.
    //
    // Layout (little endian):
    //   "LTNC" u16 version  u8 sizeof(Integer)  u8 sizeof(Float)
    //   string module_name
    //   u32 n  string intrinsic_name * n
    //   u32 n  string table_name * n
    //   u32 n  (string name, u16 address) * n            global names
    //   u32 n  unit * n                                  data literals
    //   body                                             main
    // unit:  u8 tag, then
    //   0 Float f64 | 1 Integer i64 | 2 String string | 3 Char u16
    //   4 Function function
    //   5 Closure function  u32 n (u8 chained, u16 a, u16 b) * n
    // function: string name, string module, u16 arity, u16 original_position, body
    // body:  u32 n (u16 opcode, u16 a, u16 b, u16 c) * n  then  (i32 line, i32 column) * n
    // string: u32 byte length + UTF-8 bytes
    public static class ChunkFile
    {
        public const string Extension = ".ltnc";
        private static readonly byte[] magic = Encoding.ASCII.GetBytes("LTNC");
        public const ushort Version = 2; // 2: CALL carries its argument count

        private const byte TagFloat = 0;
        private const byte TagInteger = 1;
        private const byte TagString = 2;
        private const byte TagChar = 3;
        private const byte TagFunction = 4;
        private const byte TagClosure = 5;

        // ----------------------------------------------------------------- save

        public static void Save(Chunk p_chunk, string p_path)
        {
            using (FileStream file = File.Create(p_path))
                Save(p_chunk, file);
        }

        public static void Save(Chunk p_chunk, Stream p_stream)
        {
            using (BinaryWriter w = new BinaryWriter(p_stream, Encoding.UTF8, true))
            {
                w.Write(magic);
                w.Write(Version);
                w.Write((byte)sizeof(Integer));
                w.Write((byte)sizeof(Float));
                WriteString(w, p_chunk.ModuleName);

                WritePreludeSignature(w, p_chunk.Prelude);

                Dictionary<string, Operand> globals = p_chunk.GlobalVariablesAddresses;
                w.Write((uint)globals.Count);
                foreach (KeyValuePair<string, Operand> entry in globals)
                {
                    WriteString(w, entry.Key);
                    w.Write(entry.Value);
                }

                List<Unit> data = p_chunk.GetData;
                w.Write((uint)data.Count);
                foreach (Unit unit in data)
                    WriteUnit(w, unit);

                WriteBody(w, p_chunk.Body, p_chunk.ChunkPosition);
            }
        }

        private static void WritePreludeSignature(BinaryWriter w, Library p_prelude)
        {
            w.Write((uint)p_prelude.intrinsics.Count);
            foreach (IntrinsicUnit intrinsic in p_prelude.intrinsics)
                WriteString(w, intrinsic.Name);
            w.Write((uint)p_prelude.tables.Count);
            foreach (KeyValuePair<string, TableUnit> entry in p_prelude.tables)
                WriteString(w, entry.Key);
        }

        private static void WriteUnit(BinaryWriter w, Unit p_unit)
        {
            switch (p_unit.UnitType)
            {
                case UnitType.Float:
                    w.Write(TagFloat);
                    w.Write((double)p_unit.floatValue);
                    break;
                case UnitType.Integer:
                    w.Write(TagInteger);
                    w.Write((long)p_unit.integerValue);
                    break;
                case UnitType.String:
                    w.Write(TagString);
                    WriteString(w, p_unit.ToString());
                    break;
                case UnitType.Char:
                    w.Write(TagChar);
                    w.Write((ushort)p_unit.charValue);
                    break;
                case UnitType.Function:
                    w.Write(TagFunction);
                    WriteFunction(w, (FunctionUnit)p_unit.heapUnitValue);
                    break;
                case UnitType.Closure:
                    ClosureUnit closure = (ClosureUnit)p_unit.heapUnitValue;
                    w.Write(TagClosure);
                    WriteFunction(w, closure.Function);
                    w.Write((uint)closure.UpValues.Count);
                    foreach (UpValueUnit upvalue in closure.UpValues)
                    {
                        w.Write(upvalue.IsChained ? (byte)1 : (byte)0);
                        if (upvalue.IsChained)
                        {
                            w.Write(upvalue.ChainedIndex);
                            w.Write((Operand)0);
                        }
                        else
                        {
                            w.Write(upvalue.Address);
                            w.Write(upvalue.Env);
                        }
                    }
                    break;
                default:
                    throw new InvalidDataException(
                        "Can not save a data literal of type " + p_unit.UnitType + " in a compiled file");
            }
        }

        private static void WriteFunction(BinaryWriter w, FunctionUnit p_function)
        {
            WriteString(w, p_function.Name);
            WriteString(w, p_function.Module);
            w.Write(p_function.Arity);
            w.Write(p_function.OriginalPosition);
            WriteBody(w, p_function.Body, p_function.ChunkPosition);
        }

        private static void WriteBody(BinaryWriter w, List<Instruction> p_body, ChunkPosition p_positions)
        {
            w.Write((uint)p_body.Count);
            foreach (Instruction instruction in p_body)
            {
                w.Write((Operand)instruction.opCode);
                w.Write(instruction.opA);
                w.Write(instruction.opB);
                w.Write(instruction.opC);
            }
            for (int i = 0; i < p_body.Count; i++)
            {
                PositionData position = i < p_positions.positions.Count
                    ? p_positions.positions[i]
                    : new PositionData(0, 0);
                w.Write(position.Line);
                w.Write(position.Column);
            }
        }

        private static void WriteString(BinaryWriter w, string p_string)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(p_string ?? "");
            w.Write((uint)bytes.Length);
            w.Write(bytes);
        }

        // ----------------------------------------------------------------- load

        public static bool IsCompiledFile(string p_path)
        {
            try
            {
                using (FileStream file = File.OpenRead(p_path))
                {
                    byte[] head = new byte[4];
                    return file.Read(head, 0, 4) == 4
                        && head[0] == magic[0] && head[1] == magic[1]
                        && head[2] == magic[2] && head[3] == magic[3];
                }
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static Chunk Load(string p_path, Library p_prelude)
        {
            using (FileStream file = File.OpenRead(p_path))
                return Load(file, p_prelude);
        }

        public static Chunk Load(Stream p_stream, Library p_prelude)
        {
            using (BinaryReader r = new BinaryReader(p_stream, Encoding.UTF8, true))
            {
                try
                {
                    return Read(r, p_prelude);
                }
                catch (EndOfStreamException)
                {
                    throw new InvalidDataException("Compiled file is truncated");
                }
            }
        }

        private static Chunk Read(BinaryReader r, Library p_prelude)
        {
            byte[] head = r.ReadBytes(4);
            if (head.Length != 4 || head[0] != magic[0] || head[1] != magic[1] || head[2] != magic[2] || head[3] != magic[3])
                throw new InvalidDataException("Not a compiled Celeste file (missing LTNC header)");
            ushort version = r.ReadUInt16();
            if (version != Version)
                throw new InvalidDataException(
                    "Compiled file has format version " + version + ", this interpreter reads version " + Version);
            byte integer_size = r.ReadByte();
            byte float_size = r.ReadByte();
            if (integer_size != sizeof(Integer) || float_size != sizeof(Float))
                throw new InvalidDataException(
                    "Compiled file uses " + (integer_size * 8) + " bit integers and " + (float_size * 8)
                    + " bit floats, this interpreter uses " + (sizeof(Integer) * 8) + " and " + (sizeof(Float) * 8));

            string module_name = ReadString(r);

            CheckPreludeSignature(r, p_prelude);

            uint global_count = r.ReadUInt32();
            Dictionary<string, Operand> globals = new Dictionary<string, Operand>();
            for (uint i = 0; i < global_count; i++)
            {
                string name = ReadString(r);
                globals[name] = r.ReadUInt16();
            }

            uint data_count = r.ReadUInt32();
            List<Unit> data = new List<Unit>((int)Math.Min(data_count, 1u << 16));
            for (uint i = 0; i < data_count; i++)
                data.Add(ReadUnit(r));

            List<Instruction> body;
            ChunkPosition positions;
            ReadBody(r, out body, out positions);

            int data_size = data.Count;
            CheckBody(body, data_size, "main");
            foreach (Unit unit in data)
            {
                if (unit.UnitType == UnitType.Function)
                    CheckBody(((FunctionUnit)unit.heapUnitValue).Body, data_size, ((FunctionUnit)unit.heapUnitValue).Name);
                else if (unit.UnitType == UnitType.Closure)
                    CheckBody(((ClosureUnit)unit.heapUnitValue).Function.Body, data_size, ((ClosureUnit)unit.heapUnitValue).Function.Name);
            }

            Chunk chunk = new Chunk(module_name, p_prelude, body, positions, data, globals);
            List<string> problems = ChunkVerifier.Verify(chunk);
            if (problems.Count > 0)
                throw new InvalidDataException("Compiled file is damaged: " + string.Join(" | ", problems.GetRange(0, Math.Min(3, problems.Count)))
                    + (problems.Count > 3 ? " | (+" + (problems.Count - 3) + " more)" : ""));
            return chunk;
        }

        private static void CheckPreludeSignature(BinaryReader r, Library p_prelude)
        {
            uint intrinsic_count = r.ReadUInt32();
            List<string> intrinsics = new List<string>();
            for (uint i = 0; i < intrinsic_count; i++)
                intrinsics.Add(ReadString(r));
            uint table_count = r.ReadUInt32();
            List<string> tables = new List<string>();
            for (uint i = 0; i < table_count; i++)
                tables.Add(ReadString(r));

            bool same = intrinsics.Count == p_prelude.intrinsics.Count && tables.Count == p_prelude.tables.Count;
            for (int i = 0; same && i < intrinsics.Count; i++)
                same = intrinsics[i] == p_prelude.intrinsics[i].Name;
            int index = 0;
            if (same)
                foreach (KeyValuePair<string, TableUnit> entry in p_prelude.tables)
                {
                    if (tables[index] != entry.Key) { same = false; break; }
                    index++;
                }
            if (!same)
                throw new InvalidDataException(
                    "Compiled file was made with a different prelude; compile the source again");
        }

        private static Unit ReadUnit(BinaryReader r)
        {
            byte tag = r.ReadByte();
            switch (tag)
            {
                case TagFloat:
                    return new Unit((Float)r.ReadDouble());
                case TagInteger:
                    return new Unit((Integer)r.ReadInt64());
                case TagString:
                    return new Unit(ReadString(r));
                case TagChar:
                    return new Unit((char)r.ReadUInt16());
                case TagFunction:
                    return new Unit(ReadFunction(r));
                case TagClosure:
                    {
                        FunctionUnit function = ReadFunction(r);
                        uint count = r.ReadUInt32();
                        List<UpValueUnit> upvalues = new List<UpValueUnit>();
                        for (uint i = 0; i < count; i++)
                        {
                            bool chained = r.ReadByte() != 0;
                            Operand a = r.ReadUInt16();
                            Operand b = r.ReadUInt16();
                            upvalues.Add(chained ? new UpValueUnit(a, true) : new UpValueUnit(a, b));
                        }
                        return new Unit(new ClosureUnit(function, upvalues));
                    }
                default:
                    throw new InvalidDataException("Unknown data literal tag " + tag + " in compiled file");
            }
        }

        private static FunctionUnit ReadFunction(BinaryReader r)
        {
            string name = ReadString(r);
            string module = ReadString(r);
            Operand arity = r.ReadUInt16();
            Operand original_position = r.ReadUInt16();
            List<Instruction> body;
            ChunkPosition positions;
            ReadBody(r, out body, out positions);
            FunctionUnit function = new FunctionUnit(name, module);
            function.Set(arity, body, positions, original_position);
            return function;
        }

        private static readonly int opcode_count = Enum.GetValues(typeof(OpCode)).Length;

        private static void ReadBody(BinaryReader r, out List<Instruction> p_body, out ChunkPosition p_positions)
        {
            uint count = r.ReadUInt32();
            p_body = new List<Instruction>((int)Math.Min(count, 1u << 16));
            for (uint i = 0; i < count; i++)
            {
                Operand opcode = r.ReadUInt16();
                if (opcode >= opcode_count)
                    throw new InvalidDataException("Unknown opcode " + opcode + " in compiled file");
                p_body.Add(new Instruction((OpCode)opcode, r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16()));
            }
            List<PositionData> positions = new List<PositionData>(p_body.Count);
            for (uint i = 0; i < count; i++)
                positions.Add(new PositionData(r.ReadInt32(), r.ReadInt32()));
            p_positions = new ChunkPosition(positions);
        }

        // A damaged or hand-made file must not make the VM read data that is
        // not there, so data addresses are checked once at load time.
        private static void CheckBody(List<Instruction> p_body, int p_dataSize, string p_where)
        {
            foreach (Instruction instruction in p_body)
            {
                bool bad = false;
                switch (instruction.opCode)
                {
                    case OpCode.LOAD_DATA:
                        bad = instruction.opA >= p_dataSize;
                        break;
                    case OpCode.DECLARE_FUNCTION:
                        bad = instruction.opC >= p_dataSize;
                        break;
                }
                if (bad)
                    throw new InvalidDataException(
                        "Compiled file is damaged: " + instruction + " in " + p_where + " points past the data");
            }
        }

        private static string ReadString(BinaryReader r)
        {
            uint length = r.ReadUInt32();
            if (length > int.MaxValue)
                throw new InvalidDataException("Compiled file is damaged: string too long");
            byte[] bytes = r.ReadBytes((int)length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
