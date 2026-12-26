using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private const string LeaveInputHandle = "CoopLeaveConfirm";
    private static GameObject? _leaveConfirm;
    private static bool _leaveOwnsInput;
    private static bool LeaveConfirmOpen => _leaveConfirm is { activeSelf: true };

    private static void BuildLeaveConfirm()
    {
        _leaveConfirm = Img("LeaveConfirmBackdrop", _root!.transform, new Color(0f, 0f, 0f, .55f), 0f, 0f, 0f, 0f);
        var backdrop = _leaveConfirm.GetComponent<RectTransform>();
        backdrop.anchorMin = Vector2.zero;
        backdrop.anchorMax = Vector2.one;
        backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;

        var panel = Img("LeaveConfirm", backdrop, PanelBg, 0f, 0f, 640f, 204f);
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero;
        Heading("LeaveTitle", rect, "离开本局？", 29, 26f, 18f, 588f, 47f);
        Txt("LeaveMessage", rect, "确认后将返回主菜单。", 23, 26f, 75f, 588f, 36f, Dim);
        Btn("StayInRoom", rect, "继续联机", 26f, 132f, 280f, 51f, CloseLeaveConfirm, BtnAlt);
        Btn("ConfirmLeaveRoom", rect, "离开房间", 334f, 132f, 280f, 51f, ConfirmLeaveRoom, BarBg).color = CoopUiSkin.Danger;
        _leaveConfirm.SetActive(false);
    }

    private static void RequestLeaveRoom()
    {
        if (!CoopSession.RunActive)
        {
            if (CoopRuntime.IsConnected)
                ConfirmLeaveRoom();
            return;
        }

        StopDrag();
        if (!_lobbyOwnsInput && MyInput.IsEnabled)
        {
            MyInput.Handle(LeaveInputHandle);
            _leaveOwnsInput = true;
        }
        _leaveConfirm!.SetActive(true);
    }

    private static void CloseLeaveConfirm()
    {
        _leaveConfirm?.SetActive(false);
        if (_leaveOwnsInput)
        {
            MyInput.ReturnHandle(LeaveInputHandle);
            _leaveOwnsInput = false;
        }
    }

    private static void ConfirmLeaveRoom()
    {
        CloseLeaveConfirm();
        if (CoopRuntime.Host is { } host) host.RequestExit(LeaveConfirmedRoom);
        else LeaveConfirmedRoom();
    }

    private static void LeaveConfirmedRoom()
    {
        CoopPlugin.DisconnectClient();
        CoopRoster.Clear();
        if (CoopSession.RunActive)
            CoopSession.OnRunOver(new System.Text.Json.Nodes.JsonObject { ["reason"] = "left_room" });
        else
            Toast("已离开房间");
    }
}
