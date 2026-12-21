namespace Avp.Core;

/// <summary>One instruction from a fight script: wait some ticks, or run
/// another script to its end first.</summary>
internal readonly record struct Step(int Ticks, IEnumerator<Step>? Sub)
{
    public static implicit operator Step(int ticks) => new(ticks, null);
}

/// <summary>Runs nested scripts one tick at a time. Choreography written as
/// iterators reads top to bottom instead of as a pile of stage counters.</summary>
internal sealed class ScriptRunner
{
    private readonly Stack<IEnumerator<Step>> _stack = new();
    private int _wait;

    public ScriptRunner(IEnumerator<Step> root) => _stack.Push(root);

    public bool Done => _stack.Count == 0;

    public void Tick()
    {
        if (_wait > 0 && --_wait > 0) return;
        while (_stack.Count > 0)
        {
            var top = _stack.Peek();
            if (!top.MoveNext()) { _stack.Pop(); continue; }
            if (top.Current.Sub is { } sub) { _stack.Push(sub); continue; }
            if (top.Current.Ticks > 0) { _wait = top.Current.Ticks; return; }
        }
    }
}
