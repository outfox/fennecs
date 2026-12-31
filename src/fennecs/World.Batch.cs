// SPDX-License-Identifier: MIT

namespace fennecs;

public partial class World
{
    internal void Submit(Batch batch)
    {
        if (Mode != WorldMode.Immediate)
        {
            _deferredOperations.Enqueue(new DeferredOperation { Opcode = Opcode.Batch, Data = batch });
            return;
        }

        Commit(batch);
    }


    private void Commit(Batch batch)
    {
        try
        {
            foreach (var addition in batch.Additions) AssertTargetExists(addition);
            batch.Aspect.Commit(batch);
        }
        finally
        {
            batch.Release();
        }
    }
}
