using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Sound;
using FFXIVClientStructs.SQEX.CDev.Engine.Sd.Driver;
using FFXIVClientStructs.SQEX.CDev.Engine.Sd.Driver.Sead;
using FFXIVClientStructs.SQEX.Sd.Driver.Core;

namespace BgmSplit;

public sealed unsafe class BgmTap : IDisposable
{
    private const int MaxSends = 5;
    private const int MaxFrames = 4096;

    private static readonly int OwnerOffset = GetOwnerOffset();
    private static readonly int BusIdOffset = GetBusIdOffset();

    private delegate void VoiceRenderDelegate(CoreSourceVoice* voice, float* scratch);
    private delegate void MixerRenderDelegate(void* context);

    private readonly BgmRing ring;
    private readonly IPluginLog log;
    private readonly Hook<VoiceRenderDelegate> voiceHook;
    private readonly Hook<MixerRenderDelegate> mixerHook;
    private readonly VoiceRenderDelegate voiceOriginal;
    private readonly MixerRenderDelegate mixerOriginal;
    private readonly CallGate calls = new();
    private readonly object gate = new();
    private readonly float[] mix = new float[MaxFrames * 2];
    private readonly Dictionary<nint, byte> lastBus = new(256);
    private readonly nint self = GetCurrentProcess();
    private int voicesThisBlock;
    private int errorLogged;
    private bool closed;

    private volatile uint busMask;
    private volatile bool keepInGame;

    public BgmTap(BgmRing ring, IGameInteropProvider interop, IPluginLog log)
    {
        this.ring = ring;
        this.log = log;
        this.voiceHook = interop.HookFromAddress<VoiceRenderDelegate>(
            (nint)CoreSourceVoice.Addresses.Render.Value, this.VoiceRender);
        this.mixerHook = interop.HookFromAddress<MixerRenderDelegate>(
            (nint)CoreSystem.Addresses.Render.Value, this.MixerRender);
        this.voiceOriginal = this.voiceHook.Original;
        this.mixerOriginal = this.mixerHook.Original;
        this.voiceHook.Enable();
        this.mixerHook.Enable();
    }

    public int ActiveVoices { get; private set; }
    public float Peak { get; private set; }
    public long BlocksRendered { get; private set; }

    public void Configure(Configuration config)
    {
        uint mask = 0;
        if (config.Enabled)
        {
            if (config.Music) mask |= Bit(SoundBus.Music) | Bit(SoundBus.TimeStretchBGM);
            if (config.Jingles) mask |= Bit(SoundBus.Zingle);
            if (config.Orchestrion) mask |= Bit(SoundBus.Orchestrion);
        }

        this.busMask = mask;
        this.keepInGame = config.KeepInGame;
    }

    public void Dispose()
    {
        this.busMask = 0;
        this.voiceHook.Disable();
        this.mixerHook.Disable();
        if (!this.calls.WaitUntilIdle(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(2)))
            this.log.Warning("The game's audio was still busy while unloading");
        lock (this.gate) this.closed = true;
        this.voiceHook.Dispose();
        this.mixerHook.Dispose();
    }

    private static int GetOwnerOffset()
    {
        SoundTrack track;
        return (int)((byte*)&track.Owner - (byte*)&track);
    }

    private static int GetBusIdOffset()
    {
        RootSound sound;
        return (int)(&sound.BusId - (byte*)&sound);
    }

    private static void ClearBlock(float* block, int channels, int frames) => new Span<float>(block, channels * frames).Clear();

    private static uint Bit(SoundBus bus) => 1u << (int)bus;

    private void MixerRender(void* context)
    {
        this.calls.Enter();
        try
        {
            this.RenderMix(context);
        }
        finally
        {
            this.calls.Exit();
        }
    }

    private void VoiceRender(CoreSourceVoice* voice, float* scratch)
    {
        this.calls.Enter();
        try
        {
            this.RenderVoice(voice, scratch);
        }
        finally
        {
            this.calls.Exit();
        }
    }

