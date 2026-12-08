using Reclave.Engine.Server;

namespace Reclave.Game.Server.AI;

/// <summary>GC:1008AFA0. Подтверждение каждый такт, минимальный срок и строгое вытеснение.</summary>
public sealed class AiActivity(int capacity, int minimumHold)
{
    public readonly record struct Holder(ObjectReference Owner, byte Priority, int Acquired, int Confirmed);
    private readonly Holder[] _holders = Enumerable.Repeat(new Holder(default, 0, -1, -1), Math.Max(0, capacity)).ToArray();
    public IReadOnlyList<Holder> Holders => _holders;
    public bool HasCapacity => _holders.Length != 0;
    public AiActivity(IReadOnlyList<Holder> holders, int minimumHold) : this(holders.Count, minimumHold)
    { for (var i = 0; i < holders.Count; i++) { _holders[i] = holders[i]; } }

    public bool Request(ObjectReference owner, byte priority, int tick)
    {
        if (owner.Index <= 0) { return false; }
        var slot = -1; var weakestPriority = 255; var empty = false;
        for (var i = 0; i < _holders.Length; i++)
        {
            var h = _holders[i];
            if (h.Owner == owner)
            { _holders[i] = h with { Priority = priority, Confirmed = tick }; return true; }
            if (!empty && h.Owner.Index <= 0 && h.Confirmed < tick)
            { slot = i; weakestPriority = 0; empty = true; continue; }
            if (h.Confirmed >= tick - 1)
            {
                if (h.Priority < weakestPriority && tick > h.Acquired + minimumHold)
                { slot = i; weakestPriority = h.Priority; }
            }
            else
            {
                _holders[i] = new(default, 0, -1, -1);
                slot = i; weakestPriority = 0;
            }
        }
        if (slot < 0 || _holders[slot].Owner.Index > 0 && priority <= weakestPriority) { return false; }
        _holders[slot] = new(owner, priority, tick, tick);
        return true;
    }

    public void Release(ObjectReference owner)
    {
        for (var i = 0; i < _holders.Length; i++)
        { if (_holders[i].Owner == owner) { _holders[i] = new(default, 0, -1, _holders[i].Confirmed); } }
    }
}
