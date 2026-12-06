# Changelog

## 1.3.0

- Guests who have the mod can now respawn everyone with their own key. The press is sent to the host, who does the respawn; the host can turn this off with `AllowGuestRespawn`.
- On-screen messages: a countdown while you wait for an auto-respawn, and what your key press did (how many players came back, or why nothing happened). Turn them off with `ShowMessages`.
- Nothing revives a player in the first 1.5 seconds after they die. Reviving sooner could drop them out of the map.
- Added auto-respawn (`Auto Respawn` section, off by default): dead players come back after `DelaySeconds`. While it is on, everyone being dead no longer ends the run; they respawn right away instead.

## 1.2.5

- Rewritten from scratch, based on the original by ShaderLaze.
- Fixed respawning doing nothing on current R.E.P.O. versions (`PlayerAvatar.Spawn` gained a parameter, so every key press threw `MissingMethodException`).
- Respawning at the death position now works in singleplayer and also restores `RespawnHealAmount` HP; before, the heal only applied to truck respawns.
- Pressing the key in the main menu no longer throws.
- Guests pressing the key get a log line instead of sending revives the game rejects.
- Config descriptions are in English.

## 1.2.4

- Original release by ShaderLaze.
