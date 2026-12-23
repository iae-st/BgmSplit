using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BgmSplit;

public delegate void FillBuffer(Span<float> stereo);

public sealed unsafe class WaveOut : IDisposable
{
    public const int SampleRate = 48000;
    private const int Frames = 480;
    private const int BufferCount = 6;
    private const int HeaderDone = 1;

    private readonly nint handle;
    private readonly AutoResetEvent signal = new(false);
    private readonly Thread thread;
    private readonly FillBuffer fill;
    private volatile bool stopping;

    public WaveOut(int device, FillBuffer fill)
    {
        this.fill = fill;
        var format = new WaveFormat
        {
            Tag = 3, Channels = 2, SamplesPerSec = SampleRate, AvgBytesPerSec = SampleRate * 8, BlockAlign = 8, BitsPerSample = 32,
        };
        var result = waveOutOpen(out this.handle, device, ref format, this.signal.SafeWaitHandle.DangerousGetHandle(), 0, 0x50000);
        if (result != 0) throw new InvalidOperationException($"Windows could not open this device (error {result}).");
        this.thread = new Thread(this.Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "BGM output" };
        this.thread.Start();
    }

    public bool Failed { get; private set; }

    public static List<string> GetDevices()
    {
        var list = new List<string>();
        for (var i = 0; i < waveOutGetNumDevs(); i++)
            list.Add(waveOutGetDevCaps(i, out var caps, Marshal.SizeOf<WaveCaps>()) == 0 ? caps.Name : $"Device {i + 1}");
        return list;
    }

    public void Dispose()
    {
        this.stopping = true;
        this.signal.Set();
        this.thread.Join(2000);
        this.signal.Dispose();
    }

    private void Run()
    {
        var headerSize = sizeof(WaveHeader);
        var headers = (WaveHeader*)NativeMemory.AllocZeroed((nuint)(headerSize * BufferCount));
        var samples = (float*)NativeMemory.AllocZeroed(Frames * 8 * BufferCount);
        for (var i = 0; i < BufferCount; i++)
        {
            headers[i].Data = (nint)(samples + (i * Frames * 2));
            headers[i].Length = Frames * 8;
            waveOutPrepareHeader(this.handle, headers + i, headerSize);
            headers[i].Flags |= HeaderDone;
        }

        while (!this.stopping && !this.Failed)
        {
            for (var i = 0; i < BufferCount; i++)
            {
                if ((Volatile.Read(ref headers[i].Flags) & HeaderDone) == 0) continue;
                this.fill(new Span<float>((void*)headers[i].Data, Frames * 2));
                headers[i].Flags &= ~HeaderDone;
                if (waveOutWrite(this.handle, headers + i, headerSize) != 0) { this.Failed = true; break; }
            }

            this.signal.WaitOne(200);
        }

        waveOutReset(this.handle);
        for (var i = 0; i < BufferCount; i++) waveOutUnprepareHeader(this.handle, headers + i, headerSize);
        waveOutClose(this.handle);
        NativeMemory.Free(samples);
        NativeMemory.Free(headers);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public int Length, Recorded;
        public nint User;
        public int Flags, Loops;
        public nint Next, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveCaps
    {
        public ushort Mid, Pid;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels, Reserved;
        public uint Support;
    }

    [DllImport("winmm.dll")] private static extern int waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveOutGetDevCapsW")] private static extern int waveOutGetDevCaps(nint id, out WaveCaps caps, int size);
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint handle, int id, ref WaveFormat format, nint callback, nint instance, int flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint handle, WaveHeader* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(nint handle, WaveHeader* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint handle, WaveHeader* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(nint handle);
    [DllImport("winmm.dll")] private static extern int waveOutClose(nint handle);
}
