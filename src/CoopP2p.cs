using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PVZCard.Coop;

internal static class CoopP2p
{
    private const string Prefix = "PVZP2P1";
    private const float OfferLifetime = 180;
    private const float ConnectTimeout = 30;
    private static readonly List<P2pConnection> hosted = new();
    private static P2pConnection pending;
    private static P2pConnection client;
    private static bool inviting;
    private static float expiresAt;

    internal static string Code { get; private set; }
    internal static string Status { get; private set; }
    internal static bool Pending => pending != null;
    internal static bool CanApplyAnswer => inviting && Pending && Code != null && !pending.HasRemoteDescription;
    internal static bool CanInvite(CoopSession session) => session.IsHost && !session.RunStarting &&
        (session.RunActive ? session.Players.Any(p => !p.host && !p.connected)
            : session.Players.Count < CoopSession.MaxPlayers);

    internal static void Invite(CoopSession session)
    {
        if (!CanInvite(session))
        {
            Status = "没有可用的队友席位";
            return;
        }
        Begin(true, Guid.NewGuid().ToString("N"), null);
    }

    internal static void Accept(CoopSession session, string invitation)
    {
        if (session.Mode != CoopMode.None && !(session.UsingP2p && session.Reconnecting)) return;
        if (!TryReadCode(invitation, "I", out string id, out string description))
        {
            Status = "剪贴板里没有可用的 P2P 邀请";
            return;
        }
        Begin(false, id, description);
    }

    internal static void ApplyAnswer(string answer)
    {
        if (!CanApplyAnswer) return;
        if (!TryReadCode(answer, "A", out string id, out string description) || id != pending.SignalId)
        {
            Status = "应答与当前邀请不匹配";
            return;
        }
        try
        {
            pending.ApplyRemote(description, "answer");
            expiresAt = Time.realtimeSinceStartup + ConnectTimeout;
            Status = "正在建立 P2P 直连…";
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    private static void Begin(bool offer, string id, string description)
    {
        Cancel();
        try
        {
            inviting = offer;
            pending = new P2pConnection(id);
            if (offer) pending.CreateOffer();
            else pending.CreateAnswer(description);
            expiresAt = Time.realtimeSinceStartup + OfferLifetime;
            Status = "正在查找可直连的地址…";
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    internal static void Update(CoopSession session)
    {
        if (!session.IsHost && hosted.Count > 0)
        {
            foreach (var connection in hosted) connection.Dispose();
            hosted.Clear();
        }
        for (int i = hosted.Count - 1; i >= 0; i--)
        {
            var connection = hosted[i];
            float now = Time.realtimeSinceStartup;
            connection.IdleSince = connection.HasOpenStream ? 0 : connection.IdleSince > 0 ? connection.IdleSince : now;
            if (connection.Failed || (connection.IdleSince > 0 && now - connection.IdleSince > P2pConnection.HostedReconnectGrace))
            {
                connection.Dispose();
                hosted.RemoveAt(i);
                continue;
            }
            var channel = connection.TakeOpenStream();
            if (channel != null) session.Server.AttachP2p(channel);
        }

        if (client != null && (client.Failed || !session.UsingP2p || session.Mode != CoopMode.Client))
        {
            client.Dispose();
            client = null;
        }
        if (client != null && session.Reconnecting && session.Link?.Connected != true)
        {
            var channel = client.TakeOpenStream();
            if (channel != null) session.AttachP2p(channel);
        }
        if (pending == null) return;
        if (inviting ? !session.IsHost : session.Mode != CoopMode.None && !session.Reconnecting)
        {
            Cancel();
            return;
        }
        if (pending.Failed || Time.realtimeSinceStartup >= expiresAt)
        {
            Fail(Code == null ? "未能取得 P2P 地址" : "P2P 配对超时，请重新生成邀请");
            return;
        }
        try
        {
            if (Code == null)
            {
                string description = pending.LocalDescription();
                if (description == null) return;
                Code = $"{Prefix}.{(inviting ? "I" : "A")}.{pending.SignalId}." +
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(description));
                Status = inviting ? "邀请已生成，等待队友应答" : "应答已生成，交给房主粘贴";
            }
            var channel = pending.TakeOpenStream();
            if (channel == null) return;
            if (inviting)
            {
                session.Server.AttachP2p(channel);
                hosted.Add(pending);
            }
            else
            {
                client?.Dispose();
                client = pending;
                session.AttachP2p(channel);
            }
            pending = null;
            Code = null;
            Status = "P2P 直连通道已建立";
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    internal static void RetryChannel()
    {
        if (client == null || Pending) return;
        try { client.OpenReconnectChannel(Time.realtimeSinceStartup); }
        catch (Exception ex) { Log.Error("P2P reopen: " + ex.Message); }
    }

    internal static void Cancel()
    {
        pending?.Dispose();
        pending = null;
        Code = null;
        Status = null;
    }

    internal static Action DetachClient()
    {
        var detached = client;
        client = null;
        return detached == null ? null : new Action(detached.Dispose);
    }

    internal static void Reset()
    {
        Cancel();
        client?.Dispose();
        client = null;
        foreach (var connection in hosted) connection.Dispose();
        hosted.Clear();
    }

    private static void Fail(string reason)
    {
        Cancel();
        Status = reason;
        Log.Error("P2P: " + reason);
    }

    private static bool TryReadCode(string code, string kind, out string id, out string description)
    {
        id = null;
        description = null;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 2 * P2pConnection.MaxDescriptionBytes) return false;
        var parts = code.Trim().Split('.');
        if (parts.Length != 4 || parts[0] != Prefix || parts[1] != kind ||
            !Guid.TryParseExact(parts[2], "N", out _)) return false;
        try
        {
            byte[] bytes = Convert.FromBase64String(parts[3]);
            if (bytes.Length >= P2pConnection.MaxDescriptionBytes) return false;
            string sdp = Encoding.UTF8.GetString(bytes);
            if (!sdp.StartsWith("v=0", StringComparison.Ordinal) || !sdp.Contains("m=application ") ||
                !sdp.Contains("a=fingerprint:") || !sdp.Contains("a=candidate:") || sdp.Contains("\0")) return false;
            id = parts[2];
            description = sdp;
            return true;
        }
        catch (FormatException) { return false; }
    }
}
