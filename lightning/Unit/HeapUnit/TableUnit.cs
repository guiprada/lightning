using System;
using System.Collections.Generic;

using lightningExceptions;
using lightningTools;
using lightningVM;

namespace lightningUnit
{
    public class TableUnit : HeapUnit
    {
        public List<Unit> Elements { get; private set; }
        public Dictionary<Unit, Unit> Map { get; private set; }
        public TableUnit ExtensionTable { get; set; }
        public override UnitType UnitType
        {
            get
            {
                return UnitType.Table;
            }
        }
        public int ElementsSize => Elements != null ? Elements.Count : 0;
        public int MapSize  => Map     != null ? Map.Count     : 0;
        public int Size     => ElementsSize + MapSize;

        // Returns integer indices for all non-void (non-hole) slots in Elements.
        public List<Unit> GetIndexesElements()
        {
            List<Unit> indexes = new List<Unit>();
            if (Elements != null)
            {
                for (int i = 0; i < ElementsSize; i++)
                {
                    if (Elements[i].UnitType != UnitType.Void) indexes.Add(new Unit(i));
                }
            }
            return indexes;
        }
        
        public List<Unit> GetIndexesMap()
        {
            List<Unit> indexes = new List<Unit>();
            if (Map != null)
            {
                foreach (KeyValuePair<Unit, Unit> entry in Map)
                {
                    indexes.Add(entry.Key);
                }
            }
            return indexes;
        }
        public List<Unit> GetIndexes()
        {
            var indexes = GetIndexesElements();
            indexes.AddRange(GetIndexesMap());
            return indexes;
        }

        public IEnumerable<KeyValuePair<Unit, Unit>> GetEnumerableElements()
        {
            if (Elements == null) yield break;
            for (int i = 0; i < ElementsSize; i++) {
                var value = Elements[i];
                if (value.UnitType != UnitType.Void) yield return new KeyValuePair<Unit, Unit>(new Unit(i), value);
            }
        }
        public IEnumerable<KeyValuePair<Unit, Unit>> GetEnumerableMap()
        {
            if (Map == null) yield break;
            foreach (KeyValuePair<Unit, Unit> entry in Map) {
                yield return new KeyValuePair<Unit, Unit>(entry.Key, entry.Value);
            }
        }

        public IEnumerable<KeyValuePair<Unit, Unit>> GetEnumerable()
        {
            foreach (var item in GetEnumerableElements())
            {
                yield return item;
            }

            foreach (var item in GetEnumerableMap())
            {
                yield return item;
            }
        }

        // Parameterless constructor - both null, fully lazy
        public TableUnit()
        {
            Elements = null;
            Map = null;
            ExtensionTable = null;
        }

        // Both p_elements and p_map may be null (null = that side not allocated yet)
        public TableUnit(List<Unit> p_elements, Dictionary<Unit, Unit> p_map)
        {
            Elements = p_elements;
            Map = p_map;
            ExtensionTable = null;
        }

        public void Set(string p_key, Unit p_value)
        {
            Set(new Unit(p_key), p_value);
        }
        public void Set(string p_key, Float p_value)
        {
            Set(new Unit(p_key), new Unit(p_value));
        }
        public void Set(string p_key, Integer p_value)
        {
            Set(new Unit(p_key), new Unit(p_value));
        }
        public void Set(string p_key, char p_value)
        {
            Set(new Unit(p_key), new Unit(p_value));
        }
        public void Set(string p_key, bool p_value)
        {
            Set(new Unit(p_key), new Unit(p_value));
        }
        public void Set(string p_key, HeapUnit p_value)
        {
            Set(new Unit(p_key), new Unit(p_value));
        }
        public void Set(Unit p_key, Float p_value)
        {
            Set(p_key, new Unit(p_value));
        }
        public void Set(Unit p_key, Integer p_value)
        {
            Set(p_key, new Unit(p_value));
        }
        public void Set(Unit p_key, char p_value)
        {
            Set(p_key, new Unit(p_value));
        }
        public void Set(Unit p_key, bool p_value)
        {
            Set(p_key, new Unit(p_value));
        }
        public void Set(Unit p_key, HeapUnit p_value)
        {
            Set(p_key, new Unit(p_value));
        }
        // Integer keys go to Elements when they fall inside it, right after it,
        // or after a small gap (filled with Void). Anything farther, negative or
        // beyond int range goes to Map, so t[1000000000] = x no longer allocates
        // a billion slots and t[4294967297] no longer lands on t[1].
        const int MaxElementsGap = 1024;

