using System;
using System.Threading;

namespace BgmSplit;

public static class PlayerSignals
{
    public const string InstanceName = @"Local\XivBgmSplit.Player";
    public const string StopName = @"Local\XivBgmSplit.Stop";

    public static bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(InstanceName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    public static void RequestStop(TimeSpan timeout)
    {
        if (!EventWaitHandle.TryOpenExisting(StopName, out var stop)) return;
        using (stop) stop.Set();
        SpinWait.SpinUntil(() => !IsRunning, timeout);
    }
}
