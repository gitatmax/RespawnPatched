using System;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;

namespace RespawnMod;

internal enum Notice : byte
{
    // Value: seconds until the recipient is auto-respawned; negative cancels.
    Countdown = 0,
    // Value: how many players the recipient's key press respawned.
    Result = 1,
    // The host has AllowGuestRespawn turned off.
    Denied = 2,
}

// The game drops revive, spawn and heal RPCs that don't come from the host,
// so a guest can't respawn anyone directly. Instead a guest's key press is
// sent to the host as a custom Photon event, and the host does the respawn.
//
// Trade-off: the guest needs the mod (to send the request) and so does the
// host (to act on it).
internal static class Net
{
    // Custom Photon event codes must be 0-199 (200+ are reserved by Photon).
    // EventSounds uses 71. Change this only if it clashes with another mod.
    private const byte RespawnRequestEventCode = 72;

    // Host -> one player: something to show on their screen (see Notice).
    private const byte NoticeEventCode = 73;

    private static bool _listening;

    // Raised on a client when the host sends it a notice.
    public static event Action<Notice, float>? NoticeReceived;

    // Raised on the host when a guest asks for a respawn.
    public static event Action<Player?>? RespawnRequested;

    public static void Init()
    {
        if (_listening)
            return;
        PhotonNetwork.NetworkingClient.EventReceived += OnEvent;
        _listening = true;
    }

    public static void Shutdown()
    {
        if (!_listening)
            return;
        if (PhotonNetwork.NetworkingClient != null)
            PhotonNetwork.NetworkingClient.EventReceived -= OnEvent;
        _listening = false;
    }

    // Called on a guest's client.
    public static void RequestRespawn()
    {
        if (!PhotonNetwork.InRoom)
            return;
        PhotonNetwork.RaiseEvent(
            RespawnRequestEventCode,
            null,
            new RaiseEventOptions { Receivers = ReceiverGroup.MasterClient },
            SendOptions.SendReliable);
    }

    // Called on the host.
    public static void SendNotice(Player target, Notice notice, float value)
    {
        if (!PhotonNetwork.InRoom)
            return;
        PhotonNetwork.RaiseEvent(
            NoticeEventCode,
            new object[] { (byte)notice, value },
            new RaiseEventOptions { TargetActors = new[] { target.ActorNumber } },
            SendOptions.SendReliable);
    }

    private static void OnEvent(EventData photonEvent)
    {
        if (photonEvent.Code == NoticeEventCode)
        {
            // Only the host's word counts.
            if (PhotonNetwork.MasterClient == null
                || photonEvent.Sender != PhotonNetwork.MasterClient.ActorNumber)
                return;
            if (photonEvent.CustomData is object[] data && data.Length == 2
                && data[0] is byte kind && data[1] is float value)
                NoticeReceived?.Invoke((Notice)kind, value);
            return;
        }

        if (photonEvent.Code != RespawnRequestEventCode)
            return;
        if (!PhotonNetwork.IsMasterClient)
            return;

        Player? sender = PhotonNetwork.CurrentRoom?.GetPlayer(photonEvent.Sender);
        RespawnRequested?.Invoke(sender);
    }
}