        public override void Set(Unit p_key, Unit p_value)
        {
            if (p_key.UnitType == UnitType.Integer)
            {
                long key = p_key.integerValue;
                int count = ElementsSize;
                if (key >= 0 && key < count)
                {
                    Elements[(int)key] = p_value;
                    return;
                }
                if (key >= count && key - count <= System.Math.Max(MaxElementsGap, count))
                {
                    int index = (int)key;
                    if (Elements == null) Elements = new List<Unit>();
                    while (Elements.Count < index)
                    {
                        // a gap slot may already live in Map from an earlier far Set
                        Elements.Add(TakeFromMap(Elements.Count, out Unit moved) ? moved : new Unit(UnitType.Void));
                    }
                    TakeFromMap(index, out _);
                    Elements.Add(p_value);
                    // pull in the integer keys that now follow the list
                    while (TakeFromMap(Elements.Count, out Unit next))
                        Elements.Add(next);
                    return;
                }
            }
            if (Map == null) Map = new Dictionary<Unit, Unit>(UnitKeyComparer.Instance);
            Map[p_key] = p_value;
        }

        bool TakeFromMap(int p_index, out Unit p_value)
        {
            p_value = default;
            if (Map == null || Map.Count == 0) return false;
            Unit key = new Unit((Integer)p_index);
            if (Map.TryGetValue(key, out p_value))
            {
                Map.Remove(key);
                return true;
            }
            return false;
        }

        public void Push(Unit p_value)
        {
            Set(new Unit((Integer)ElementsSize), p_value);
        }
        public override Unit Get(Unit p_key)
        {
            if (TryGet(p_key, out Unit found)) return found;
            Logger.LogLine("Table does not contain: " + p_key.ToString(), Defaults.Config.VMLogFile);
            throw Exceptions.not_found;
        }

        // Same lookup as Get, without exceptions. The extension table used to be
        // read with try/catch, which also hid real errors raised inside it.
        public bool TryGet(Unit p_key, out Unit p_found)
        {
            if (p_key.UnitType == UnitType.Integer && Elements != null)
            {
                long index = p_key.integerValue;
                if (index >= 0 && index < Elements.Count)
                {
                    p_found = Elements[(int)index];
                    return true;
                }
            }
            if (Map != null && Map.TryGetValue(p_key, out p_found)) return true;
            if (ExtensionTable != null && ExtensionTable.TryGet(p_key, out p_found)) return true;
            return methodTable.Map.TryGetValue(p_key, out p_found);
        }

        public OptionUnit Pop()
        {
            if (Elements != null && Elements.Count > 0)
            {
                int last = Elements.Count - 1;
                Unit top = Elements[last];
                Elements.RemoveAt(last);
                return new OptionUnit(top);
            }
            return OptionUnit.Empty;
        }

        public override OptionUnit GetOption(Unit p_key)
        {
            Unit this_unit;

            if (p_key.UnitType == UnitType.Integer)
            {
                if (Elements != null)
                {
                    long index = p_key.integerValue;
                    if (index >= 0 && index < Elements.Count)
                        return new OptionUnit(Elements[(int)index]);   // IsOK=true if value, false if Void
                }
                // negative or out-of-range: fall through to Map
            }
            if (Map != null && Map.TryGetValue(p_key, out this_unit)) return new OptionUnit(this_unit);
            if (ExtensionTable != null)
            {
                OptionUnit ext = ExtensionTable.GetOption(p_key);
                if (ext.HasValue) return ext;
            }
            if (methodTable.Map.TryGetValue(p_key, out this_unit)) return new OptionUnit(this_unit);
            return OptionUnit.Empty;   // not found → empty option, no throw
        }

        public OptionUnit GetOption(int p_index)
        {
            if (Elements != null && p_index >= 0 && p_index < Elements.Count)
                return new OptionUnit(Elements[p_index]);
            return OptionUnit.Empty;   // not found → empty option, no throw
        }

        public string ToStringElements()
        {
            string this_string = "";
            if (Elements != null && Elements.Count > 0)
            {
                this_string += "elements [";
                for (int i = 0; i < Elements.Count; i++)
                {
                    Unit slot = Elements[i];
                    string element_string = slot.ToString();
                    this_string += (i == 0 ? "" : ", ") + i + ":" + element_string;
                }
                this_string += "]";
            }
            return this_string;
        }

