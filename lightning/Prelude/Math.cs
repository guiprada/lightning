using System;

using lightningUnit;
using lightningVM;
namespace lightningPrelude
{
    public class LightningMath
    {
        // The math functions, by number: the intrinsics of the math table and
        // the wasm backend (whose modules call back into Apply and
        // ApplyInteger through an import, so a value is the same with the
        // wasm on or off) use this one list.
        public static readonly string[] FloatFunctions = {
            "sin", "cos", "tan", "sec", "cosec", "cotan", "asin", "acos", "atan",
            "sinh", "cosh", "tanh", "pow", "root", "sqroot", "exp", "log", "ln", "log10" };
        public static readonly string[] IntegerFunctions = { "mod", "idiv" };

        public static int Arity(string p_name)
        {
            return p_name == "pow" || p_name == "root" || p_name == "log" || p_name == "mod" || p_name == "idiv" ? 2 : 1;
        }

        // FloatFunctions[p_function] of p_a (and p_b, for the ones with two)
        public static Float Apply(int p_function, Float p_a, Float p_b)
        {
            switch (p_function)
            {
                case 0: return (Float)Math.Sin(p_a);
                case 1: return (Float)Math.Cos(p_a);
                case 2: return (Float)Math.Tan(p_a);
                case 3: return (Float)(1 / Math.Cos(p_a));
                case 4: return (Float)(1 / Math.Sin(p_a));
                case 5: return (Float)(1 / Math.Tan(p_a));
                case 6: return (Float)Math.Asin(p_a);
                case 7: return (Float)Math.Acos(p_a);
                case 8: return (Float)Math.Atan(p_a);
                case 9: return (Float)Math.Sinh(p_a);
                case 10: return (Float)Math.Cosh(p_a);
                case 11: return (Float)Math.Tanh(p_a);
                case 12: return (Float)Math.Pow(p_a, p_b);
                case 13: return (Float)Math.Pow(p_a, 1 / p_b);
                case 14: return (Float)Math.Sqrt(p_a);
                case 15: return (Float)Math.Exp(p_a);
                case 16: return (Float)Math.Log(p_a, p_b);
                case 17: return (Float)Math.Log(p_a, Math.E);
                case 18: return (Float)Math.Log(p_a, (Float)10);
                default: throw new ArgumentOutOfRangeException(nameof(p_function));
            }
        }

        // what the wasm backend asks for to_integer of a float that does not
        // fit an integer (NaN, infinities, huge values): the cast's answer
        // depends on the runtime (the browser's gives the smallest integer,
        // .NET on a PC saturates), so the host answers it as the VM would
        public const int ToIntegerFunction = 2;

        // IntegerFunctions[p_function] of p_a and p_b (ToIntegerFunction: p_a)
        public static Integer ApplyInteger(int p_function, Float p_a, Float p_b)
        {
            switch (p_function)
            {
                case 0: return (Integer)(p_a % p_b);
                case 1: return (Integer)(p_a / p_b);
                case ToIntegerFunction: return (Integer)p_a;
                default: throw new ArgumentOutOfRangeException(nameof(p_function));
            }
        }

        public static TableUnit GetTableUnit()
        {
            TableUnit math = new TableUnit();

            math.Set("pi", (Float)Math.PI);
            math.Set("e", (Float)Math.E);
#if DOUBLE
            math.Set("double", true);
#else
            math.Set("double", false);
#endif

            for (int i = 0; i < FloatFunctions.Length; i++)
            {
                int function = i;
                string name = FloatFunctions[i];
                Unit Intrinsic(VM p_vm)
                {
                    Float a = p_vm.GetNumber(0);
                    Float b = Arity(name) == 2 ? p_vm.GetNumber(1) : 0;
                    return new Unit(Apply(function, a, b));
                }
                math.Set(name, new IntrinsicUnit(name, Intrinsic, (Operand)Arity(name)));
            }
            for (int i = 0; i < IntegerFunctions.Length; i++)
            {
                int function = i;
                string name = IntegerFunctions[i];
                Unit Intrinsic(VM p_vm)
                {
                    Float a = p_vm.GetNumber(0);
                    Float b = p_vm.GetNumber(1);
                    return new Unit(ApplyInteger(function, a, b));
                }
                math.Set(name, new IntrinsicUnit(name, Intrinsic, 2));
            }

            return math;
        }
    }
}
