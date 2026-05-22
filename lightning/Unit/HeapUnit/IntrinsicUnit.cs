using System;

using lightningVM;

namespace lightningUnit
{
	public class IntrinsicUnit : HeapUnit
    {
        public string Name { get; private set; }
        public Func<VM, Unit> Function { get; private set; }
        public Operand Arity { get; private set; }

        public override UnitType UnitType
        {
            get
            {
                return UnitType.Intrinsic;
            }
        }

        public IntrinsicUnit(string p_Name, Func<VM, Unit> p_Function, Operand p_Arity)
        {
            Name = p_Name;
            Function = p_Function;
            Arity = p_Arity;
        }

        public override string ToString()
        {
            return new string("Intrinsic " + Name + "(" + Arity + ")");
        }

        protected override bool ContentEquals(HeapUnit p_other) =>
            Function == ((IntrinsicUnit)p_other).Function;

        public override int GetHashCode()
        {
            return Function.GetHashCode();
        }
    }
}