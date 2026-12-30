
using System.Collections.Generic;
using System.Threading;

namespace lightningVM
{
    public class Memory<T>
    {
        List<T> values;
        List<int> markers;
        object[] slotLocks = new object[0];

        public int Env
        {
            get
            {
                return markers.Count - 1;
            }
        }

        public int Marker
        {
            get
            {
                return markers[^1];
            }
        }

        public int Count
        {
            get
            {
                return values.Count;
            }
        }

        public int Capacity
        {
            get
            {
                return values.Capacity;
            }
        }

        public Memory()
        {
            values = new List<T>();
            markers = new List<int>();
        }

        public void Trim()
        {
            markers.TrimExcess();
            values.TrimExcess();
        }

        public void Clear()
        {
            values.Clear();
            markers.Clear();
        }

        // One lock object per slot, shared by every VM that shares this memory.
        // Locking the value itself (as before) made every number share one lock
        // (TypeUnit.Float, TypeUnit.Integer...) and, for heap values, let two
        // threads hold different locks for the same slot once one had replaced
        // the value.
        public object LockAt(int p_index)
        {
            object[] locks = Volatile.Read(ref slotLocks);
            if (p_index < locks.Length)
                return locks[p_index];
            lock (this)
            {
                locks = slotLocks;
                if (p_index >= locks.Length)
                {
                    object[] grown = new object[System.Math.Max(p_index + 1, values.Count)];
                    System.Array.Copy(locks, grown, locks.Length);
                    for (int i = locks.Length; i < grown.Length; i++)
                        grown[i] = new object();
                    Volatile.Write(ref slotLocks, grown);
                    locks = grown;
                }
                return locks[p_index];
            }
        }

        public T Get(int p_index)
        {
            return values[p_index];
        }

        public T GetAt(int p_index, int p_env)
        {
            int this_base = markers[p_env];
            return values[this_base + p_index];
        }

        public T GetAt(int p_index)
        {
            return values[markers[^1] + p_index];
        }

        public void SetAt(T p_new_value, int p_index, int p_env)
        {
            int this_base = markers[p_env];
            values[this_base + p_index] = p_new_value;
        }

        public void Set(T p_new_value, int p_index)
        {
            values[p_index] = p_new_value;
        }

        public int Add(T p_new_value)
        {
            values.Add(p_new_value);
            return values.Count - 1;
        }

        public void PushEnv()
        {
            markers.Add(values.Count);
        }

        public void PopEnv()
        {
            int last_index = markers.Count - 1;
            values.RemoveRange(markers[last_index], values.Count - markers[last_index]);
            markers.RemoveAt(last_index);
        }

    }
}