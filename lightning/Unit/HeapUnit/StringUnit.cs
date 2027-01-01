using System;
using System.Collections.Generic;

using lightningExceptions;
using lightningTools;
using lightningVM;
namespace lightningUnit
{
    public class StringUnit : HeapUnit
    {
        public string content;
        public override UnitType UnitType
        {
            get
            {
                return UnitType.String;
            }
        }
        public StringUnit(string p_value)
        {
            content = p_value;
        }
        public override string ToString()
        {
            return content;
        }

        protected override bool ContentEquals(HeapUnit p_other) =>
            content == ((StringUnit)p_other).content;

        public override Unit Get(Unit p_key) => methodTable.Get(p_key);
        public override OptionUnit GetOption(Unit p_key) => methodTable.GetOption(p_key);

        // The hash is kept with the text it was taken from, so a string that
        // changes its content (split does) still hashes its new text.
        string hashed_content;
        int hash;
        public override int GetHashCode()
        {
            string now = content;
            if (ReferenceEquals(now, System.Threading.Volatile.Read(ref hashed_content)))
                return hash;
            int fresh = now.GetHashCode();
            hash = fresh;
            System.Threading.Volatile.Write(ref hashed_content, now);
            return fresh;
        }

        public override void SetExtensionTable(TableUnit p_ExtensionTable)
        {
            methodTable.ExtensionTable = p_ExtensionTable;
        }

        public override void UnsetExtensionTable()
        {
            methodTable.ExtensionTable = null;
        }

        public override TableUnit GetExtensionTable()
        {
            return methodTable.ExtensionTable;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        ///////////////////////////////////////////////////////////////////////////////////////////////////// String
        private static TableUnit methodTable = new TableUnit();
        public static TableUnit ClassMethodTable { get { return methodTable; } }
        static StringUnit()
        {
            initSuperTable();
        }
        private static void initSuperTable()
        {
            //////////////////////////////////////////////////////
            Unit StringSlice(VM vm)
            {
                string input_string = vm.GetString(0);
                Float start = vm.GetNumber(1);
                Float end = vm.GetNumber(2);

                // slice(start, end): end is exclusive, so slice(0, length) is the
                // whole string. Out of range fails like an index out of a list
                // (it used to return true, and refused end == length).
                if (start >= 0 && start <= end && end <= input_string.Length)
                {
                    string result = input_string.Substring((int)start, (int)(end - start));
                    return new Unit(result);
                }
                Logger.LogLine("String slice out of range: " + start + ", " + end + " on length " + input_string.Length, Defaults.Config.VMLogFile);
                throw Exceptions.out_of_bounds;
            }
            methodTable.Set("slice", new IntrinsicUnit("string_slice", StringSlice, 3));

            //////////////////////////////////////////////////////

            Unit StringSplit(VM vm)
            {
                StringUnit val_input_string = vm.GetStringUnit(0);
                string input_string = val_input_string.ToString();
                Float start = vm.GetNumber(1);
                if (start >= 0 && start <= input_string.Length)
                {
                    Float end = input_string.Length;
                    string result = input_string.Substring((int)start, (int)(end - start));
                    val_input_string.content = input_string.Substring(0, (int)start);
                    return new Unit(result);
                }
                Logger.LogLine("String split out of range: " + start + " on length " + input_string.Length, Defaults.Config.VMLogFile);
                throw Exceptions.out_of_bounds;
            }
            methodTable.Set("split", new IntrinsicUnit("string_split", StringSplit, 2));

            //////////////////////////////////////////////////////

            Unit StringLength(VM vm)
            {
                StringUnit val_input_string = vm.GetStringUnit(0);
                return new Unit(val_input_string.content.Length);
            }
            methodTable.Set("length", new IntrinsicUnit("string_length", StringLength, 1));

            //////////////////////////////////////////////////////
            // "42":to_integer() and "1.5":to_float() read a number written the
            // way Celeste writes literals (digits, optional sign, '.' for the
            // fraction); anything else is "Could not convert!".
            Unit StringToInteger(VM vm)
            {
                string text = vm.GetStringUnit(0).content.Trim();
                Integer value;
                if (Integer.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out value))
                    return new Unit(value);
                throw Exceptions.can_not_convert;
            }
            methodTable.Set("to_integer", new IntrinsicUnit("string_to_integer", StringToInteger, 1));

            Unit StringToFloat(VM vm)
            {
                string text = vm.GetStringUnit(0).content.Trim();
                Float value;
                if (Float.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowExponent, System.Globalization.CultureInfo.InvariantCulture, out value))
                    return new Unit(value);
                throw Exceptions.can_not_convert;
            }
            methodTable.Set("to_float", new IntrinsicUnit("string_to_float", StringToFloat, 1));

