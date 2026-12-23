using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BgmSplit;

public static class AudioPriority
{
    private const int ProcessPowerThrottling = 4;

    public static void RaiseProcess()
    {
        using var process = Process.GetCurrentProcess();
        try
        {
            process.PriorityClass = ProcessPriorityClass.High;
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }

        var state = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 0 };
        SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottling>());
    }

    public static void RaiseThread()
    {
        var task = 0;
        AvSetMmThreadCharacteristics("Pro Audio", ref task);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling
    {
        public int Version, ControlMask, StateMask;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(nint process, int kind, ref PowerThrottling state, int size);

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW")]
    private static extern nint AvSetMmThreadCharacteristics(string name, ref int task);
}
