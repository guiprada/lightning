using System.Collections.Generic;

namespace lightningUnit
{
	public class ClosureUnit : HeapUnit
    {
        public FunctionUnit Function { get; private set; }
        public List<UpValueUnit> UpValues { get; private set; }
        public override UnitType UnitType
        {
            get
            {
                return UnitType.Closure;
            }
        }

        public ClosureUnit(FunctionUnit p_Function, List<UpValueUnit> p_UpValues)
        {
            Function = p_Function;
            UpValues = p_UpValues;
        }

        public override string ToString()
        {
            return new string("Closure of " + Function.ToString());
        }

        // Identity-based equality: two closures are the same only if they are the same instance.
        // Inherits HeapUnit.Equals (ReferenceEquals) and HeapUnit.GetHashCode (object identity hash).
    }
}