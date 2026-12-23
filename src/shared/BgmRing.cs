using System;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace BgmSplit;

public sealed unsafe class BgmRing : IDisposable
{
    public const string MapName = @"Local\XivBgmSplit.Ring.v1";
    public const int Capacity = 1 << 16;
    private const int HeaderBytes = 256;
    private const long Magic = 0x3153_4D47_4256_4958;

    private readonly MemoryMappedFile map;
    private readonly MemoryMappedViewAccessor view;
    private readonly byte* basePtr;
    private readonly float* data;

    public BgmRing(string name = MapName)
    {
        this.map = MemoryMappedFile.CreateOrOpen(name, HeaderBytes + ((long)Capacity * 2 * sizeof(float)));
        this.view = this.map.CreateViewAccessor();
        byte* p = null;
        this.view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        this.basePtr = p + this.view.PointerOffset;
        this.data = (float*)(this.basePtr + HeaderBytes);
        Interlocked.CompareExchange(ref this.MagicField, Magic, 0);
        if (Volatile.Read(ref this.MagicField) != Magic)
            throw new InvalidOperationException("The shared audio buffer belongs to a different version.");
    }

    private ref long MagicField => ref *(long*)this.basePtr;
    private ref long WriteField => ref *(long*)(this.basePtr + 64);
    private ref int RateField => ref *(int*)(this.basePtr + 72);
    private ref long PlayerTickField => ref *(long*)(this.basePtr + 128);

    public long WritePosition => Volatile.Read(ref this.WriteField);

    public int SampleRate
    {
        get => Volatile.Read(ref this.RateField);
        set => Volatile.Write(ref this.RateField, value);
    }

    public bool PlayerAlive => Math.Abs(Environment.TickCount64 - Volatile.Read(ref this.PlayerTickField)) < 2000;

    public void PlayerHeartbeat() => Volatile.Write(ref this.PlayerTickField, Environment.TickCount64);

    public void Write(ReadOnlySpan<float> stereo)
    {
        var pos = this.WriteField;
        var frames = stereo.Length / 2;
        for (var i = 0; i < frames; i++)
        {
            var slot = (int)((pos + i) & (Capacity - 1)) * 2;
            this.data[slot] = stereo[i * 2];
            this.data[slot + 1] = stereo[(i * 2) + 1];
        }

        Volatile.Write(ref this.WriteField, pos + frames);
    }

    public void ReadFrame(long position, out float left, out float right)
    {
        var slot = (int)(position & (Capacity - 1)) * 2;
        left = this.data[slot];
        right = this.data[slot + 1];
    }

    public void Dispose()
    {
        this.view.SafeMemoryMappedViewHandle.ReleasePointer();
        this.view.Dispose();
        this.map.Dispose();
    }
}
