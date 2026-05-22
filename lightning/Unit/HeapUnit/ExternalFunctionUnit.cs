using lightningExceptions;
using lightningTools;

namespace lightningUnit
{
	public class ExternalFunctionUnit : HeapUnit
    {
        public string Name { get; private set; }
        public System.Reflection.MethodInfo Function { get; private set; }
        public Operand Arity { get; private set; }

        public override UnitType UnitType
        {
            get
            {
                return UnitType.ExternalFunction;
            }
        }

        public ExternalFunctionUnit(string p_Name, System.Reflection.MethodInfo p_Function, Operand p_Arity)
        {
            if (p_Function != null)
            {
                Name = p_Name;
                Function = p_Function;
                Arity = p_Arity;
            }
            else
            {
                Logger.LogLine("Cannot create ExternalFunctionUnit from null!", Defaults.Config.VMLogFile);
                throw Exceptions.can_not_create;
            }
        }

        public override string ToString()
        {
            return new string("ExternalFunctionUnit " + Name + "(" + Arity + ")");
        }

        protected override bool ContentEquals(HeapUnit p_other) =>
            Function == ((ExternalFunctionUnit)p_other).Function;

        public override int GetHashCode()
        {
            return Function.GetHashCode();
        }
    }
}