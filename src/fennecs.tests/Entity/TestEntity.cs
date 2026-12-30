// SPDX-License-Identifier: MIT

namespace fennecs.tests;

// Synthetic handles for matching and diagnostics without a live World.
internal static class TestEntity
{
    internal static Entity Create(uint index, byte worldTag = 1, ushort generation = 1) =>
        new(((ulong)generation << Key.GenShift) | Entity.KindBits | ((ulong)worldTag << Key.WorldShift) | index);

    // Despawned Entities do not convert to Match, and a synthetic handle never lived.
    internal static Match MatchFor(uint index) => new(Create(index).Key);
}