    private void RenderMix(void* context)
    {
        lock (this.gate)
        {
            Array.Clear(this.mix);
            this.voicesThisBlock = 0;
        }

        this.mixerOriginal(context);

        try
        {
            this.Publish();
        }
        catch (Exception e)
        {
            this.LogOnce(e);
        }
    }

    private void Publish()
    {
        var frames = Math.Clamp(*CoreSystem.FrameCount(), 0, MaxFrames);
        lock (this.gate)
        {
            if (this.closed) return;
            var block = this.mix.AsSpan(0, frames * 2);
            var peak = 0f;
            foreach (ref var sample in block)
            {
                sample = float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0f;
                peak = Math.Max(peak, Math.Abs(sample));
            }

            this.ring.SampleRate = *CoreSystem.SampleRate();
            this.ring.Write(block);
            this.Peak = Math.Max(peak, this.Peak * 0.98f);
            this.ActiveVoices = this.voicesThisBlock;
            this.BlocksRendered++;
        }
    }

    private void RenderVoice(CoreSourceVoice* voice, float* scratch)
    {
        var take = false;
        try
        {
            var mask = this.busMask;
            take = mask != 0 && scratch != null && (mask & (1u << this.GetBus(voice))) != 0;
        }
        catch (Exception e)
        {
            this.LogOnce(e);
        }

        if (!take)
        {
            this.voiceOriginal(voice, scratch);
            return;
        }

        var sends = voice->Sends;
        var count = Math.Clamp(voice->SendCount, 0, MaxSends);
        var gains = stackalloc float[MaxSends];
        var targets = stackalloc nint[MaxSends];
        var gain = 0f;
        var silence = !this.keepInGame;
        for (var i = 0; i < count; i++)
        {
            gains[i] = sends[i].Gain;
            targets[i] = sends[i].Destination;
            gain = Math.Max(gain, gains[i]);
            if (silence) sends[i].Gain = 0f;
        }

        var channels = voice->OutputFormat == 1 && *CoreSystem.SpatialAudioActive() == 1 ? 16 : *CoreSystem.ChannelCount();
        var frames = Math.Clamp(*CoreSystem.FrameCount(), 0, MaxFrames);
        var readable = channels is >= 1 and <= 16;
        if (readable) ClearBlock(scratch, channels, frames);

        this.voiceOriginal(voice, scratch);

        if (silence)
        {
            for (var i = 0; i < count; i++)
            {
                if (sends[i].Destination == targets[i] && sends[i].Gain == 0f)
                    sends[i].Gain = gains[i];
            }
        }

        try
        {
            if (!readable) return;
            lock (this.gate)
            {
                Downmix.Add(scratch, channels, frames, gain, this.mix);
                this.voicesThisBlock++;
            }
        }
        catch (Exception e)
        {
            this.LogOnce(e);
        }
    }

    private int GetBus(CoreSourceVoice* voice)
    {
        if (voice->Callback == 0) return 0;
        VoiceSead owner;
        var ownerAddress = voice->Callback - 8;
        if (!this.TryRead(ownerAddress, &owner, 0x28) || owner.CoreSourceVoice != voice) return 0;

        SoundTrack* track = owner.Track;
        nint sound = 0;
        byte bus = 0;
        var known = track != null
                    && this.TryRead((nint)track + OwnerOffset, &sound, sizeof(nint)) && sound != 0
                    && this.TryRead(sound + BusIdOffset, &bus, 1);

        lock (this.lastBus)
        {
            if (known)
            {
                this.lastBus[(nint)voice] = bus;
                return bus < 32 ? bus : 0;
            }

            return this.lastBus.TryGetValue((nint)voice, out var last) && last < 32 ? last : 0;
        }
    }

    private bool TryRead(nint address, void* destination, int size)
        => ReadProcessMemory(this.self, address, destination, size, out var read) && read == size;

    private void LogOnce(Exception e)
    {
        if (Interlocked.Exchange(ref this.errorLogged, 1) == 0)
            this.log.Error(e, "BGM capture failed");
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(nint process, nint address, void* buffer, nint size, out nint read);
}
