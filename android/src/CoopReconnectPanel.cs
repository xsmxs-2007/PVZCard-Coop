using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static GameObject? _reconnectPanel;
    private static TextMeshProUGUI? _reconnectMessage;
    private static TextMeshProUGUI? _reconnectButton;
    private static float _nextManualReconnect;

    private static void BuildReconnectPanel()
    {
        _reconnectPanel = Img("ReconnectPanel", _root!.transform, PanelBg, 0f, 0f, 600f, 130f);
        var rect = _reconnectPanel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -105f);

        _reconnectMessage = Heading("ReconnectMessage", rect, "", 25, 18f, 10f, 564f, 50f, TextAlignmentOptions.Center);
        Btn("LeaveOffline", rect, "离开本局", 98f, 66f, 194f, 46f, RequestLeaveRoom, BtnAlt);
        _reconnectButton = Btn("ReconnectNow", rect, "立即重连", 308f, 66f, 194f, 46f, ReconnectNow);
        _reconnectPanel.SetActive(false);
    }

    private static bool CanShowReconnect() => CanShowField && !CoopRuntime.IsConnected &&
        !string.IsNullOrWhiteSpace(CoopPlugin.Settings.Host);

    private static bool ReconnectAttemptInProgress => CoopRuntime.Client is { Connecting: true } ||
        Time.unscaledTime < _nextManualReconnect;

    private static void UpdateReconnectPanel()
    {
        if (_reconnectPanel == null)
            return;
        bool show = CanShowReconnect();
        _reconnectPanel.SetActive(show);
        if (!show)
            return;

        bool connecting = ReconnectAttemptInProgress;
        bool delayed = CoopRuntime.ReconnectDelayRemainingMs() > 0;
        _reconnectMessage!.text = connecting ? "正在连接房主…" : delayed ? "与房主断开，稍后可重试" :
            CoopPlugin.Settings.AutoReconnect ? "与房主断开，正在等待自动重连" : "与房主断开";
        SetButtonColor(_reconnectButton!, connecting || delayed ? BtnOff : BtnBg);
    }

    private static void ReconnectNow()
    {
        if (!CanShowReconnect() || ReconnectAttemptInProgress || CoopRuntime.ReconnectDelayRemainingMs() > 0)
            return;
        _nextManualReconnect = Time.unscaledTime + 1f;
        CoopPlugin.RestartClient();
        CoopPlugin.Logger.LogInfo("[coop] manual reconnect requested in run");
    }
}
