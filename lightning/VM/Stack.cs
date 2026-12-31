using lightningExceptions;
using lightningTools;
using lightningUnit;

namespace lightningVM
{
    public struct Stack
    {
        Unit[] values;
        public int top;
        Unit[] stash;
        int stashTop;

        public Stack(int p_callStackSize)
        {
            values = new Unit[3 * p_callStackSize];
            top = 0;
            stash = new Unit[p_callStackSize];
            stashTop = 0;
        }

        public void Clear()
        {
            top = 0;
            stashTop = 0;
        }

        // The arrays start small (from the configured call stack size) and
        // double when full, up to a limit; past it the program gets a clear
        // "Stack overflow" error instead of an index error.
        public const int MaxValues = 1 << 24;

        public void Push(Unit p_value)
        {
            if (top == values.Length)
                values = Grow(values, MaxValues);
            values[top] = p_value;
            top++;
        }

        internal static T[] Grow<T>(T[] p_array, int p_max)
        {
            if (p_array.Length >= p_max)
                throw Exceptions.stack_overflow;
            T[] bigger = new T[System.Math.Min(p_max, System.Math.Max(4, p_array.Length * 2))];
            System.Array.Copy(p_array, bigger, p_array.Length);
            return bigger;
        }

        public Unit Pop()
        {
            top--;
            Unit popped = values[top];
            return popped;
        }

        public Unit Peek()
        {
            return values[top - 1];
        }

        public Unit Peek(int p_n)
        {
            if ((p_n < 0) || (p_n > (top - 1)))
            {
                Logger.LogLine("Atempt to read empty stack.", Defaults.Config.VMLogFile);
                throw Exceptions.empty_stack;
            }
            return values[top - p_n - 1];
        }

        public void PushStash()
        {
            if (stashTop == stash.Length)
                stash = Grow(stash, MaxValues);
            stash[stashTop] = Pop();
            stashTop++;
        }

        public void PopStash()
        {
            Push(stash[stashTop - 1]);
            stashTop--;
        }
    }
}