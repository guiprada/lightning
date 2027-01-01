using System;
using System.Collections.Generic;

namespace lightningUnit
{
    // Comparer for table and module keys.
    //
    // The == operator is fail-fast on purpose: comparing values of different
    // types throws "Could not compare!". A dictionary, though, compares keys
    // whenever two hashes collide, and -1 and false (or 1 and true) share a
    // hash, so a table holding both keys threw on Set or Get. Here keys of
    // different types are simply different keys; same-type keys still use
    // Unit.Equals.
    public sealed class UnitKeyComparer : IEqualityComparer<Unit>
    {
        public static readonly UnitKeyComparer Instance = new UnitKeyComparer();

        private UnitKeyComparer() { }

        public bool Equals(Unit p_a, Unit p_b)
        {
            HeapUnit a = p_a.heapUnitValue;
            HeapUnit b = p_b.heapUnitValue;
            // Integer, Float, Char and Boolean keep their value next to a shared
            // type marker, so the same marker means the same type.
            if (ReferenceEquals(a, b))
            {
                if (ReferenceEquals(a, TypeUnit.Integer)) return p_a.integerValue == p_b.integerValue;
                if (ReferenceEquals(a, TypeUnit.Float)) return p_a.floatValue == p_b.floatValue;
                if (ReferenceEquals(a, TypeUnit.Char)) return p_a.charValue == p_b.charValue;
                if (ReferenceEquals(a, TypeUnit.Boolean)) return p_a.boolValue == p_b.boolValue;
                if (a is TypeUnit) return p_a.Equals(p_b);   // Void and the rest keep their old answer
                return true;                                 // the same heap value
            }
            UnitType type = a.UnitType;
            if (type != b.UnitType)
                return false;
            // Unit.Equals(object) boxed the key on every lookup, which made each
            // method call allocate. Strings are the common heap key.
            if (a is StringUnit sa)
                return sa.content == ((StringUnit)b).content;
            return p_a.Equals(p_b);
        }

        public int GetHashCode(Unit p_unit)
        {
            return HashCode.Combine((int)p_unit.UnitType, p_unit.GetHashCode());
        }
    }
}