        public string ToStringMap()
        {
            string this_string = "map [";
            if (Map != null && Map.Count > 0)
            {
                bool first = true;
                foreach (KeyValuePair<Unit, Unit> entry in Map)
                {
                    this_string += (first ? "" : ", ") + '{' + entry.Key.ToString() + ':' + entry.Value + '}';
                    first = false;
                }
                this_string+= "]";
            }
            return this_string;
        }

        // User-facing string: just values for elements, "key : value" for map. Skips void/empty slots.
        public string ToUserString()
        {
            string value = "";
            bool first = true;
            if (Elements != null)
            {
                foreach (Unit element in Elements)
                {
                    if (element.UnitType == UnitType.Void) continue;
                    string s = System.Text.RegularExpressions.Regex.Unescape(element.ToString());
                    if (first) { value += s; first = false; }
                    else         value += ", " + s;
                }
            }
            foreach (KeyValuePair<Unit, Unit> entry in GetEnumerableMap())
            {
                string kv = System.Text.RegularExpressions.Regex.Unescape(entry.Key.ToString()) + " : " +
                            System.Text.RegularExpressions.Regex.Unescape(entry.Value.ToString());
                if (first) { value += kv; first = false; }
                else         value += ", " + kv;
            }
            return value;
        }

        // Debug/C# string
        public override string ToString()
        {
            string this_string = "table [" +
                ToStringElements() +
                ToStringMap() + "]";
            
            return this_string;
        }

        public override void SetExtensionTable(TableUnit p_ExtensionTable)
        {
            ExtensionTable = p_ExtensionTable;
        }

        public override void UnsetExtensionTable()
        {
            ExtensionTable = null;
        }

        public override TableUnit GetExtensionTable()
        {
            return ExtensionTable;
        }

