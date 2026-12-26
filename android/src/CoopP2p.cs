using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static class CoopP2p
{
    private const string Prefix = "PVZP2P1";
    private static readonly List<P2pConnection> Hosted = new();
    private static P2pConnection? _pending, _client;
    private static bool _offering;
    private static float _expires, _retryAt;

    internal static string Status { get; private set; } = "";
    internal static string? Code { get; private set; }
    internal static bool CanApplyAnswer => _offering && Code != null && _pending is { HasRemoteDescription: false };

    internal static void Invite()
    {
        if (CoopRuntime.Host?.CanInviteP2p == true)
            Begin(true, Guid.NewGuid().ToString("N"), null);
        else
            Status = "没有可用的队友席位";
    }

    internal static void Accept(string invitation)
    {
        if (CoopRuntime.IsConnected || CoopSession.RunActive && CoopRuntime.Client?.UsesP2p != true)
            return;
        if (TryParse(invitation, "I", out var id, out var sdp))
            Begin(false, id, sdp);
        else
            Status = "剪贴板里没有可用的 P2P 邀请";
    }

    internal static void ApplyAnswer(string answer)
    {
        if (!CanApplyAnswer)
            return;
        var pending = _pending!;
        if (!TryParse(answer, "A", out var id, out var sdp) || id != pending.SignalId)
        {
            Status = "应答与当前邀请不匹配";
            return;
        }
        try
        {
            pending.ApplyRemote(sdp, "answer");
            _expires = Time.realtimeSinceStartup + 30f;
            Status = "正在建立 P2P 直连…";
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private static void Begin(bool offering, string id, string? offer)
    {
        Cancel();
        try
        {
            _offering = offering;
            _pending = new P2pConnection(id);
            if (offering) _pending.CreateOffer();
            else _pending.CreateAnswer(offer!);
            _expires = Time.realtimeSinceStartup + 180f;
            Status = "正在查找可直连的地址…";
        }
        catch (Exception e) { Fail(e.Message); }
    }

    internal static void Tick()
    {
        var host = CoopRuntime.Host;
        float now = Time.realtimeSinceStartup;
        for (int index = Hosted.Count - 1; index >= 0; index--)
        {
            var connection = Hosted[index];
            connection.IdleSince = connection.HasOpenStream ? 0 : connection.IdleSince > 0 ? connection.IdleSince : now;
            if (host == null || connection.Failed || connection.IdleSince > 0 && now - connection.IdleSince > P2pConnection.HostedReconnectGrace)
            {
                connection.Dispose();
                Hosted.RemoveAt(index);
            }
            else if (connection.TakeOpenStream() is { } incoming)
                host.AttachP2p(incoming);
        }

        if (_client?.Failed == true)
        {
            _client.Dispose();
            _client = null;
            Status = "P2P 已断开，请交换新邀请";
        }
        if (_client != null && CoopRuntime.Client is { Connected: false, Connecting: false })
        {
            if (_client.TakeOpenStream() is { } reopened)
                CoopPlugin.AttachP2p(reopened);
            else if (CoopSession.RunActive && CoopPlugin.Settings.AutoReconnect && now >= _retryAt)
                RetryChannel();
        }

        if (_pending is not { } pending)
            return;
        if (_offering ? host == null : CoopRuntime.IsConnected)
        {
            Cancel();
            return;
        }
        if (pending.Failed || now >= _expires)
        {
            Fail(Code == null ? "未能取得 P2P 地址" : "P2P 配对超时，请重新生成邀请");
            return;
        }

        try
        {
            if (Code == null && pending.LocalDescription() is { } sdp)
            {
                Code = $"{Prefix}.{(_offering ? "I" : "A")}.{pending.SignalId}." +
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(sdp));
                Status = _offering ? "复制邀请给队友" : "复制应答给房主";
            }
            if (pending.TakeOpenStream() is not { } stream)
                return;
            if (_offering)
            {
                host!.AttachP2p(stream);
                Hosted.Add(pending);
            }
            else
            {
                _client?.Dispose();
                _client = pending;
                _retryAt = now + 4f;
                CoopPlugin.AttachP2p(stream);
            }
            _pending = null;
            Code = null;
            Status = "P2P 直连通道已建立";
        }
        catch (Exception e) { Fail(e.Message); }
    }

    internal static void RetryChannel()
    {
        float now = Time.realtimeSinceStartup;
        _retryAt = now + 4f;
        if (_pending != null || _client == null)
            return;
        try { _client.OpenReconnectChannel(now); }
        catch (Exception e) { Status = e.Message; }
    }

    internal static void Cancel()
    {
        _pending?.Dispose();
        _pending = null;
        Code = null;
        Status = "";
    }

    internal static Action? DetachClient()
    {
        var detached = _client;
        _client = null;
        return detached == null ? null : new Action(detached.Dispose);
    }

    internal static void Reset(bool drainHosted = false)
    {
        Cancel();
        _client?.Dispose();
        _client = null;
        foreach (var connection in Hosted)
            if (drainHosted) connection.DisposeAfterDrain();
            else connection.Dispose();
        Hosted.Clear();
    }

    private static void Fail(string reason)
    {
        Cancel();
        Status = reason;
        CoopPlugin.Logger.LogWarning($"[coop] P2P: {reason}");
    }

    private static bool TryParse(string code, string kind, out string id, out string sdp)
    {
        id = sdp = "";
        if (string.IsNullOrWhiteSpace(code) || code.Length > 2 * P2pConnection.MaxDescriptionBytes)
            return false;
        var parts = code.Trim().Split('.');
        if (parts.Length != 4 || parts[0] != Prefix || parts[1] != kind || !Guid.TryParseExact(parts[2], "N", out _))
            return false;
        try
        {
            var bytes = Convert.FromBase64String(parts[3]);
            if (bytes.Length >= P2pConnection.MaxDescriptionBytes)
                return false;
            sdp = Encoding.UTF8.GetString(bytes);
            if (!sdp.StartsWith("v=0", StringComparison.Ordinal) || !sdp.Contains("m=application ") ||
                !sdp.Contains("a=fingerprint:") || !sdp.Contains("a=candidate:") || sdp.Contains('\0'))
                return false;
            id = parts[2];
            return true;
        }
        catch (FormatException) { return false; }
    }
}
