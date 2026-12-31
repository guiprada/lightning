using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

using lightningChunk;
using lightningUnit;
using lightningExceptions;

namespace lightningVM
{
    // A baseline JIT: turns the IR of a function into a .NET delegate
    // (System.Linq.Expressions, compiled by the .NET JIT to machine code).
    //
    // The compiled function keeps its variables in .NET locals instead of the
    // VM's variable envs, and keeps the operand stack in .NET temporaries
    // inside a straight run of code; it spills to the VM stack before a call,
    // a jump or an instruction that works on the stack itself (GET, SET,
    // NEW_TABLE...), so a callee finds its arguments where the interpreter
    // puts them. Every operation does what the interpreter does (JitOps
    // mirrors VM.Run), so a compiled function behaves like the interpreted
    // one; only error positions are lost.
    //
    // Closure bodies are compiled too (upvalues are read from the env the
    // call opens). Functions that create closures (DECLARE_FUNCTION) or read
    // variables outside their own envs are left to the interpreter. A function is compiled after Threshold interpreted
    // calls; compiled code runs at most MaxDepth calls deep on the .NET stack,
    // deeper calls go back to the interpreter, whose call stack is its own.
    public static class Jit
    {
        public static bool Enabled = Environment.GetEnvironmentVariable("LIGHTNING_JIT") == "1";
        public static int Threshold =
            int.TryParse(Environment.GetEnvironmentVariable("LIGHTNING_JIT_THRESHOLD"), out int t) && t > 0 ? t : 2;
        public const int MaxDepth = 200;

        // How many functions were compiled and how many were left to the
        // interpreter, with the first instruction that stopped each one.
        public static int Compiled;
        public static double CompileMs;
        public static readonly Dictionary<string, int> Rejected = new Dictionary<string, int>();

        public static string Stats()
        {
            lock (Rejected)
            {
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, int> r in Rejected)
                    parts.Add(r.Key + " " + r.Value);
                return "jit: " + Compiled + " functions and " + LoopsCompiled + " loops compiled (" + GuardRebuilds + " rebuilt without types; loops: tree " + TreeMs.ToString("0") + " ms, compile " + NetCompileMs.ToString("0") + " ms of which .NET JIT " + RyuJitMs.ToString("0") + " ms) in " + CompileMs.ToString("0") + " ms, left to the interpreter: " + (parts.Count == 0 ? "none" : string.Join(", ", parts));
            }
        }

        // When false (tests), a hot function is compiled on the spot; when
        // true it is compiled on a thread-pool thread while the interpreter
        // keeps running it, which hides the compile time (the first compile
        // also loads the expression compiler, tens of milliseconds).
        public static bool Background = Environment.GetEnvironmentVariable("LIGHTNING_JIT_SYNC") != "1";

        // The first compile loads and warms up the expression compiler (tens
        // of milliseconds); with the JIT on, do that on a pool thread at
        // startup, while the program starts in the interpreter.
        static Jit()
        {
            if (Enabled && Background)
                System.Threading.ThreadPool.UnsafeQueueUserWorkItem(_ => WarmUp(), null);
        }

        static void WarmUp()
        {
            try
            {
                ParameterExpression w = Expression.Parameter(typeof(VM), "vm");
                ParameterExpression t = Expression.Variable(U, "t");
                Expression body = Expression.Block(U, new[] { t },
                    Expression.Assign(t, Op("Add", Op("Void"), Op("Void"))),
                    Expression.IfThen(Expression.Not(Op("LtB", t, t)), Expression.Empty()),
                    t);
                Expression.Lambda<Func<VM, Unit>>(body, "jit_warm_up", new[] { w }).Compile();
            }
            catch (Exception)
            {
                // only a warm-up
            }
        }

        // Counts a call; compiles the function when it gets hot. True when
        // p_function.Jitted is ready.
        public static bool Warm(FunctionUnit p_function, VM p_vm = null)
        {
            if (p_function.JitFailed)
                return false;
            if (++p_function.JitCalls != Threshold)
                return p_function.Jitted != null;
            int version = p_function.JitVersion;
            // the arguments of this call (on the VM stack) and the constants
            // the function loads, read here on the program's thread
            FunctionSnapshot snap = p_vm == null || p_function.JitPlain ? null : TakeFunctionSnapshot(p_function, p_vm);
            if (Background)
            {
                System.Threading.ThreadPool.UnsafeQueueUserWorkItem(_ => Build(p_function, version, snap), null);
                return false;
            }
            Build(p_function, version, snap);
            return p_function.Jitted != null;
        }

        // What a function is specialized to: the integer arguments of the call
        // that made it hot and the integer constants it loads.
        public class FunctionSnapshot
        {
            public bool[] IntArguments;
            public Dictionary<int, long> Constants = new Dictionary<int, long>();
        }

        static FunctionSnapshot TakeFunctionSnapshot(FunctionUnit p_function, VM p_vm)
        {
            List<Instruction> body = p_function.Body;
            foreach (Instruction ins in body)
                if (ins.opCode == OpCode.CLOSE_CLOSURE)
                    return null; // closures keep the plain code (their entry opens the upvalue env)
            FunctionSnapshot snap = new FunctionSnapshot();
            int arity = p_function.Arity;
            snap.IntArguments = new bool[arity];
            if (arity >= 1 && arity <= MaxDirectArity && p_vm.JitStackCount() >= arity)
                for (int i = 0; i < arity; i++)
                    snap.IntArguments[i] = p_vm.JitPeek(i).IsInteger;
            foreach (Instruction ins in body)
                if (ins.opCode == OpCode.LOAD_DATA && !snap.Constants.ContainsKey(ins.opA))
                {
                    Unit value = p_vm.JitData(ins.opA);
                    if (value.IsInteger)
                        snap.Constants[ins.opA] = value.integerValue;
                }
            return snap;
        }

        // A specialized function was called with other types (or its
        // constants changed): it is rebuilt with plain Units.
        public static void FunctionGuardFailed(FunctionUnit p_function)
        {
            lock (Rejected)
            {
                if (p_function.JitPlain)
                    return;
                p_function.JitPlain = true;
                p_function.JitVersion++;
                p_function.Jitted = null;
                p_function.Direct1 = null;
                p_function.Direct2 = null;
                p_function.Direct3 = null;
                p_function.JitCalls = Threshold - 1;
                p_function.JitFailed = false;
                GuardRebuilds++;
            }
        }

        // Back jumps before a loop is compiled. A loop is compiled where it
        // runs, so it pays off also in the main body and in a function that
        // is called once.
        public static int LoopThreshold =
            int.TryParse(Environment.GetEnvironmentVariable("LIGHTNING_JIT_LOOP_THRESHOLD"), out int t) && t > 0 ? t : 200;
        public static int LoopsCompiled;

        // Counts a back jump; returns the compiled loop when it is ready.
        // The types the loop's variables hold now are read here (the loop is
        // specialized to them, see Emit); the loop is built on the pool.
        public static Func<VM, int> WarmLoop(FunctionUnit p_function, int p_back, VM p_vm)
        {
            Func<VM, int>[] loops = p_function.Loops;
            if (loops != null)
            {
                Func<VM, int> ready = loops[p_back];
                if (ready != null)
                    return ready;
            }
            int[] hits = p_function.LoopHits;
            if (hits == null)
            {
                hits = new int[p_function.Body.Count];
                p_function.LoopHits = hits;
            }
            if (hits[p_back] < 0 || ++hits[p_back] != LoopThreshold)
                return null;
            BuildLoop(p_function, p_back, p_vm);
            return p_function.Loops?[p_back];
        }

        // What the VM holds at a loop's JUMP_BACK when it gets hot, read on
        // the program's thread so the loop can be built on a pool thread: the
        // outer variables it uses (by key, see Emit) with whether a closure
        // holds an open upvalue on them, and the constants it loads.
        public class LoopSnapshot
        {
            public Dictionary<long, Unit> Variables = new Dictionary<long, Unit>();
            public HashSet<long> Upvalues = new HashSet<long>();
            public Dictionary<int, Unit> Data = new Dictionary<int, Unit>();
        }

