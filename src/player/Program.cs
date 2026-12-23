using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;

namespace BgmSplit;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, PlayerSignals.InstanceName, out var first);
        if (!first) return;
        AudioPriority.RaiseProcess();
        ApplicationConfiguration.Initialize();
        Application.Run(new PlayerForm());
    }
}

internal sealed record Settings(string Device, int Volume);

internal sealed class PlayerForm : Form
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "pluginConfigs", "BgmSplit", "player.json");

    private const int OldNameLength = 31;

    private readonly BgmRing ring = new();
    private readonly EventWaitHandle stop = new(false, EventResetMode.ManualReset, PlayerSignals.StopName);
    private readonly RingReader reader;
    private readonly ComboBox devices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
    private readonly TrackBar volume = new() { Maximum = 100, TickFrequency = 10, Width = 340 };
    private readonly Label volumeLabel = new() { AutoSize = true };
    private readonly ProgressBar meter = new() { Width = 340, Height = 14 };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(340, 0) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private AudioOutput? output;
    private string error = "";
    private float gain = 1f;
    private float peak;
    private bool loading = true;

    public PlayerForm()
    {
        this.reader = new RingReader(this.ring, AudioOutput.SampleRate);
        this.Text = "BGM Split Player";
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.AutoSize = true;
        this.AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var refresh = new Button { Text = "Refresh list", AutoSize = true };
        refresh.Click += (_, _) => this.LoadDevices((this.devices.SelectedItem as AudioDevice)?.Name);
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12), WrapContents = false };
        panel.Controls.AddRange([
            new Label { Text = "Play the BGM on", AutoSize = true }, this.devices, refresh,
            new Label { Text = "Pick a device you do not listen to. Whatever plays on it is what OBS records as BGM.", AutoSize = true, MaximumSize = new Size(340, 0) },
            this.volumeLabel, this.volume, this.meter, this.status]);
        this.Controls.Add(panel);

        var saved = LoadSettings();
        this.volume.Value = Math.Clamp(saved.Volume, 0, 100);
        this.ApplyVolume();
        this.LoadDevices(saved.Device);
        this.loading = false;
        this.OpenDevice();

        this.devices.SelectedIndexChanged += (_, _) => { if (!this.loading) { this.OpenDevice(); this.Save(); } };
        this.volume.ValueChanged += (_, _) => { this.ApplyVolume(); this.Save(); };
        this.devices.MouseWheel += (_, e) => { if (!this.devices.DroppedDown) ((HandledMouseEventArgs)e).Handled = true; };
        this.timer.Tick += (_, _) => this.UpdateStatus();
        this.timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        this.timer.Stop();
        this.output?.Dispose();
        this.ring.Dispose();
        this.stop.Dispose();
        base.OnFormClosed(e);
    }

    private static Settings LoadSettings()
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings("", 100);
        }
        catch (Exception)
        {
            return new Settings("", 100);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings((this.devices.SelectedItem as AudioDevice)?.Name ?? "", this.volume.Value)));
        }
        catch (Exception e)
        {
            this.error = "Could not save the settings: " + e.Message;
        }
    }

    private void LoadDevices(string? selected)
    {
        this.loading = true;
        this.devices.Items.Clear();
        var found = AudioOutput.GetDevices();
        this.devices.Items.AddRange(found.ToArray<object>());
        this.devices.SelectedIndex = FindDevice(found, selected);
        this.loading = false;
        if (this.output is null || this.output.Failed || this.devices.SelectedIndex < 0) this.OpenDevice();
    }

    private static int FindDevice(List<AudioDevice> found, string? name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        var exact = found.FindIndex(d => d.Name == name);
        return exact >= 0 || name.Length < OldNameLength ? exact : found.FindIndex(d => d.Name.StartsWith(name, StringComparison.Ordinal));
    }

    private void OpenDevice()
    {
        this.output?.Dispose();
        this.output = null;
        this.error = "";
        if (this.devices.SelectedItem is not AudioDevice device) return;
        try
        {
            this.output = new AudioOutput(device.Id, this.Fill);
        }
        catch (Exception e)
        {
            this.error = e.Message;
        }
    }

    private void Fill(Span<float> stereo, int buffersBehind)
    {
        this.reader.Fill(stereo, Volatile.Read(ref this.gain), buffersBehind);
        var max = 0f;
        foreach (var sample in stereo) max = Math.Max(max, Math.Abs(sample));
        Volatile.Write(ref this.peak, Math.Max(max, Volatile.Read(ref this.peak) * 0.95f));
    }

    private void ApplyVolume()
    {
        Volatile.Write(ref this.gain, this.volume.Value / 100f);
        this.volumeLabel.Text = $"Volume: {this.volume.Value}%";
    }

    private void UpdateStatus()
    {
        if (this.stop.WaitOne(0))
        {
            this.Close();
            return;
        }

        this.ring.PlayerHeartbeat();
        if (this.output is { Failed: true })
        {
            this.output.Dispose();
            this.output = null;
            this.error = "The device went away. Refresh the list and pick it again.";
        }

        this.meter.Value = this.output is null ? 0 : (int)(Math.Clamp(Volatile.Read(ref this.peak), 0f, 1f) * 100);
        this.status.Text = this.error.Length > 0 ? this.error
            : this.output is null ? "Pick a device to start."
            : !this.reader.Receiving ? "Waiting for the game."
            : $"Receiving from the game. Dropouts: {this.reader.Underruns} from the game, {this.output.Stalls} from this app";
    }
}
