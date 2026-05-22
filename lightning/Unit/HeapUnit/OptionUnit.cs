using System;

using lightningExceptions;
using lightningTools;
using lightningVM;

namespace lightningUnit
{
    public class OptionUnit : HeapUnit
    {
        public Unit Value { get; private set; }
        public bool HasValue {
            get
            {
                if (Value.UnitType == UnitType.Void)
                    return false;
                return true;
            }
        }
        public bool IsEmpty {
            get
            {
                if (Value.UnitType == UnitType.Void)
                    return true;
                return false;
            }
        }
        // Alias for IsOK - slot cont

        public override UnitType UnitType
        {
            get
            {
                return UnitType.Option;
            }
        }

        // Singleton empty option - zero allocation on any miss
        public static readonly OptionUnit Empty = new OptionUnit();

        private OptionUnit()
        {
            Value = new Unit(UnitType.Void);
        }

        public OptionUnit(Unit p_value)
        {
            if (p_value.UnitType == UnitType.Option)
                Value = ((OptionUnit)p_value.heapUnitValue).Value;
            else
                Value = p_value;
        }

        public override String ToString()
        {
            return "Option: " +  Value.ToString();
        }

        protected override bool ContentEquals(HeapUnit p_other)
        {
            OptionUnit other_option = (OptionUnit)p_other;
            if (!this.HasValue && !other_option.HasValue) return true;
            if (!this.HasValue || !other_option.HasValue) return false;
            return this.Value.Equals(other_option.Value);
        }

        public override int CompareTo(object p_compareTo)
        {
            Logger.LogLine("Trying to compare with OptionUnit!", Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }

        public override int GetHashCode()
        {
            if (HasValue)
                return Value.GetHashCode();
            else
                return Empty.GetHashCode();
        }

        public override Unit Get(Unit p_key) => methodTable.Get(p_key);

        public override OptionUnit GetOption(Unit p_key)
        {
            // Own methods (is_ok, unwrap, etc.) have priority
            Unit found;
            if (methodTable.Map.TryGetValue(p_key, out found))
                return new OptionUnit(found);
            // Empty option propagates silently - ? chain returns Empty
            if (!HasValue) return Empty;
            // Delegate to contained value for ? chain propagation
            if (Value.heapUnitValue is TypeUnit) return Empty;
            return Value.heapUnitValue.GetOption(p_key);
        }

        public Unit Unwrap()
        {
            if (Value.UnitType == UnitType.Void)
            {
                Logger.LogLine("Option is VOID!", Defaults.Config.VMLogFile);
                throw Exceptions.not_supported;
            }
            else
                return Value;
        }

        public Unit Expect(string p_msg)
        {
            if (Value.UnitType == UnitType.Void)
            {
                Logger.LogLine("Option is VOID! " + p_msg, Defaults.Config.VMLogFile);
                throw Exceptions.not_supported;
            }
            else
                return Value;
        }

        public static Unit Expect(Unit p_value, string p_msg)
        {
            if (p_value.UnitType == UnitType.Option)
            {
                return ((OptionUnit)p_value.heapUnitValue).Expect(p_msg);
            }
            return p_value;
        }

        public Unit Default(Unit p_default)
        {
            if (Value.UnitType == UnitType.Void)
                return p_default;
            else
                return Value;
        }

        public static Unit Default(Unit p_value, Unit p_default)
        {
            if (p_value.UnitType == UnitType.Option)
            {
                return ((OptionUnit)p_value.heapUnitValue).Default(p_default);
            }
            return p_value;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////////////////////////////// Table
        private static TableUnit methodTable = new TableUnit();
        public static TableUnit ClassMethodTable { get { return methodTable; } }
        static OptionUnit()
        {
            initMethodTable();
        }
        private static void initMethodTable()
        {
            {
                Unit HasValue (VM vm)
                {
                    OptionUnit this_option = vm.GetOptionUnit(0);

                    return new Unit(this_option.HasValue);
                }
                methodTable.Set("has_value", new IntrinsicUnit("option_has_value", HasValue, 1));

                //////////////////////////////////////////////////////
                Unit Empty (VM vm)
                {
                    OptionUnit this_option = vm.GetOptionUnit(0);

                    return new Unit(this_option.IsEmpty);
                }
                methodTable.Set("is_empty", new IntrinsicUnit("option_is_empty", Empty, 1));

                //////////////////////////////////////////////////////
                Unit UnWrapOption (VM vm)
                {
                    OptionUnit this_option = vm.GetOptionUnit(0);

                    return this_option.Unwrap();
                }
                methodTable.Set("unwrap", new IntrinsicUnit("option_unwrap", UnWrapOption, 1));

                //////////////////////////////////////////////////////
                Unit Expect (VM vm)
                {
                    OptionUnit this_option = vm.GetOptionUnit(0);
                    StringUnit expect_string = vm.GetStringUnit(1);

                    return this_option.Expect(expect_string.content);
                }
                methodTable.Set("expect", new IntrinsicUnit("option_expect", Expect, 2));

                //////////////////////////////////////////////////////
                Unit Default (VM vm)
                {
                    OptionUnit this_option = vm.GetOptionUnit(0);
                    Unit default_unit = vm.GetUnit(1);

                    return this_option.Default(default_unit);
                }
                methodTable.Set("default", new IntrinsicUnit("option_default", Default, 2));

                //////////////////////////////////////////////////////
            }
        }
    }
}