using System;
using System.Diagnostics;

namespace BgmSplit;

public sealed class PlayerRemote : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    private readonly PlayerControl control = new();
    private PlayerRequest request;
    private long lastPoll;

    public PlayerRemote(bool showWindow)
    {
        this.request = new PlayerRequest(Environment.ProcessId, 1, showWindow, null, null, 0);
        this.control.ClearStatus();
        this.control.Write(this.request);
    }

    public PlayerStatus? Status { get; private set; }

    public string Device => this.request.Device ?? this.Status?.Device ?? "";
    public int Volume => this.request.Volume ?? this.Status?.Volume ?? 100;

    public void Poll()
    {
        if (this.lastPoll != 0 && Stopwatch.GetElapsedTime(this.lastPoll) < PollInterval) return;
        this.lastPoll = Stopwatch.GetTimestamp();
        this.Status = this.control.ReadStatus() ?? this.Status;
        if (this.Status is { } status && status.Applied >= this.request.Sequence && (this.request.Device ?? (object?)this.request.Volume) is not null)
            this.Send(this.request with { Device = null, Volume = null });
    }

    public void SetDevice(string device) => this.Send(this.request with { Device = device });
    public void SetVolume(int volume) => this.Send(this.request with { Volume = volume });
    public void ShowWindow(bool show) => this.Send(this.request with { ShowWindow = show });
    public void RefreshDevices() => this.Send(this.request with { Refresh = this.request.Refresh + 1 });

    public void Dispose()
    {
        this.control.ClearRequest();
        this.control.Dispose();
    }

    private void Send(PlayerRequest next)
    {
        this.request = next with { Sequence = this.request.Sequence + 1 };
        this.control.Write(this.request);
    }
}
