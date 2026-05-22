using System;

using lightningExceptions;
using lightningTools;
using lightningVM;

namespace lightningUnit
{
    public class ResultUnit : HeapUnit
    {
        public Unit Value { get; private set; }
        public Exception E { get; private set;}
        public bool HasValue { get; private set; }

        public override UnitType UnitType
        {
            get
            {
                return UnitType.Result;
            }
        }

        public ResultUnit(Exception p_e)
        {
            E = p_e;
            HasValue = false;
            Value = new Unit(UnitType.Void);
        }
        public ResultUnit(string p_error_string)
        {
            E = new Exception(p_error_string);
            HasValue = false;
            Value = new Unit(UnitType.Void);
        }
        public ResultUnit(Unit p_value)
        {
            if(p_value.UnitType == UnitType.Void)
            {
                E = null;
                HasValue = false;
                Value = new Unit(UnitType.Void);
            }
            else if (p_value.UnitType == UnitType.Option)
            {
                OptionUnit this_option = (OptionUnit)p_value.heapUnitValue;
                if (this_option.HasValue)
                {
                    E = null;
                    HasValue = true;
                    Value = p_value;
                }
                else
                {
                    E = null;
                    HasValue = false;
                    Value = new Unit(UnitType.Void);
                }
            }
            else
            {   
                E = null;
                HasValue = true;
                Value = p_value;
            }
        }
        public ResultUnit()
        {
            E = null;
            HasValue = false;
            Value = new Unit(UnitType.Void);
        }

        public override String ToString()
        {
            if (HasValue)
                return "Result OK: " + Value.ToString();
            else if (E != null)
                return "Result Error: " + E.ToString();
            else
                return "Result Empty";
        }

        protected override bool ContentEquals(HeapUnit p_other)
        {
            ResultUnit other_result = (ResultUnit)p_other;
            if (!this.HasValue && !other_result.HasValue)
                return (this.E == other_result.E);
            if (!this.HasValue || !other_result.HasValue)
                return false;
            return this.Value.Equals(other_result.Value);
        }

        public override int CompareTo(object p_compareTo)
        {
            Logger.LogLine("Trying to compare with ResultUnit!", Defaults.Config.VMLogFile);
            throw Exceptions.can_not_compare;
        }

        public override int GetHashCode()
        {
            if (HasValue)
                return Value.GetHashCode();
            else
                return E?.GetHashCode() ?? 0;
        }

        public override Unit Get(Unit p_key) => methodTable.Get(p_key);
        public override OptionUnit GetOption(Unit p_key) => methodTable.GetOption(p_key);

        public Unit UnWrap()
        {
            if (!HasValue)
            {
                Logger.LogLine("Trying to unwrap empty Result!", Defaults.Config.VMLogFile);
                if (E != null)
                    throw new AggregateException(Exceptions.not_supported, E);
                else
                    throw Exceptions.not_supported;
            }
            else
                return Value;
        }

        public string GetErrorString()
        {
            if (E != null)
                return E.ToString();
            return "";
        }

        public static Unit UnWrap(Unit p_value)
        {
            if (p_value.UnitType == UnitType.Result)
            {
                return ((ResultUnit)p_value.heapUnitValue).UnWrap();
            }
            return p_value;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////////////////////////////// Table
        private static TableUnit methodTable = new TableUnit();
        public static TableUnit ClassMethodTable { get { return methodTable; } }
        static ResultUnit()
        {
            initMethodTable();
        }
        private static void initMethodTable()
        {
            {
                Unit HasValue (VM vm)
                {
                    ResultUnit this_result = vm.GetResultUnit(0);

                    return new Unit(this_result.HasValue);
                }
                methodTable.Set("has_value", new IntrinsicUnit("result_has_value", HasValue, 1));

                //////////////////////////////////////////////////////
                Unit IsError (VM vm)
                {
                    ResultUnit this_result = vm.GetResultUnit(0);

                    return new Unit(this_result.E != null);
                }
                methodTable.Set("is_error", new IntrinsicUnit("result_is_error", IsError, 1));

                //////////////////////////////////////////////////////
                Unit Unwrap (VM vm)
                {
                    ResultUnit this_result = vm.GetResultUnit(0);

                    return this_result.UnWrap();
                }
                methodTable.Set("unwrap", new IntrinsicUnit("result_unwrap", Unwrap, 1));

                //////////////////////////////////////////////////////
                Unit GetError (VM vm)
                {
                    ResultUnit this_result = vm.GetResultUnit(0);

                    return new Unit(new StringUnit(this_result.GetErrorString()));
                }
                methodTable.Set("get_error", new IntrinsicUnit("result_get_error", GetError, 1));
            }
        }
    }
}