        ////////////////////////////////////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////////////////////////////// Table
        private static TableUnit methodTable = new TableUnit();
        public static TableUnit ClassMethodTable { get { return methodTable; } }
        static TableUnit()
        {
            initMethodTable();
        }
        private static void initMethodTable()
        {
            {
                //////////////////////////////////////////////////////
                // Table methods
                //////////////////////////////////////////////////////

                Unit Clone(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Dictionary<Unit, Unit> table_copy = null;
                    if (this_table.Map != null)
                    {
                        table_copy = new Dictionary<Unit, Unit>(UnitKeyComparer.Instance);
                        foreach (KeyValuePair<Unit, Unit> entry in this_table.Map)
                            table_copy.Add(entry.Key, entry.Value);
                    }

                    List<Unit> elements_copy = null;
                    if (this_table.Elements != null)
                        elements_copy = new List<Unit>(this_table.Elements);

                    TableUnit copy = new TableUnit(elements_copy, table_copy);

                    copy.ExtensionTable = this_table.ExtensionTable;

                    return new Unit(copy);
                }
                methodTable.Set("clone", new IntrinsicUnit("table_clone", Clone, 1));

                //////////////////////////////////////////////////////
                Unit Size(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    return new Unit((Integer)this_table.Size);
                }
                methodTable.Set("size", new IntrinsicUnit("table_size", Size, 1));

                Unit ElemSize(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    return new Unit((Integer)this_table.ElementsSize);
                }
                methodTable.Set("size_elem", new IntrinsicUnit("table_size_elem", ElemSize, 1));

                Unit MapSize(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    return new Unit((Integer)this_table.MapSize);
                }
                methodTable.Set("size_map", new IntrinsicUnit("table_size_map", MapSize, 1));

                //////////////////////////////////////////////////////
                Unit Clear(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    this_table.Map?.Clear();
                    this_table.Elements?.Clear();

                    return new Unit(true);
                }
                methodTable.Set("clear", new IntrinsicUnit("table_clear", Clear, 1)); 

                //////////////////////////////////////////////////////
                Unit ToStringTable(VM vm)
                {
                    return new Unit(vm.GetTable(0).ToUserString());
                }
                methodTable.Set("to_string", new IntrinsicUnit("table_to_string", ToStringTable, 1));

                //////////////////////////////////////////////////////
                Unit ToStringTableElements(VM vm)
                {
                    return new Unit(vm.GetTable(0).ToStringElements());
                }
                methodTable.Set("elements_to_string", new IntrinsicUnit("table_elements_to_string", ToStringTableElements, 1));

                //////////////////////////////////////////////////////
                Unit ToStringTableMap(VM vm)
                {
                    return new Unit(vm.GetTable(0).ToStringMap());
                }
                methodTable.Set("map_to_string", new IntrinsicUnit("table_map_to_string", ToStringTableMap, 1));

                //////////////////////////////////////////////////////
                Unit MakeIterator(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    IEnumerator<KeyValuePair<Unit, Unit>> enumerator = this_table.GetEnumerable().GetEnumerator();

                    TableUnit iterator = new TableUnit();
                    iterator.Set("key", new Unit(UnitType.Void));
                    iterator.Set("value", new Unit(UnitType.Void));

                    Unit next(VM vm)
                    {
                        if (enumerator.MoveNext())
                        {
                            var value = enumerator.Current;
                            iterator.Set("key", (Unit)(value.Key));
                            iterator.Set("value", (Unit)(value.Value));
                            return new Unit(true);
                        }
                        return new Unit(false);
                    };

                    iterator.Set("next", new IntrinsicUnit("table_iterator_next", next, 0));
                    return new Unit(iterator);
                }
                methodTable.Set("iterator", new IntrinsicUnit("table_iterator", MakeIterator, 1));

                //////////////////////////////////////////////////////
                Unit MakeMapIterator(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    IEnumerator<KeyValuePair<Unit, Unit>> enumerator = this_table.GetEnumerableMap().GetEnumerator();

                    TableUnit iterator = new TableUnit();
                    iterator.Set("key", new Unit(UnitType.Void));
                    iterator.Set("value", new Unit(UnitType.Void));

                    Unit next(VM vm)
                    {
                        if (enumerator.MoveNext())
                        {
                            var value = enumerator.Current;
                            iterator.Set("key", (Unit)(value.Key));
                            iterator.Set("value", (Unit)(value.Value));
                            return new Unit(true);
                        }
                        return new Unit(false);
                    };

                    iterator.Set("next", new IntrinsicUnit("table_iterator_map_next", next, 0));
                    return new Unit(iterator);
                }
                methodTable.Set("iterator_map", new IntrinsicUnit("table_iterator_map", MakeMapIterator, 1));
                //methodTable.Set("list_iterator", new IntrinsicUnit("list_iterator", MakeListIterator, 1));

                //////////////////////////////////////////////////////
                Unit MakeElementsIterator(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    IEnumerator<KeyValuePair<Unit, Unit>> enumerator = this_table.GetEnumerableElements().GetEnumerator();

                    TableUnit iterator = new TableUnit();
                    iterator.Set("key", new Unit(UnitType.Void));
                    iterator.Set("value", new Unit(UnitType.Void));

                    Unit next(VM vm)
                    {
                        if (enumerator.MoveNext())
                        {
                            var value = enumerator.Current;
                            iterator.Set("key", (Unit)(value.Key));
                            iterator.Set("value", (Unit)(value.Value));
                            return new Unit(true);
                        }
                        return new Unit(false);
                    };

                    iterator.Set("next", new IntrinsicUnit("table_iterator_elements_next", next, 0));
                    return new Unit(iterator);
                }
                methodTable.Set("iterator_elements", new IntrinsicUnit("table_iterator_elements", MakeElementsIterator, 1));
                //methodTable.Set("index_iterator", new IntrinsicUnit("list_index_iterator", MakeIndexesIterator, 1));

                //////////////////////////////////////////////////////
                Unit Indexes(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    
                    return new Unit(new TableUnit(this_table.GetIndexes(), null));
                }
                methodTable.Set("indexes", new IntrinsicUnit("table_indexes", Indexes, 1));

                //////////////////////////////////////////////////////
                Unit IndexesElements(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    
                    return new Unit(new TableUnit(this_table.GetIndexesElements(), null));
                }
                methodTable.Set("indexes_elements", new IntrinsicUnit("table_indexes_elements", IndexesElements, 1));

                //////////////////////////////////////////////////////
                Unit IndexesMap (VM vm)
                {TableUnit this_table = vm.GetTable(0);
                    
                    return new Unit(new TableUnit(this_table.GetIndexesMap(), null));
                }
                methodTable.Set("indexes_map", new IntrinsicUnit("table_indexes_map", IndexesMap, 1));

                //////////////////////////////////////////////////////
                Unit SetExtensionTable(VM vm)
                {
                    Unit this_unit = vm.GetUnit(0);
                    TableUnit extension_table = vm.GetTable(1);

                    if (extension_table.GetExtensionTable() != null)
                    {
                        Logger.LogLine("Extension Table has an Extention Table!", Defaults.Config.VMLogFile);
                        throw Exceptions.extension_table_has_extension_table;
                    }
                    if (this_unit.heapUnitValue.GetExtensionTable() != null)
                    {
                        Logger.LogLine("Table already has an Extention Table!", Defaults.Config.VMLogFile);
                        throw Exceptions.can_not_override_extension_table;
                    }

                    this_unit.heapUnitValue.SetExtensionTable(extension_table);
                    return new Unit(true);
                }
                methodTable.Set("set_extension_table", new IntrinsicUnit("table_set_extension_table", SetExtensionTable, 2));

                //////////////////////////////////////////////////////
                Unit UnsetExtensionTable(VM vm)
                {
                    Unit this_unit = vm.GetUnit(0);
                    this_unit.heapUnitValue.UnsetExtensionTable();

                    return new Unit(true);
                }
                methodTable.Set("unset_extension_table", new IntrinsicUnit("table_unset_extension_table", UnsetExtensionTable, 1));

                //////////////////////////////////////////////////////
                Unit GetExtensionTable(VM vm)
                {
                    Unit this_unit = vm.GetUnit(0);
                    TableUnit extension_table = this_unit.heapUnitValue.GetExtensionTable();
                    if (extension_table == null)
                        return new Unit(OptionUnit.Empty);

                    return new Unit(new OptionUnit(new Unit(extension_table)));
                }
                methodTable.Set("get_extension_table", new IntrinsicUnit("table_get_extension_table", GetExtensionTable, 1));

                //////////////////////////////////////////////////////
                // a.merge(b) - a wins: add b's entries only if key not already in a
                Unit Merge(VM vm)
                {
                    TableUnit a = vm.GetTable(0);
                    TableUnit b = vm.GetTable(1);

                    if (b.Elements != null)
                    {
                        if (a.Elements == null) a.Elements = new List<Unit>();
                        for (int i = 0; i < b.Elements.Count; i++)
                        {
                            while (a.Elements.Count <= i) a.Elements.Add(new Unit(UnitType.Void));
                            if (a.Elements[i].UnitType == UnitType.Void) a.Elements[i] = b.Elements[i];
                        }
                    }
                    if (b.Map != null)
                    {
                        if (a.Map == null) a.Map = new Dictionary<Unit, Unit>(UnitKeyComparer.Instance);
                        foreach (KeyValuePair<Unit, Unit> u in b.Map)
                            if (!a.Map.ContainsKey(u.Key)) a.Map.Add(u.Key, u.Value);
                    }
                    return new Unit(true);
                }
                methodTable.Set("merge", new IntrinsicUnit("table_merge", Merge, 2));

                //////////////////////////////////////////////////////
                Unit MergeElements(VM vm)
                {
                    TableUnit a = vm.GetTable(0);
                    TableUnit b = vm.GetTable(1);

                    if (b.Elements != null)
                    {
                        if (a.Elements == null) a.Elements = new List<Unit>();
                        for (int i = 0; i < b.Elements.Count; i++)
                        {
                            while (a.Elements.Count <= i) a.Elements.Add(new Unit(UnitType.Void));
                            if (a.Elements[i].UnitType == UnitType.Void) a.Elements[i] = b.Elements[i];
                        }
                    }
                    return new Unit(true);
                }
                methodTable.Set("merge_elements", new IntrinsicUnit("table_merge_elements", MergeElements, 2));

                //////////////////////////////////////////////////////
                Unit MergeMap(VM vm)
                {
                    TableUnit a = vm.GetTable(0);
                    TableUnit b = vm.GetTable(1);

                    if (b.Map != null)
                    {
                        if (a.Map == null) a.Map = new Dictionary<Unit, Unit>(UnitKeyComparer.Instance);
                        foreach (KeyValuePair<Unit, Unit> u in b.Map)
                            if (!a.Map.ContainsKey(u.Key)) a.Map.Add(u.Key, u.Value);
                    }
                    return new Unit(true);
                }
                methodTable.Set("merge_map", new IntrinsicUnit("table_merge_map", MergeMap, 2));

                //////////////////////////////////////////////////////
                // List methods (merged from ListUnit)
                //////////////////////////////////////////////////////

                //////////////////////////////////////////////////////
                Unit Push(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Unit value = vm.GetUnit(1);
                    this_table.Push(value);

                    return new Unit(true);
                }
                methodTable.Set("push", new IntrinsicUnit("table_push", Push, 2));

                //////////////////////////////////////////////////////
                Unit Pop(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);

                    return new Unit(this_table.Pop());           // nothing to pop → empty option
                }
                methodTable.Set("pop", new IntrinsicUnit("list_pop", Pop, 1));

                //////////////////////////////////////////////////////
                Unit Shorten(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    int n = (int)vm.GetInteger(1);
                    if (this_table.Elements != null && this_table.Elements.Count > n)
                        this_table.Elements.RemoveRange(n, this_table.Elements.Count - n);
                    return new Unit(true);
                }
                methodTable.Set("shorten", new IntrinsicUnit("list_shorten", Shorten, 2));

                //////////////////////////////////////////////////////
                Unit Split(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    int range_init = (int)vm.GetInteger(1);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("split called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }
                    List<Unit> new_elements = this_table.Elements.GetRange(range_init, this_table.Elements.Count - range_init);
                    this_table.Elements.RemoveRange(range_init, this_table.Elements.Count - range_init);

                    return new Unit(new TableUnit(new_elements, null));
                }
                methodTable.Set("split", new IntrinsicUnit("list_split", Split, 2));

                //////////////////////////////////////////////////////
                Unit Slice(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    int range_init = (int)vm.GetInteger(1);
                    int range_end = (int)vm.GetInteger(2);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("slice called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }
                    List<Unit> new_elements = this_table.Elements.GetRange(range_init, range_end - range_init + 1);
                    this_table.Elements.RemoveRange(range_init, range_end - range_init + 1);

                    return new Unit(new TableUnit(new_elements, null));
                }
                methodTable.Set("slice", new IntrinsicUnit("list_slice", Slice, 3));

                //////////////////////////////////////////////////////
                Unit Reverse(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("reverse called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }
                    this_table.Elements.Reverse();

                    return new Unit(true);
                }
                methodTable.Set("reverse", new IntrinsicUnit("list_reverse", Reverse, 1));

                //////////////////////////////////////////////////////
                Unit Sort(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("sort called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }
                    // void/hole slots sort to the end
                    this_table.Elements.Sort((a, b) => {
                        bool aVoid = a.UnitType == UnitType.Void;
                        bool bVoid = b.UnitType == UnitType.Void;
                        if (aVoid && bVoid) return 0;
                        if (aVoid) return 1;
                        if (bVoid) return -1;
                        return a.CompareTo(b);
                    });

                    return new Unit(true);
                }
                methodTable.Set("sort", new IntrinsicUnit("list_sort", Sort, 1));

                //////////////////////////////////////////////////////
                var rng = new Random();
                Unit Shuffle(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("shuffle called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }
                    List<Unit> list = this_table.Elements;
                    int n = list.Count;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int rand_position = rng.Next(n);
                        Unit swap = list[rand_position];
                        list[rand_position] = list[i];
                        list[i] = swap;
                    }

                    return new Unit(true);
                }
                methodTable.Set("shuffle", new IntrinsicUnit("list_shuffle", Shuffle, 1));

                //////////////////////////////////////////////////////
                Unit Map(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Unit func = vm.GetUnit(1);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("map called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }

                    for (int index = 0; index < this_table.Elements.Count; index++)
                    {
                        Unit opt = this_table.Elements[index];
                        if (opt.UnitType == UnitType.Void) continue;
                        List<Unit> args = new List<Unit>();
                        args.Add(opt);
                        args.Add(new Unit(index));
                        this_table.Elements[index] = vm.ProtectedCallFunction(func, args);
                    }

                    return new Unit(true);
                }
                methodTable.Set("map", new IntrinsicUnit("list_map", Map, 2));

                //////////////////////////////////////////////////////
                Unit ParallelMap(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Unit func = vm.GetUnit(1);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("pmap called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }

                    int init = 0;
                    int end = this_table.Elements.Count;
                    VM[] vms = new VM[end];
                    for (int i = init; i < end; i++)
                    {
                        vms[i] = vm.GetParallelVM();
                    }
                    System.Threading.Tasks.Parallel.For(init, end, (index) =>
                    {
                        Unit opt = this_table.Elements[index];
                        if (opt.UnitType == UnitType.Void) return;
                        List<Unit> args = new List<Unit>();
                        args.Add(opt);
                        args.Add(new Unit(index));
                        this_table.Elements[index] = vms[index].ProtectedCallFunction(func, args);
                    });
                    for (int i = init; i < end; i++)
                    {
                        vm.RecycleVM(vms[i]);
                    }
                    return new Unit(true);
                }
                methodTable.Set("pmap", new IntrinsicUnit("list_pmap", ParallelMap, 2));

                //////////////////////////////////////////////////////
                Unit RangeMap(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Integer n_tasks = vm.GetInteger(1);
                    Unit func = vm.GetUnit(2);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("rmap called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }

                    int init = 0;
                    int end = (int)n_tasks;
                    VM[] vms = new VM[end];
                    for (int i = 0; i < end; i++)
                    {
                        vms[i] = vm.GetParallelVM();
                    }

                    int count = this_table.Elements.Count;
                    int step = (count / (int)n_tasks) + 1;

                    System.Threading.Tasks.Parallel.For(init, end, (index) =>
                    {
                        List<Unit> args = new List<Unit>();
                        int range_start = index * step;
                        int range_end = range_start + step;
                        if (range_end > count) range_end = count;

                        for (int i = range_start; i < range_end; i++)
                        {
                            Unit opt = this_table.Elements[i];
                            if (opt.UnitType == UnitType.Void) continue;
                            args.Clear();
                            args.Add(opt);
                            args.Add(new Unit((Integer)i));
                            this_table.Elements[i] = vms[index].ProtectedCallFunction(func, args);
                        }
                    });
                    for (int i = 0; i < end; i++)
                    {
                        vm.RecycleVM(vms[i]);
                    }
                    return new Unit(true);
                }
                methodTable.Set("rmap", new IntrinsicUnit("list_rmap", RangeMap, 3));

                //////////////////////////////////////////////////////
                Unit Reduce(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Unit func = vm.GetUnit(1);
                    Unit accumulator = vm.GetUnit(2);
                    if (this_table.Elements == null)
                    {
                        Logger.LogLine("reduce called on a map-only table", Defaults.Config.VMLogFile);
                        throw Exceptions.not_supported;
                    }

                    for (int index = 0; index < this_table.Elements.Count; index++)
                    {
                        Unit opt = this_table.Elements[index];
                        if (opt.UnitType == UnitType.Void) continue;
                        List<Unit> args = new List<Unit>();
                        args.Add(opt);
                        args.Add(new Unit(index));
                        args.Add(accumulator);
                        vm.ProtectedCallFunction(func, args);
                    }

                    return accumulator;
                }
                methodTable.Set("reduce", new IntrinsicUnit("list_reduce", Reduce, 3));

                //////////////////////////////////////////////////////
                Unit ExtendToSize(VM vm)
                {
                    TableUnit this_table = vm.GetTable(0);
                    Integer new_end = vm.GetInteger(1);
                    if (new_end >= 0 && this_table.Elements == null)
                    {
                        this_table.Elements = new List<Unit>();
                    }

                    int size = this_table.ElementsSize;
                    for (int i = size; i < new_end; i++)
                        this_table.Elements.Add(new Unit(UnitType.Void));

                    return new Unit(true);                }
                methodTable.Set("extend_to_size", new IntrinsicUnit("table_extend_to_size", ExtendToSize, 2));
                //methodTable.Set("init", new IntrinsicUnit("list_init", Init, 2));

                // Methods that only touch their own table, with no callback into
                // the VM: a parallel VM locks the table while they run, like GET
                // and SET. map, pmap, rmap, reduce and the iterators call back
                // into Lightning and stay unlocked (a lock held there could
                // deadlock against the tasks that pmap/rmap start).
                string[] locking = {
                    "clone", "size", "size_elem", "size_map", "clear",
                    "to_string", "elements_to_string", "map_to_string",
                    "indexes", "indexes_elements", "indexes_map",
                    "set_extension_table", "unset_extension_table", "get_extension_table",
                    "merge", "merge_elements", "merge_map",
                    "push", "pop", "shorten", "split", "slice", "reverse", "sort", "shuffle",
                    "extend_to_size",
                };
                foreach (string name in locking)
                    ((IntrinsicUnit)methodTable.Map[new Unit(name)].heapUnitValue).LocksTarget = true;
            }
        }
    }
}