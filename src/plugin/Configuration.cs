using Dalamud.Configuration;

namespace BgmSplit;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public bool KeepInGame { get; set; }
    public bool Music { get; set; } = true;
    public bool Jingles { get; set; } = true;
    public bool Orchestrion { get; set; } = true;
    public bool AutoStartPlayer { get; set; } = true;
    public bool ShowPlayerWindow { get; set; }
}
