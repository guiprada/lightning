using System;
using System.Collections.Generic;

using lightningChunk;

namespace lightningUnit
{
	public class FunctionUnit : HeapUnit
    {
        public string Name { get; private set; }
        public Operand Arity { get; private set; }
        public List<Instruction> Body { get; private set; }
        public ChunkPosition ChunkPosition { get; private set; }
        public string Module { get; private set; }
        public Operand OriginalPosition { get; private set; }

        // JIT state (see lightningVM.Jit): the compiled body, how many calls
        // it has had while interpreted, and whether compiling it failed.
        public System.Func<lightningVM.VM, Unit> Jitted;
        // the same code taking its arguments as .NET arguments (by arity)
        public System.Func<lightningVM.VM, Unit, Unit> Direct1;
        public System.Func<lightningVM.VM, Unit, Unit, Unit> Direct2;
        public System.Func<lightningVM.VM, Unit, Unit, Unit, Unit> Direct3;
        public int JitCalls;
        public bool JitFailed;
        // The function compiled ahead to native code (the playground's wasm
        // module, see WasmBackend): one entry per mix of argument types, at
        // the index whose bit a is set when argument a is a float (null where
        // there is no such variant). Each takes the arguments first argument
        // first, a float as its bits, and returns the result the same way.
        public NativeCall[] Natives;
        public int JitVersion;

        // Called when the body changes (module relocation), so a compiled
        // copy of the old body is not used.
        // Hot loops (see Jit.WarmLoop), by the pc of their JUMP_BACK: back jumps
        // counted, the compiled loop (returns the pc to go on from), and
        // loops the JIT gave up on (hits set to -1).
        public int[] LoopHits;
        public Func<lightningVM.VM, int>[] Loops;
        public int[] LoopGuardFails;
        // compiled with Units only (a call broke its type guards)
        public bool JitPlain;

        public void InvalidateJit()
        {
            lock (lightningVM.Jit.Rejected)
            {
                JitVersion++;
                Jitted = null;
                Direct1 = null;
                Direct2 = null;
                Direct3 = null;
                JitCalls = 0;
                JitFailed = false;
                LoopHits = null;
                Loops = null;
                LoopGuardFails = null;
            }
        }

        public override UnitType UnitType
        {
            get
            {
                return UnitType.Function;
            }
        }

        public FunctionUnit(string p_Name, string p_Module)
        {
            Name = p_Name;
            Module = p_Module;
        }

        public void Set(Operand p_Arity, List<Instruction> p_Body, ChunkPosition p_ChunkPosition, Operand p_OriginalPosition)
        {
            Arity = p_Arity;
            Body = p_Body;
            ChunkPosition = p_ChunkPosition;
            OriginalPosition = p_OriginalPosition;
        }
        public override string ToString()
        {
            string str = new string("fun" + " " + Name + ":" + Module + " " + " (" + Arity + ")\n");
            foreach (Instruction i in Body)
            {
                str += i.ToString() + "\n";
            }
            return str;
        }

        protected override bool ContentEquals(HeapUnit p_other)
        {
            FunctionUnit other_func = (FunctionUnit)p_other;
            return other_func.Name == this.Name && other_func.Module == this.Module;
        }

        public override int GetHashCode()
        {
            return Name.GetHashCode() + Module.GetHashCode();
        }
    }

    public class NativeCall
    {
        public System.Func<long[], long> Call;
        public bool FloatResult;
    }
}
