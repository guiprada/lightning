using System;

using lightningUnit;
using lightningVM;
namespace lightningPrelude
{
    public class LightningChar
    {
        public static TableUnit GetTableUnit()
        {
            TableUnit char_table = new TableUnit();

            //////////////////////////////////////////////////////

            Unit IsAlpha(VM p_vm)
            {
                // a Char ('a') or the first letter of a String ("abc")
                if (p_vm.GetUnit(0).UnitType == UnitType.Char)
                    return new Unit(Char.IsLetter(p_vm.GetChar(0)));
                string input_string = p_vm.GetString(0);
                if (1 <= input_string.Length)
                {
                    char head = input_string[0];
                    if (Char.IsLetter(head))
                    {
                        return new Unit(true);
                    }
                }
                return new Unit(false);
            }
            char_table.Set("is_alpha", new IntrinsicUnit("char_is_alpha", IsAlpha, 1));

            //////////////////////////////////////////////////////

            Unit IsDigit(VM p_vm)
            {
                // a Char ('a') or the first letter of a String ("abc")
                if (p_vm.GetUnit(0).UnitType == UnitType.Char)
                    return new Unit(Char.IsDigit(p_vm.GetChar(0)));
                string input_string = p_vm.GetString(0);
                if (1 <= input_string.Length)
                {
                    char head = input_string[0];
                    if (Char.IsDigit(head))
                    {
                        return new Unit(true);
                    }
                }
                return new Unit(false);
            }
            char_table.Set("is_digit", new IntrinsicUnit("char_is_digit", IsDigit, 1));

            return char_table;
        }
    }
}