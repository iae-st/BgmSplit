using System;
using System.Diagnostics;
using System.Threading;

namespace BgmSplit;

public sealed class CallGate
{
    private int active;

    public void Enter() => Interlocked.Increment(ref this.active);

    public void Exit() => Interlocked.Decrement(ref this.active);

    public bool WaitUntilIdle(TimeSpan settle, TimeSpan timeout)
    {
        var start = Stopwatch.GetTimestamp();
        var idleSince = start;
        while (true)
        {
            var now = Stopwatch.GetTimestamp();
            if (Volatile.Read(ref this.active) != 0) idleSince = now;
            else if (Stopwatch.GetElapsedTime(idleSince, now) >= settle) return true;
            if (Stopwatch.GetElapsedTime(start, now) >= timeout) return false;
            Thread.Sleep(1);
        }
    }
}
