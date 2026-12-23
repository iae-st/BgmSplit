# BGM Split

A Dalamud plugin that takes the BGM out of FFXIV's sound and plays it through a small hidden app, so OBS can put it on the VOD only.

| OBS source | Live (track 1) | VOD (track 2) |
|---|---|---|
| Game | yes | yes |
| Mic | yes | yes |
| Spotify | yes | no |
| BGM device | no | yes |

## Install

1. In game, type `/xlsettings` and open **Experimental**.
2. Under **Custom Plugin Repositories**, add this link, press **+** and save:

   ```
   https://raw.githubusercontent.com/iae-st/DalamudPlugins/main/pluginmaster.json
   ```

3. Type `/xlplugins`, search for **BGM Split** and install it.
4. Type `/bgmsplit` and pick an output that you do not listen to and nothing else plays on, such as "Steam Streaming Speakers" or a virtual cable.
5. In the game's sound settings, keep the BGM slider **up and unmuted**. At 0 there is nothing to send.
6. The level bar in the `/bgmsplit` window should move while music plays.

You will no longer hear the BGM yourself unless the player uses an output you listen to. That is what keeps it off the live stream.

The player closes when the plugin is turned off, updated, or the game closes.

## OBS

1. In **Settings > Audio**, disable Desktop Audio. It would mix everything together again.
2. Add an **Application Audio Capture** source for the game and one for Spotify.
   If your game capture source has its own "Capture Audio" option, use that or a separate source, not both.
3. For the BGM, add an **Audio Output Capture** source and choose the device you picked in `/bgmsplit`.
   Application Audio Capture can start crackling on long streams. If you want to use it for the BGM anyway, turn on **Show the player window** in `/bgmsplit`, because OBS lists apps by their window.
4. In **Edit > Advanced Audio Properties**, tick the tracks as in the table above. Untick everything else.
5. In **Settings > Output**, choose Output Mode **Advanced**. On the Streaming tab, set Audio Track to **1** and Twitch VOD Track to **2**. This option only shows when the stream service is Twitch.
6. To test without going live, record tracks 1 and 2 to an MKV file (Recording tab) and switch between them in VLC.

## Known limits

- Pre-rendered movies have their music mixed into the video sound, so it stays in the game audio.
- The BGM skips the game's underwater and muffling filters, equalizer, and master volume.
- Music that the game speeds up or slows down may sound rough, because its pitch correction is skipped too.
- A game patch can break it until Dalamud and the plugin update.
- One game client at a time.

## Development

Needs the .NET 10 SDK and a Dalamud installation from XIVLauncher.

```
dotnet build src/plugin/BgmSplit.csproj -c Release
```

To test a local build, add the full path of `src\plugin\bin\Release\BgmSplit.dll` under **Dev Plugin Locations** in `/xlsettings`, and turn off the installed version first.

## Release a new version

Push a tag such as `v1.1.0`. GitHub builds it and creates the release. The plugin list picks it up within about an hour, or right away if you run its **Update list** workflow by hand.
