using lightningVM;

namespace lightningUnit
{
	public class UpValueUnit : HeapUnit
    {
        public Operand Address { get; private set; }
        public Operand Env { get; private set; }
        private bool isCaptured;
        public bool IsCaptured { get { return isCaptured; } }
        private lightningVM.Memory<Unit> variables;
        private Unit value;
        public override UnitType UnitType
        {
            get
            {
                return UnitType.UpValue;
            }
        }
        public Unit UpValue
        {
            get
            {
                if (isCaptured)
                    return value;
                else
                    return variables.GetAt(Address, Env);
            }
            set
            {
                if (isCaptured)
                    this.value = value;
                else
                    variables.SetAt(value, Address, Env);
            }
        }

        public UpValueUnit(Operand p_Address, Operand p_Env)
        {
            Address = p_Address;
            Env = p_Env;
            isCaptured = false;
            variables = null;
            value = new Unit(UnitType.Void);
        }

        public void Attach(lightningVM.Memory<Unit> p_variables)
        {
            variables = p_variables;
        }

        public void Capture()
        {
            if (isCaptured == false)
            {
                isCaptured = true;
                value = variables.GetAt(Address, Env);
            }
        }
        public override string ToString()
        {
            return new string("upvalue " + Address + " on env " + Env + " HeapUnit: " + UpValue.ToString());
        }

        public override bool ToBool()
        {
            return UpValue.ToBool();
        }

        // Identity-based equality: UpValues are VM internals and should not be user-compared.
        // Inherits HeapUnit.Equals (ReferenceEquals) and HeapUnit.GetHashCode (object identity hash).
    }
}