            //////////////////////////////////////////////////////

            Unit StringCopy(VM vm)
            {
                Unit val_input_string = vm.GetUnit(0);
                if (val_input_string.UnitType == UnitType.String)
                    return new Unit(val_input_string.ToString());
                else
                {
                    Logger.LogLine("Trying to make a string copy of a non string!", Defaults.Config.VMLogFile);
                    throw Exceptions.not_supported;
                }
            }
            methodTable.Set("copy", new IntrinsicUnit("string_copy", StringCopy, 1));

            //////////////////////////////////////////////////////
            Unit ToList(VM vm)
            {
                string val_input_string = vm.GetString(0);
                TableUnit string_table = new TableUnit();
                foreach (char c in val_input_string.ToCharArray())
                    string_table.Push(new Unit(c));
                return new Unit(string_table);
            }
            methodTable.Set("to_list", new IntrinsicUnit("string_to_list", ToList, 1));

            //////////////////////////////////////////////////////
            Unit CharAt(VM vm)
            {
                string input_string = vm.GetString(0);
                Integer index = vm.GetInteger(1);
                return new Unit(input_string[(int)index]);
            }
            methodTable.Set("char_at", new IntrinsicUnit("string_char_at", CharAt, 2));

            //////////////////////////////////////////////////////
            Unit Contains(VM vm)
            {
                string input_string = vm.GetString(0);
                string contained_string = vm.GetString(1);

                return new Unit(input_string.Contains(contained_string));
            }
            methodTable.Set("contains", new IntrinsicUnit("string_contains", Contains, 2));

            //////////////////////////////////////////////////////
            Unit ContainsChar(VM vm)
            {
                string input_string = vm.GetString(0);
                char contained_char = vm.GetChar(1);

                return new Unit(input_string.Contains(contained_char));
            }
            methodTable.Set("contains_char", new IntrinsicUnit("string_contains_char", ContainsChar, 2));

            //////////////////////////////////////////////////////
            Unit Escape(VM vm)
            {
                string input_string = vm.GetString(0);
                return new Unit(System.Text.RegularExpressions.Regex.Escape(input_string));
            }
            methodTable.Set("escape", new IntrinsicUnit("string_escape", Escape, 1));

            //////////////////////////////////////////////////////
            Unit Unescape(VM vm)
            {
                string input_string = vm.GetString(0);
                return new Unit(System.Text.RegularExpressions.Regex.Unescape(input_string));
            }
            methodTable.Set("unescape", new IntrinsicUnit("string_unescape", Unescape, 1));

            //////////////////////////////////////////////////////
            // A new string in lower or upper case (accented letters too:
            // "ÇÃO" -> "ção"), the same on every machine.
            Unit ToLower(VM vm)
            {
                return new Unit(vm.GetString(0).ToLowerInvariant());
            }
            methodTable.Set("to_lower", new IntrinsicUnit("string_to_lower", ToLower, 1));

            Unit ToUpper(VM vm)
            {
                return new Unit(vm.GetString(0).ToUpperInvariant());
            }
            methodTable.Set("to_upper", new IntrinsicUnit("string_to_upper", ToUpper, 1));
        }
    }
}