# BGM Split

Takes the real BGM out of FFXIV's sound and plays it through a small separate app, so OBS can put it on the VOD only.

| OBS source       | Live (track 1) | VOD (track 2) |
| ---------------- | -------------- | ------------- |
| Game             | yes            | yes           |
| Mic              | yes            | yes           |
| Spotify          | yes            | no            |
| BGM Split Player | no             | yes           |

## Install

1. Put this folder somewhere permanent.
2. In game, type `/xlsettings`, open **Experimental**, and under **Dev Plugin Locations** add the full path to `dist\BgmSplit.dll`. Press **+**, then save.
3. Type `/xlplugins`, open **Dev Tools > Installed Dev Plugins** and enable **BGM Split**.
4. The **BGM Split Player** window opens. Pick an output you do not listen to. "Steam Streaming Speakers" is a good choice.
5. In the game's sound settings, keep the BGM slider **up and unmuted**. At 0 there is nothing to send.
6. Type `/bgmsplit` in game. The level bar should move while music plays.

You will no longer hear the BGM yourself. That is what keeps it off the live stream.

## OBS

1. In **Settings > Audio**, disable Desktop Audio. It would mix everything together again.
2. Add three **Application Audio Capture** sources: the game, Spotify, and BGM Split Player.
   If your game capture source has its own "Capture Audio" option, use that or a separate source, not both.
3. In **Edit > Advanced Audio Properties**, tick the tracks as in the table above. Untick everything else.
4. In **Settings > Output**, choose Output Mode **Advanced**. On the Streaming tab, set Audio Track to **1** and Twitch VOD Track to **2**. This option only shows when the stream service is Twitch.
5. Do a short private test first. OBS can record tracks 1 and 2 to a file (Recording tab) so you can listen to each.

## Known limits

- Pre-rendered movies have their music mixed into the video sound, so it stays in the game audio.
- The BGM skips the game's underwater and muffling filters, and the master volume.
- Music that the game speeds up or slows down may sound rough, because its pitch correction is skipped too.
