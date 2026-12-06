# RespawnPatched

Press F1 to instantly revive every dead player, or have them come back automatically after a delay.

## Who needs it

The host must have the mod; the host is the one who actually revives players.

Guests only need it if they want to press the key themselves. A guest's key press is sent to the host, who does the respawn. Guests without the mod still get revived, they just can't trigger it.

Auto-respawn runs entirely on the host, so it works for every player whether or not they have the mod.

## Notes

A from-scratch rewrite for current R.E.P.O. versions, based on [Respawn](https://thunderstore.io/c/repo/p/ShaderLaze/Respawn/) by ShaderLaze. If you have the original installed, remove it first, since both use the same plugin ID.

## Configuration

Settings

- **RespawnAtDeathPosition**: Respawn players where they died (true) or at the truck spawn point (false). Default false.
- **RespawnHealAmount**: HP restored on respawn, on top of the 1 HP the game's revive gives. Default 19.
- **ActivationKey**: Key that respawns all dead players. Each player sets their own. Default F1.
- **ShowMessages**: Show the respawn countdown and key-press results on your screen. Each player sets their own. Default true.
- **AllowGuestRespawn**: Let guests who have the mod respawn everyone with their key. Default true.

Auto Respawn

- **Enabled**: Respawn dead players automatically. Default false.
- **DelaySeconds**: Seconds a player stays dead before respawning. Default 10.

While auto-respawn is on, everyone being dead no longer ends the run: they all respawn right away instead of waiting out the delay.

Everything except ActivationKey and ShowMessages is read from the host's config.

Players without the mod are still respawned, but see no countdown or messages.
