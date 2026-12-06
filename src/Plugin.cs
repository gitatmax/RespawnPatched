using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Realtime;
using UnityEngine;

namespace RespawnMod;

// Rewrite of ShaderLaze's Respawn 1.2.4 for current R.E.P.O. versions.
// GUID and config keys are unchanged so existing configs carry over.
[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
public class Plugin : BaseUnityPlugin
{
    public const string PluginGUID = "ShaderLaze.Respawn";
    public const string PluginName = "Respawn";
    public const string PluginVersion = "1.3.0";

    internal static ManualLogSource Log = null!;
    internal static ConfigEntry<bool> RespawnAtDeathPosition = null!;
    internal static ConfigEntry<int> RespawnHealAmount = null!;
    internal static ConfigEntry<KeyCode> ActivationKey = null!;
    internal static ConfigEntry<bool> AllowGuestRespawn = null!;
    internal static ConfigEntry<bool> ShowMessages = null!;
    internal static ConfigEntry<bool> AutoRespawn = null!;
    internal static ConfigEntry<float> AutoRespawnDelay = null!;

    private void Awake()
    {
        Log = Logger;
        RespawnAtDeathPosition = Config.Bind("Settings", "RespawnAtDeathPosition", false,
            "Respawn players where they died (true) or at the truck spawn point (false).");
        RespawnHealAmount = Config.Bind("Settings", "RespawnHealAmount", 19,
            "HP restored on respawn, on top of the 1 HP the game's revive gives.");
        ActivationKey = Config.Bind("Settings", "ActivationKey", KeyCode.F1,
            "Key that respawns all dead players. Each player can set their own.");
        AllowGuestRespawn = Config.Bind("Settings", "AllowGuestRespawn", true,
            "Host setting. Let guests who have the mod respawn everyone with their own key.");
        ShowMessages = Config.Bind("Settings", "ShowMessages", true,
            "Show respawn messages on your screen: the countdown while you are dead, "
            + "and what your key press did.");
        AutoRespawn = Config.Bind("Auto Respawn", "Enabled", false,
            "Host setting. Respawn dead players automatically after a delay. "
            + "While this is on, everyone being dead no longer ends the run.");
        AutoRespawnDelay = Config.Bind("Auto Respawn", "DelaySeconds", 10f,
            new ConfigDescription(
                "Host setting. Seconds a player stays dead before respawning automatically. "
                + "If everyone is dead they respawn right away.",
                new AcceptableValueRange<float>(0f, 600f)));

        Net.Init();

        // The plugin's own GameObject doesn't reliably get Update calls in
        // R.E.P.O., so poll the key from a hidden object that survives scene
        // loads, as the original did.
        var updater = new GameObject("RespawnUpdater") { hideFlags = HideFlags.HideAndDontSave };
        updater.AddComponent<RespawnUpdater>();
        DontDestroyOnLoad(updater);

        Log.LogInfo($"{PluginName} {PluginVersion} loaded. Activation key: {ActivationKey.Value}");
    }

    private void OnDestroy() => Net.Shutdown();
}

public class RespawnUpdater : MonoBehaviour
{
    // Where the game parks a death head that isn't in play.
    private static readonly Vector3 ParkedHeadPosition = new(0f, 3000f, 0f);

    // Minimum gap between respawn requests, on both the sending guest and
    // the receiving host, so a held or mashed key can't flood the room.
    private const float RequestCooldown = 1f;

    // If a revive didn't take (the death head wasn't ready yet), wait this
    // long before auto-respawn tries that player again.
    private const float AutoRetryInterval = 2f;

    // A player must have been dead this long before anything revives them.
    // The game takes about half a second to finish the death and move the
    // death head to the body; reviving earlier puts the player at the head's
    // off-map parking spot, where they fall forever.
    private const float MinDeadTime = 1.5f;

    private sealed class PendingRespawn
    {
        public float DeadSince;
        public float DueAt;
        public float RetryAt;
        // The DueAt the player's screen is counting down to, if any.
        public float? ShownDueAt;
    }

    // How long a guest waits for the host to answer a key press before
    // concluding the host doesn't have the mod.
    private const float ReplyTimeout = 2.5f;
    private const float MessageDuration = 3f;

    private readonly Dictionary<PlayerAvatar, PendingRespawn> _pending = new();
    private float _nextRequestTime;
    private float _nextGuestRequestAccepted;
    private bool _holdingWipeCheck;

    // On-screen state for the local player. Times are Time.time for the
    // countdown (it follows the game clock, like the host's timer) and
    // unscaled time for messages.
    private float _countdownDueAt = -1f;
    private string _message = "";
    private float _messageUntil;
    private float _awaitingReplyUntil = -1f;
    private GUIStyle? _textStyle;

    private void OnEnable()
    {
        Net.RespawnRequested += OnGuestRequest;
        Net.NoticeReceived += OnNotice;
    }

    private void OnDisable()
    {
        Net.RespawnRequested -= OnGuestRequest;
        Net.NoticeReceived -= OnNotice;
    }

    private void Update()
    {
        if (Input.GetKeyDown(Plugin.ActivationKey.Value))
            OnKeyPressed();

        if (_awaitingReplyUntil >= 0f && Time.unscaledTime > _awaitingReplyUntil)
        {
            _awaitingReplyUntil = -1f;
            ShowMessage("No answer. The host needs the Respawn mod too.");
        }

        // The countdown only means something while the local player is dead.
        if (_countdownDueAt >= 0f && (PlayerAvatar.instance == null || !PlayerAvatar.instance.deadSet))
            _countdownDueAt = -1f;

        if (InGame() && SemiFunc.IsMasterClientOrSingleplayer())
            TrackDeaths();
        else
            _pending.Clear();

        AutoRespawnTick();
    }

    // Host: remember when each dead player died.
    private void TrackDeaths()
    {
        float now = Time.time;
        bool anyDead = false;
        foreach (PlayerAvatar player in GameDirector.instance.PlayerList)
        {
            if (player == null)
                continue;
            if (!player.deadSet)
            {
                _pending.Remove(player);
                continue;
            }
            anyDead = true;
            if (!_pending.ContainsKey(player))
            {
                _pending[player] = new PendingRespawn
                {
                    DeadSince = now,
                    DueAt = now + Mathf.Max(Plugin.AutoRespawnDelay.Value, MinDeadTime),
                };
            }
        }
        // Also drops entries for players who left.
        if (!anyDead)
            _pending.Clear();
    }

    private void OnKeyPressed()
    {
        // Outside a level (main menu, loading) there is nobody to respawn.
        if (!InGame())
            return;

        if (SemiFunc.IsMasterClientOrSingleplayer())
        {
            OnNotice(Notice.Result, RespawnAllDeadPlayers());
            return;
        }

        // Guest: ask the host to do it.
        if (Time.unscaledTime < _nextRequestTime)
            return;
        _nextRequestTime = Time.unscaledTime + RequestCooldown;
        _awaitingReplyUntil = Time.unscaledTime + ReplyTimeout;
        Net.RequestRespawn();
        Plugin.Log.LogInfo("Asked the host to respawn dead players.");
    }

    // ---- On-screen messages ----

    // Runs on whoever the notice is for: called directly for the host's own
    // player, and from the network for guests.
    private void OnNotice(Notice notice, float value)
    {
        switch (notice)
        {
            case Notice.Countdown:
                _countdownDueAt = value < 0f ? -1f : Time.time + value;
                break;
            case Notice.Result:
                _awaitingReplyUntil = -1f;
                int count = Mathf.RoundToInt(value);
                ShowMessage(count switch
                {
                    0 => "Nobody is ready to respawn.",
                    1 => "Respawned 1 player.",
                    _ => $"Respawned {count} players.",
                });
                break;
            case Notice.Denied:
                _awaitingReplyUntil = -1f;
                ShowMessage("The host has guest respawns turned off.");
                break;
        }
    }

    private void ShowMessage(string text)
    {
        _message = text;
        _messageUntil = Time.unscaledTime + MessageDuration;
    }

    // Host: put a notice on one player's screen.
    private void Notify(PlayerAvatar player, Notice notice, float value)
    {
        if (player.isLocal || !SemiFunc.IsMultiplayer())
            OnNotice(notice, value);
        else if (player.photonView != null && player.photonView.Owner != null)
            Net.SendNotice(player.photonView.Owner, notice, value);
    }

    // Drawn with IMGUI rather than the game's HUD, which is hidden or
    // repurposed while the player is dead and spectating.
    private void OnGUI()
    {
        if (!Plugin.ShowMessages.Value || Event.current.type != EventType.Repaint)
            return;

        if (_countdownDueAt >= 0f)
        {
            float left = _countdownDueAt - Time.time;
            // A countdown stuck well past zero means the respawn isn't
            // coming (say, the host left); stop showing it.
            if (left > -3f)
                DrawText(left > 0f ? $"Respawning in {Mathf.CeilToInt(left)}" : "Respawning...", 0.70f);
        }

        if (Time.unscaledTime < _messageUntil)
            DrawText(_message, 0.76f);
    }

    private void DrawText(string text, float heightFraction)
    {
        _textStyle ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
        };
        _textStyle.fontSize = Mathf.Max(14, Screen.height / 34);

        var rect = new Rect(0f, Screen.height * heightFraction, Screen.width, _textStyle.fontSize * 1.6f);
        var shadow = new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height);
        _textStyle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        GUI.Label(shadow, text, _textStyle);
        _textStyle.normal.textColor = Color.white;
        GUI.Label(rect, text, _textStyle);
    }

    // Runs on the host when a guest presses their key.
    private void OnGuestRequest(Player? sender)
    {
        string who = sender?.NickName ?? "a guest";
        if (!Plugin.AllowGuestRespawn.Value)
        {
            Plugin.Log.LogInfo($"Ignored respawn request from {who}: AllowGuestRespawn is off.");
            if (sender != null)
                Net.SendNotice(sender, Notice.Denied, 0f);
            return;
        }
        if (!InGame() || Time.unscaledTime < _nextGuestRequestAccepted)
            return;
        _nextGuestRequestAccepted = Time.unscaledTime + RequestCooldown;

        Plugin.Log.LogInfo($"Respawn requested by {who}.");
        int count = RespawnAllDeadPlayers();
        if (sender != null)
            Net.SendNotice(sender, Notice.Result, count);
    }

    private static bool InGame() =>
        GameDirector.instance != null && GameDirector.instance.PlayerList != null;

    private static bool IsDead(PlayerAvatar? player) =>
        player != null && player.deadSet;

    // A dead player can only be revived once their death head is in play:
    // the revive puts them wherever the head is.
    private bool CanRespawn(PlayerAvatar player) =>
        player.playerDeathHead != null
        && player.playerDeathHead.triggered
        && player.playerDeathHead.transform.position != ParkedHeadPosition
        && _pending.TryGetValue(player, out PendingRespawn? pending)
        && Time.time - pending.DeadSince >= MinDeadTime;

    private int RespawnAllDeadPlayers()
    {
        if (!InGame())
            return 0;

        int count = 0;
        foreach (PlayerAvatar player in GameDirector.instance.PlayerList.ToArray())
        {
            if (!IsDead(player) || !CanRespawn(player))
                continue;
            if (RespawnPlayer(player))
                count++;
        }
        Plugin.Log.LogInfo($"Respawned {count} dead player(s).");
        return count;
    }

    // ---- Auto respawn (host only) ----

    private void AutoRespawnTick()
    {
        bool active = Plugin.AutoRespawn.Value
            && InGame()
            && RunManager.instance != null
            && SemiFunc.IsMasterClientOrSingleplayer()
            && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop())
            && !WipeCheck.Restarting();

        if (!active)
        {
            // Auto-respawn was switched off (or the level ended) with
            // countdowns on screen: take them down.
            foreach (KeyValuePair<PlayerAvatar, PendingRespawn> entry in _pending)
            {
                if (entry.Value.ShownDueAt == null || entry.Key == null)
                    continue;
                entry.Value.ShownDueAt = null;
                Notify(entry.Key, Notice.Countdown, -1f);
            }
            ReleaseWipeCheck();
            return;
        }

        List<PlayerAvatar> players = GameDirector.instance.PlayerList;
        bool anyDead = false;
        bool allDead = players.Count > 0;
        foreach (PlayerAvatar player in players)
        {
            if (IsDead(player))
                anyDead = true;
            else
                allDead = false;
        }

        if (!anyDead)
        {
            ReleaseWipeCheck();
            return;
        }

        // With everyone dead the game fails the level, in the worst case on
        // the very frame the last player's body is disabled. Hold that check
        // off until someone is back up.
        if (allDead)
            HoldWipeCheck();
        else
            ReleaseWipeCheck();

        float now = Time.time;
        foreach (PlayerAvatar player in players.ToArray())
        {
            if (!IsDead(player) || !_pending.TryGetValue(player, out PendingRespawn? pending))
                continue;

            // With everyone dead nobody waits out the delay.
            if (allDead)
                pending.DueAt = Mathf.Min(pending.DueAt, pending.DeadSince + MinDeadTime);

            // Start (or correct) the countdown on the dead player's screen.
            if (pending.ShownDueAt != pending.DueAt)
            {
                pending.ShownDueAt = pending.DueAt;
                Notify(player, Notice.Countdown, Mathf.Max(0f, pending.DueAt - now));
            }

            if (now < pending.RetryAt || now < pending.DueAt || !CanRespawn(player))
                continue;

            pending.RetryAt = now + AutoRetryInterval;
            RespawnPlayer(player);
        }
    }

    private void HoldWipeCheck()
    {
        if (_holdingWipeCheck)
            return;
        if (WipeCheck.SetDisabled(true))
            _holdingWipeCheck = true;
    }

    private void ReleaseWipeCheck()
    {
        if (!_holdingWipeCheck)
            return;
        _holdingWipeCheck = false;
        // During a level change the game sets this flag itself and resets it
        // when the next level starts; leave it alone then.
        if (RunManager.instance != null && !WipeCheck.Restarting())
            WipeCheck.SetDisabled(false);
    }

    // ---- Respawning one player ----

    // PlayerAvatar.Spawn gained a third (_debug) parameter in a game update,
    // which broke the original build with MissingMethodException. Calling it
    // through reflection works with either signature; any parameters past
    // position and rotation get their default value.
    private static readonly MethodInfo? SpawnMethod = typeof(PlayerAvatar)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(m => m.Name == "Spawn")
        .Where(m =>
        {
            ParameterInfo[] p = m.GetParameters();
            return p.Length >= 2
                && p[0].ParameterType == typeof(Vector3)
                && p[1].ParameterType == typeof(Quaternion)
                && p.Skip(2).All(x => x.HasDefaultValue);
        })
        .OrderBy(m => m.GetParameters().Length)
        .FirstOrDefault();

    private static bool Spawn(PlayerAvatar player, Vector3 position, Quaternion rotation)
    {
        if (SpawnMethod == null)
        {
            Plugin.Log.LogError("PlayerAvatar.Spawn(Vector3, Quaternion, ...) not found; the game changed again.");
            return false;
        }
        ParameterInfo[] parameters = SpawnMethod.GetParameters();
        object?[] args = new object?[parameters.Length];
        args[0] = position;
        args[1] = rotation;
        for (int i = 2; i < parameters.Length; i++)
            args[i] = parameters[i].DefaultValue;
        SpawnMethod.Invoke(player, args);
        return true;
    }

    private static bool RespawnPlayer(PlayerAvatar player)
    {
        if (Plugin.RespawnAtDeathPosition.Value)
        {
            // Revive() calls the RPC directly in singleplayer; the original
            // sent a raw Photon RPC here.
            player.Revive(false);
        }
        else
        {
            SpawnPoint[] spawnPoints = FindObjectsOfType<SpawnPoint>();
            if (spawnPoints.Length == 0)
            {
                Plugin.Log.LogWarning("No spawn points found.");
                return false;
            }
            Transform spawn = spawnPoints[Random.Range(0, spawnPoints.Length)].transform;
            player.Revive(false);
            if (!Spawn(player, spawn.position, spawn.rotation))
                return false;
            // Revive teleports the player's tumble body to the death head,
            // and a tumbling player follows that body. Bring it along, or a
            // player who died mid-tumble (say, falling into a pit) is dragged
            // straight back to where they died.
            if (player.tumble != null && player.tumble.physGrabObject != null)
                player.tumble.physGrabObject.Teleport(spawn.position, spawn.rotation);
        }

        int heal = Plugin.RespawnHealAmount.Value;
        if (heal > 0)
            player.playerHealth.HealOther(heal, true);

        Plugin.Log.LogInfo($"Respawned player: {player.playerName}");
        return true;
    }
}

// RunManager fails the level as soon as every player is disabled. These two
// fields aren't in the game libs this mod compiles against, so they're
// reached by reflection; if a game update renames them, auto-respawn still
// works but a full wipe ends the run as in the base game.
internal static class WipeCheck
{
    private const BindingFlags Flags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly FieldInfo? DisabledField =
        typeof(RunManager).GetField("allPlayersDeadCheckDisabled", Flags);
    private static readonly FieldInfo? RestartingField =
        typeof(RunManager).GetField("restarting", Flags);

    private static bool _warned;

    public static bool Restarting() =>
        RunManager.instance != null
        && RestartingField?.GetValue(RunManager.instance) is true;

    public static bool SetDisabled(bool disabled)
    {
        if (DisabledField == null || RunManager.instance == null)
        {
            if (DisabledField == null && !_warned)
            {
                _warned = true;
                Plugin.Log.LogWarning(
                    "RunManager.allPlayersDeadCheckDisabled not found; a full wipe will still end the run.");
            }
            return false;
        }
        DisabledField.SetValue(RunManager.instance, disabled);
        return true;
    }
}
