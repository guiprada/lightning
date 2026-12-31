using System;
using System.Collections.Generic;
using System.IO;

using lightningTools;
using lightningChunk;
using lightningVM;
using lightningCompiler;
using lightningAST;
using lightningUnit;
using lightningExceptions;

namespace lightningPrelude
{
    public class Prelude
    {
        // Where write and write_line print. Null means the console. A host such
        // as the browser playground sets it to capture what a program prints
        // (the .ast and .chunk dumps call Console.SetOut, so a host's own
        // SetOut does not survive them).
        public static System.IO.TextWriter OutputWriter = null;
        static System.IO.TextWriter Output => OutputWriter ?? Console.Out;

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        //////////////////////////////////////////////////////////////////////////////////////////////////// Prelude

        public static void AddLibraries(Library p_lib1, Library p_lib2)
        {
            foreach (IntrinsicUnit i in p_lib2.intrinsics)
            {
                p_lib1.intrinsics.Add(i);
            }
            foreach (KeyValuePair<string, TableUnit> entry in p_lib2.tables)
            {
                p_lib1.tables.Add(entry.Key, entry.Value);
            }
        }

        public static Library GetPrelude()
        {
            Dictionary<string, TableUnit> tables = new Dictionary<string, TableUnit>();
            tables.Add("string", StringUnit.ClassMethodTable);
            tables.Add("table", TableUnit.ClassMethodTable);

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            //////////////////////////////////////////////////////////////////////////////////////////////////// machine
            tables.Add("machine", Machine.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////////////////////////////// tuple
            tables.Add("tuple", Tuple.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////////////////////////////// nuple
            tables.Add("nuple", Nuple.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            ///////////////////////////////////////////////////////////////////////////////////////////////////// roslyn
            tables.Add("roslyn", Roslyn.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            /////////////////////////////////////////////////////////////////////////////////////////////////////// rand
            tables.Add("rand", Rand.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            /////////////////////////////////////////////////////////////////////////////////////////////////////// math
            tables.Add("math", LightningMath.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            /////////////////////////////////////////////////////////////////////////////////////////////////////// time
            tables.Add("time", Time.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            /////////////////////////////////////////////////////////////////////////////////////////////////////// char
            tables.Add("char", LightningChar.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            /////////////////////////////////////////////////////////////////////////////////////////////////////// file
            tables.Add("file", LightningFile.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            //////////////////////////////////////////////////////////////////////////////////////////////////////// ir
            tables.Add("ir", LightningIR.GetTableUnit());

            ////////////////////////////////////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////////////////// Global Intrinsics

            List<IntrinsicUnit> functions = new List<IntrinsicUnit>();

            //////////////////////////////////////////////////////
            Unit Eval(VM p_vm)
            {
                string eval_code = p_vm.GetString(0);
                string eval_name = "eval@" + lightningPath.ToLambdaName(p_vm.CurrentInstructionModule())+ p_vm.CurrentInstructionPositionData();

                Scanner scanner = new Scanner(eval_code, eval_name);
                List<Token> tokens = scanner.Tokens;
                if(scanner.HasScanned == false){
                    Logger.LogLine("Scanning Error on eval: " + eval_name, Defaults.Config.VMLogFile);
                    throw Exceptions.Detailed(Exceptions.scanner_error, "eval " + eval_name, scanner.Errors);
                }

                Parser parser = new Parser(tokens, eval_name);

                Node program = parser.ParsedTree;
                if(parser.HasParsed == false){
                        Logger.LogLine("Parsing Error on eval: " + eval_name, Defaults.Config.VMLogFile);
                        throw Exceptions.Detailed(Exceptions.parser_error, "eval " + eval_name, parser.Errors);
                }

                Compiler chunker = new Compiler(program, eval_name, p_vm.Prelude);
                Chunk chunk = chunker.Chunk;
                if (chunker.HasChunked == false){
                    Logger.LogLine("Code Generation Error on eval: " + eval_name, Defaults.Config.VMLogFile);
                    throw Exceptions.Detailed(Exceptions.compiler_error, "eval " + eval_name, chunker.Errors);
                }
                else
                {
                    VM imported_vm = new VM(chunk);
                    ResultUnit result = imported_vm.ProtectedRun();
                    if (result.HasValue)
                    {
                        if (result.Value.UnitType == UnitType.Table || result.Value.UnitType == UnitType.Function)
                            MakeModule(result.Value, eval_name, p_vm, imported_vm);
                        return result.Value;
                    }
                }
                Logger.LogLine("Code Execution was not OK :| on eval: " + eval_name, Defaults.Config.VMLogFile);
                throw Exceptions.code_execution_error;
            }
            functions.Add(new IntrinsicUnit("eval", Eval, 1));

            ////////////////////////////////////////////////////
            Unit Require(VM p_vm)
            {
                string path = p_vm.GetString(0);
                string name = lightningPath.ModuleName(path);
                foreach (ModuleUnit v in p_vm.modules)// skip already imported modules
                {
                    if (v.Name == name)
                        return new Unit(v);
                }

                if (ChunkFile.IsCompiledFile(path))
                    return RunModule(LoadCompiledModule(path, name, p_vm.Prelude), name, p_vm);

                string module_code;
                using (var sr = new StreamReader(path))
                {
                    module_code = sr.ReadToEnd();
                }

                // a module written in the IR (.ltna), for instance by the
                // compiler written in Celeste
                if (ChunkText.LooksLikeIR(module_code))
                {
                    Chunk ir_chunk;
                    try
                    {
                        ir_chunk = ChunkText.Read(module_code, p_vm.Prelude);
                    }
                    catch (FormatException e)
                    {
                        throw Exceptions.Detailed(Exceptions.parser_error, "module " + name, new List<string> { e.Message });
                    }
                    if (ir_chunk.ModuleName != name)
                        throw Exceptions.Detailed(Exceptions.io_error, "module " + name, new List<string> {
                            "IR says module " + ir_chunk.ModuleName + " but it is required as " + name });
                    return RunModule(ir_chunk, name, p_vm);
                }

                if (module_code == null)
                {
                    Logger.LogLine("Failed to read module: " + name, Defaults.Config.VMLogFile);
                    throw Exceptions.io_error;
                }
                else
                {
                    Scanner scanner = new Scanner(module_code, name);
                    List<Token> tokens = scanner.Tokens;
                    if(scanner.HasScanned == false){
                        Logger.LogLine("Scanning Error on module: " + name, Defaults.Config.VMLogFile);
                        throw Exceptions.Detailed(Exceptions.scanner_error, "module " + name, scanner.Errors);
                    }

                    Parser parser = new Parser(tokens, name);
                    Node program = parser.ParsedTree;
                    if(parser.HasParsed == false){
                        Logger.LogLine("Parsing Error on module: " + name, Defaults.Config.VMLogFile);
                        throw Exceptions.Detailed(Exceptions.parser_error, "module " + name, parser.Errors);
                    }

                    Compiler chunker = new Compiler(program, name, p_vm.Prelude);
                    Chunk chunk = chunker.Chunk;
                    if (chunker.HasChunked == false){
                        Logger.LogLine("Code Generation Error on module: " + name, Defaults.Config.VMLogFile);
                        throw Exceptions.Detailed(Exceptions.compiler_error, "module " + name, chunker.Errors);
                    }
                    else
                        return RunModule(chunk, name, p_vm);
                }
            }
            functions.Add(new IntrinsicUnit("require", Require, 1));

            Unit Try(VM p_vm)
            {
                Unit this_callable = p_vm.GetUnit(0);
                Unit this_arguments_unit = p_vm.GetUnit(1);

                if (Unit.IsCallable(this_callable))
                {
                    List<Unit> this_arguments = null;
                    // NOTE: a single non-Table argument is not supported here - there is no way to
                    // distinguish "one argument that is a Table" from "a Table of arguments".
                    if (this_arguments_unit.UnitType == UnitType.Table)
                        this_arguments = ((TableUnit)this_arguments_unit.heapUnitValue).Elements;
                    
                    VM try_vm = p_vm.GetVM();
                    try
                    {
                        Unit result = try_vm.CallFunction(this_callable, this_arguments);
                        p_vm.RecycleVM(try_vm);
                        return new Unit(new ResultUnit(result));
                    }
                    catch(Exception e)
                    {
                        Logger.LogLine("------------------- (Try log) " + p_vm.CurrentInstructionPositionDataString(), Defaults.Config.TryLogFile);
                        Logger.LogLine(e.ToString() + "\n---", Defaults.Config.TryLogFile);
                        p_vm.RecycleVM(try_vm);
                        return new Unit(new ResultUnit(e));
                    }
                }

                return new Unit(new ResultUnit("Trying to call a: " + this_callable.UnitType));
            }
            functions.Add(new IntrinsicUnit("try", Try, 2));

            //////////////////////////////////////////////////////
            Unit WriteLine(VM p_vm)
            {
                try
                {
                    Output.WriteLine(p_vm.GetUnit(0).ToString());
                    return new Unit(new ResultUnit());
                }
                catch (Exception e)
                {
                    return new Unit(new ResultUnit(e));
                }
            }
            functions.Add(new IntrinsicUnit("write_line", WriteLine, 1));

            //////////////////////////////////////////////////////
            Unit Write(VM p_vm)
            {
                Output.Write(p_vm.GetUnit(0).ToString());
                return new Unit(true);
            }
            functions.Add(new IntrinsicUnit("write", Write, 1));

            //////////////////////////////////////////////////////
            Unit WriteLineRaw(VM p_vm)
            {
                Output.WriteLine(System.Text.RegularExpressions.Regex.Escape(p_vm.GetUnit(0).ToString()));
                return new Unit(true);
            }
            functions.Add(new IntrinsicUnit("write_line_raw", WriteLineRaw, 1));

            //////////////////////////////////////////////////////
            Unit WriteRaw(VM p_vm)
            {
                Output.Write(System.Text.RegularExpressions.Regex.Escape(p_vm.GetUnit(0).ToString()));
                return new Unit(true);
            }
            functions.Add(new IntrinsicUnit("write_raw", WriteRaw, 1));

            //////////////////////////////////////////////////////
            Unit Readln(VM p_vm)
            {
                string read = Console.ReadLine();
                return new Unit(read);
            }
            functions.Add(new IntrinsicUnit("read_line", Readln, 0));

            //////////////////////////////////////////////////////
            Unit readNumber(VM p_vm)
            {
                string read = Console.ReadLine();
                if (Float.TryParse(read, out Float n))
                    return new Unit(new OptionUnit(new Unit(n)));
                else
                    return new Unit(OptionUnit.Empty);
            }
            functions.Add(new IntrinsicUnit("read_number", readNumber, 0));

            //////////////////////////////////////////////////////
            Unit Read(VM p_vm)
            {
                int read = Console.Read();
                if (read > 0)
                {
                    char next = Convert.ToChar(read);
                    return new Unit(new OptionUnit(new Unit(Char.ToString(next))));
                }
                else
                    return new Unit(OptionUnit.Empty);
            }
            functions.Add(new IntrinsicUnit("read", Read, 0));

            //////////////////////////////////////////////////////
            Unit Type(VM p_vm)
            {
                UnitType this_type = p_vm.GetUnit(0).UnitType;
                return new Unit(this_type.ToString());
            }
            functions.Add(new IntrinsicUnit("type", Type, 1));

            //////////////////////////////////////////////////////
            Unit ToInteger(VM p_vm)
            {
                Float this_float = p_vm.GetFloat(0);
                return new Unit((Integer)this_float);
            }
            functions.Add(new IntrinsicUnit("to_integer", ToInteger, 1));

            //////////////////////////////////////////////////////
            Unit ToFloat(VM p_vm)
            {
                Integer this_integer = p_vm.GetInteger(0);
                return new Unit((Float)this_integer);
            }
            functions.Add(new IntrinsicUnit("to_float", ToFloat, 1));

            //////////////////////////////////////////////////////
            Unit ToString(VM p_vm)
            {
                string this_string = p_vm.GetUnit(0).ToString();
                return new Unit(this_string);
            }
            functions.Add(new IntrinsicUnit("to_string", ToString, 1));

            //////////////////////////////////////////////////////
            Unit IsNumber(VM p_vm)
            {
                Unit this_unit = p_vm.GetUnit(0);
                return new Unit(Unit.IsNumeric(this_unit));
            }
            functions.Add(new IntrinsicUnit("is_number", IsNumber, 1));

            //////////////////////////////////////////////////////
            // Coercive numeric comparison: Integer vs Integer is exact;
            // Integer vs Float or Float vs Float compares as Double.
            // Use wrapper:to_integer() or wrapper:to_float() before calling this for wrapped types.
            Unit NumberEquals(VM p_vm)
            {
                Unit lhs = p_vm.GetUnit(0);
                Unit rhs = p_vm.GetUnit(1);
                UnitType lhs_type = lhs.UnitType;
                UnitType rhs_type = rhs.UnitType;
                if (!Unit.IsNumeric(lhs) || !Unit.IsNumeric(rhs))
                {
                    Logger.LogLine("number_equals: both arguments must be Integer or Float.", Defaults.Config.VMLogFile);
                    throw Exceptions.can_not_compare;
                }
                if (lhs_type == UnitType.Integer && rhs_type == UnitType.Integer)
                    return new Unit(lhs.integerValue == rhs.integerValue);
                double lhs_double = (lhs_type == UnitType.Float) ? (double)lhs.floatValue : (double)lhs.integerValue;
                double rhs_double = (rhs_type == UnitType.Float) ? (double)rhs.floatValue : (double)rhs.integerValue;
                return new Unit(lhs_double == rhs_double);
            }
            functions.Add(new IntrinsicUnit("number_equals", NumberEquals, 2));

            //////////////////////////////////////////////////////
            Unit TableNew(VM p_vm)
            {
                TableUnit new_table = new TableUnit();

                return new Unit(new_table);
            }
            functions.Add(new IntrinsicUnit("Table", TableNew, 0));

            //////////////////////////////////////////////////////
            Unit ListNew(VM p_vm)
            {
                // size parameter ignored - lazy model allocates Elements on first Set()
                return new Unit(new TableUnit());
            }
            functions.Add(new IntrinsicUnit("List", ListNew, 0));

            //////////////////////////////////////////////////////
            Unit ListInitNew(VM p_vm)
            {
                Integer size = p_vm.GetInteger(0);
                Unit default_value = p_vm.GetUnit(1);
                TableUnit new_list = new TableUnit();
                for(int i = 0; i < size; i++)
                    new_list.Set(new Unit((Integer)i), default_value);

                return new Unit(new_list);
            }
            functions.Add(new IntrinsicUnit("ListInit", ListInitNew, 2));

            //////////////////////////////////////////////////////
            Unit Tasks(VM p_vm)
            {

                Integer n_tasks = p_vm.GetInteger(0);
                Unit func = p_vm.GetUnit(1);
                Unit arguments = p_vm.GetUnit(2);

                VM[] vms = new VM[n_tasks];
                for (int i = 0; i < (int)n_tasks; i++)
                {
                    vms[i] = p_vm.GetParallelVM();
                }

                // One Result per task, in order: Ok(return value) or the error.
                // It used to return true even when every task had failed.
                ResultUnit[] results = new ResultUnit[n_tasks];
                System.Threading.Tasks.Parallel.For(0, n_tasks, (index) =>
                {
                    List<Unit> args = new List<Unit>();
                    args.Add(arguments);
                    try
                    {
                        results[index] = new ResultUnit(vms[index].CallFunction(func, args));
                    }
                    catch (Exception e)
                    {
                        Logger.LogLine("Task " + index + " failed:\n" + e.ToString(), Defaults.Config.VMLogFile);
                        results[index] = new ResultUnit(e);
                    }
                });
                for (int i = 0; i<n_tasks; i++)
                {
                    p_vm.RecycleVM(vms[i]);
                }
                TableUnit result_table = new TableUnit();
                foreach (ResultUnit r in results)
                    result_table.Push(new Unit(r));
                return new Unit(result_table);
            }

            functions.Add(new IntrinsicUnit("tasks", Tasks, 3));

            //////////////////////////////////////////////////////
            Unit GetOS(VM p_vm)
            {
                return new Unit(Environment.OSVersion.VersionString);
            }
            functions.Add(new IntrinsicUnit("get_os", GetOS, 0));

            //////////////////////////////////////////////////////
            Unit NewLine(VM p_vm)
            {
                return new Unit(Environment.NewLine);
            }
            functions.Add(new IntrinsicUnit("new_line", NewLine, 0));

            //////////////////////////////////////////////////////
            Unit NewOption (VM vm)
            {
                Unit value = vm.GetUnit(0);
                return new Unit(new OptionUnit(value));
            }
            functions.Add(new IntrinsicUnit("OptionNew", NewOption, 1));

            //////////////////////////////////////////////////////
            Unit NewEmptyOption (VM vm)
            {
                return new Unit(OptionUnit.Empty);
            }
            functions.Add(new IntrinsicUnit("OptionEmpty", NewEmptyOption, 0));

            //////////////////////////////////////////////////////
            Unit NewResultValue (VM vm)
            {
                Unit value = vm.GetUnit(0);
                return new Unit(new ResultUnit(value));
            }
            functions.Add(new IntrinsicUnit("ResultValue", NewResultValue, 1));

            //////////////////////////////////////////////////////
            Unit NewEmptyResult (VM vm)
            {
                return new Unit(new ResultUnit());
            }
            functions.Add(new IntrinsicUnit("ResultEmpty", NewEmptyResult, 0));

            //////////////////////////////////////////////////////
            Unit NewErrorResult (VM vm)
            {
                string error_string = vm.GetString(0);
                return new Unit(new ResultUnit(error_string));
            }
            functions.Add(new IntrinsicUnit("ResultError", NewErrorResult, 1));

            //////////////////////////////////////////////////////
            Library prelude = new Library(functions, tables);

            return prelude;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        ///////////////////////////////////////////////////////////////////////////////////////////////// Relocation

        struct RelocationInfo
        {
            public VM importingVM;
            public VM importedVM;
            public Dictionary<Operand, Operand> relocatedGlobals;
            public List<Operand> toBeRelocatedGlobals;
            public Dictionary<Operand, Operand> relocatedData;
            public List<Operand> toBeRelocatedData;
            public List<int> relocatedTables;
            public Dictionary<Operand, Operand> relocatedModules;
            public ModuleUnit module;
            public Operand moduleIndex;
            // A function reached by more than one path (a table and a global,
            // recursion) is relocated once: a second pass would remap its
            // module indexes again.
            public HashSet<FunctionUnit> relocatedFunctions;
            // Functions of submodules that ImportModule already pointed at
            // their module's new index; their LOAD_IMPORTED_* are not
            // remapped again (the new index could collide with an old one).
            public HashSet<FunctionUnit> pointedFunctions;
            public RelocationInfo(
                VM p_importingVM,
                VM p_importedVM,
                Dictionary<Operand, Operand> p_relocatedGlobals,
                List<Operand> p_toBeRelocatedGlobals,
                Dictionary<Operand, Operand> p_relocatedData,
                List<Operand> p_toBeRelocatedData,
                List<int> p_relocatedTables,
                Dictionary<Operand, Operand> p_relocatedModules,
                ModuleUnit p_module,
                Operand p_moduleIndex)
            {
                importingVM = p_importingVM;
                importedVM = p_importedVM;
                relocatedGlobals = p_relocatedGlobals;
                toBeRelocatedGlobals = p_toBeRelocatedGlobals;
                relocatedData = p_relocatedData;
                toBeRelocatedData = p_toBeRelocatedData;
                relocatedTables = p_relocatedTables;
                relocatedModules = p_relocatedModules;
                module = p_module;
                moduleIndex = p_moduleIndex;
                relocatedFunctions = new HashSet<FunctionUnit>(ReferenceEqualityComparer.Instance);
                pointedFunctions = new HashSet<FunctionUnit>(ReferenceEqualityComparer.Instance);
            }
        }

        static Unit RunModule(Chunk chunk, string name, VM importing_vm)
        {
            VM imported_vm = new VM(chunk);
            ResultUnit result = imported_vm.ProtectedRun();
            if (result.HasValue)
            {
                MakeModule(result.Value, name, importing_vm, imported_vm);
                return result.Value;
            }
            Logger.LogLine("Code execution was not OK :| on module: " + name, Defaults.Config.VMLogFile);
            throw Exceptions.code_execution_error;
        }

        // A module compiled to .ltnc. Its functions carry the module name they
        // were compiled under, and relocation matches on that name, so the file
        // must be required by the same name (the path without its extension).
        static Chunk LoadCompiledModule(string path, string name, Library prelude)
        {
            Chunk chunk;
            try
            {
                chunk = ChunkFile.Load(path, prelude);
            }
            catch (InvalidDataException e)
            {
                Logger.LogLine("Could not load compiled module: " + name + ": " + e.Message, Defaults.Config.VMLogFile);
                throw Exceptions.Detailed(Exceptions.io_error, "module " + name, new List<string> { e.Message });
            }
            if (chunk.ModuleName != name)
                throw Exceptions.Detailed(Exceptions.io_error, "module " + name, new List<string> {
                    "compiled as module " + chunk.ModuleName + " but required as " + name });
            return chunk;
        }

        internal static ModuleUnit MakeModule(Unit this_value, string name, VM importing_vm, VM imported_vm)
        {
            Dictionary<Operand, Operand> relocated_modules = new Dictionary<Operand, Operand>();
            HashSet<FunctionUnit> pointed = new HashSet<FunctionUnit>(ReferenceEqualityComparer.Instance);
            foreach (ModuleUnit m in imported_vm.modules)
            {
                Operand old_module_index = m.ImportIndex;
                Operand copied_module_index;
                // Match by instance, not by name: the same file loaded again
                // in another VM is another module, whose globals were
                // relocated in another order; sharing the index would make its
                // functions read the first copy's globals.
                int existing = importing_vm.modules.FindIndex(x => ReferenceEquals(x, m));
                if (existing < 0)
                {
                    copied_module_index = importing_vm.AddModule(m);
                }
                else
                    copied_module_index = (Operand)existing;

                m.ImportIndex = copied_module_index;// ready for next import
                relocated_modules.Add(old_module_index, copied_module_index);
                ImportModule(m, (Operand)copied_module_index, pointed, importing_vm, imported_vm);
            }

            ModuleUnit module = new ModuleUnit(name, null, null, null);
            Operand module_index = importing_vm.AddModule(module);
            module.ImportIndex = module_index;
            RelocationInfo relocationInfo = new RelocationInfo(
                importing_vm,
                imported_vm,
                new Dictionary<Operand, Operand>(),
                new List<Operand>(),
                new Dictionary<Operand, Operand>(),
                new List<Operand>(),
                new List<int>(),
                relocated_modules,
                module,
                (Operand)module_index);
            relocationInfo.pointedFunctions = pointed;

            if (this_value.UnitType == UnitType.Function)
                RelocateFunction((FunctionUnit)this_value.heapUnitValue, relocationInfo);
            else if (this_value.UnitType == UnitType.Closure)
                RelocateClosure((ClosureUnit)this_value.heapUnitValue, relocationInfo);
            else if (this_value.UnitType == UnitType.Table)
                FindFunction((TableUnit)this_value.heapUnitValue, relocationInfo);

            return module;
        }

        static void FindFunction(TableUnit table, RelocationInfo relocationInfo)
        {
            if (!relocationInfo.relocatedTables.Contains(table.GetHashCode()))
            {
                relocationInfo.relocatedTables.Add(table.GetHashCode());
                foreach (KeyValuePair<Unit, Unit> entry in table.GetEnumerableMap())
                {
                    if (entry.Value.UnitType == UnitType.Function)
                        RelocateFunction((FunctionUnit)entry.Value.heapUnitValue, relocationInfo);
                    else if (entry.Value.UnitType == UnitType.Closure)
                        RelocateClosure((ClosureUnit)entry.Value.heapUnitValue, relocationInfo);
                    else if (entry.Value.UnitType == UnitType.Table)
                        FindFunction((TableUnit)entry.Value.heapUnitValue, relocationInfo);

                    relocationInfo.module.Set(entry.Key, entry.Value);
                }
            }
        }

        static void RelocateClosure(ClosureUnit closure, RelocationInfo relocationInfo)
        {
            foreach (UpValueUnit v in closure.UpValues)
            {
                if (v.UpValue.UnitType == UnitType.Closure)
                {
                    RelocateClosure((ClosureUnit)v.UpValue.heapUnitValue, relocationInfo);
                }
                else if (v.UpValue.UnitType == UnitType.Function)
                {
                    RelocateFunction((FunctionUnit)v.UpValue.heapUnitValue, relocationInfo);
                }
            }

            RelocateFunction(closure.Function, relocationInfo);
        }

        static void RelocateFunction(FunctionUnit function, RelocationInfo relocationInfo)
        {
            if (!relocationInfo.relocatedFunctions.Add(function))
                return;
            List<TableUnit> relocation_stack = new List<TableUnit>();
            // Functions held in the module's globals that this function calls
            // (helpers, recursion): they read the module's data too, so they
            // are relocated as well. Relocating a function twice changes
            // nothing (see relocatedFunctions).
            List<Unit> function_stack = new List<Unit>();
            RelocateChunk(function, relocationInfo);

            for (Operand i = 0; i < relocationInfo.toBeRelocatedGlobals.Count; i++)
            {
                Unit new_value = relocationInfo.importedVM.GetGlobal(relocationInfo.toBeRelocatedGlobals[i]);

                relocationInfo.module.Globals.Add(new_value);
                relocationInfo.relocatedGlobals.Add(
                    relocationInfo.toBeRelocatedGlobals[i],
                    (Operand)(relocationInfo.module.Globals.Count - 1));

                if (new_value.UnitType == UnitType.Table)
                    relocation_stack.Add((TableUnit)new_value.heapUnitValue);
                else if (new_value.UnitType == UnitType.Function || new_value.UnitType == UnitType.Closure)
                    function_stack.Add(new_value);
            }
            relocationInfo.toBeRelocatedGlobals.Clear();

            for (Operand i = 0; i < relocationInfo.toBeRelocatedData.Count; i++)
            {
                Unit new_value =
                    relocationInfo.importedVM.Data[relocationInfo.toBeRelocatedData[i]];

                relocationInfo.module.Data.Add(new_value);
                relocationInfo.relocatedData.Add(
                    relocationInfo.toBeRelocatedData[i],
                    (Operand)(relocationInfo.module.Data.Count - 1));

                if (new_value.UnitType == UnitType.Table)
                    relocation_stack.Add((TableUnit)new_value.heapUnitValue);
            }
            relocationInfo.toBeRelocatedData.Clear();

            foreach (TableUnit v in relocation_stack)
            {
                FindFunction(v, relocationInfo);
            }
            foreach (Unit v in function_stack)
            {
                if (v.UnitType == UnitType.Function)
                    RelocateFunction((FunctionUnit)v.heapUnitValue, relocationInfo);
                else
                    RelocateClosure((ClosureUnit)v.heapUnitValue, relocationInfo);
            }
        }

        static void RelocateChunk(FunctionUnit function, RelocationInfo relocationInfo)
        {
            for (Operand i = 0; i < function.Body.Count; i++)
            {
                Instruction next = function.Body[i];

                if (next.opCode == OpCode.LOAD_GLOBAL)
                {
                    if (next.opA >= relocationInfo.importedVM.Prelude.intrinsics.Count)// do not reimport intrinsics
                    {
                        if (relocationInfo.relocatedGlobals.ContainsKey(next.opA))
                        {
                            next.opCode = OpCode.LOAD_IMPORTED_GLOBAL;
                            next.opA = relocationInfo.relocatedGlobals[next.opA];
                            next.opB = relocationInfo.moduleIndex;
                        }
                        else if (relocationInfo.toBeRelocatedGlobals.Contains(next.opA))
                        {
                            next.opCode = OpCode.LOAD_IMPORTED_GLOBAL;
                            next.opA =
                                (Operand)(relocationInfo.toBeRelocatedGlobals.IndexOf(next.opA) +
                                relocationInfo.relocatedGlobals.Count);
                            next.opB = relocationInfo.moduleIndex;
                        }
                        else
                        {
                            Operand global_count =
                                (Operand)(relocationInfo.relocatedGlobals.Count +
                                relocationInfo.toBeRelocatedGlobals.Count);
                            relocationInfo.toBeRelocatedGlobals.Add(next.opA);
                            next.opCode = OpCode.LOAD_IMPORTED_GLOBAL;
                            next.opA = global_count;
                            next.opB = relocationInfo.moduleIndex;
                        }
                    }
                }
                else if (next.opCode == OpCode.ASSIGN_GLOBAL)
                {
                    if (next.opA >= relocationInfo.importedVM.Prelude.intrinsics.Count)// do not reimport intrinsics
                    {
                        next.opC = next.opB;
                        if (relocationInfo.relocatedGlobals.ContainsKey(next.opA))
                        {
                            next.opCode = OpCode.ASSIGN_IMPORTED_GLOBAL;
                            next.opA = relocationInfo.relocatedGlobals[next.opA];
                            next.opB = relocationInfo.moduleIndex;
                        }
                        else if (relocationInfo.toBeRelocatedGlobals.Contains(next.opA))
                        {
                            next.opCode = OpCode.ASSIGN_IMPORTED_GLOBAL;
                            next.opA =
                                (Operand)(relocationInfo.toBeRelocatedGlobals.IndexOf(next.opA) +
                                relocationInfo.relocatedGlobals.Count);
                            next.opB = relocationInfo.moduleIndex;
                        }
                        else
                        {
                            Operand global_count =
                                (Operand)(relocationInfo.relocatedGlobals.Count +
                                relocationInfo.toBeRelocatedGlobals.Count);
                            relocationInfo.toBeRelocatedGlobals.Add(next.opA);
                            next.opCode = OpCode.ASSIGN_IMPORTED_GLOBAL;
                            next.opA = global_count;
                            next.opB = relocationInfo.moduleIndex;
                        }
                    }
                }
                else if (next.opCode == OpCode.LOAD_DATA)
                {
                    if (relocationInfo.relocatedData.ContainsKey(next.opA))
                    {
                        next.opCode = OpCode.LOAD_IMPORTED_DATA;
                        next.opA = relocationInfo.relocatedData[next.opA];
                        next.opB = relocationInfo.moduleIndex;
                    }
                    else if (relocationInfo.toBeRelocatedData.Contains(next.opA))
                    {
                        next.opCode = OpCode.LOAD_IMPORTED_DATA;
                        next.opA =
                            (Operand)(relocationInfo.toBeRelocatedData.IndexOf(next.opA) +
                            relocationInfo.relocatedData.Count);
                        next.opB = relocationInfo.moduleIndex;
                    }
                    else
                    {
                        Operand global_count =
                            (Operand)(relocationInfo.relocatedData.Count +
                            relocationInfo.toBeRelocatedData.Count);
                        relocationInfo.toBeRelocatedData.Add(next.opA);
                        next.opCode = OpCode.LOAD_IMPORTED_DATA;
                        next.opA = global_count;
                        next.opB = relocationInfo.moduleIndex;
                    }
                }
                else if (next.opCode == OpCode.DECLARE_FUNCTION && relocationInfo.pointedFunctions.Contains(function))
                {
                    // already moved to the importing VM's data by ImportModule
                }
                else if (next.opCode == OpCode.DECLARE_FUNCTION)
                {
                    Unit this_value = relocationInfo.importedVM.Data[next.opC];
                    int data_idx = relocationInfo.importingVM.Data.FindIndex(
                        u => u.UnitType == this_value.UnitType && u.Equals(this_value));
                    if (data_idx >= 0)
                    {
                        next.opC = (Operand)data_idx;
                    }
                    else
                    {
                        next.opC = (Operand)relocationInfo.importingVM.Data.Count;
                        relocationInfo.importingVM.Data.Add(this_value);
                        // a local function declared inside a module function
                        // may be a plain function or a closure
                        FunctionUnit declared = this_value.UnitType == UnitType.Closure
                            ? ((ClosureUnit)this_value.heapUnitValue).Function
                            : (FunctionUnit)this_value.heapUnitValue;
                        RelocateChunk(declared, relocationInfo);
                    }
                }
                else if (next.opCode == OpCode.LOAD_IMPORTED_GLOBAL)
                {
                    if (relocationInfo.pointedFunctions.Contains(function))
                    {
                        // already points at the submodule's new index
                    }
                    else if (relocationInfo.relocatedModules.ContainsKey(next.opB))
                    {
                        next.opB = relocationInfo.relocatedModules[next.opB];
                    }
                    else
                    {
                        bool found = false;
                        foreach (ModuleUnit v in relocationInfo.importingVM.modules)
                        {
                            if (function.Module == v.Name)
                            {
                                next.opB = v.ImportIndex;
                                found = true;
                                break;
                            }
                        }
                        if (found == false)
                            Console.WriteLine("Can not find LOAD_IMPORTED_GLOBAL index" + function.Module);
                    }
                }
                else if (next.opCode == OpCode.ASSIGN_IMPORTED_GLOBAL)
                {
                    if (relocationInfo.pointedFunctions.Contains(function))
                    {
                        // already points at the submodule's new index
                    }
                    else if (relocationInfo.relocatedModules.ContainsKey(next.opB))
                    {
                        next.opB = relocationInfo.relocatedModules[next.opB];
                    }
                    else
                    {
                        bool found = false;
                        foreach (ModuleUnit v in relocationInfo.importingVM.modules)
                        {
                            if (function.Module == v.Name)
                            {
                                next.opB = v.ImportIndex;
                                found = true;
                                break;
                            }
                        }
                        if (found == false)
                            Console.WriteLine("Can not find ASSIGN_IMPORTED_GLOBAL index" + function.Module);
                    }
                }
                else if (next.opCode == OpCode.LOAD_IMPORTED_DATA)
                {
                    if (relocationInfo.pointedFunctions.Contains(function))
                    {
                        // already points at the submodule's new index
                    }
                    else if (relocationInfo.relocatedModules.ContainsKey(next.opB))
                    {
                        next.opB = relocationInfo.relocatedModules[next.opB];
                    }
                    else
                    {
                        bool found = false;
                        foreach (ModuleUnit v in relocationInfo.importingVM.modules)
                        {
                            if (function.Module == v.Name)
                            {
                                next.opB = v.ImportIndex;
                                found = true;
                                break;
                            }
                        }
                        if (found == false)
                            Console.WriteLine("Can not find LOAD_IMPORTED_DATA index" + function.Module);
                    }
                }

                function.Body[i] = next;
                    function.InvalidateJit();
            }
        }
        // A module already imported by the module being imported now moves to
        // a new index in the importing VM: every function of it, the ones in
        // its table and the helpers in its globals, points to the new index.
        static void ImportModule(ModuleUnit module, Operand new_index, HashSet<FunctionUnit> pointed, VM importing_vm, VM imported_vm)
        {
            foreach (KeyValuePair<Unit, Unit> entry in module.Table)
                PointToModule(module, entry.Value, new_index, pointed, importing_vm, imported_vm);
            foreach (Unit global in module.Globals)
                PointToModule(module, global, new_index, pointed, importing_vm, imported_vm);
        }

        static void PointToModule(ModuleUnit module, Unit value, Operand new_index, HashSet<FunctionUnit> pointed, VM importing_vm, VM imported_vm)
        {
            FunctionUnit function;
            if (value.UnitType == UnitType.Function)
                function = (FunctionUnit)value.heapUnitValue;
            else if (value.UnitType == UnitType.Closure)
                function = ((ClosureUnit)value.heapUnitValue).Function;
            else
                return;
            // A module's table can also hold functions of the modules it
            // imported (FindFunction copies every table it walks); those
            // belong to their own module and are pointed when it is imported.
            if (function.Module != module.Name)
                return;
            if (!pointed.Add(function))
                return;
            for (Operand i = 0; i < function.Body.Count; i++)
            {
                Instruction next = function.Body[i];

                if ((next.opCode == OpCode.LOAD_IMPORTED_GLOBAL) ||
                    (next.opCode == OpCode.LOAD_IMPORTED_DATA) ||
                    (next.opCode == OpCode.ASSIGN_IMPORTED_GLOBAL))
                {
                    next.opB = new_index;
                    function.Body[i] = next;
                    function.InvalidateJit();
                }
                else if (next.opCode == OpCode.DECLARE_FUNCTION)
                {
                    // The function this one declares lives in the data of the
                    // VM it ran in; the code now runs in the importing VM.
                    Unit declared = imported_vm.Data[next.opC];
                    int data_idx = importing_vm.Data.FindIndex(u => u.UnitType == declared.UnitType && u.Equals(declared));
                    if (data_idx < 0)
                    {
                        data_idx = importing_vm.Data.Count;
                        importing_vm.Data.Add(declared);
                    }
                    next.opC = (Operand)data_idx;
                    function.Body[i] = next;
                    function.InvalidateJit();
                    PointToModule(module, declared, new_index, pointed, importing_vm, imported_vm);
                }
            }
        }
    }
}
