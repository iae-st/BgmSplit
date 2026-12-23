using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BgmSplit;

public delegate void FillBuffer(Span<float> stereo, int buffersBehind);

public sealed record AudioDevice(string Id, string Name)
{
    public override string ToString() => this.Name;
}

public sealed unsafe class AudioOutput : IDisposable
{
    public const int SampleRate = 48000;
    private const int Frames = 480;
    private const long BufferDuration = 2_000_000;
    private const int StreamFlags = unchecked((int)0x88040000);
    private const int AllContexts = 23;

    private readonly string deviceId;
    private readonly FillBuffer fill;
    private readonly AutoResetEvent signal = new(false);
    private readonly ManualResetEventSlim ready = new(false);
    private readonly Thread thread;
    private Exception? startError;
    private volatile bool stopping;

    public AudioOutput(string deviceId, FillBuffer fill)
    {
        this.deviceId = deviceId;
        this.fill = fill;
        this.thread = new Thread(this.Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "BGM output" };
        this.thread.SetApartmentState(ApartmentState.MTA);
        this.thread.Start();
        this.ready.Wait();
        if (this.startError is null) return;
        this.thread.Join();
        throw new InvalidOperationException($"Windows could not open this device (error {this.startError.HResult:X8}).", this.startError);
    }

    public bool Failed { get; private set; }
    public int Stalls { get; private set; }

    public static List<AudioDevice> GetDevices()
    {
        var list = new List<AudioDevice>();
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        enumerator.EnumAudioEndpoints(0, 1, out var devices);
        devices.GetCount(out var count);
        for (var i = 0; i < count; i++)
        {
            devices.Item(i, out var device);
            device.GetId(out var id);
            list.Add(new AudioDevice(id, GetName(device) ?? $"Device {i + 1}"));
        }

        return list;
    }

    public void Dispose()
    {
        this.stopping = true;
        this.signal.Set();
        if (!this.thread.Join(2000)) return;
        this.signal.Dispose();
        this.ready.Dispose();
    }

    private static string? GetName(IMMDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        store.GetValue(ref key, out var value);
        try
        {
            return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private void Run()
    {
        IAudioClient? client = null;
        IAudioRenderClient? render = null;
        try
        {
            AudioPriority.RaiseThread();
            var capacity = this.Open(out client, out render);
            this.ready.Set();
            this.Play(client, render, capacity);
        }
        catch (Exception e)
        {
            if (!this.ready.IsSet) this.startError = e;
            this.Failed = true;
            this.ready.Set();
        }
        finally
        {
            if (render is not null) Marshal.ReleaseComObject(render);
            if (client is not null) Marshal.ReleaseComObject(client);
        }
    }

    private int Open(out IAudioClient client, out IAudioRenderClient render)
    {
        ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDevice(this.deviceId, out var device);
        var clientId = typeof(IAudioClient).GUID;
        device.Activate(ref clientId, AllContexts, 0, out var activated);
        client = (IAudioClient)activated;
        var format = new WaveFormat
        {
            Tag = 3, Channels = 2, SamplesPerSec = SampleRate, AvgBytesPerSec = SampleRate * 8, BlockAlign = 8, BitsPerSample = 32,
        };
        client.Initialize(0, StreamFlags, BufferDuration, 0, ref format, 0);
        client.SetEventHandle(this.signal.SafeWaitHandle.DangerousGetHandle());
        client.GetBufferSize(out var capacity);
        var renderId = typeof(IAudioRenderClient).GUID;
        client.GetService(ref renderId, out var service);
        render = (IAudioRenderClient)service;
        render.GetBuffer(capacity, out var data);
        new Span<float>((void*)data, capacity * 2).Clear();
        render.ReleaseBuffer(capacity, 0);
        client.Start();
        return capacity;
    }

    private void Play(IAudioClient client, IAudioRenderClient render, int capacity)
    {
        while (!this.stopping)
        {
            client.GetCurrentPadding(out var padding);
            if (padding == 0) this.Stalls++;
            for (var behind = ((capacity - padding) / Frames) - 1; behind >= 0; behind--)
            {
                render.GetBuffer(Frames, out var data);
                this.fill(new Span<float>((void*)data, Frames * 2), behind);
                render.ReleaseBuffer(Frames, 0);
            }

            this.signal.WaitOne(200);
        }

        client.Stop();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public nint Pointer, Extra;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore(int access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out int count);
        void GetAt(int index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, int flags, long bufferDuration, long period, ref WaveFormat format, nint session);
        void GetBufferSize(out int frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out int frames);
        void IsFormatSupported(int shareMode, ref WaveFormat format, out nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long normal, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        void GetBuffer(int frames, out nint data);
        void ReleaseBuffer(int frames, int flags);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
