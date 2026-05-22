using System;

using lightningExceptions;
using lightningTools;
using lightningVM;

namespace lightningUnit
{
    public class WrapperUnit<T> : HeapUnit
    {
        public object content;
        public TableUnit ExtensionTable { get; private set; }
        public override UnitType UnitType
        {
            get
            {
                return UnitType.Wrapper;
            }
        }
        public WrapperUnit(object p_content, TableUnit p_ExtentionTable = null)
        {
            content = p_content;
            ExtensionTable = p_ExtentionTable;
        }

        // Cascade: user ExtensionTable first, then shared class method table.
        public override Unit Get(Unit p_key)
        {
            Unit found;
            if (ExtensionTable != null && ExtensionTable.Map.TryGetValue(p_key, out found))
                return found;
            if (classMethodTable.Map.TryGetValue(p_key, out found))
                return found;
            Logger.LogLine("WrapperUnit key not found: " + p_key, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }

        public override OptionUnit GetOption(Unit p_key)
        {
            Unit found;
            if (ExtensionTable != null && ExtensionTable.Map.TryGetValue(p_key, out found))
                return new OptionUnit(found);
            if (classMethodTable.Map.TryGetValue(p_key, out found))
                return new OptionUnit(found);
            return OptionUnit.Empty;
        }

        public override string ToString()
        {
            return content.ToString();
        }

        // Identity equality and hash inherited from HeapUnit base.

        public T Unwrap()
        {
            if (this.content.GetType() == typeof(T))
            {
                return (T)content;
            }
            else
            {
                Logger.LogLine("Unwrap<" + typeof(T) + ">() type Error!", Defaults.Config.VMLogFile);
                throw Exceptions.wrong_type;
            }
        }

        public override void SetExtensionTable(TableUnit p_ExtensionTable)
        {
            ExtensionTable = p_ExtensionTable;
        }

        public override void UnsetExtensionTable()
        {
            ExtensionTable = null;
        }

        public override TableUnit GetExtensionTable()
        {
            return ExtensionTable;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        /////////////////////////////////////////////////////////////////////////////////////////////////// Wrapper
        private static TableUnit classMethodTable = new TableUnit();
        static WrapperUnit()
        {
            initClassMethodTable();
        }
        private static void initClassMethodTable()
        {
            //////////////////////////////////////////////////////
            // Convert.ToDouble handles most numeric types; for non-IConvertible (e.g. Int128) use dynamic.
            Unit WrapperToNumber(VM vm)
            {
                object c = ((WrapperUnit<T>)vm.GetUnit(0).heapUnitValue).content;
                if (c is IConvertible)
                    return new Unit((Float)Convert.ToDouble(c));
                return new Unit((Float)(double)(dynamic)c);
            }
            classMethodTable.Set("to_number",  new IntrinsicUnit("wrapper_to_number",  WrapperToNumber,  1));
            classMethodTable.Set("to_float",   new IntrinsicUnit("wrapper_to_float",   WrapperToNumber,  1));

            //////////////////////////////////////////////////////
            Unit WrapperToInteger(VM vm)
            {
                object c = ((WrapperUnit<T>)vm.GetUnit(0).heapUnitValue).content;
                // IConvertible covers most numeric types; for others (e.g. Int128) try dynamic cast.
                if (c is IConvertible)
                    return new Unit((Integer)Convert.ToInt64(c));
                return new Unit((Integer)(long)(dynamic)c);
            }
            classMethodTable.Set("to_integer", new IntrinsicUnit("wrapper_to_integer", WrapperToInteger, 1));

            //////////////////////////////////////////////////////
            // Convert.ToBoolean: 0 → false, non-zero → true for numeric types.
            Unit WrapperToBool(VM vm)
            {
                object c = ((WrapperUnit<T>)vm.GetUnit(0).heapUnitValue).content;
                if (c is IConvertible)
                    return new Unit(Convert.ToBoolean(c));
                return new Unit((bool)(dynamic)c);
            }
            classMethodTable.Set("to_bool",    new IntrinsicUnit("wrapper_to_bool",    WrapperToBool,    1));

            //////////////////////////////////////////////////////
            // Convert.ToChar: valid for integral types and char.
            Unit WrapperToChar(VM vm)
            {
                object c = ((WrapperUnit<T>)vm.GetUnit(0).heapUnitValue).content;
                if (c is IConvertible)
                    return new Unit(Convert.ToChar(c));
                return new Unit((char)(dynamic)c);
            }
            classMethodTable.Set("to_char",    new IntrinsicUnit("wrapper_to_char",    WrapperToChar,    1));

            //////////////////////////////////////////////////////
            // unwrap: convert content back to a native Lightning type via Unit.FromObject.
            // Mirrors the C# UnWrap<T>() but without the type guard — Lightning callers have no T.
            // Known C# types become Option(primitive); unknown (e.g. Int128) stay Option(WrapperUnit).
            Unit WrapperUnwrap(VM vm)
            {
                WrapperUnit<T> w = (WrapperUnit<T>)vm.GetUnit(0).heapUnitValue;
                return Unit.FromObject(w.content);
            }
            classMethodTable.Set("unwrap", new IntrinsicUnit("wrapper_unwrap", WrapperUnwrap, 1));

            //////////////////////////////////////////////////////
            Unit WrapperToString(VM vm)
            {
                object c = ((WrapperUnit<T>)vm.GetUnit(0).heapUnitValue).content;
                return new Unit(c.ToString());
            }
            classMethodTable.Set("to_string",  new IntrinsicUnit("wrapper_to_string",  WrapperToString,  1));
        }
    }
}
