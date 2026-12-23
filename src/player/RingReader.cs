using System;

namespace BgmSplit;

public sealed class RingReader(BgmRing ring, int outputRate)
{
    private const double TargetSeconds = 0.15;
    private const double MaxSeconds = 0.45;

    private double position;
    private double smoothedFill;
    private bool playing;
    private long lastWrite;
    private int idleBlocks;

    public int Underruns { get; private set; }
    public bool Receiving { get; private set; }

    public void Fill(Span<float> stereo, float volume, int buffersBehind = 0)
    {
        stereo.Clear();
        var write = ring.WritePosition;
        this.idleBlocks = write == this.lastWrite ? this.idleBlocks + 1 : 0;
        this.lastWrite = write;
        this.Receiving = this.idleBlocks < 50 && write > 0;

        double rate = ring.SampleRate;
        if (rate is < 8000 or > 192000) return;
        var target = TargetSeconds * rate;
        var frames = stereo.Length / 2;
        var behind = buffersBehind * frames * rate / outputRate;
        var fill = write - this.position;

        if (!this.playing || fill < 0 || fill - behind > MaxSeconds * rate)
        {
            if (!this.Receiving || write < target + behind || this.idleBlocks > 0) { this.playing = false; return; }
            this.position = write - target - behind;
            this.smoothedFill = target;
            this.playing = true;
            fill = target + behind;
        }

        this.smoothedFill += (fill - behind - this.smoothedFill) * 0.02;
        var correction = Math.Clamp((this.smoothedFill - target) / target * 0.01, -0.005, 0.005);
        var step = rate / outputRate * (1 + correction);

        if (fill < (frames * step) + 2)
        {
            this.Underruns += this.Receiving ? 1 : 0;
            this.playing = false;
            return;
        }

        for (var i = 0; i < frames; i++)
        {
            var whole = (long)this.position;
            var fraction = (float)(this.position - whole);
            ring.ReadFrame(whole, out var l0, out var r0);
            ring.ReadFrame(whole + 1, out var l1, out var r1);
            stereo[i * 2] = (l0 + ((l1 - l0) * fraction)) * volume;
            stereo[(i * 2) + 1] = (r0 + ((r1 - r0) * fraction)) * volume;
            this.position += step;
        }
    }
}