        static LoopSnapshot TakeSnapshot(List<Instruction> p_body, int p_back, VM p_vm)
        {
            LoopSnapshot snap = new LoopSnapshot();
            int first = p_back - p_body[p_back].opA;
            int[] depth = LoopDepths(p_body, first, p_back);
            int env_now = p_vm.JitEnv();
            for (int pc = first; pc <= p_back; pc++)
            {
                Instruction ins = p_body[pc];
                if (ins.opCode == OpCode.LOAD_DATA)
                {
                    if (!snap.Data.ContainsKey(ins.opA))
                        snap.Data[ins.opA] = p_vm.JitData(ins.opA);
                    continue;
                }
                if (depth == null || (ins.opCode != OpCode.LOAD_VARIABLE && ins.opCode != OpCode.ASSIGN_VARIABLE)) continue;
                if (depth[pc - first] < 0) continue;
                int k = depth[pc - first] - ins.opB;
                if (k > 0) continue;
                long key = ((long)(-k) << 16) | (uint)ins.opA;
                int env = env_now + k;
                if (env < 0 || snap.Variables.ContainsKey(key)) continue;
                snap.Variables[key] = p_vm.JitLoadVariableAt(ins.opA, env);
                if (p_vm.JitHasUpvalue(ins.opA, env))
                    snap.Upvalues.Add(key);
            }
            return snap;
        }

        // How many times a specialized loop may find other types on entry
        // before it is rebuilt without the specialization.
        public const int MaxGuardFailures = 3;

        // A specialized loop refused to start (a variable or constant it was
        // specialized to holds another type now).
        public static void LoopGuardFailed(FunctionUnit p_function, int p_back, VM p_vm)
        {
            int[] fails = p_function.LoopGuardFails;
            if (fails == null)
            {
                fails = new int[p_function.Body.Count];
                p_function.LoopGuardFails = fails;
            }
            if (++fails[p_back] != MaxGuardFailures)
                return;
            lock (Rejected)
            {
                if (p_function.Loops != null)
                    p_function.Loops[p_back] = null;
                GuardRebuilds++;
            }
            BuildLoop(p_function, p_back, null);
        }
        public static int GuardRebuilds;
        public static double TreeMs, NetCompileMs, RyuJitMs;

        static void BuildLoop(FunctionUnit p_function, int p_back, VM p_vm)
        {
            int version = p_function.JitVersion;
            List<Instruction> body = new List<Instruction>(p_function.Body);
            LoopSnapshot snap = p_vm == null ? null : TakeSnapshot(body, p_back, p_vm);
            if (Background)
                System.Threading.ThreadPool.UnsafeQueueUserWorkItem(_ => FinishLoop(p_function, p_back, version, body, snap), null);
            else
                FinishLoop(p_function, p_back, version, body, snap);
        }

