using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static CoopHost? _savePickerHost, _saveNameEditorHost;
    private static bool _continueSave;
    private static int _saveIndex;
    private static string _newSaveName = "";
    private static GameObject? _savePicker, _savedSlotRow;
    private static TextMeshProUGUI? _saveMode, _saveModePrevious, _saveModeNext, _saveName, _savedSlotName;
    private static TextMeshProUGUI? _savedSlotPrevious, _savedSlotNext, _savedSlotPosition, _activeSaveLabel;

    private static bool ContinueSave => _continueSave && ReferenceEquals(_savePickerHost, CoopRuntime.Host);

    private static void BuildSavePicker(Transform parent)
    {
        _savePicker = Rect("SavePicker", parent, 20, 7, 360, 125).gameObject;
        var picker = _savePicker.transform;
        _saveMode = Heading("SaveMode", picker, "新游戏", 26, 49, 0, 262, 42, TextAlignmentOptions.Center);
        _saveModePrevious = Btn("SaveModePrevious", picker, "‹", 0, 0, 44, 42, () => SelectSaveMode(false), BtnAlt);
        _saveModeNext = Btn("SaveModeNext", picker, "›", 316, 0, 44, 42, () => SelectSaveMode(true), BtnAlt);
        _saveName = Field("SaveName", picker, 0, 48, 360, 44, () => BeginEdit(EditField.SaveName));
        _saveName.richText = false;
        _saveName.overflowMode = TextOverflowModes.Ellipsis;

        _savedSlotRow = Rect("SavedSlotRow", picker, 0, 48, 360, 77).gameObject;
        var row = _savedSlotRow.transform;
        _savedSlotName = Heading("SavedSlotName", row, "", 24, 53, 0, 254, 44, TextAlignmentOptions.Center);
        _savedSlotName.richText = false;
        _savedSlotName.overflowMode = TextOverflowModes.Ellipsis;
        _savedSlotPrevious = Btn("SavedSlotPrevious", row, "‹", 0, 0, 44, 44, () => MoveSavedSlot(-1), BtnAlt);
        _savedSlotNext = Btn("SavedSlotNext", row, "›", 316, 0, 44, 44, () => MoveSavedSlot(1), BtnAlt);
        _savedSlotPosition = Txt("SavedSlotPosition", row, "", 18, 0, 45, 360, 25, Dim, TextAlignmentOptions.Center);

        _activeSaveLabel = Heading("ActiveSave", parent, "", 24, 20, 20, 360, 54);
        _activeSaveLabel.richText = false;
        _activeSaveLabel.overflowMode = TextOverflowModes.Ellipsis;
    }

    private static void RefreshSavePicker(CoopHost? host)
    {
        if (!ReferenceEquals(host, _savePickerHost))
        {
            _savePickerHost = host;
            _continueSave = false;
            _saveIndex = 0;
            _newSaveName = "";
        }

        _activeSaveLabel!.gameObject.SetActive(host is { Running: true, ActiveSaveName: not null });
        _activeSaveLabel.text = host?.ActiveSaveName ?? "";
        _savePicker!.SetActive(host is { Running: false });
        if (host == null || host.Running)
            return;

        int count = host.SavedSlots.Count;
        _continueSave &= count > 0;
        _saveMode!.text = _continueSave ? "继续" : "新游戏";
        _saveModePrevious!.transform.parent.gameObject.SetActive(_continueSave);
        _saveModeNext!.transform.parent.gameObject.SetActive(!_continueSave && count > 0);
        _saveName!.transform.parent.gameObject.SetActive(!_continueSave);
        _saveName.text = _newSaveName.Length == 0 ? "输入存档名" : _newSaveName;
        _savedSlotRow!.SetActive(_continueSave);
        if (!_continueSave)
            return;

        _saveIndex = Mathf.Clamp(_saveIndex, 0, count - 1);
        _savedSlotName!.text = host.SavedSlots[_saveIndex].Name;
        _savedSlotPosition!.text = $"{_saveIndex + 1} / {count}";
        _savedSlotPrevious!.transform.parent.gameObject.SetActive(_saveIndex > 0);
        _savedSlotNext!.transform.parent.gameObject.SetActive(_saveIndex < count - 1);
    }

    private static void SelectSaveMode(bool continueSave)
    {
        if (CoopRuntime.Host is not { Running: false } host || continueSave && host.SavedSlots.Count == 0)
            return;
        _continueSave = continueSave;
        RefreshLobby(CoopRoster.Snapshot());
    }

    private static void MoveSavedSlot(int step)
    {
        if (ContinueSave)
        {
            _saveIndex += step;
            RefreshLobby(CoopRoster.Snapshot());
        }
    }

    private static void StartSelectedGame(CoopHost host)
    {
        if (SelectedSave(host) is { } slot)
            host.ResumeCheckpoint(slot.SlotId);
        else
            host.StartRun(_newSaveName);
    }

    private static CoopHost.SavedSlot? SelectedSave(CoopHost host) =>
        ContinueSave && host.SavedSlots.Count > 0
            ? host.SavedSlots[Mathf.Clamp(_saveIndex, 0, host.SavedSlots.Count - 1)]
            : null;
}
