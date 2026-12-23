using System;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
using System.Threading;

namespace BgmSplit;

public sealed record PlayerRequest(int HostProcess, long Sequence, bool ShowWindow, string? Device, int? Volume, int Refresh);

public sealed record PlayerStatus(
    long Applied, string[] Devices, string Device, int Volume, float Peak, bool Receiving, int GameDropouts, int PlayerDropouts, string Error);

public sealed unsafe class PlayerControl : IDisposable
{
    public const string MapName = @"Local\XivBgmSplit.Control.v1";
    private const int SlotBytes = 1 << 15;
    private const int SlotHeader = 16;

    private readonly MemoryMappedFile map;
    private readonly MemoryMappedViewAccessor view;
    private readonly byte* basePtr;

    public PlayerControl(string name = MapName)
    {
        this.map = MemoryMappedFile.CreateOrOpen(name, SlotBytes * 2);
        this.view = this.map.CreateViewAccessor();
        byte* p = null;
        this.view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        this.basePtr = p + this.view.PointerOffset;
    }

    public PlayerRequest? ReadRequest() => Read<PlayerRequest>(this.basePtr);
    public PlayerStatus? ReadStatus() => Read<PlayerStatus>(this.basePtr + SlotBytes);
    public void Write(PlayerRequest request) => Write(this.basePtr, request);
    public void Write(PlayerStatus status) => Write(this.basePtr + SlotBytes, status);
    public void ClearRequest() => Write<PlayerRequest>(this.basePtr, null);
    public void ClearStatus() => Write<PlayerStatus>(this.basePtr + SlotBytes, null);

    public void Dispose()
    {
        this.view.SafeMemoryMappedViewHandle.ReleasePointer();
        this.view.Dispose();
        this.map.Dispose();
    }

    private static void Write<T>(byte* slot, T? value) where T : class
    {
        var bytes = value is null ? [] : JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > SlotBytes - SlotHeader) return;
        ref var version = ref *(long*)slot;
        var next = (version | 1) + 1;
        Volatile.Write(ref version, next - 1);
        Thread.MemoryBarrier();
        *(int*)(slot + 8) = bytes.Length;
        bytes.CopyTo(new Span<byte>(slot + SlotHeader, SlotBytes - SlotHeader));
        Volatile.Write(ref version, next);
    }

    private static T? Read<T>(byte* slot) where T : class
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var before = Volatile.Read(ref *(long*)slot);
            if ((before & 1) != 0) { Thread.Yield(); continue; }
            var length = *(int*)(slot + 8);
            if (length is <= 0 or > SlotBytes - SlotHeader) return null;
            var bytes = new Span<byte>(slot + SlotHeader, length).ToArray();
            Thread.MemoryBarrier();
            if (Volatile.Read(ref *(long*)slot) != before) continue;
            try
            {
                return JsonSerializer.Deserialize<T>(bytes);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return null;
    }
}