        static void FinishLoop(FunctionUnit p_function, int p_back, int p_version, List<Instruction> p_body, LoopSnapshot p_snap)
        {
            Func<VM, int> compiled = null;
            string reason = null;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Expression<Func<VM, int>> lambda = PrepareLoop(p_body, p_back, p_snap, out reason);
                long built = System.Diagnostics.Stopwatch.GetTimestamp();
                TimeSpan jit0 = System.Runtime.JitInfo.GetCompilationTime(true);
                compiled = lambda?.Compile();
                TimeSpan jit1 = System.Runtime.JitInfo.GetCompilationTime(true);
                lock (Rejected)
                {
                    TreeMs += System.Diagnostics.Stopwatch.GetElapsedTime(started, built).TotalMilliseconds;
                    NetCompileMs += System.Diagnostics.Stopwatch.GetElapsedTime(built).TotalMilliseconds;
                    RyuJitMs += (jit1 - jit0).TotalMilliseconds;
                }
            }
            catch (Exception e)
            {
                compiled = null;
                reason = "error: " + e.GetType().Name;
            }
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            lock (Rejected)
            {
                CompileMs += ms;
                if (p_function.JitVersion != p_version)
                    return;
                if (compiled == null)
                {
                    int[] hits = p_function.LoopHits;
                    if (hits != null) hits[p_back] = -1;
                    string key = "loop " + (reason ?? "error");
                    Rejected[key] = Rejected.TryGetValue(key, out int c) ? c + 1 : 1;
                    return;
                }
                LoopsCompiled++;
                Func<VM, int>[] loops = p_function.Loops ?? new Func<VM, int>[p_function.Body.Count];
                loops[p_back] = compiled;
                p_function.Loops = loops;
            }
        }

        static void Build(FunctionUnit p_function, int p_version, FunctionSnapshot p_snap)
        {
            Func<VM, Unit> compiled = null;
            Delegate direct = null;
            string reason = null;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                compiled = Compile(p_function, p_snap, out reason, out direct);
            }
            catch (Exception e)
            {
                compiled = null;
                reason = "error: " + e.GetType().Name;
            }
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            lock (Rejected)
            {
                CompileMs += ms;
                if (p_function.JitVersion != p_version)
                    return; // the body changed while it was being compiled
                if (compiled == null)
                {
                    p_function.JitFailed = true;
                    string key = reason ?? "error";
                    Rejected[key] = Rejected.TryGetValue(key, out int c) ? c + 1 : 1;
                    return;
                }
                Compiled++;
                switch (direct)
                {
                    case Func<VM, Unit, Unit> d1: p_function.Direct1 = d1; break;
                    case Func<VM, Unit, Unit, Unit> d2: p_function.Direct2 = d2; break;
                    case Func<VM, Unit, Unit, Unit, Unit> d3: p_function.Direct3 = d3; break;
                }
                p_function.Jitted = compiled;
            }
        }

        internal struct Scope
        {
            public int id;     // pc of the OPEN_ENV
            public int count;  // variables declared so far
        }

        // The open envs at each instruction, found by walking the control
        // flow; null when the function uses something not supported.
        internal static Scope[][] Analyse(List<Instruction> p_body, ref string rejectReason)
        {
            int n = p_body.Count;
            Scope[][] states = new Scope[n][];
            Stack<int> work = new Stack<int>();
            states[0] = new Scope[0];
            work.Push(0);
            while (work.Count > 0)
            {
                int pc = work.Pop();
                Scope[] state = states[pc];
                Instruction ins = p_body[pc];
                Scope[] next = state;
                List<int> successors = new List<int>(2);
                switch (ins.opCode)
                {
                    case OpCode.OPEN_ENV:
                        next = new Scope[state.Length + 1];
                        Array.Copy(state, next, state.Length);
                        next[state.Length] = new Scope { id = pc, count = 0 };
                        successors.Add(pc + 1);
                        break;
                    case OpCode.CLOSE_ENV:
                        if (state.Length == 0) return null;
                        next = new Scope[state.Length - 1];
                        Array.Copy(state, next, next.Length);
                        successors.Add(pc + 1);
                        break;
                    case OpCode.DECLARE_VARIABLE:
                        if (state.Length == 0) return null;
                        next = (Scope[])state.Clone();
                        next[next.Length - 1].count++;
                        successors.Add(pc + 1);
                        break;
                    case OpCode.LOAD_VARIABLE:
                    case OpCode.ASSIGN_VARIABLE:
                        {
                            int env = state.Length - 1 - ins.opB;
                            if (env < 0 || ins.opA >= state[env].count) { rejectReason = "outer variable"; return null; }
                            successors.Add(pc + 1);
                            break;
                        }
                    case OpCode.JUMP:
                        successors.Add(pc + ins.opA);
                        break;
                    case OpCode.JUMP_BACK:
                        successors.Add(pc - ins.opA);
                        break;
                    case OpCode.JUMP_IF_NOT_TRUE:
                        successors.Add(pc + ins.opA);
                        successors.Add(pc + 1);
                        break;
                    case OpCode.RETURN:
                    case OpCode.CLOSE_FUNCTION:
                    case OpCode.CLOSE_CLOSURE:
                        break;
                    case OpCode.DECLARE_FUNCTION:
                    case OpCode.DECLARE_GLOBAL:
                    case OpCode.EXIT:
                        rejectReason = ins.opCode.ToString();
                        return null;
                    default:
                        successors.Add(pc + 1);
                        break;
                }
                foreach (int s in successors)
                {
                    if (s < 0 || s >= n) return null;
                    if (states[s] == null)
                    {
                        states[s] = next;
                        work.Push(s);
                    }
                    else if (!Same(states[s], next))
                    {
                        rejectReason = "env shape";
                        return null;
                    }
                }
            }
            return states;
        }

        // Env depth at each instruction of a loop, relative to the env open
        // when it starts (-1 where it is not reached); null when two paths
        // disagree.
        static int[] LoopDepths(List<Instruction> p_body, int p_first, int p_last)
        {
            int[] depth = new int[p_last - p_first + 1];
            for (int i = 0; i < depth.Length; i++) depth[i] = -1;
            Stack<int> work = new Stack<int>();
            depth[0] = 0;
            work.Push(p_first);
            while (work.Count > 0)
            {
                int pc = work.Pop();
                int d = depth[pc - p_first];
                Instruction ins = p_body[pc];
                int next = d;
                List<int> successors = new List<int>(2);
                switch (ins.opCode)
                {
                    case OpCode.OPEN_ENV: next = d + 1; successors.Add(pc + 1); break;
                    case OpCode.CLOSE_ENV: next = d - 1; successors.Add(pc + 1); break;
                    case OpCode.JUMP: successors.Add(pc + ins.opA); break;
                    case OpCode.JUMP_BACK: successors.Add(pc - ins.opA); break;
                    case OpCode.JUMP_IF_NOT_TRUE: successors.Add(pc + ins.opA); successors.Add(pc + 1); break;
                    case OpCode.RETURN:
                    case OpCode.RETURN_SET:
                    case OpCode.CLOSE_FUNCTION:
                    case OpCode.CLOSE_CLOSURE:
                    case OpCode.EXIT:
                        break;
                    default: successors.Add(pc + 1); break;
                }
                foreach (int t in successors)
                {
                    if (t < p_first || t > p_last) continue; // leaves the loop
                    if (depth[t - p_first] < 0)
                    {
                        depth[t - p_first] = next;
                        work.Push(t);
                    }
                    else if (depth[t - p_first] != next)
                        return null;
                }
            }
            return depth;
        }

        static bool Same(Scope[] a, Scope[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].id != b[i].id || a[i].count != b[i].count) return false;
            return true;
        }

        static readonly Type U = typeof(Unit);
        static Expression Call(Expression p_vm, string p_name, params Expression[] p_args)
        {
            return Expression.Call(p_vm, typeof(VM).GetMethod(p_name), p_args);
        }
        static Expression Op(string p_name, params Expression[] p_args)
        {
            return Expression.Call(typeof(JitOps).GetMethod(p_name), p_args);
        }

        // Arguments are passed straight to functions of up to this many
        // parameters (FunctionUnit.Direct1..3), without the VM stack.
        public const int MaxDirectArity = 3;

        // Returns the entry the interpreter calls (arguments on the VM stack)
        // and, for 1 to 3 parameters, p_direct, which takes them as .NET
        // arguments.
        public static Func<VM, Unit> Compile(FunctionUnit p_function, out string rejectReason, out Delegate p_direct)
        {
            return Compile(p_function, null, out rejectReason, out p_direct);
        }

        // With a snapshot, the function's variables become longs when every
        // value they get is an integer: the code is built with all of them as
        // longs, and built again without each one that got something else,
        // until none does (a few rounds; building is cheap next to the .NET
        // compile). Integer arguments and constants are checked on entry; a
        // call with other types runs in the interpreter, and the function is
        // rebuilt with Units (FunctionGuardFailed).
        public static Func<VM, Unit> Compile(FunctionUnit p_function, FunctionSnapshot p_snap, out string rejectReason, out Delegate p_direct)
        {
            List<Instruction> body = new List<Instruction>(p_function.Body);
            if (p_snap == null)
                return (Func<VM, Unit>)Emit(p_function, body, -1, null, out rejectReason, out p_direct);
            FunctionTypes types = new FunctionTypes { Snap = p_snap };
            for (int round = 0; round < 8; round++)
            {
                types.Retry = false;
                object built = Emit(p_function, body, -1, types, out rejectReason, out p_direct, false);
                if (built == null)
                    return null;
                if (!types.Retry)
                    return (Func<VM, Unit>)Emit(p_function, body, -1, types, out rejectReason, out p_direct, true);
            }
            return (Func<VM, Unit>)Emit(p_function, body, -1, null, out rejectReason, out p_direct);
        }

        class FunctionTypes
        {
            public FunctionSnapshot Snap;
            public HashSet<long> Demoted = new HashSet<long>(); // locals that stay Units
            public bool Retry;
        }

        // A loop: the code from the target of the JUMP_BACK at p_back to
        // p_back. It works on the VM's own envs (variables, OPEN_ENV,
        // CLOSE_ENV), so it can start and stop at any iteration; a jump out of
        // the loop, or an instruction it leaves to the interpreter (RETURN...),
        // returns the pc where the interpreter goes on.
        //
        // With p_vm (the VM at the loop's JUMP_BACK), the variables that hold
        // integers now, with no open upvalue on them, and the integer
        // constants the loop loads, are specialized: kept as .NET longs, with
        // integer arithmetic and comparisons on them. On entry the loop checks
        // they still hold integers, and returns its first pc (the loop goes on
        // in the interpreter) if not; Jit.LoopGuardFailed rebuilds it without
        // the specialization after a few of those. An assignment that gives
        // such a variable another type leaves the loop there (the values are
        // written back to the VM and the interpreter goes on after it).
        public static Expression<Func<VM, int>> PrepareLoop(List<Instruction> p_body, int p_back, LoopSnapshot p_snap, out string rejectReason)
        {
            return (Expression<Func<VM, int>>)Emit(null, p_body, p_back, p_snap, out rejectReason, out _, false);
        }

        static readonly System.Reflection.ConstructorInfo UnitFromInteger = typeof(Unit).GetConstructor(new[] { typeof(Integer) });
        static Expression Box(Expression p_value)
        {
            return p_value.Type == typeof(long) ? Expression.New(UnitFromInteger, p_value) : p_value;
        }

        static object Emit(FunctionUnit p_function, List<Instruction> body, int p_back, object p_spec, out string rejectReason, out Delegate p_direct, bool p_compile = true)
        {
            LoopSnapshot p_snap = p_spec as LoopSnapshot;
            FunctionTypes ftypes = p_spec as FunctionTypes;
            rejectReason = null;
            p_direct = null;
            bool is_loop = p_back >= 0;
            int n = body.Count;
            int first = 0, last = n - 1;
            Scope[][] states;
            if (is_loop)
            {
                first = p_back - body[p_back].opA;
                last = p_back;
                states = new Scope[n][];
                Scope[] none = new Scope[0];
                for (int pc = first; pc <= last; pc++)
                    states[pc] = none;
            }
            else
            {
                states = Analyse(body, ref rejectReason);
                if (states == null)
                    return null;
            }
            bool Inside(int p_pc) { return p_pc >= first && p_pc <= last; }

            bool[] target = new bool[n];
            for (int pc = first; pc <= last; pc++)
            {
                Instruction ins = body[pc];
                if (states[pc] == null) continue;
                int to = -1;
                if (ins.opCode == OpCode.JUMP || ins.opCode == OpCode.JUMP_IF_NOT_TRUE) to = pc + ins.opA;
                if (ins.opCode == OpCode.JUMP_BACK) to = pc - ins.opA;
                if (to >= 0 && Inside(to)) target[to] = true;
            }

            ParameterExpression vm = Expression.Parameter(typeof(VM), "vm");
            LabelTarget ret = Expression.Label(U, "ret");
            LabelTarget exit = Expression.Label(typeof(int), "exit");
            LabelTarget[] labels = new LabelTarget[n];
            for (int pc = first; pc <= last; pc++)
                if (target[pc]) labels[pc] = Expression.Label("L" + pc);

            Dictionary<long, ParameterExpression> locals = new Dictionary<long, ParameterExpression>();
            List<ParameterExpression> variables = new List<ParameterExpression>();

            // In a loop, the variables of envs already open when it starts stay at
            // the same place while it runs, so they are kept in .NET locals:
            // loaded on entry, written back before a call, an upvalue access
            // or a jump out (a closure may see them through an open upvalue),
            // and loaded again after a call.
            int[] depth = null;
            Dictionary<long, ParameterExpression> outer = new Dictionary<long, ParameterExpression>();
            HashSet<long> written = new HashSet<long>();
            HashSet<long> ints = new HashSet<long>();            // outer variables kept as longs
            Dictionary<int, long> constants = new Dictionary<int, long>(); // LOAD_DATA index -> integer
            ParameterExpression entry_env = Expression.Variable(typeof(int), "e0");
            // whether a closure holds an open upvalue on one of them; only
            // then do calls and upvalue accesses need them written back
            ParameterExpression shared = Expression.Variable(typeof(bool), "shared");
            if (is_loop)
            {
                depth = LoopDepths(body, first, last);
                if (depth != null)
                    for (int pc = first; pc <= last; pc++)
                    {
                        Instruction ins = body[pc];
                        if (ins.opCode != OpCode.LOAD_VARIABLE && ins.opCode != OpCode.ASSIGN_VARIABLE) continue;
                        if (depth[pc - first] < 0) continue;
                        int k = depth[pc - first] - ins.opB;
                        if (k > 0) continue; // an env opened inside the loop
                        long key = ((long)(-k) << 16) | (uint)ins.opA;
                        if (!outer.ContainsKey(key))
                        {
                            ParameterExpression v = Expression.Variable(U, "o" + (-k) + "_" + ins.opA);
                            outer[key] = v;
                            variables.Add(v);
                        }
                        if (ins.opCode == OpCode.ASSIGN_VARIABLE) written.Add(key);
                    }
                if (outer.Count > 0)
                {
                    variables.Add(entry_env);
                    variables.Add(shared);
                }
                if (p_snap != null)
                {
                    foreach (long key in new List<long>(outer.Keys))
                    {
                        if (!p_snap.Variables.TryGetValue(key, out Unit now) || !now.IsInteger || p_snap.Upvalues.Contains(key))
                            continue;
                        ParameterExpression old = outer[key];
                        variables.Remove(old);
                        ParameterExpression v = Expression.Variable(typeof(long), old.Name + "_int");
                        outer[key] = v;
                        variables.Add(v);
                        ints.Add(key);
                    }
                    for (int pc = first; pc <= last; pc++)
                    {
                        Instruction ins = body[pc];
                        if (ins.opCode != OpCode.LOAD_DATA || constants.ContainsKey(ins.opA)) continue;
                        if (p_snap.Data.TryGetValue(ins.opA, out Unit value) && value.IsInteger)
                            constants[ins.opA] = value.integerValue;
                    }
                }
            }
            long OuterKey(int p_pc, Instruction p_ins)
            {
                if (depth == null || depth[p_pc - first] < 0) return -1;
                int k = depth[p_pc - first] - p_ins.opB;
                if (k > 0) return -1;
                return ((long)(-k) << 16) | (uint)p_ins.opA;
            }
            Expression OuterEnv(long p_key) { return Expression.Subtract(entry_env, Expression.Constant((int)(p_key >> 16))); }
            Expression OuterIndex(long p_key) { return Expression.Constant((int)(p_key & 0xFFFF)); }
            List<Expression> code = new List<Expression>();
            Expression StoreAll()
            {
                List<Expression> store = new List<Expression>();
                foreach (long key in written)
                    store.Add(Call(vm, "JitStoreVariable", Box(outer[key]), OuterIndex(key), OuterEnv(key)));
                store.Add(Expression.Empty());
                return Expression.Block(store);
            }
            Expression LoadAll()
            {
                List<Expression> load = new List<Expression>();
                // the specialized ones have no open upvalue, so nothing else
                // changes them
                foreach (KeyValuePair<long, ParameterExpression> o in outer)
                    if (!ints.Contains(o.Key))
                        load.Add(Expression.Assign(o.Value, Call(vm, "JitLoadVariableAt", OuterIndex(o.Key), OuterEnv(o.Key))));
                load.Add(Expression.Empty());
                return Expression.Block(load);
            }
            void Spill()
            {
                if (written.Count > 0)
                    code.Add(Expression.IfThen(shared, StoreAll()));
            }
            void Reload()
            {
                if (outer.Count > 0)
                    code.Add(Expression.IfThen(shared, LoadAll()));
            }
            if (is_loop && (outer.Count > 0 || constants.Count > 0))
            {
                code.Add(Expression.Assign(entry_env, Call(vm, "JitEnv")));
                // entry guards: the loop starts only with the types it was
                // specialized to (nothing has run yet, so the interpreter can
                // just go on at the loop's first pc)
                Expression refuse = Expression.Return(exit, Expression.Constant(first));
                foreach (long key in ints)
                {
                    ParameterExpression t = Expression.Variable(U, "g" + key);
                    variables.Add(t);
                    code.Add(Expression.Assign(t, Call(vm, "JitLoadVariableAt", OuterIndex(key), OuterEnv(key))));
                    code.Add(Expression.IfThen(Expression.OrElse(Expression.Not(Expression.Property(t, "IsInteger")),
                        Call(vm, "JitHasUpvalue", OuterIndex(key), OuterEnv(key))), refuse));
                    code.Add(Expression.Assign(outer[key], Expression.Field(t, "integerValue")));
                }
                foreach (KeyValuePair<int, long> c in constants)
                {
                    ParameterExpression t = Expression.Variable(U, "d" + c.Key);
                    variables.Add(t);
                    code.Add(Expression.Assign(t, Call(vm, "JitData", Expression.Constant(c.Key))));
                    code.Add(Expression.IfThen(Expression.OrElse(Expression.Not(Expression.Property(t, "IsInteger")),
                        Expression.NotEqual(Expression.Field(t, "integerValue"), Expression.Constant(c.Value))), refuse));
                }
                code.Add(LoadAll());
                Expression any = Expression.Constant(false);
                foreach (long key in outer.Keys)
                    any = Expression.OrElse(any, Call(vm, "JitHasUpvalue", OuterIndex(key), OuterEnv(key)));
                code.Add(Expression.Assign(shared, any));
            }
            if (is_loop && constants.Count > 0 && outer.Count == 0)
            {
                variables.Add(entry_env);
                variables.Add(shared);
            }
            if (ftypes != null)
                foreach (KeyValuePair<int, long> c in ftypes.Snap.Constants)
                    constants[c.Key] = c.Value;
            List<ParameterExpression> pending = new List<ParameterExpression>();

            // With a direct entry the arguments start as the pending stack,
            // where the prologue's DECLARE_VARIABLEs take them (the first
            // argument on top, as the caller leaves them on the VM stack).
            int arity = is_loop ? 0 : p_function.Arity;
            bool is_direct = arity >= 1 && arity <= MaxDirectArity;
            List<ParameterExpression> arguments = new List<ParameterExpression>();
            if (is_direct)
                for (int i = 0; i < arity; i++)
                    arguments.Add(Expression.Parameter(U, "a" + i));
            if (ftypes != null)
            {
                // entry guards: a call with other types goes to the interpreter
                // (the arguments back on the VM stack, first on top)
                List<Expression> fallback = new List<Expression>();
                if (is_direct)
                    for (int i = arity - 1; i >= 0; i--)
                        fallback.Add(Call(vm, "JitPush", arguments[i]));
                fallback.Add(Expression.Return(ret, Call(vm, "JitFallback", Expression.Constant(p_function))));
                Expression refuse = Expression.Block(fallback);
                if (is_direct)
                    for (int i = 0; i < arity; i++)
                        if (ftypes.Snap.IntArguments[i])
                            code.Add(Expression.IfThen(Expression.Not(Expression.Property(arguments[i], "IsInteger")), refuse));
                foreach (KeyValuePair<int, long> c in constants)
                {
                    ParameterExpression t = Expression.Variable(U, "d" + c.Key);
                    variables.Add(t);
                    code.Add(Expression.Assign(t, Call(vm, "JitData", Expression.Constant(c.Key))));
                    code.Add(Expression.IfThen(Expression.OrElse(Expression.Not(Expression.Property(t, "IsInteger")),
                        Expression.NotEqual(Expression.Field(t, "integerValue"), Expression.Constant(c.Value))), refuse));
                }
            }
            if (is_direct)
                for (int i = arity - 1; i >= 0; i--)
                {
                    if (ftypes != null && ftypes.Snap.IntArguments[i])
                    {
                        ParameterExpression l = Expression.Variable(typeof(long), "la" + i);
                        variables.Add(l);
                        code.Add(Expression.Assign(l, Expression.Field(arguments[i], "integerValue")));
                        pending.Add(l);
                    }
                    else
                        pending.Add(arguments[i]);
                }

            long LocalKey(Scope[] p_state, int p_index, int p_shift)
            {
                int id = p_state[p_state.Length - 1 - p_shift].id;
                return ((long)id << 16) | (uint)p_index;
            }
            ParameterExpression Local(Scope[] p_state, int p_index, int p_shift)
            {
                int id = p_state[p_state.Length - 1 - p_shift].id;
                long key = ((long)id << 16) | (uint)p_index;
                if (!locals.TryGetValue(key, out ParameterExpression local))
                {
                    bool as_long = ftypes != null && !ftypes.Demoted.Contains(key);
                    local = Expression.Variable(as_long ? typeof(long) : U, "v" + id + "_" + p_index);
                    locals[key] = local;
                    variables.Add(local);
                }
                return local;
            }
            // One temporary per depth of the pending stack, and a few for
            // values popped from the VM stack inside one instruction, so the
            // compiled frame stays small.
            List<ParameterExpression> slots = new List<ParameterExpression>();
            List<ParameterExpression> long_slots = new List<ParameterExpression>();
            List<ParameterExpression> popped = new List<ParameterExpression>();
            int popIndex = 0;
            ParameterExpression Temp(List<ParameterExpression> p_pool, int p_index, string p_name, Type p_type = null)
            {
                while (p_pool.Count <= p_index)
                {
                    ParameterExpression t = Expression.Variable(p_type ?? U, p_name + p_pool.Count);
                    p_pool.Add(t);
                    variables.Add(t);
                }
                return p_pool[p_index];
            }
            // A pending value is a Unit or, in a specialized loop, a long.
            void Push(Expression p_value)
            {
                ParameterExpression t = p_value.Type == typeof(long)
                    ? Temp(long_slots, pending.Count, "l", typeof(long))
                    : Temp(slots, pending.Count, "s");
                code.Add(Expression.Assign(t, p_value));
                pending.Add(t);
            }
            Expression PopRaw()
            {
                if (pending.Count > 0)
                {
                    ParameterExpression t = pending[pending.Count - 1];
                    pending.RemoveAt(pending.Count - 1);
                    return t;
                }
                ParameterExpression p = Temp(popped, popIndex++, "p");
                code.Add(Expression.Assign(p, Call(vm, "JitPop")));
                return p;
            }
            Expression Pop() { return Box(PopRaw()); }
            void Flush()
            {
                foreach (ParameterExpression t in pending)
                    code.Add(Call(vm, "JitPush", Box(t)));
                pending.Clear();
            }
            bool IsLong(Expression p_value) { return p_value.Type == typeof(long); }
            void Demote(long p_key)
            {
                if (ftypes != null && ftypes.Demoted.Add(p_key))
                    ftypes.Retry = true;
            }
            // shared by every fused comparison and checked assignment
            ParameterExpression condition = null;
            ParameterExpression assigned = null;
            Expression Int(int p_value) { return Expression.Constant(p_value); }
            Expression Long(long p_value) { return Expression.Constant(p_value); }

            // a jump: inside the code, a goto; out of a loop, back to the
            // interpreter at the target (the pending stack is already flushed)
            Expression Exit(int p_to)
            {
                List<Expression> leave = new List<Expression>();
                foreach (long key in written)
                    leave.Add(Call(vm, "JitStoreVariable", Box(outer[key]), OuterIndex(key), OuterEnv(key)));
                leave.Add(Expression.Return(exit, Expression.Constant(p_to)));
                return Expression.Block(leave);
            }
            Expression Goto(int p_to)
            {
                if (labels[p_to] != null)
                    return Expression.Goto(labels[p_to]);
                return Exit(p_to);
            }

            for (int pc = first; pc <= last; pc++)
            {
                if (target[pc])
                {
                    Flush();
                    code.Add(Expression.Label(labels[pc]));
                }
                Scope[] state = states[pc];
                if (state == null)
                    continue; // unreachable
                Instruction ins = body[pc];
                popIndex = 0;
                if (is_loop)
                {
                    bool handled = true;
                    switch (ins.opCode)
                    {
                        case OpCode.LOAD_VARIABLE:
                            {
                                long key = OuterKey(pc, ins);
                                if (key >= 0) Push(outer[key]);
                                else Push(Call(vm, "JitLoadVariable", Int(ins.opA), Int(ins.opB)));
                                break;
                            }
                        case OpCode.DECLARE_VARIABLE:
                            {
                                code.Add(Call(vm, "JitDeclareVariable", Pop()));
                                break;
                            }
                        case OpCode.ASSIGN_VARIABLE:
                            {
                                long key = OuterKey(pc, ins);
                                if (key < 0)
                                {
                                    Push(Call(vm, "JitAssignVariable", Int(ins.opA), Int(ins.opB), Int(ins.opC), Pop()));
                                    break;
                                }
                                ParameterExpression local = outer[key];
                                if (ints.Contains(key))
                                {
                                    if (!AssignInteger(local, key)) { rejectReason = "assign operator"; return null; }
                                    break;
                                }
                                Expression v = Op("CheckValue", Pop());
                                switch (ins.opC)
                                {
                                    case VM.ASSIGN: code.Add(Expression.Assign(local, v)); break;
                                    case VM.ADDITION_ASSIGN: code.Add(Expression.Assign(local, Op("OpAdd", local, v))); break;
                                    case VM.SUBTRACTION_ASSIGN: code.Add(Expression.Assign(local, Op("OpSub", local, v))); break;
                                    case VM.MULTIPLICATION_ASSIGN: code.Add(Expression.Assign(local, Op("OpMul", local, v))); break;
                                    case VM.DIVISION_ASSIGN: code.Add(Expression.Assign(local, Op("OpDiv", local, v))); break;
                                    default: rejectReason = "assign operator"; return null;
                                }
                                Push(local);
                                break;
                            }
                        case OpCode.LOAD_UPVALUE:
                            Spill();
                            Push(Call(vm, "JitUpvalue", Int(ins.opA)));
                            break;
                        case OpCode.ASSIGN_UPVALUE:
                            {
                                Expression v = Pop();
                                Spill();
                                Push(Call(vm, "JitAssignUpvalue", Int(ins.opA), Int(ins.opB), v));
                                Reload();
                                break;
                            }
                        case OpCode.OPEN_ENV: code.Add(Call(vm, "JitOpenEnv")); break;
                        case OpCode.CLOSE_ENV: code.Add(Call(vm, "JitCloseEnv")); break;
                        case OpCode.RETURN:
                        case OpCode.RETURN_SET:
                        case OpCode.CLOSE_FUNCTION:
                        case OpCode.CLOSE_CLOSURE:
                        case OpCode.EXIT:
                            // the interpreter runs this one
                            Flush();
                            code.Add(Exit(pc));
                            break;
                        default:
                            handled = false;
                            break;
                    }
                    if (handled)
                        continue;
                }
                switch (ins.opCode)
                {
                    case OpCode.POP:
                        if (pending.Count > 0) pending.RemoveAt(pending.Count - 1);
                        else code.Add(Call(vm, "JitPop"));
                        break;
                    case OpCode.DUP:
                        {
                            Expression v = PopRaw();
                            Push(v);
                            Push(v);
                            break;
                        }
                    case OpCode.LOAD_DATA:
                        if (constants.TryGetValue(ins.opA, out long constant)) Push(Long(constant));
                        else Push(Call(vm, "JitData", Int(ins.opA)));
                        break;
                    case OpCode.LOAD_VARIABLE: Push(Local(state, ins.opA, ins.opB)); break;
                    case OpCode.LOAD_GLOBAL: Push(Call(vm, "JitGlobal", Int(ins.opA))); break;
                    case OpCode.LOAD_IMPORTED_GLOBAL: Push(Call(vm, "JitImportedGlobal", Expression.Constant(ins.opA), Expression.Constant(ins.opB))); break;
                    case OpCode.LOAD_IMPORTED_DATA: Push(Call(vm, "JitImportedData", Expression.Constant(ins.opA), Expression.Constant(ins.opB))); break;
                    case OpCode.LOAD_INTRINSIC: Push(Call(vm, "JitIntrinsic", Int(ins.opA))); break;
                    case OpCode.LOAD_VOID: Push(Op("Void")); break;
                    case OpCode.LOAD_TRUE: Push(Op("Bool", Expression.Constant(true))); break;
                    case OpCode.LOAD_FALSE: Push(Op("Bool", Expression.Constant(false))); break;
                    case OpCode.DECLARE_VARIABLE:
                        {
                            Expression raw = PopRaw();
                            Scope[] after = states[pc + 1];
                            ParameterExpression local = Local(after, after[after.Length - 1].count - 1, 0);
                            if (IsLong(local))
                            {
                                if (IsLong(raw)) code.Add(Expression.Assign(local, raw));
                                else
                                {
                                    Demote(LocalKey(after, after[after.Length - 1].count - 1, 0));
                                    code.Add(Op("CheckValue", Box(raw)));
                                }
                            }
                            else
                                code.Add(Expression.Assign(local, Op("CheckValue", Box(raw))));
                            break;
                        }
                    case OpCode.ASSIGN_VARIABLE:
                        {
                            ParameterExpression local = Local(state, ins.opA, ins.opB);
                            if (IsLong(local))
                            {
                                Expression raw = PopRaw();
                                Expression r = null;
                                if (IsLong(raw))
                                    switch (ins.opC)
                                    {
                                        case VM.ASSIGN: r = raw; break;
                                        case VM.ADDITION_ASSIGN: r = Expression.Add(local, raw); break;
                                        case VM.SUBTRACTION_ASSIGN: r = Expression.Subtract(local, raw); break;
                                        case VM.MULTIPLICATION_ASSIGN: r = Expression.Multiply(local, raw); break;
                                    }
                                if (r == null)
                                {
                                    // not an integer for sure: this local stays a Unit
                                    Demote(LocalKey(state, ins.opA, ins.opB));
                                    Push(Box(local));
                                    break;
                                }
                                code.Add(Expression.Assign(local, r));
                                Push(local);
                                break;
                            }
                            Expression v = Op("CheckValue", Pop());
                            switch (ins.opC)
                            {
                                case VM.ASSIGN: code.Add(Expression.Assign(local, v)); break;
                                case VM.ADDITION_ASSIGN: code.Add(Expression.Assign(local, Op("OpAdd", local, v))); break;
                                case VM.SUBTRACTION_ASSIGN: code.Add(Expression.Assign(local, Op("OpSub", local, v))); break;
                                case VM.MULTIPLICATION_ASSIGN: code.Add(Expression.Assign(local, Op("OpMul", local, v))); break;
                                case VM.DIVISION_ASSIGN: code.Add(Expression.Assign(local, Op("OpDiv", local, v))); break;
                                default: return null;
                            }
                            Push(local);
                            break;
                        }
                    case OpCode.ASSIGN_GLOBAL:
                        Push(Call(vm, "JitAssignGlobal", Expression.Constant(ins.opA), Expression.Constant(ins.opB), Pop()));
                        break;
                    case OpCode.ASSIGN_IMPORTED_GLOBAL:
                        Push(Call(vm, "JitAssignImportedGlobal", Expression.Constant(ins.opA), Expression.Constant(ins.opB), Expression.Constant(ins.opC), Pop()));
                        break;
                    case OpCode.GET: Flush(); code.Add(Call(vm, "JitGet", Int(ins.opA))); break;
                    case OpCode.SET: Flush(); code.Add(Call(vm, "JitSet", Int(ins.opA), Int(ins.opB))); break;
                    case OpCode.NEW_TABLE: Flush(); code.Add(Call(vm, "JitNewTable", Int(ins.opA))); break;
                    case OpCode.NEW_LIST: Flush(); code.Add(Call(vm, "JitNewList", Int(ins.opA))); break;
                    case OpCode.PUSH_STASH: Flush(); code.Add(Call(vm, "JitPushStash")); break;
                    case OpCode.POP_STASH: Flush(); code.Add(Call(vm, "JitPopStash")); break;
                    case OpCode.JUMP:
                        Flush();
                        code.Add(Goto(pc + ins.opA));
                        break;
                    case OpCode.JUMP_BACK:
                        Flush();
                        code.Add(Goto(pc - ins.opA));
                        break;
                    case OpCode.JUMP_IF_NOT_TRUE:
                        {
                            Expression c = Pop();
                            Flush();
                            code.Add(Expression.IfThen(Expression.Not(Op("ToBool", c)), Goto(pc + ins.opA)));
                            break;
                        }
                    case OpCode.OPEN_ENV:
                    case OpCode.CLOSE_ENV:
                    case OpCode.RETURN_SET:
                        break;
                    case OpCode.RETURN:
                        code.Add(Expression.Return(ret, Pop()));
                        pending.Clear();
                        break;
                    case OpCode.CLOSE_FUNCTION:
                    case OpCode.CLOSE_CLOSURE:
                        pending.Clear();
                        code.Add(Expression.Return(ret, Op("Void")));
                        break;
                    case OpCode.LOAD_UPVALUE: Push(Call(vm, "JitUpvalue", Int(ins.opA))); break;
                    case OpCode.ASSIGN_UPVALUE:
                        Push(Call(vm, "JitAssignUpvalue", Int(ins.opA), Int(ins.opB), Pop()));
                        break;
                    case OpCode.ADD: Binary("Add"); break;
                    case OpCode.APPEND: Binary("Append"); break;
                    case OpCode.SUBTRACT: Binary("Sub"); break;
                    case OpCode.MULTIPLY: Binary("Mul"); break;
                    case OpCode.DIVIDE: Binary("OpDiv"); break;
                    case OpCode.EQUALS when Fused("EqB", false): break;
                    case OpCode.NOT_EQUALS when Fused("NeB", false): break;
                    case OpCode.GREATER_EQUALS when Fused("GeB", false): break;
                    case OpCode.LESS_EQUALS when Fused("LeB", false): break;
                    case OpCode.GREATER when Fused("GtB", false): break;
                    case OpCode.LESS when Fused("LtB", false): break;
                    case OpCode.LESS_IMMEDIATE when Fused("LtIB", true): break;
                    case OpCode.LESS_EQUALS_IMMEDIATE when Fused("LeIB", true): break;
                    case OpCode.GREATER_IMMEDIATE when Fused("GtIB", true): break;
                    case OpCode.GREATER_EQUALS_IMMEDIATE when Fused("GeIB", true): break;
                    case OpCode.EQUALS_IMMEDIATE when Fused("EqIB", true): break;
                    case OpCode.NOT_EQUALS_IMMEDIATE when Fused("NeIB", true): break;
                    case OpCode.EQUALS: Binary("Eq"); break;
                    case OpCode.NOT_EQUALS: Binary("Ne"); break;
                    case OpCode.GREATER_EQUALS: Binary("Ge"); break;
                    case OpCode.LESS_EQUALS: Binary("Le"); break;
                    case OpCode.GREATER: Binary("Gt"); break;
                    case OpCode.LESS: Binary("Lt"); break;
                    case OpCode.AND: Binary("And"); break;
                    case OpCode.OR: Binary("Or"); break;
                    case OpCode.XOR: Binary("Xor"); break;
                    case OpCode.NEGATE: Push(Op("Neg", Pop())); break;
                    case OpCode.NOT: Push(Op("Not", Pop())); break;
                    case OpCode.ADD_IMMEDIATE: Immediate("AddI"); break;
                    case OpCode.SUBTRACT_IMMEDIATE: Immediate("SubI"); break;
                    case OpCode.MULTIPLY_IMMEDIATE: Immediate("MulI"); break;
                    case OpCode.LESS_IMMEDIATE: Immediate("LtI"); break;
                    case OpCode.LESS_EQUALS_IMMEDIATE: Immediate("LeI"); break;
                    case OpCode.GREATER_IMMEDIATE: Immediate("GtI"); break;
                    case OpCode.GREATER_EQUALS_IMMEDIATE: Immediate("GeI"); break;
                    case OpCode.EQUALS_IMMEDIATE: Immediate("EqI"); break;
                    case OpCode.NOT_EQUALS_IMMEDIATE: Immediate("NeI"); break;
                    case OpCode.CALL:
                        if (ins.opA >= 1 && ins.opA <= MaxDirectArity && pending.Count >= ins.opA + 1)
                        {
                            // callable and arguments are all in .NET temporaries:
                            // hand them over without the VM stack
                            Expression callee = Pop();
                            List<Expression> call_args = new List<Expression> { callee };
                            for (int k = 0; k < ins.opA; k++)
                                call_args.Add(Pop());
                            Flush();
                            Spill();
                            Push(Call(vm, "JitCall" + ins.opA, call_args.ToArray()));
                            Reload();
                            break;
                        }
                        Flush();
                        Spill();
                        Push(Call(vm, "JitCall", Int(ins.opA)));
                        Reload();
                        break;
                    default:
                        rejectReason = ins.opCode.ToString();
                        return null;
                }

                continue;
                // A comparison followed by JUMP_IF_NOT_TRUE becomes one branch
                // on a .NET bool (same result: the comparison makes a Bool).
                bool Fused(string p_op, bool p_immediate)
                {
                    if (pc + 1 > last || target[pc + 1] || body[pc + 1].opCode != OpCode.JUMP_IF_NOT_TRUE)
                        return false;
                    Expression test;
                    string name = p_op.Substring(0, 2);
                    if (p_immediate)
                    {
                        Expression a = PopRaw();
                        test = IsLong(a) ? NativeTest(name, a, Long(ins.opA)) : Op(p_op, Box(a), Long(ins.opA));
                    }
                    else
                    {
                        Expression rhs = PopRaw();
                        Expression lhs = PopRaw();
                        test = IsLong(lhs) && IsLong(rhs) ? NativeTest(name, lhs, rhs) : Op(p_op, Box(lhs), Box(rhs));
                    }
                    if (condition == null)
                    {
                        condition = Expression.Variable(typeof(bool), "c");
                        variables.Add(condition);
                    }
                    ParameterExpression b = condition;
                    code.Add(Expression.Assign(b, test));
                    Flush();
                    code.Add(Expression.IfThen(Expression.Not(b), Goto(pc + 1 + body[pc + 1].opA)));
                    pc++; // the JUMP_IF_NOT_TRUE
                    return true;
                }
                void Binary(string p_op)
                {
                    Expression rhs = PopRaw();
                    Expression lhs = PopRaw();
                    Expression native = IsLong(lhs) && IsLong(rhs) ? Native(p_op, lhs, rhs) : null;
                    Push(native ?? Op(p_op, Box(lhs), Box(rhs)));
                }
                void Immediate(string p_op)
                {
                    Expression a = PopRaw();
                    Expression native = IsLong(a) ? Native(p_op.Substring(0, p_op.Length - 1), a, Long(ins.opA)) : null;
                    Push(native ?? Op(p_op, Box(a), Long(ins.opA)));
                }
                // Integer operations on longs, as the Unit operations do them
                // on two integers (wrapping); null when there is none.
                Expression Native(string p_op, Expression a, Expression b)
                {
                    switch (p_op)
                    {
                        case "Add": return Expression.Add(a, b);
                        case "Sub": return Expression.Subtract(a, b);
                        case "Mul": return Expression.Multiply(a, b);
                        case "Lt": return Op("Bool", Expression.LessThan(a, b));
                        case "Le": return Op("Bool", Expression.LessThanOrEqual(a, b));
                        case "Gt": return Op("Bool", Expression.GreaterThan(a, b));
                        case "Ge": return Op("Bool", Expression.GreaterThanOrEqual(a, b));
                        case "Eq": return Op("Bool", Expression.Equal(a, b));
                        case "Ne": return Op("Bool", Expression.NotEqual(a, b));
                        default: return null;
                    }
                }
                Expression NativeTest(string p_op, Expression a, Expression b)
                {
                    switch (p_op)
                    {
                        case "Lt": return Expression.LessThan(a, b);
                        case "Le": return Expression.LessThanOrEqual(a, b);
                        case "Gt": return Expression.GreaterThan(a, b);
                        case "Ge": return Expression.GreaterThanOrEqual(a, b);
                        case "Eq": return Expression.Equal(a, b);
                        case "Ne": return Expression.NotEqual(a, b);
                        default: return null;
                    }
                }
                // ASSIGN_VARIABLE to a specialized variable: integer arithmetic
                // when the value is a long; otherwise the Unit operation, and if
                // the result is not an integer the loop leaves here, as if the
                // interpreter had run the assignment.
                bool AssignInteger(ParameterExpression local, long key)
                {
                    Expression raw = PopRaw();
                    if (IsLong(raw))
                    {
                        Expression r;
                        switch (ins.opC)
                        {
                            case VM.ASSIGN: r = raw; break;
                            case VM.ADDITION_ASSIGN: r = Expression.Add(local, raw); break;
                            case VM.SUBTRACTION_ASSIGN: r = Expression.Subtract(local, raw); break;
                            case VM.MULTIPLICATION_ASSIGN: r = Expression.Multiply(local, raw); break;
                            default: r = null; break;
                        }
                        if (r != null)
                        {
                            code.Add(Expression.Assign(local, r));
                            Push(local);
                            return true;
                        }
                    }
                    Expression v = Op("CheckValue", Box(raw));
                    Expression result;
                    switch (ins.opC)
                    {
                        case VM.ASSIGN: result = v; break;
                        case VM.ADDITION_ASSIGN: result = Op("OpAdd", Box(local), v); break;
                        case VM.SUBTRACTION_ASSIGN: result = Op("OpSub", Box(local), v); break;
                        case VM.MULTIPLICATION_ASSIGN: result = Op("OpMul", Box(local), v); break;
                        case VM.DIVISION_ASSIGN: result = Op("OpDiv", Box(local), v); break;
                        default: return false;
                    }
                    if (assigned == null)
                    {
                        assigned = Expression.Variable(U, "r");
                        variables.Add(assigned);
                    }
                    ParameterExpression t = assigned;
                    code.Add(Expression.Assign(t, result));
                    List<Expression> leave = new List<Expression>();
                    foreach (ParameterExpression p in pending)
                        leave.Add(Call(vm, "JitPush", Box(p)));
                    foreach (long w in written)
                        if (w != key)
                            leave.Add(Call(vm, "JitStoreVariable", Box(outer[w]), OuterIndex(w), OuterEnv(w)));
                    leave.Add(Call(vm, "JitStoreVariable", t, OuterIndex(key), OuterEnv(key)));
                    leave.Add(Call(vm, "JitPush", t));
                    leave.Add(Expression.Return(exit, Expression.Constant(pc + 1)));
                    code.Add(Expression.IfThenElse(Expression.Property(t, "IsInteger"),
                        Expression.Assign(local, Expression.Field(t, "integerValue")),
                        Expression.Block(leave)));
                    Push(local);
                    return true;
                }
            }
            if (Environment.GetEnvironmentVariable("LIGHTNING_JIT_SIZES") == "1")
                Console.Error.WriteLine("jit size: " + (is_loop ? "loop" : p_function.Name) + " ins " + (last - first + 1) + " vars " + variables.Count + " exprs " + code.Count);
            if (is_loop)
            {
                // the code ends in its JUMP_BACK, so it only leaves by exit
                code.Add(Expression.Label(exit, Expression.Constant(-1)));
                return Expression.Lambda<Func<VM, int>>(Expression.Block(typeof(int), variables, code), "jit_loop_" + first, new[] { vm });
            }
            code.Add(Expression.Label(ret, Op("Void")));
            if (!p_compile)
                return code; // a round that only finds which locals stay Units
            Expression block = Expression.Block(U, variables, code);
            if (!is_direct)
                return Expression.Lambda<Func<VM, Unit>>(block, "jit_" + p_function.Name, new[] { vm }).Compile();

            List<ParameterExpression> direct_parameters = new List<ParameterExpression> { vm };
            direct_parameters.AddRange(arguments);
            List<Type> types = new List<Type> { typeof(VM) };
            for (int i = 0; i < arity; i++) types.Add(U);
            types.Add(U);
            Type direct_type = Expression.GetFuncType(types.ToArray());
            Delegate direct = Expression.Lambda(direct_type, block, "jit_" + p_function.Name, direct_parameters).Compile();
            p_direct = direct;

            // the stack entry pops the arguments (first argument on top) and
            // calls the direct one
            ParameterExpression svm = Expression.Parameter(typeof(VM), "vm");
            List<ParameterExpression> popped_args = new List<ParameterExpression>();
            List<Expression> wrapper = new List<Expression>();
            for (int i = 0; i < arity; i++)
            {
                ParameterExpression a = Expression.Variable(U, "a" + i);
                popped_args.Add(a);
                wrapper.Add(Expression.Assign(a, Call(svm, "JitPop")));
            }
            List<Expression> invoke_args = new List<Expression> { svm };
            invoke_args.AddRange(popped_args);
            wrapper.Add(Expression.Invoke(Expression.Constant(direct, direct_type), invoke_args));
            return Expression.Lambda<Func<VM, Unit>>(Expression.Block(U, popped_args, wrapper), "jit_stack_" + p_function.Name, new[] { svm }).Compile();
        }
    }

    // The operations of VM.Run, one per method, with the same fast paths and
    // the same fallbacks.
    public static class JitOps
    {
        // The slow paths stay out of line, so the compiled code holds only the
        // fast ones (the .NET JIT is most of the compile time).
        [MethodImpl(MethodImplOptions.NoInlining)] public static Unit SlowAdd(Unit a, Unit b) { return a + b; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static Unit SlowSub(Unit a, Unit b) { return a - b; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static Unit SlowMul(Unit a, Unit b) { return a * b; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static Unit SlowMulBA(Unit a, Unit b) { return b * a; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static int SlowCompare(Unit a, Unit b) { return a.CompareTo(b); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Void() { return new Unit(UnitType.Void); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Bool(bool p_value) { return new Unit(p_value); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ToBool(Unit p_value) { return p_value.ToBool(); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit CheckValue(Unit p_value)
        {
            if (Unit.IsEmpty(p_value))
                throw Exceptions.non_value_assign;
            return p_value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Add(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue + b.integerValue);
            if (a.IsFloat && b.IsFloat) return new Unit(a.floatValue + b.floatValue);
            return SlowAdd(a, b);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Sub(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue - b.integerValue);
            if (a.IsFloat && b.IsFloat) return new Unit(a.floatValue - b.floatValue);
            return SlowSub(a, b);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Mul(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue * b.integerValue);
            if (a.IsFloat && b.IsFloat) return new Unit(a.floatValue * b.floatValue);
            return SlowMulBA(a, b);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit OpAdd(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue + b.integerValue);
            return SlowAdd(a, b);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit OpSub(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue - b.integerValue);
            return SlowSub(a, b);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit OpMul(Unit a, Unit b)
        {
            if (a.IsInteger && b.IsInteger) return new Unit(a.integerValue * b.integerValue);
            return SlowMul(a, b);
        }
        public static Unit OpDiv(Unit a, Unit b) { return a / b; }
        public static Unit Neg(Unit a) { return -a; }
        public static Unit Append(Unit a, Unit b) { return new Unit(a.ToString() + b.ToString()); }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Eq(Unit lhs, Unit rhs) { return new Unit(VM.FastEquals(rhs, lhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool EqB(Unit lhs, Unit rhs) { return VM.FastEquals(rhs, lhs); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool NeB(Unit lhs, Unit rhs) { return !VM.FastEquals(rhs, lhs); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Ne(Unit lhs, Unit rhs) { return new Unit(!VM.FastEquals(rhs, lhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Ge(Unit lhs, Unit rhs) { return new Unit(GeB(lhs, rhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GeB(Unit lhs, Unit rhs)
        {
            if (lhs.IsInteger && rhs.IsInteger) return lhs.integerValue >= rhs.integerValue;
            if (lhs.IsFloat && rhs.IsFloat) return lhs.floatValue >= rhs.floatValue;
            return SlowCompare(lhs, rhs) >= 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Le(Unit lhs, Unit rhs) { return new Unit(LeB(lhs, rhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool LeB(Unit lhs, Unit rhs)
        {
            if (lhs.IsInteger && rhs.IsInteger) return lhs.integerValue <= rhs.integerValue;
            if (lhs.IsFloat && rhs.IsFloat) return lhs.floatValue <= rhs.floatValue;
            return SlowCompare(lhs, rhs) <= 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Gt(Unit lhs, Unit rhs) { return new Unit(GtB(lhs, rhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GtB(Unit lhs, Unit rhs)
        {
            if (lhs.IsInteger && rhs.IsInteger) return lhs.integerValue > rhs.integerValue;
            if (lhs.IsFloat && rhs.IsFloat) return lhs.floatValue > rhs.floatValue;
            return SlowCompare(lhs, rhs) > 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit Lt(Unit lhs, Unit rhs) { return new Unit(LtB(lhs, rhs)); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool LtB(Unit lhs, Unit rhs)
        {
            if (lhs.IsInteger && rhs.IsInteger) return lhs.integerValue < rhs.integerValue;
            if (lhs.IsFloat && rhs.IsFloat) return lhs.floatValue < rhs.floatValue;
            return SlowCompare(lhs, rhs) < 0;
        }
        public static Unit Not(Unit a) { return new Unit(!a.ToBool()); }
        public static Unit And(Unit a, Unit b) { return new Unit(a.ToBool() && b.ToBool()); }
        public static Unit Or(Unit a, Unit b) { return new Unit(a.ToBool() || b.ToBool()); }
        public static Unit Xor(Unit a, Unit b) { return new Unit(a.ToBool() ^ b.ToBool()); }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit AddI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue + k);
            return a + new Unit((Integer)k);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit SubI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue - k);
            return a - new Unit((Integer)k);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit MulI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue * k);
            return new Unit((Integer)k) * a;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit LtI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue < k);
            return new Unit(SlowCompare(a, new Unit((Integer)k)) < 0);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool LtIB(Unit a, long k)
        {
            if (a.IsInteger) return a.integerValue < k;
            return SlowCompare(a, new Unit((Integer)k)) < 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit LeI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue <= k);
            return new Unit(SlowCompare(a, new Unit((Integer)k)) <= 0);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool LeIB(Unit a, long k)
        {
            if (a.IsInteger) return a.integerValue <= k;
            return SlowCompare(a, new Unit((Integer)k)) <= 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit GtI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue > k);
            return new Unit(SlowCompare(a, new Unit((Integer)k)) > 0);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GtIB(Unit a, long k)
        {
            if (a.IsInteger) return a.integerValue > k;
            return SlowCompare(a, new Unit((Integer)k)) > 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit GeI(Unit a, long k)
        {
            if (a.IsInteger) return new Unit(a.integerValue >= k);
            return new Unit(SlowCompare(a, new Unit((Integer)k)) >= 0);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GeIB(Unit a, long k)
        {
            if (a.IsInteger) return a.integerValue >= k;
            return SlowCompare(a, new Unit((Integer)k)) >= 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit EqI(Unit a, long k)
        {
            return new Unit(a.IsInteger ? a.integerValue == k : VM.FastEquals(new Unit((Integer)k), a));
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool EqIB(Unit a, long k)
        {
            return a.IsInteger ? a.integerValue == k : VM.FastEquals(new Unit((Integer)k), a);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Unit NeI(Unit a, long k)
        {
            return new Unit(a.IsInteger ? a.integerValue != k : !VM.FastEquals(new Unit((Integer)k), a));
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool NeIB(Unit a, long k)
        {
            return a.IsInteger ? a.integerValue != k : !VM.FastEquals(new Unit((Integer)k), a);
        }
    }
}
