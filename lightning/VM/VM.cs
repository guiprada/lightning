﻿using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;

using lightningTools;
using lightningChunk;
using lightningUnit;
using lightningPrelude;
using lightningExceptions;

namespace lightningVM
{
    public class VM
    {
        Operand IP;
        FunctionUnit main;
        private bool parallelVM;

        InstructionStack instructions;
        List<Instruction> instructionsCache;

        Memory<Unit> globals; // used for global variables
        Memory<Unit> variables; // used for scoped variables
        List<Unit> data;

        public Stack stack;

        Memory<UpValueUnit> upValues;
        UpValueEnv registeredUpValues;

        public List<IntrinsicUnit> Intrinsics { get; private set; }
        public Library Prelude { get; private set; }
        public Dictionary<string, int> LoadedModules { get; private set; }
        public List<ModuleUnit> modules;
        public List<Unit> Data { get { return data; } }
        int Env { get { return variables.Env; } }

        static Stack<VM> vmPool;
        public const Operand ASSIGN = (Operand)AssignmentOperatorType.ASSIGN;
        public const Operand ADDITION_ASSIGN = (Operand)AssignmentOperatorType.ADDITION_ASSIGN;
        public const Operand SUBTRACTION_ASSIGN = (Operand)AssignmentOperatorType.SUBTRACTION_ASSIGN;
        public const Operand MULTIPLICATION_ASSIGN = (Operand)AssignmentOperatorType.MULTIPLICATION_ASSIGN;
        public const Operand DIVISION_ASSIGN = (Operand)AssignmentOperatorType.DIVISION_ASSIGN;

        //////////////////////////////////////////////////// Public
        // static VM()
        // {
        // }

        public VM(Chunk p_chunk)
        {
            IP = 0;
            parallelVM = false;

            main = p_chunk.MainFunctionUnit("Main");

            instructions = new InstructionStack(Defaults.Config.CallStackSize, main, out instructionsCache);

            stack = new Stack(Defaults.Config.CallStackSize);

            variables = new Memory<Unit>();
            upValues = new Memory<UpValueUnit>();
            registeredUpValues = new UpValueEnv(variables);

            data = p_chunk.GetData;
            Prelude = p_chunk.Prelude;
            globals = new Memory<Unit>();
            Intrinsics = p_chunk.Prelude.intrinsics;
            foreach (IntrinsicUnit v in Intrinsics)
            {
                // lock(globals) // not needed because this vm initialization does not run in parallel
                globals.Add(new Unit(v));
            }
            foreach (KeyValuePair<string, TableUnit> entry in p_chunk.Prelude.tables)
            {
                // lock(globals) // not needed because this vm initialization does not run in parallel
                globals.Add(new Unit(entry.Value));
            }
            LoadedModules = new Dictionary<string, int>();
            modules = new List<ModuleUnit>();

            vmPool = new Stack<VM>();
        }

        private VM(
            FunctionUnit p_main,
            List<Unit> p_data,
            Memory<Unit> p_globals,
            Library p_Prelude,
            Dictionary<string, int> p_LoadedModules,
            List<ModuleUnit> p_modules,
            Stack<VM> p_vmPool,
            bool p_parallelVM)
        {
            main = p_main;
            data = p_data;
            globals = p_globals;
            Prelude = p_Prelude;
            LoadedModules = p_LoadedModules;
            modules = p_modules;
            vmPool = p_vmPool;

            IP = 0;
            parallelVM = p_parallelVM;

            instructions = new InstructionStack(Defaults.Config.CallStackSize, main, out instructionsCache);
            stack = new Stack(Defaults.Config.CallStackSize);
            variables = new Memory<Unit>();
            upValues = new Memory<UpValueUnit>();
            registeredUpValues = new UpValueEnv(variables);
        }

        public void ResoursesTrim()
        {
            variables.Trim();
            upValues.Trim();
            registeredUpValues.Trim();
        }
        public void ReleaseVMs(int p_count)
        {
            for (int i = 0; i < p_count; i++)
                if (vmPool.Count > 0)
                    vmPool.Pop();
            vmPool.TrimExcess();
        }
        public void ReleaseVMs()
        {
            vmPool.Clear();
            vmPool.TrimExcess();
        }

        public int CountVMs()
        {
            return vmPool.Count;
        }

        void Reset()
        {
            IP = 0;
            parallelVM = true;
            instructions.Reset();
            stack.Clear();
            variables.Clear();
            upValues.Clear();
            registeredUpValues.Clear();
            // an error that stopped compiled code left these behind
            jitDepth = 0;
            nativeStop = -1;
        }
        public void RecycleVM(VM p_vm)
        {
            p_vm.Reset();
            vmPool.Push(p_vm);
        }

        public VM GetVM()
        {
            return GetVM(parallelVM);
        }
        public VM GetParallelVM()
        {
            return GetVM(true);
        }
        private VM GetVM(bool p_parallelVM)
        {
            if (vmPool.Count > 0)
            {
                VM new_vm = vmPool.Pop();
                new_vm.SetParallel(p_parallelVM);
                return new_vm;
            }
            else
            {
                VM new_vm = new VM(main, data, globals, Prelude, LoadedModules, modules, vmPool, p_parallelVM);
                return new_vm;
            }
        }

        public void SetParallel(bool p_parallelVM)
        {
            parallelVM = p_parallelVM;
        }

        public Operand AddModule(ModuleUnit p_module)
        {
            modules.Add(p_module);
            // A second copy of a module (the same file loaded in another VM)
            // keeps its own index; the name keeps pointing to the first.
            LoadedModules.TryAdd(p_module.Name, modules.Count - 1);
            return (Operand)(modules.Count - 1);
        }

        public Unit GetGlobal(Operand p_address)
        {
            Unit value;
            lock (globals) // not needed because require does not run in parallel
                value = globals.Get(p_address);
            return value;
        }

        // Sets a global variable from outside a run (the IDE's image).
        public void SetGlobal(Operand p_address, Unit p_value)
        {
            lock (globals)
                globals.Set(p_value, p_address);
        }

        public Unit GetGlobal(Chunk p_chunk, string p_name)
        {
            Nullable<Operand> maybe_address = p_chunk.GetGlobalVariableAddress(p_name);
            if (maybe_address.HasValue)
                return GetGlobal(maybe_address.Value);
            else
            {
                Logger.LogLine("Global value: " + p_name + " not found in module: " + p_chunk.ModuleName, Defaults.Config.VMLogFile);
                throw Exceptions.not_found;
            }
        }

        //////////////////////////// Accessors
        ///
        public Unit GetUnit(int p_n)
        {
            return stack.Peek(p_n);
        }

        public string GetString(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.String)
            {
                Logger.LogLine("Expected a String.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return ((StringUnit)this_value.heapUnitValue).content;
        }

        public Float GetNumber(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType == UnitType.Integer)
                return this_value.integerValue;
            if (this_value.UnitType == UnitType.Float)
                return this_value.floatValue;

            Logger.LogLine("Expected a Float or Integer.", Defaults.Config.VMLogFile);
            throw Exceptions.wrong_type;
        }

        public Float GetFloat(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType == UnitType.Float)
                return this_value.floatValue;

            Logger.LogLine("Expected a Float.", Defaults.Config.VMLogFile);
            throw Exceptions.wrong_type;
        }

        public Integer GetInteger(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType == UnitType.Integer)
                return this_value.integerValue;

