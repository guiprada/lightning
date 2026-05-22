using lightningUnit;
using lightningVM;
namespace lightningPrelude
{
    public class Nuple
    {
        public static TableUnit GetTableUnit()
        {
            TableUnit nuple = new TableUnit();
            TableUnit nupleMethods = new TableUnit();

            Unit NupleNewInit(VM p_vm)
            {
                Integer size = p_vm.GetInteger(0);
                Unit[] new_nuple = new Unit[size];
                for(int i = 0; i < size; i++)
                    new_nuple[i] = new Unit(OptionUnit.Empty);
                WrapperUnit<Unit[]> new_nuple_object = new WrapperUnit<Unit[]>(new_nuple, nupleMethods);

                return new Unit(new_nuple_object);
            }
            nuple.Set("NewInit", new IntrinsicUnit("nuple_NewInit", NupleNewInit, 2));

            //////////////////////////////////////////////////////
            Unit NupleFromList(VM p_vm)
            {
                TableUnit this_table = p_vm.GetTable(0);
                var this_table_indexes = this_table.GetIndexesElements();
                Unit[] new_nuple = new Unit[this_table_indexes.Count];
                
                int index = 0;
                foreach (Unit table_index in this_table_indexes) {
                    //new_nuple[index] = this_table.Get(table_index);
                    new_nuple[index] = this_table.Elements[(int)table_index.integerValue];
                    index++;
                }
                WrapperUnit<Unit[]> new_nuple_object = new WrapperUnit<Unit[]>(new_nuple, nupleMethods);

                return new Unit(new_nuple_object);
            }
            nuple.Set("FromList", new IntrinsicUnit("nuple_FromList", NupleFromList, 1));

            //////////////////////////////////////////////////////
            Unit NupleGet(VM p_vm)
            {
                Unit[] this_nuple = p_vm.GetWrappedContent<Unit[]>(0);

                return this_nuple[(int)p_vm.GetInteger(1)];
            }
            nupleMethods.Set("get", new IntrinsicUnit("nuple_get", NupleGet, 2));

            //////////////////////////////////////////////////////
            Unit NupleSet(VM p_vm)
            {
                p_vm.GetWrappedContent<Unit[]>(0)[(int)p_vm.GetInteger(1)] = p_vm.GetUnit(2);

                return new Unit(true);
            }
            nupleMethods.Set("set", new IntrinsicUnit("nuple_set", NupleSet, 3));

            //////////////////////////////////////////////////////
            Unit NupleSize(VM p_vm)
            {
                Unit[] this_nuple = p_vm.GetWrappedContent<Unit[]>(0);

                return new Unit(this_nuple.Length);
            }
            nupleMethods.Set("size", new IntrinsicUnit("nuple_size", NupleSize, 1));

            return nuple;
        }
    }
}