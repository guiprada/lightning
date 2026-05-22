using System;
using System.Collections.Generic;

using lightningExceptions;
using lightningTools;
using lightningVM;

namespace lightningUnit
{
    public abstract class HeapUnit
    {
        public abstract UnitType UnitType { get; }
        public abstract override string ToString();
        public virtual bool ToBool()
        {
            Logger.LogLine("Can not convert " + UnitType + " to Bool.", Defaults.Config.VMLogFile);
            throw Exceptions.can_not_convert;
        }
        public override bool Equals(object p_other)
        {
            if (p_other is Unit other_unit)
            {
                if (other_unit.UnitType != this.UnitType)
                {
                    Logger.LogLine("Trying to compare " + this.UnitType + " to " + other_unit.UnitType + "!", Defaults.Config.VMLogFile);
                    throw Exceptions.can_not_compare;
                }
                return ContentEquals(other_unit.heapUnitValue);
            }
            Logger.LogLine("Trying to compare HeapUnit to non Unit type.", Defaults.Config.VMLogFile);
            throw Exceptions.can_not_compare;
        }

        protected virtual bool ContentEquals(HeapUnit p_other) => ReferenceEquals(this, p_other);

        // Default: identity-based hash via object.GetHashCode().
        // Subclasses that need content-based hashing (StringUnit, TypeUnit, etc.) override this.
        public override int GetHashCode() => base.GetHashCode();
        public virtual Unit Get(Unit p_key)
        {
            Logger.LogLine("Trying to Get a value of " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual OptionUnit GetOption(Unit p_key)
        {
            Logger.LogLine("Trying to GetOption a value of " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual void Set(Unit index, Unit value)
        {
            Logger.LogLine("Trying to Set a Table value of " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual void SetExtensionTable(TableUnit p_ExtensionTable)
        {
            Logger.LogLine("Trying to set a Extension Table of a " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual void UnsetExtensionTable()
        {
            Logger.LogLine("Trying to unset a Extension Table of a " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual TableUnit GetExtensionTable()
        {
            Logger.LogLine("Trying to get a Extension Table of a " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.not_supported;
        }
        public virtual int CompareTo(object p_compareTo)
        {
            Logger.LogLine("Trying to compare a " + UnitType, Defaults.Config.VMLogFile);
            throw Exceptions.can_not_compare;
        }
    }
}
