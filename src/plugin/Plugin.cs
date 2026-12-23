using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace BgmSplit;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bgmsplit";
    private static readonly Vector4 Good = new(0.4f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.6f, 0.3f, 1f);

    private readonly Configuration config;
    private readonly BgmRing ring;
    private readonly BgmTap tap;
    private readonly PlayerRemote player;
    private bool open;
    private bool askedForDevice;
    private long rateBlocks;
    private long rateTime;
    private double blocksPerSecond;

    public Plugin()
    {
        this.config = Interface.GetPluginConfig() as Configuration ?? new Configuration();
        this.ring = new BgmRing();
        try
        {
            this.player = new PlayerRemote(this.config.ShowPlayerWindow);
            this.tap = new BgmTap(this.ring, Interop, Log);
        }
        catch
        {
            this.player?.Dispose();
            this.ring.Dispose();
            throw;
        }

        this.tap.Configure(this.config);
        Commands.AddHandler(Command, new CommandInfo((_, _) => this.open = !this.open) { HelpMessage = "Open the BGM Split window." });
        Interface.UiBuilder.Draw += this.Draw;
        Interface.UiBuilder.OpenMainUi += this.Open;
        Interface.UiBuilder.OpenConfigUi += this.Open;
        if (this.config.AutoStartPlayer && !PlayerSignals.IsRunning) this.StartPlayer();
    }

    [PluginService] internal static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public void Dispose()
    {
        Interface.UiBuilder.Draw -= this.Draw;
        Interface.UiBuilder.OpenMainUi -= this.Open;
        Interface.UiBuilder.OpenConfigUi -= this.Open;
        Commands.RemoveHandler(Command);
        this.tap.Dispose();
        this.ring.Dispose();
        PlayerSignals.RequestStop(TimeSpan.FromSeconds(2));
        this.player.Dispose();
    }

    private void Open() => this.open = true;

    private void StartPlayer()
    {
        try
        {
            var exe = Path.Combine(Interface.AssemblyLocation.DirectoryName!, "player", "BgmSplitPlayer.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("The player app is missing.", exe);

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not start the player");
        }
    }

    private void Draw()
    {
        if (this.open || !this.askedForDevice) this.player.Poll();
        if (!this.askedForDevice && this.player.Status is { } status)
        {
            this.askedForDevice = true;
            this.open |= status.Device.Length == 0;
        }

        if (!this.open) return;
        ImGui.SetNextWindowSize(new Vector2(430, 0), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("BGM Split", ref this.open)) this.DrawContents();
        ImGui.End();
    }

    private void DrawContents()
    {
        var changed = false;
        changed |= Toggle("Send the BGM to the player app", this.config.Enabled, v => this.config.Enabled = v);
        changed |= Toggle("Also keep it in the game's own sound", this.config.KeepInGame, v => this.config.KeepInGame = v);
        ImGui.TextDisabled("Leave this off, or the BGM is on your live stream too.");
        ImGui.Separator();
        ImGui.Text("What counts as BGM");
        changed |= Toggle("Music", this.config.Music, v => this.config.Music = v);
        changed |= Toggle("Jingles (fanfares and similar)", this.config.Jingles, v => this.config.Jingles = v);
        changed |= Toggle("Orchestrions in houses", this.config.Orchestrion, v => this.config.Orchestrion = v);
        ImGui.Separator();
        changed |= Toggle("Start the player app with the plugin", this.config.AutoStartPlayer, v => this.config.AutoStartPlayer = v);
        if (changed)
        {
            this.tap.Configure(this.config);
            Interface.SavePluginConfig(this.config);
        }

        if (this.ring.PlayerAlive)
        {
            this.DrawPlayer();
        }
        else
        {
            ImGui.TextColored(Bad, "Player app: not running, so nothing plays the BGM");
            if (ImGui.Button("Start the player app")) this.StartPlayer();
        }

        ImGui.ProgressBar(Math.Clamp(this.tap.Peak, 0f, 1f), new Vector2(-1, 0), $"BGM level ({this.tap.ActiveVoices} playing)");
        this.UpdateRate();
        ImGui.TextDisabled($"Mixer: {this.blocksPerSecond:0} blocks/s (about 188 is normal)");
        ImGui.TextWrapped("Keep the BGM slider in the game's sound settings up and unmuted. At 0 there is nothing to send.");
    }

    private void DrawPlayer()
    {
        if (this.player.Status is not { } status)
        {
            ImGui.TextDisabled("Waiting for the player app...");
            return;
        }

        var device = this.player.Device;
        ImGui.Text("Play the BGM on");
        ImGui.SetNextItemWidth(-90);
        if (ImGui.BeginCombo("##device", device.Length > 0 ? device : "Pick a device"))
        {
            for (var i = 0; i < status.Devices.Length; i++)
            {
                if (ImGui.Selectable($"{status.Devices[i]}##{i}", status.Devices[i] == device) && status.Devices[i] != device)
                    this.player.SetDevice(status.Devices[i]);
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("Refresh")) this.player.RefreshDevices();
        ImGui.TextWrapped("Pick a device you do not listen to. In OBS, record it with Audio Output Capture.");

        var volume = this.player.Volume;
        ImGui.SetNextItemWidth(-90);
        if (ImGui.SliderInt("Volume", ref volume, 0, 100)) this.player.SetVolume(Math.Clamp(volume, 0, 100));

        if (status.Error.Length > 0) ImGui.TextColored(Bad, status.Error);
        else if (device.Length == 0) ImGui.TextColored(Bad, "Pick a device to start");
        else if (!status.Receiving) ImGui.TextColored(Bad, "Player: waiting for the game's sound");
        else ImGui.TextColored(Good, "Player: receiving the BGM");
        ImGui.TextDisabled($"Dropouts: {status.GameDropouts} from the game, {status.PlayerDropouts} from the player");

        if (Toggle("Show the player window", this.config.ShowPlayerWindow, v => this.config.ShowPlayerWindow = v))
        {
            this.player.ShowWindow(this.config.ShowPlayerWindow);
            Interface.SavePluginConfig(this.config);
        }

        ImGui.TextDisabled("Only needed for OBS's Application Audio Capture.");
        ImGui.Separator();
    }

    private void UpdateRate()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(this.rateTime, now).TotalSeconds;
        if (elapsed < 1) return;
        var blocks = this.tap.BlocksRendered;
        if (elapsed < 5) this.blocksPerSecond = (blocks - this.rateBlocks) / elapsed;
        this.rateBlocks = blocks;
        this.rateTime = now;
    }

    private static bool Toggle(string label, bool value, Action<bool> set)
    {
        if (!ImGui.Checkbox(label, ref value)) return false;
        set(value);
        return true;
    }
}
