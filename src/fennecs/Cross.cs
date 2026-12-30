using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace fennecs;

/// <summary>
/// External Enumerator / Permutate for Archetype Storages.
/// </summary>
public static partial class Cross
{
    #region Cross Join

    internal static bool FullPermutation(Span<int> counter, Span<int> limiter)
    {
        Debug.Assert(counter.Length == limiter.Length, "The counter and limiter spans should have the same sizes.");

        // Loop through all counters, counting up to goal and wrapping until saturated
        // Example: 0-0-0 to 1-3-2:
        // 000 -> 010 -> 020 -> 001 -> 011 -> 021 -> 002 -> 012 -> 022 -> 032

        for (var i = 0; i < counter.Length; i++)
        {
            // Increment the current counter
            counter[i]++;

            // Successful increment?
            if (counter[i] < limiter[i]) return true;

            // Current counter reached its goal, reset it and move to the next
            counter[i] = 0;

            //Continue until last counter fills up
            if (i == counter.Length - 1) break;
        }

        return false;
    }
    #endregion


    #region Read Join

    // Each cursor belongs to one iteration. Only the immutable wildcard results are shared.
    internal struct ReadJoin
    {
        [InlineArray(MaxArity)]
        private struct Slots
        {
            private Slot _first;
        }

        private struct Slot
        {
            internal IStorage? Direct;
            internal IStorage[]? Matches;
            internal int Index;

            internal readonly IStorage Current => Direct ?? Matches![Index];
        }

        private Slots _slots;
        private readonly int _arity;

        internal ReadJoin(Archetype table, ReadOnlySpan<TypeExpression> types)
        {
            Debug.Assert(types.Length is >= 1 and <= MaxArity);
            for (var i = 0; i < types.Length; i++)
            {
                ref var slot = ref _slots[i];
                if (types[i].isWildcard)
                {
                    slot.Matches = table.MatchReadable(types[i]);
                    if (slot.Matches.Length == 0) return;
                }
                else if (!table.TryGetStorage(types[i], out slot.Direct)) return;
            }
            _arity = types.Length;
        }

        internal readonly bool Empty => _arity == 0;
        internal readonly ReadOnlySpan<C> Span<C>(int slot) => _slots[slot].Current.ReadAs<C>();
        internal readonly Span<C> Writable<C>(int slot) => ((Storage<C>)_slots[slot].Current).Span;
        internal readonly C Get<C>(int slot, int row) => _slots[slot].Current.GetAs<C>(row);

        internal bool Iterate()
        {
            for (var i = 0; i < _arity; i++)
            {
                ref var slot = ref _slots[i];
                if (slot.Matches is null) continue;
                if (++slot.Index < slot.Matches.Length) return true;
                slot.Index = 0;
            }
            return false;
        }
    }

    #endregion

    private static readonly ArrayPool<int> ArrayPool = ArrayPool<int>.Create();
}