            Logger.LogLine("Expected a Integer.", Defaults.Config.VMLogFile);
            throw Exceptions.wrong_type;
        }

        public TableUnit GetTable(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Table)
            {
                Logger.LogLine("Expected a Table.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return (TableUnit)this_value.heapUnitValue;
        }

        public T GetWrappedContent<T>(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Wrapper)
            {
                Logger.LogLine("Expected a Wrapper.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return ((WrapperUnit<T>)this_value.heapUnitValue).Unwrap();
        }

        public WrapperUnit<T> GetWrapperUnit<T>(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Wrapper)
            {
                Logger.LogLine("Expected a Wrapper.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return (WrapperUnit<T>)this_value.heapUnitValue;
        }

        public StringUnit GetStringUnit(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.String)
            {
                Logger.LogLine("Expected a String.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return (StringUnit)this_value.heapUnitValue;
        }

        public char GetChar(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Char)
            {
                Logger.LogLine("Expected a Char.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return this_value.charValue;
        }

        public bool GetBool(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Boolean)
            {
                Logger.LogLine("Expected a Boolean.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return this_value.ToBool();
        }

        // GetOptionUnit is intentionally strict - does NOT unwrap.
        // Called by OptionUnit's own methods (is_ok, unwrap, etc.) where self IS the OptionUnit.
        public OptionUnit GetOptionUnit(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Option)
            {
                Logger.LogLine("Expected an Option.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return (OptionUnit)this_value.heapUnitValue;
        }

        public ResultUnit GetResultUnit(int p_n)
        {
            Unit this_value = stack.Peek(p_n);
            if (this_value.UnitType != UnitType.Result)
            {
                Logger.LogLine("Expected an Result.", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
            return (ResultUnit)this_value.heapUnitValue;
        }

        //////////////////////////// End Accessors
        public Unit ProtectedCallFunction(Unit p_callable, List<Unit> p_args = null)
        {
            try
            {
                return CallFunction(p_callable, p_args);
            }
            catch (Exception e)
            {
                Logger.LogLine("VM Busted ...\n" + CurrentInstructionPositionDataString() + "\n" + e.ToString(), Defaults.Config.VMLogFile);
                return new Unit(UnitType.Void);
            }
        }
        public Unit CallFunction(Unit p_callable, List<Unit> p_args = null)
        {
            UnitType this_type = p_callable.UnitType;

            if (this_type == UnitType.Function)
            {
                if (p_args != null)
                    for (int i = p_args.Count - 1; i >= 0; i--)
                        stack.Push(p_args[i]);

                FunctionUnit jit_func = (FunctionUnit)p_callable.heapUnitValue;
                if (jit_func.Natives != null && TryNative(jit_func))
                    return stack.Pop();
                if (Jit.Enabled && jitDepth < Jit.MaxDepth && (jit_func.Jitted != null || Jit.Warm(jit_func, this)))
                {
                    jitDepth++;
                    Unit jit_result = jit_func.Jitted(this);
                    jitDepth--;
                    return jit_result;
                }

                instructions.PushRET((Operand)(main.Body.Count - 1));
                FunctionUnit this_func = (FunctionUnit)p_callable.heapUnitValue;
                instructions.PushFunction(this_func, Env, out instructionsCache);
            }
            else if (this_type == UnitType.Closure)
            {
                if (p_args != null)
                    for (int i = p_args.Count - 1; i >= 0; i--)
                        stack.Push(p_args[i]);

                ClosureUnit this_closure = (ClosureUnit)p_callable.heapUnitValue;
                if (Jit.Enabled && jitDepth < Jit.MaxDepth && (this_closure.Function.Jitted != null || Jit.Warm(this_closure.Function)))
                    return RunJittedClosure(this_closure);
                instructions.PushRET((Operand)(main.Body.Count - 1));

                upValues.PushEnv();


                foreach (UpValueUnit u in this_closure.UpValues)
                {
                    upValues.Add(u);
                }
                instructions.PushFunction(this_closure.Function, Env, out instructionsCache);
            }
            else if (this_type == UnitType.Intrinsic)
            {
                IntrinsicUnit this_intrinsic = (IntrinsicUnit)p_callable.heapUnitValue;
                if (p_args != null && p_args.Count == this_intrinsic.Arity)
                    for (int i = this_intrinsic.Arity - 1; i >= 0; i--)
                        stack.Push(p_args[i]);

                Unit intrinsic_result = this_intrinsic.Function(this);
                stack.top -= this_intrinsic.Arity;

                return intrinsic_result;
            }
            else if (this_type == UnitType.ExternalFunction)
            {
                ExternalFunctionUnit this_external_function = (ExternalFunctionUnit)p_callable.heapUnitValue;
                object[] arguments = [this_external_function.Arity];

                if (p_args != null && p_args.Count == this_external_function.Arity)
                    for (int i = this_external_function.Arity - 1; i >= 0; i--)
                        arguments[i] = Unit.ToObject(p_args[i]);

                Unit this_external_result = Unit.FromObject(this_external_function.Function.Invoke(null, arguments));
                return this_external_result;
            }

            Operand before_call_IP = IP;
            IP = 0;
            ResultUnit result = Run();
            IP = before_call_IP;
            if (result.E != null)
                Error("Function Execution was not OK!");// never returns
            else
                return result.Value;

            return new Unit(UnitType.Void);// this is dead code just to keep the compiler happy
        }
        //////////////////////////////////////////////////// End Public

        ModuleUnit GetModule(string p_moduleName)
        {
            return modules[LoadedModules[p_moduleName]];
        }

        // Same result as p_a.Equals(p_b), without boxing when both sides are
        // numbers or bools of the same type.
        internal static bool FastEquals(Unit p_a, Unit p_b)
        {
            if (p_a.IsInteger && p_b.IsInteger) return p_a.integerValue == p_b.integerValue;
            if (p_a.IsFloat && p_b.IsFloat) return p_a.floatValue == p_b.floatValue;
            if (p_a.IsBoolean && p_b.IsBoolean) return p_a.boolValue == p_b.boolValue;
            return p_a.Equals(p_b);
        }

        Operand CalculateEnvShift(Operand p_nShift)
        {
            return (Operand)(variables.Env - p_nShift);
        }

        Operand CalculateEnvShiftUpVal(Operand p_env)
        {
            return (Operand)(p_env - 1);// there are no global upvalues
        }

        void EnvPush()
        {
            // Variable addresses carry the env in a 16 bit operand
            // (CalculateEnvShift), so the env count must stay below its range.
            if (variables.Env >= Operand.MaxValue - 1)
                throw Exceptions.stack_overflow;
            variables.PushEnv();
            registeredUpValues.PushEnv();
        }

        void EnvPop()
        {
            registeredUpValues.PopEnv();
            variables.PopEnv();
        }

        void EnvSet(int p_target_env)
        {
            while ((variables.Env) > p_target_env)
            {
                EnvPop();
            }
        }

        public void Error(string p_msg)
        {
            Logger.LogLine("VM Error: " + CurrentInstructionPositionDataString() +  p_msg, Defaults.Config.VMLogFile);
            throw Exceptions.code_execution_error;
        }

        public string CurrentInstructionPositionDataString()
        {
            return "Function: " + instructions.ExecutingFunction.Name +
                    " from module: " + instructions.ExecutingFunction.Module +
                    " on position: " + instructions.ExecutingFunction.ChunkPosition.GetPosition(IP);
        }

        public string CurrentInstructionModule()
        {
            return instructions.ExecutingFunction.Module;
        }
        public PositionData CurrentInstructionPositionData()
        {
            return instructions.ExecutingFunction.ChunkPosition.GetPosition(IP);
        }

        //////////////////////////////////////////////////// JIT support
        // Compiled functions (Jit.cs) keep their locals in .NET variables and
        // use the VM only for its stack, globals, data and calls.
        int jitDepth = 0;
        int nativeStop = -1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Unit JitPop() { return stack.Pop(); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void JitPush(Unit p_value) { stack.Push(p_value); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Unit JitData(int p_index) { return data[p_index]; }
        public Unit JitIntrinsic(int p_index) { return new Unit(Intrinsics[p_index]); }
        public Unit JitImportedGlobal(Operand p_index, Operand p_module) { return modules[p_module].GetGlobal(p_index); }
        public Unit JitImportedData(Operand p_index, Operand p_module) { return modules[p_module].GetData(p_index); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Unit JitGlobal(int p_index)
        {
            if (parallelVM == true)
                return JitGlobalLocked(p_index);
            return globals.Get(p_index);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        Unit JitGlobalLocked(int p_index)
        {
            lock (globals.LockAt(p_index))
                return globals.Get(p_index);
        }
        public Unit JitAssignGlobal(Operand p_address, Operand p_op, Unit p_value)
        {
            if (p_value.UnitType == UnitType.Void)
                throw Exceptions.non_value_assign;
            AssignGlobal(p_address, p_op, p_value);
            return p_value;
        }
        public Unit JitAssignImportedGlobal(Operand p_index, Operand p_module, Operand p_op, Unit p_value)
        {
            if (Unit.IsEmpty(p_value))
                throw Exceptions.non_value_assign;
            modules[p_module].SetOpGlobal(p_value, p_op, p_index);
            return p_value;
        }
        public void JitGet(int p_indexes) { ExecGet((Operand)p_indexes); }
        public void JitSet(int p_indexes, int p_op) { ExecSet((Operand)p_indexes, (Operand)p_op); }
        public void JitNewTable(int p_n) { ExecNewTable(p_n); }
        public void JitNewList(int p_n) { ExecNewList(p_n); }
        public void JitPushStash() { stack.PushStash(); }
        public void JitPopStash() { stack.PopStash(); }

        // CALL from compiled code: the callable is on the stack top, the
        // arguments below it; returns the result.
        public Unit JitCall(int p_argc)
        {
            Unit this_callable = stack.Pop();
            UnitType this_type = this_callable.UnitType;
            if (this_type == UnitType.Function)
            {
                FunctionUnit this_func = (FunctionUnit)this_callable.heapUnitValue;
                if (p_argc != this_func.Arity && p_argc != ChunkText.CallArgsUnknown)
                    ArgumentCountError(this_func, p_argc);
                if (this_func.Natives != null && TryNative(this_func))
                    return stack.Pop();
                if (jitDepth < Jit.MaxDepth && (this_func.Jitted != null || Jit.Warm(this_func, this)))
                {
                    jitDepth++;
                    Unit result = this_func.Jitted(this);
                    jitDepth--;
                    return result;
                }
                return RunNested(this_func);
            }
            if (this_type == UnitType.Closure)
            {
                ClosureUnit this_closure = (ClosureUnit)this_callable.heapUnitValue;
                if (p_argc != this_closure.Function.Arity && p_argc != ChunkText.CallArgsUnknown)
                    ArgumentCountError(this_closure.Function, p_argc);
                if (jitDepth < Jit.MaxDepth && (this_closure.Function.Jitted != null || Jit.Warm(this_closure.Function)))
                    return RunJittedClosure(this_closure);
                upValues.PushEnv();
                foreach (UpValueUnit u in this_closure.UpValues)
                    upValues.Add(u);
                return RunNested(this_closure.Function);
            }
            if (this_type == UnitType.Intrinsic)
            {
                IntrinsicUnit this_intrinsic = (IntrinsicUnit)this_callable.heapUnitValue;
                if (p_argc != this_intrinsic.Arity && p_argc != ChunkText.CallArgsUnknown)
                    ArgumentCountError(this_intrinsic.Name, this_intrinsic.Arity, p_argc);
                Unit result;
                if (parallelVM && this_intrinsic.LocksTarget && this_intrinsic.Arity > 0)
                {
                    HeapUnit target = stack.Peek(0).heapUnitValue;
                    lock (target)
                        result = this_intrinsic.Function(this);
                }
                else
                    result = this_intrinsic.Function(this);
                stack.top -= this_intrinsic.Arity;
                return result;
            }
            if (this_type == UnitType.ExternalFunction)
            {
                ExternalFunctionUnit this_external_function = (ExternalFunctionUnit)this_callable.heapUnitValue;
                object[] arguments = new object[this_external_function.Arity];
                for (int i = this_external_function.Arity - 1; i >= 0; i--)
                    arguments[i] = Unit.ToObject(stack.Pop());
                return Unit.FromObject(this_external_function.Function.Invoke(null, arguments));
            }
            Error("Trying to call " + this_callable.UnitType);
            return new Unit(UnitType.Void);
        }

        // Thrown by native code that could not run this call (the browser's
        // stack is too short, say): the VM runs it instead.
        public class NativeUnavailable : Exception { }

        // Calls p_function's native code when it has a variant for the types
        // of the arguments on the stack (integers and floats): pops them,
        // pushes the result and returns true.
        bool TryNative(FunctionUnit p_function)
        {
            int n = p_function.Arity;
            if (stack.top < n)
                return false;
            int mask = 0;
            for (int i = 0; i < n; i++)
            {
                Unit a = stack.Peek(i);
                if (a.IsFloat) mask |= 1 << i;
                else if (!a.IsInteger) return false;
            }
            NativeCall[] natives = p_function.Natives;
            if (mask >= natives.Length || natives[mask] == null)
                return false;
            NativeCall native = natives[mask];
            long[] arguments = new long[n];
            for (int i = 0; i < n; i++)
            {
                Unit a = stack.Peek(i);
                arguments[i] = a.IsFloat ? BitConverter.DoubleToInt64Bits(a.floatValue) : a.integerValue;
            }
            long result;
            try
            {
                result = native.Call(arguments);
            }
            catch (NativeUnavailable)
            {
                // the interpreter runs this call and the later ones (trying the
                // native code again at every nested call would repeat the
                // failure at every level)
                p_function.Natives = null;
                return false;
            }
            stack.top -= n;
            stack.Push(native.FloatResult ? new Unit((Float)BitConverter.Int64BitsToDouble(result)) : new Unit((Integer)result));
            return true;
        }

        // A compiled closure body reads its upvalues from the upvalue env that
        // the call opens, as the interpreter's does.
        Unit RunJittedClosure(ClosureUnit p_closure)
        {
            upValues.PushEnv();
            foreach (UpValueUnit u in p_closure.UpValues)
                upValues.Add(u);
            jitDepth++;
            Unit result = p_closure.Function.Jitted(this);
            jitDepth--;
            upValues.PopEnv();
            return result;
        }

        // Loop code runs over the VM's own envs, as the interpreter does.
        public Unit JitLoadVariable(int p_index, int p_shift)
        {
            return variables.GetAt((Operand)p_index, CalculateEnvShift((Operand)p_shift));
        }

        public int JitEnv() { return variables.Env; }
        public int JitStackCount() { return stack.top; }
        public Unit JitPeek(int p_n) { return stack.Peek(p_n); }

        // A specialized function refused a call: run this call in the
        // interpreter (the arguments are on the VM stack) and rebuild it.
        public Unit JitFallback(FunctionUnit p_function)
        {
            Jit.FunctionGuardFailed(p_function);
            return RunNested(p_function);
        }
        public bool JitHasUpvalue(int p_index, int p_env) { return registeredUpValues.Has((Operand)p_index, p_env); }
        public Unit JitLoadVariableAt(int p_index, int p_env) { return variables.GetAt(p_index, p_env); }
        public void JitStoreVariable(Unit p_value, int p_index, int p_env) { variables.SetAt(p_value, p_index, p_env); }

        public void JitDeclareVariable(Unit p_value)
        {
            if (Unit.IsEmpty(p_value))
                throw Exceptions.non_value_assign;
            variables.Add(p_value);
        }

        // ASSIGN_VARIABLE: returns what the interpreter leaves on the stack.
        public Unit JitAssignVariable(int p_index, int p_shift, int p_op, Unit p_value)
        {
            if (Unit.IsEmpty(p_value))
                throw Exceptions.non_value_assign;
            Operand shift = CalculateEnvShift((Operand)p_shift);
            Unit result;
            switch (p_op)
            {
                case ASSIGN: result = p_value; break;
                case ADDITION_ASSIGN: result = variables.GetAt((Operand)p_index, shift) + p_value; break;
                case SUBTRACTION_ASSIGN: result = variables.GetAt((Operand)p_index, shift) - p_value; break;
                case MULTIPLICATION_ASSIGN: result = variables.GetAt((Operand)p_index, shift) * p_value; break;
                case DIVISION_ASSIGN: result = variables.GetAt((Operand)p_index, shift) / p_value; break;
                default: throw Exceptions.unknown_operator;
            }
            variables.SetAt(result, (Operand)p_index, shift);
            return result;
        }

        public void JitOpenEnv() { EnvPush(); }
        public void JitCloseEnv() { EnvPop(); }

        public Unit JitUpvalue(int p_index)
        {
            if (parallelVM == true)
            {
                UpValueUnit locked = upValues.GetAt(p_index);
                lock (locked)
                    return locked.UpValue;
            }
            return upValues.GetAt(p_index).UpValue;
        }

        // ASSIGN_UPVALUE; like the interpreter, the assigned value (not the
        // result of a compound operation) stays as the expression's value.
        public Unit JitAssignUpvalue(int p_index, int p_op, Unit p_value)
        {
            UpValueUnit this_upValue = upValues.GetAt(p_index);
            if (parallelVM == true)
            {
                lock (this_upValue)
                    this_upValue.UpValue = UpvalueOp(this_upValue.UpValue, p_op, p_value);
            }
            else
                this_upValue.UpValue = UpvalueOp(this_upValue.UpValue, p_op, p_value);
            return p_value;
        }

        static Unit UpvalueOp(Unit p_old, int p_op, Unit p_value)
        {
            switch (p_op)
            {
                case ASSIGN: return p_value;
                case ADDITION_ASSIGN: return p_old + p_value;
                case SUBTRACTION_ASSIGN: return p_old - p_value;
                case MULTIPLICATION_ASSIGN: return p_old * p_value;
                case DIVISION_ASSIGN: return p_old / p_value;
                default: throw Exceptions.unknown_operator;
            }
        }

        void ArgumentCountError(FunctionUnit p_function, int p_argc)
        {
            ArgumentCountError("Function " + p_function.Name, p_function.Arity, p_argc);
        }

        // A call with the wrong number of arguments used to take whatever was
        // on the stack, or leave the extra ones there.
        void ArgumentCountError(string p_name, int p_arity, int p_argc)
        {
            string message = p_name + " takes " + p_arity + " argument(s), called with " + p_argc;
            Logger.LogLine("VM Error: " + CurrentInstructionPositionDataString() + message, Defaults.Config.VMLogFile);
            throw new Exception(message);
        }

        // CALL of 1 to 3 arguments from compiled code, with the callable and
        // the arguments in .NET values (p_a0 is the first argument): a
        // compiled callee of that arity gets them directly; anything else goes
        // through the VM stack as usual.
        public Unit JitCall1(Unit p_callable, Unit p_a0)
        {
            if (p_callable.heapUnitValue is FunctionUnit f && f.Direct1 != null && jitDepth < Jit.MaxDepth)
            {
                jitDepth++;
                Unit result = f.Direct1(this, p_a0);
                jitDepth--;
                return result;
            }
            if (p_callable.heapUnitValue is ClosureUnit c && c.Function.Direct1 != null && jitDepth < Jit.MaxDepth)
            {
                upValues.PushEnv();
                foreach (UpValueUnit u in c.UpValues)
                    upValues.Add(u);
                jitDepth++;
                Unit result = c.Function.Direct1(this, p_a0);
                jitDepth--;
                upValues.PopEnv();
                return result;
            }
            stack.Push(p_a0);
            stack.Push(p_callable);
            return JitCall(1);
        }
        public Unit JitCall2(Unit p_callable, Unit p_a0, Unit p_a1)
        {
            if (p_callable.heapUnitValue is FunctionUnit f && f.Direct2 != null && jitDepth < Jit.MaxDepth)
            {
                jitDepth++;
                Unit result = f.Direct2(this, p_a0, p_a1);
                jitDepth--;
                return result;
            }
            if (p_callable.heapUnitValue is ClosureUnit c && c.Function.Direct2 != null && jitDepth < Jit.MaxDepth)
            {
                upValues.PushEnv();
                foreach (UpValueUnit u in c.UpValues)
                    upValues.Add(u);
                jitDepth++;
                Unit result = c.Function.Direct2(this, p_a0, p_a1);
                jitDepth--;
                upValues.PopEnv();
                return result;
            }
            stack.Push(p_a1);
            stack.Push(p_a0);
            stack.Push(p_callable);
            return JitCall(2);
        }
        public Unit JitCall3(Unit p_callable, Unit p_a0, Unit p_a1, Unit p_a2)
        {
            if (p_callable.heapUnitValue is FunctionUnit f && f.Direct3 != null && jitDepth < Jit.MaxDepth)
            {
                jitDepth++;
                Unit result = f.Direct3(this, p_a0, p_a1, p_a2);
                jitDepth--;
                return result;
            }
            if (p_callable.heapUnitValue is ClosureUnit c && c.Function.Direct3 != null && jitDepth < Jit.MaxDepth)
            {
                upValues.PushEnv();
                foreach (UpValueUnit u in c.UpValues)
                    upValues.Add(u);
                jitDepth++;
                Unit result = c.Function.Direct3(this, p_a0, p_a1, p_a2);
                jitDepth--;
                upValues.PopEnv();
                return result;
            }
            stack.Push(p_a2);
            stack.Push(p_a1);
            stack.Push(p_a0);
            stack.Push(p_callable);
            return JitCall(3);
        }

        // Runs an interpreted function (its arguments on the stack) from
        // compiled code, until it returns to the frame that was on top.
        Unit RunNested(FunctionUnit p_function)
        {
            Operand saved_IP = IP;
            List<Instruction> saved_cache = instructionsCache;
            int saved_stop = nativeStop;
            nativeStop = instructions.ExecutingInstructionsIndex;
            instructions.PushRET(IP);
            instructions.PushFunction(p_function, Env, out instructionsCache);
            IP = 0;
            ResultUnit result = Run();
            nativeStop = saved_stop;
            IP = saved_IP;
            instructionsCache = saved_cache;
            if (result.E != null)
                Error("Function Execution was not OK!");
            return result.Value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void AssignGlobal(Operand address, Operand op, Unit new_value)
        {
                            if (parallelVM == true)
                            {
                                switch (op)
                                {
                                    case ASSIGN:
                                        lock (globals.LockAt(address))
                                            globals.Set(new_value, address);
                                        break;
                                    case ADDITION_ASSIGN:
                                        lock (globals.LockAt(address))
                                        {
                                            Unit result = globals.Get(address) + new_value;
                                            globals.Set(result, address);
                                        }
                                        break;
                                    case SUBTRACTION_ASSIGN:
                                        lock (globals.LockAt(address))
                                        {
                                            Unit result = globals.Get(address) - new_value;
                                            globals.Set(result, address);
                                        }
                                        break;
                                    case MULTIPLICATION_ASSIGN:
                                        lock (globals.LockAt(address))
                                        {
                                            Unit result = globals.Get(address) * new_value;
                                            globals.Set(result, address);
                                        }
                                        break;
                                    case DIVISION_ASSIGN:
                                        lock (globals.LockAt(address))
                                        {
                                            Unit result = globals.Get(address) / new_value;
                                            globals.Set(result, address);
                                        }
                                        break;
                                    default:
                                        throw Exceptions.unknown_operator;
                                }
                            }
                            else
                            {
                                Unit result;
                                switch (op)
                                {
                                    case ASSIGN:
                                        globals.Set(new_value, address);
                                        break;
                                    case ADDITION_ASSIGN:
                                        result = globals.Get(address) + new_value;
                                        globals.Set(result, address);
                                        break;
                                    case SUBTRACTION_ASSIGN:
                                        result = globals.Get(address) - new_value;
                                        globals.Set(result, address);
                                        break;
                                    case MULTIPLICATION_ASSIGN:
                                        result = globals.Get(address) * new_value;
                                        globals.Set(result, address);
                                        break;
                                    case DIVISION_ASSIGN:
                                        result = globals.Get(address) / new_value;
                                        globals.Set(result, address);
                                        break;
                                    default:
                                        throw Exceptions.unknown_operator;
                                }
                            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ExecGet(Operand p_indexes)
        {
                            Operand indexes_counter = p_indexes;

                            // Stack: value, index_0 ... index_n-1 (top). Read them in
                            // place instead of copying the indexes to a new array.
                            Unit value = stack.Peek(indexes_counter);
                            for (int i = indexes_counter - 1; i >= 0; i--)
                            {
                                Unit index = stack.Peek(i);
                                if (parallelVM)
                                {
                                    // a parallel task may be writing to the same table
                                    lock (value.heapUnitValue)
                                        value = value.heapUnitValue.Get(index);
                                }
                                else
                                    value = value.heapUnitValue.Get(index);
                            }
                            stack.top -= indexes_counter + 1;
                            stack.Push(value);
        }

        void ExecSet(Operand p_indexes, Operand p_op)
        {
                            Operand indexes_counter = p_indexes;
                            Operand op = p_op;

                            // Stack: new_value, table, index_0 ... index_n-1 (top).
                            // The new value stays on the stack as the expression result.
                            Unit this_table = stack.Peek(indexes_counter);
                            for (int i = indexes_counter - 1; i > 0; i--)
                            {
                                Unit step = stack.Peek(i);
                                if (parallelVM)
                                {
                                    lock (this_table.heapUnitValue)
                                        this_table = this_table.heapUnitValue.Get(step);
                                }
                                else
                                    this_table = this_table.heapUnitValue.Get(step);
                            }
                            Unit index = stack.Peek(0);
                            stack.top -= indexes_counter + 1;
                            Unit new_value = stack.Peek();
                            if (op == ASSIGN)
                            {
                                if (parallelVM)
                                {
                                    // plain assignment was the one write without a lock;
                                    // List and Dictionary break under concurrent writes
                                    lock (this_table.heapUnitValue)
                                        this_table.heapUnitValue.Set(index, new_value);
                                }
                                else
                                    this_table.heapUnitValue.Set(index, new_value);
                            }
                            else if (parallelVM == true)
                            {
                                Unit old_value;
                                Unit result;
                                switch (op)
                                {
                                    case ADDITION_ASSIGN:
                                        lock (this_table.heapUnitValue)
                                        {
                                            old_value = ((TableUnit)this_table.heapUnitValue).Get(index);
                                            result = old_value + new_value;
                                            this_table.heapUnitValue.Set(index, result);
                                        }
                                        break;
                                    case SUBTRACTION_ASSIGN:
                                        lock (this_table.heapUnitValue)
                                        {
                                            old_value = ((TableUnit)this_table.heapUnitValue).Get(index);
                                            result = old_value - new_value;
                                            this_table.heapUnitValue.Set(index, result);
                                        }
                                        break;
                                    case MULTIPLICATION_ASSIGN:
                                        lock (this_table.heapUnitValue)
                                        {
                                            old_value = ((TableUnit)this_table.heapUnitValue).Get(index);
                                            result = old_value * new_value;
                                            this_table.heapUnitValue.Set(index, result);
                                        }
                                        break;
                                    case DIVISION_ASSIGN:
                                        lock (this_table.heapUnitValue)
                                        {
                                            old_value = ((TableUnit)this_table.heapUnitValue).Get(index);
                                            result = old_value / new_value;
                                            this_table.heapUnitValue.Set(index, result);
                                        }
                                        break;
                                    default:
                                        throw Exceptions.unknown_operator;

                                }
                            }
                            else
                            {
                                Unit old_value = this_table.heapUnitValue.Get(index);
                                Unit result;
                                switch (op)
                                {
                                    case ADDITION_ASSIGN:
                                        result = old_value + new_value;
                                        break;
                                    case SUBTRACTION_ASSIGN:
                                        result = old_value - new_value;
                                        break;
                                    case MULTIPLICATION_ASSIGN:
                                        result = old_value * new_value;
                                        break;
                                    case DIVISION_ASSIGN:
                                        result = old_value / new_value;
                                        break;
                                    default:
                                        throw Exceptions.unknown_operator;

                                }
                                this_table.heapUnitValue.Set(index, result);
                            }
        }

        void ExecNewTable(int n_table)
        {
            TableUnit new_table = new TableUnit();
            for (int i = 0; i < n_table; i++)
            {
                Unit val = stack.Pop();
                Unit key = stack.Pop();
                new_table.Set(key, val);
            }
            stack.Push(new Unit(new_table));
        }

        void ExecNewList(int n_table)
        {
            List<Unit> elements = new List<Unit>(n_table);
            for (int i = 0; i < n_table; i++)
                elements.Add(stack.Pop());
            stack.Push(new Unit(new TableUnit(elements, null)));
        }

        public ResultUnit ProtectedRun()
        {
            jitDepth = 0;
            nativeStop = -1;
            try
            {
                return Run();
            }
            catch (Exception e)
            {
                Logger.LogLine("VM Busted ...\n" + CurrentInstructionPositionDataString() + "\n" + e.ToString(), Defaults.Config.VMLogFile);
                return new ResultUnit(e);
            }
        }
        private ResultUnit Run()
        {
            Instruction instruction;

            while (true)
            {
                instruction = instructionsCache[IP];

                switch (instruction.opCode)
                {
                    case OpCode.POP:
                        IP++;
                        stack.Pop();
                        break;
                    case OpCode.DUP:
                        IP++;
                        stack.Push(stack.Peek());
                        break;
                    case OpCode.LOAD_DATA:
                        IP++;
                        stack.Push(data[instruction.opA]);
                        break;
                    case OpCode.LOAD_VARIABLE:
                        IP++;
                        stack.Push(variables.GetAt(instruction.opA, CalculateEnvShift(instruction.opB)));
                        break;
                    case OpCode.LOAD_GLOBAL:
                        IP++;
                        if (parallelVM == true)
                            lock (globals.LockAt(instruction.opA)) // needed because global may be loaded from parallel functions
                                stack.Push(globals.Get(instruction.opA));
                        else
                            stack.Push(globals.Get(instruction.opA));
                        break;
                    case OpCode.LOAD_IMPORTED_GLOBAL:
                        IP++;
                        stack.Push(modules[instruction.opB].GetGlobal(instruction.opA));
                        break;
                    case OpCode.LOAD_IMPORTED_DATA:
                        IP++;
                        stack.Push(modules[instruction.opB].GetData(instruction.opA));
                        break;
                    case OpCode.LOAD_UPVALUE:
                        IP++;
                        if (parallelVM == true)
                            lock (upValues.GetAt(instruction.opA)) // needed because upvalue may be loaded from parallel functions
                                stack.Push(upValues.GetAt(instruction.opA).UpValue);
                        else
                            stack.Push(upValues.GetAt(instruction.opA).UpValue);
                        break;
                    case OpCode.LOAD_VOID:
                        IP++;
                        stack.Push(new Unit(UnitType.Void));
                        break;
                    case OpCode.LOAD_TRUE:
                        IP++;
                        stack.Push(new Unit(true));
                        break;
                    case OpCode.LOAD_FALSE:
                        IP++;
                        stack.Push(new Unit(false));
                        break;
                    case OpCode.LOAD_INTRINSIC:
                        IP++;
                        stack.Push(new Unit(Intrinsics[instruction.opA]));
                        break;
                    case OpCode.DECLARE_VARIABLE:
                        IP++;

                        if (Unit.IsEmpty(stack.Peek()))
                            throw Exceptions.non_value_assign;

                        variables.Add(stack.Pop());
                        break;
                    case OpCode.DECLARE_GLOBAL:
                        IP++;

                        // lock(globals) // not needed because global declaration can not happen inside parallel functions

                        if (Unit.IsEmpty(stack.Peek()))
                            throw Exceptions.non_value_assign;

                        globals.Add(stack.Pop());
                        break;
                    case OpCode.DECLARE_FUNCTION:
                        {
                            IP++;
                            Operand env = instruction.opA;
                            Operand is_function_expression = instruction.opB;
                            Operand new_fun_address = instruction.opC;
                            Unit this_callable = data[new_fun_address];
                            if (this_callable.UnitType == UnitType.Function)
                            {
                                if (is_function_expression == 0)
                                    if (env == 0)// Global
                                    {
                                        // lock(globals) // not needed because global declaration can not happen inside parallel functions
                                        globals.Add(this_callable);
                                    }
                                    else
                                    {
                                        variables.Add(this_callable);
                                    }
                                else
                                    stack.Push(this_callable);
                            }
                            else
                            {
                                ClosureUnit this_closure = (ClosureUnit)this_callable.heapUnitValue;

                                // new upvalues
                                List<UpValueUnit> new_upValues = new List<UpValueUnit>();
                                foreach (UpValueUnit u in this_closure.UpValues)
                                {
                                    UpValueUnit new_upvalue;
                                    if (u.IsChained)
                                        // Chained: reuse the upvalue from the immediately enclosing closure.
                                        new_upvalue = upValues.GetAt(u.ChainedIndex);
                                    else
                                    {
                                        // Direct: u.Env is relativeDepth (computed at compile time).
                                        // runtimeEnv = registeredUpValues.Top - 1 - relativeDepth
                                        // This is correct even when outer functions have returned and
                                        // their registeredUpValues slots were recycled, because we
                                        // measure depth from the current top rather than using an
                                        // absolute slot index.
                                        Operand runtimeEnv = (Operand)(registeredUpValues.Top - 1 - u.Env);
                                        new_upvalue = registeredUpValues.Get(u.Address, runtimeEnv);
                                    }
                                    new_upValues.Add(new_upvalue);
                                }
                                ClosureUnit new_closure = new ClosureUnit(this_closure.Function, new_upValues);

                                Unit new_closure_unit = new Unit(new_closure);
                                if (is_function_expression == 0)
                                    if (env == 0)// yes they exist!
                                    {
                                        // lock(globals) // not needed because global declaration can not happen inside parallel functions
                                        globals.Add(new_closure_unit);
                                    }
                                    else
                                    {
                                        variables.Add(new_closure_unit);
                                    }
                                else
                                    stack.Push(new_closure_unit);
                            }
                            break;
                        }
                    case OpCode.ASSIGN_VARIABLE:
                        {
                            IP++;

                            Unit old_value = variables.GetAt(instruction.opA, CalculateEnvShift(instruction.opB));
                            Unit result;

                            if (Unit.IsEmpty(stack.Peek()))
                                throw Exceptions.non_value_assign;

                            switch (instruction.opC)
                            {
                                case ASSIGN:
                                    variables.SetAt(stack.Peek(), instruction.opA, CalculateEnvShift(instruction.opB));
                                    break;
                                case ADDITION_ASSIGN:
                                    result = old_value + stack.Pop();
                                    stack.Push(result);
                                    variables.SetAt(result, instruction.opA, CalculateEnvShift(instruction.opB));
                                    break;
                                case SUBTRACTION_ASSIGN:
                                    result = old_value - stack.Pop();
                                    stack.Push(result);
                                    variables.SetAt(result, instruction.opA, CalculateEnvShift(instruction.opB));
                                    break;
                                case MULTIPLICATION_ASSIGN:
                                    result = old_value * stack.Pop();
                                    stack.Push(result);
                                    variables.SetAt(result, instruction.opA, CalculateEnvShift(instruction.opB));
                                    break;
                                case DIVISION_ASSIGN:
                                    result = old_value / stack.Pop();
                                    stack.Push(result);
                                    variables.SetAt(result, instruction.opA, CalculateEnvShift(instruction.opB));
                                    break;
                                default:
                                    throw Exceptions.unknown_operator;
                            }
                            break;
                        }
                    case OpCode.ASSIGN_GLOBAL:
                        {
                            IP++;
                            Unit new_value = stack.Peek();
                            if (new_value.UnitType == UnitType.Void)
                                throw Exceptions.non_value_assign;
                            AssignGlobal(instruction.opA, instruction.opB, new_value);
                            break;
                        }
                    case OpCode.ASSIGN_IMPORTED_GLOBAL:
                        IP++;

                        if (Unit.IsEmpty(stack.Peek()))
                            throw Exceptions.non_value_assign;

                        modules[instruction.opB].SetOpGlobal(stack.Peek(), instruction.opC, instruction.opA);
                        break;
                    case OpCode.ASSIGN_UPVALUE:
                        IP++;
                        if (parallelVM == true)
                        {
                            UpValueUnit this_upValue;
                            this_upValue = upValues.GetAt(instruction.opA);
                            switch (instruction.opB)
                            {
                                case ASSIGN:
                                    lock (this_upValue)
                                        this_upValue.UpValue = stack.Peek();
                                    break;
                                case ADDITION_ASSIGN:
                                    lock (this_upValue)
                                        this_upValue.UpValue = upValues.GetAt(instruction.opA).UpValue + stack.Peek();
                                    break;
                                case SUBTRACTION_ASSIGN:
                                    lock (this_upValue)
                                        this_upValue.UpValue = upValues.GetAt(instruction.opA).UpValue - stack.Peek();
                                    break;
                                case MULTIPLICATION_ASSIGN:
                                    lock (this_upValue)
                                        this_upValue.UpValue = upValues.GetAt(instruction.opA).UpValue * stack.Peek();
                                    break;
                                case DIVISION_ASSIGN:
                                    lock (this_upValue)
                                        this_upValue.UpValue = upValues.GetAt(instruction.opA).UpValue / stack.Peek();
                                    break;
                                default:
                                    throw Exceptions.unknown_operator;
                            }
                        }
                        else
                        {
                            UpValueUnit this_upValue = upValues.GetAt(instruction.opA);
                            switch (instruction.opB)
                            {
                                case ASSIGN:
                                    this_upValue.UpValue = stack.Peek();
                                    break;
                                case ADDITION_ASSIGN:
                                    this_upValue.UpValue = this_upValue.UpValue + stack.Peek();
                                    break;
                                case SUBTRACTION_ASSIGN:
                                    this_upValue.UpValue = this_upValue.UpValue - stack.Peek();
                                    break;
                                case MULTIPLICATION_ASSIGN:
                                    this_upValue.UpValue = this_upValue.UpValue * stack.Peek();
                                    break;
                                case DIVISION_ASSIGN:
                                    this_upValue.UpValue = this_upValue.UpValue / stack.Peek();
                                    break;
                                default:
                                    throw Exceptions.unknown_operator;
                            }
                        }
                        break;
                    case OpCode.GET:
                        IP++;
                        ExecGet(instruction.opA);
                        break;

                    case OpCode.SET:
                        IP++;
                        ExecSet(instruction.opA, instruction.opB);
                        break;
                    case OpCode.JUMP:
                        IP += instruction.opA;
                        break;
                    case OpCode.JUMP_IF_NOT_TRUE:
                        if (stack.Pop().ToBool() == false)
                        {
                            IP += instruction.opA;
                        }
                        else
                        {
                            IP++;
                        }
                        break;
                    case OpCode.JUMP_BACK:
                        if (Jit.Enabled && jitDepth < Jit.MaxDepth)
                        {
                            FunctionUnit loop_function = instructions.ExecutingFunction;
                            Func<VM, int> loop = Jit.WarmLoop(loop_function, IP, this);
                            if (loop != null)
                            {
                                int header = IP - instruction.opA;
                                jitDepth++;
                                int next = loop(this);
                                jitDepth--;
                                if (next == header)
                                    Jit.LoopGuardFailed(loop_function, IP, this);
                                IP = (Operand)next;
                                break;
                            }
                        }
                        IP -= instruction.opA;
                        break;
                    case OpCode.OPEN_ENV:
                        IP++;
                        EnvPush();
                        break;
                    case OpCode.CLOSE_ENV:
                        IP++;
                        EnvPop();
                        break;
                    case OpCode.RETURN:
                        IP = instructions.PopRET();
                        break;
                    case OpCode.RETURN_SET:
                        instructions.PushRET((Operand)(instruction.opA + IP));
                        IP++;
                        break;
                    case OpCode.ADD_IMMEDIATE:
                        {
                            IP++;
                            Unit opA = stack.Pop();
                            if (opA.IsInteger)
                                stack.Push(new Unit(opA.integerValue + instruction.opA));
                            else
                                stack.Push(opA + new Unit((Integer)instruction.opA));
                            break;
                        }
                    case OpCode.SUBTRACT_IMMEDIATE:
                        {
                            IP++;
                            Unit opA = stack.Pop();
                            if (opA.IsInteger)
                                stack.Push(new Unit(opA.integerValue - instruction.opA));
                            else
                                stack.Push(opA - new Unit((Integer)instruction.opA));
                            break;
                        }
                    case OpCode.MULTIPLY_IMMEDIATE:
                        {
                            IP++;
                            Unit opA = stack.Pop();
                            if (opA.IsInteger)
                                stack.Push(new Unit(opA.integerValue * instruction.opA));
                            else
                                stack.Push(new Unit((Integer)instruction.opA) * opA);
                            break;
                        }
                    case OpCode.LESS_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue < instruction.opA));
                            else
                                stack.Push(new Unit(lhs.CompareTo(new Unit((Integer)instruction.opA)) < 0));
                            break;
                        }
                    case OpCode.LESS_EQUALS_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue <= instruction.opA));
                            else
                                stack.Push(new Unit(lhs.CompareTo(new Unit((Integer)instruction.opA)) <= 0));
                            break;
                        }
                    case OpCode.GREATER_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue > instruction.opA));
                            else
                                stack.Push(new Unit(lhs.CompareTo(new Unit((Integer)instruction.opA)) > 0));
                            break;
                        }
                    case OpCode.GREATER_EQUALS_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue >= instruction.opA));
                            else
                                stack.Push(new Unit(lhs.CompareTo(new Unit((Integer)instruction.opA)) >= 0));
                            break;
                        }
                    case OpCode.EQUALS_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            stack.Push(new Unit(lhs.IsInteger ? lhs.integerValue == instruction.opA : FastEquals(new Unit((Integer)instruction.opA), lhs)));
                            break;
                        }
                    case OpCode.NOT_EQUALS_IMMEDIATE:
                        {
                            IP++;
                            Unit lhs = stack.Pop();
                            stack.Push(new Unit(lhs.IsInteger ? lhs.integerValue != instruction.opA : !FastEquals(new Unit((Integer)instruction.opA), lhs)));
                            break;
                        }
                    case OpCode.ADD:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            Unit opA = stack.Pop();
                            if (opA.IsInteger && opB.IsInteger)
                                stack.Push(new Unit(opA.integerValue + opB.integerValue));
                            else if (opA.IsFloat && opB.IsFloat)
                                stack.Push(new Unit(opA.floatValue + opB.floatValue));
                            else
                                stack.Push(opA + opB);

                            break;
                        }
                    case OpCode.APPEND:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            string result = stack.Pop().ToString() + opB.ToString();
                            stack.Push(new Unit(result));
                            break;
                        }
                    case OpCode.SUBTRACT:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            Unit opA = stack.Pop();
                            if (opA.IsInteger && opB.IsInteger)
                                stack.Push(new Unit(opA.integerValue - opB.integerValue));
                            else if (opA.IsFloat && opB.IsFloat)
                                stack.Push(new Unit(opA.floatValue - opB.floatValue));
                            else
                                stack.Push(opA - opB);
                            break;
                        }
                    case OpCode.MULTIPLY:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            Unit opA = stack.Pop();
                            if (opA.IsInteger && opB.IsInteger)
                                stack.Push(new Unit(opA.integerValue * opB.integerValue));
                            else if (opA.IsFloat && opB.IsFloat)
                                stack.Push(new Unit(opA.floatValue * opB.floatValue));
                            else
                                stack.Push(opB * opA);
                            break;
                        }
                    case OpCode.DIVIDE:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            stack.Push(stack.Pop() / opB);
                            break;
                        }
                    case OpCode.NEGATE:
                        IP++;
                        stack.Push(-stack.Pop());
                        break;
                    case OpCode.EQUALS:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            stack.Push(new Unit(FastEquals(rhs, lhs)));
                            break;
                        }
                    case OpCode.NOT_EQUALS:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            stack.Push(new Unit(!FastEquals(rhs, lhs)));
                            break;
                        }
                    case OpCode.GREATER_EQUALS:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger && rhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue >= rhs.integerValue));
                            else if (lhs.IsFloat && rhs.IsFloat)
                                stack.Push(new Unit(lhs.floatValue >= rhs.floatValue));
                            else
                                stack.Push(new Unit(lhs.CompareTo(rhs) >= 0));
                        }
                        break;
                    case OpCode.LESS_EQUALS:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger && rhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue <= rhs.integerValue));
                            else if (lhs.IsFloat && rhs.IsFloat)
                                stack.Push(new Unit(lhs.floatValue <= rhs.floatValue));
                            else
                                stack.Push(new Unit(lhs.CompareTo(rhs) <= 0));
                        }
                        break;
                    case OpCode.GREATER:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger && rhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue > rhs.integerValue));
                            else if (lhs.IsFloat && rhs.IsFloat)
                                stack.Push(new Unit(lhs.floatValue > rhs.floatValue));
                            else
                                stack.Push(new Unit(lhs.CompareTo(rhs) > 0));
                        }
                        break;
                    case OpCode.LESS:
                        {
                            IP++;
                            Unit rhs = stack.Pop();
                            Unit lhs = stack.Pop();
                            if (lhs.IsInteger && rhs.IsInteger)
                                stack.Push(new Unit(lhs.integerValue < rhs.integerValue));
                            else if (lhs.IsFloat && rhs.IsFloat)
                                stack.Push(new Unit(lhs.floatValue < rhs.floatValue));
                            else
                                stack.Push(new Unit(lhs.CompareTo(rhs) < 0));
                        }
                        break;
                    case OpCode.NOT:
                        {
                            IP++;
                            stack.Push(new Unit(!stack.Pop().ToBool()));
                            break;
                        }
                    case OpCode.AND:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            stack.Push(new Unit(stack.Pop().ToBool() && opB.ToBool()));
                            break;
                        }
                    case OpCode.OR:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            stack.Push(new Unit(stack.Pop().ToBool() || opB.ToBool()));
                            break;
                        }
                    case OpCode.XOR:
                        {
                            IP++;
                            Unit opB = stack.Pop();
                            stack.Push(new Unit(stack.Pop().ToBool() ^ opB.ToBool()));
                            break;
                        }
                    case OpCode.CLOSE_CLOSURE:
                        upValues.PopEnv();
                        EnvSet(instructions.TargetEnv);
                        IP = instructions.PopFunction(out instructionsCache);
                        if (instructions.ExecutingInstructionsIndex == nativeStop)
                            return new ResultUnit(stack.Pop());
                        break;
                    case OpCode.CLOSE_FUNCTION:
                        EnvSet(instructions.TargetEnv);
                        IP = instructions.PopFunction(out instructionsCache);
                        if (instructions.ExecutingInstructionsIndex == nativeStop)
                            return new ResultUnit(stack.Pop());
                        break;
                    case OpCode.NEW_TABLE:
                        IP++;
                        ExecNewTable(instruction.opA);
                        break;
                    case OpCode.NEW_LIST:
                        IP++;
                        ExecNewList(instruction.opA);
                        break;
                    case OpCode.CALL:
                        {
                            IP++;

                            Unit this_callable = stack.Pop();
                            UnitType this_type = this_callable.UnitType;

                            if (this_type == UnitType.Function)
                            {
                                FunctionUnit this_func = (FunctionUnit)this_callable.heapUnitValue;
                                if (instruction.opA != this_func.Arity && instruction.opA != ChunkText.CallArgsUnknown)
                                    ArgumentCountError(this_func, instruction.opA);

                                if (this_func.Natives != null && TryNative(this_func))
                                    break;

                                if (Jit.Enabled && jitDepth < Jit.MaxDepth && (this_func.Jitted != null || Jit.Warm(this_func, this)))
                                {
                                    jitDepth++;
                                    Unit jit_result = this_func.Jitted(this);
                                    jitDepth--;
                                    stack.Push(jit_result);
                                    break;
                                }

                                instructions.PushRET(IP);
                                instructions.PushFunction(this_func, Env, out instructionsCache);

                                IP = 0;
                            }
                            else if (this_type == UnitType.Closure)
                            {
                                ClosureUnit this_closure = (ClosureUnit)this_callable.heapUnitValue;
                                if (instruction.opA != this_closure.Function.Arity && instruction.opA != ChunkText.CallArgsUnknown)
                                    ArgumentCountError(this_closure.Function, instruction.opA);

                                FunctionUnit closure_func = this_closure.Function;
                                if (Jit.Enabled && jitDepth < Jit.MaxDepth && (closure_func.Jitted != null || Jit.Warm(closure_func)))
                                {
                                    stack.Push(RunJittedClosure(this_closure));
                                    break;
                                }

                                upValues.PushEnv();

                                foreach (UpValueUnit u in this_closure.UpValues)
                                {
                                    upValues.Add(u);
                                }

                                instructions.PushRET(IP);
                                instructions.PushFunction(this_closure.Function, Env, out instructionsCache);

                                IP = 0;
                            }
                            else if (this_type == UnitType.Intrinsic)
                            {
                                IntrinsicUnit this_intrinsic = (IntrinsicUnit)this_callable.heapUnitValue;
                                if (instruction.opA != this_intrinsic.Arity && instruction.opA != ChunkText.CallArgsUnknown)
                                    ArgumentCountError(this_intrinsic.Name, this_intrinsic.Arity, instruction.opA);
                                Unit result;
                                if (parallelVM && this_intrinsic.LocksTarget && this_intrinsic.Arity > 0)
                                {
                                    HeapUnit target = stack.Peek(0).heapUnitValue; // argument 0, as GetTable(0) reads it
                                    lock (target)
                                        result = this_intrinsic.Function(this);
                                }
                                else
                                    result = this_intrinsic.Function(this);
                                stack.top -= this_intrinsic.Arity;
                                stack.Push(result);
                            }
                            else if (this_type == UnitType.ExternalFunction)
                            {
                                ExternalFunctionUnit this_external_function = (ExternalFunctionUnit)this_callable.heapUnitValue;
                                object[] arguments = [this_external_function.Arity];

                                for (int i = this_external_function.Arity - 1; i >= 0; i--){
                                    object arg = Unit.ToObject(stack.Pop());
                                    arguments[i] = arg;
                                }

                                Unit result = Unit.FromObject(this_external_function.Function.Invoke(null, arguments));
                                stack.Push(result);
                            }
                            else
                            {
                                Error("Trying to call " + this_callable.UnitType);
                            }
                            break;
                        }
                    case OpCode.PUSH_STASH:
                        IP++;
                        stack.PushStash();
                        break;
                    case OpCode.POP_STASH:
                        IP++;
                        stack.PopStash();
                        break;
                    case OpCode.EXIT:
                        if (stack.top > 0)
                            return new ResultUnit(stack.Pop());
                        return new ResultUnit(new Unit(UnitType.Void));
                    default:
                        Error("Unkown OpCode: " + instruction.opCode);
                        return new ResultUnit("Unkown OpCode");
                }
            }
        }

        public int StackCount()
        {
            return stack.top;
        }

        public int GlobalsCount()
        {
            int value;
            lock (globals) // I think it is not needed
                value = globals.Count;
            return value;
        }

        public int VariablesCount()
        {
            return variables.Count;
        }

        public int VariablesCapacity()
        {
            return variables.Capacity;
        }

        public int UpValuesCount()
        {
            int value;
            // lock(upValues)
            value = upValues.Count;
            return value;
        }

        public int UpValueCapacity()
        {
            int value;
            // lock(upValues)
            value = upValues.Capacity;
            return value;
        }
    }
}
