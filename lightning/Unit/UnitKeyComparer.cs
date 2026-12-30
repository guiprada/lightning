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
            if (p_a.UnitType != p_b.UnitType)
                return false;
            return p_a.Equals(p_b);
        }

        public int GetHashCode(Unit p_unit)
        {
            return HashCode.Combine((int)p_unit.UnitType, p_unit.GetHashCode());
        }
    }
}
