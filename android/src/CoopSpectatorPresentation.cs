using System;
using System.Collections.Generic;
using Game;
using Game.Cards;
using Game.Scene.Battle;
using Game.UI;
using PVZCard.Coop;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PVZCard.Coop.Android;

internal static class CoopSpectatorPresentation
{
    private const float FrameInterval = .05f;
    private sealed class Replica(CardDriver driver, CoopSpectator.Card state)
    {
        internal readonly CardDriver Driver = driver;
        internal CoopSpectator.Card State = state;
        internal Vector3 Position = state.pose!.Position;
        internal Quaternion Rotation = state.pose!.Rotation;
        internal Vector3 Scale = state.pose!.Scale;
    }

    private static readonly Dictionary<int, Replica> Cards = new();
    private static readonly Dictionary<int, CardView> SampledCards = new();
    private static readonly SpectatorCardInspection Inspection = new();
    private static readonly HashSet<int> ActiveIds = new();
    private static readonly List<int> RemovedIds = new();
    private static readonly Dictionary<Renderer, bool> Hidden = new();
    private static readonly Dictionary<Graphic, (string Original, string Shown)> Hud = new();
    private static Transform? _root;
    private static CoopSpectator.View? _view;
    private static float _blendStart, _maskAt;
    private static Camera? _modifiedCamera;
    private static Vector3 _originalPosition, _cameraFrom, _cameraPosition;
    private static Quaternion _originalRotation, _cameraRotationFrom, _cameraRotation;
    private static bool _originalOrthographic;
    private static float _originalFov, _originalZoom;
    private static bool _installed;

    internal static bool CreatingCard { get; private set; }
    internal static int InspectedCard => Inspection.CardId;

    internal static void Update(CoopSpectator.View view, float now)
    {
        try
        {
            if (!_installed)
            {
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    RenderPipelineManager.beginCameraRendering += (Action<ScriptableRenderContext, Camera>)((_, camera) => BeforeCamera(camera));
                    RenderPipelineManager.endCameraRendering += (Action<ScriptableRenderContext, Camera>)((_, camera) => AfterCamera(camera));
                }
                else
                {
                    Camera.onPreCull += (Action<Camera>)BeforeCamera;
                    Camera.onPostRender += (Action<Camera>)AfterCamera;
                }
                _installed = true;
            }
            if (!ReferenceEquals(view, _view))
            {
                _cameraFrom = _view == null ? view.camera!.Position : _cameraPosition;
                _cameraRotationFrom = _view == null ? view.camera!.Rotation : _cameraRotation;
                _view = view;
                _blendStart = now;
                UpdateCards(view);
            }
            if (now >= _maskAt)
            {
                _maskAt = now + FrameInterval;
                MaskLocalCards();
            }

            float t = Mathf.Clamp01((now - _blendStart) / CoopSpectator.BlendDuration);
            _cameraPosition = Vector3.Lerp(_cameraFrom, view.camera!.Position, t);
            _cameraRotation = Quaternion.Slerp(_cameraRotationFrom, view.camera.Rotation, t);
            foreach (var replica in Cards.Values)
            {
                var transform = replica.Driver.CardView.transform;
                var pose = replica.State.pose!;
                transform.SetPositionAndRotation(Vector3.Lerp(replica.Position, pose.Position, t),
                    Quaternion.Slerp(replica.Rotation, pose.Rotation, t));
                var scale = Vector3.Lerp(replica.Scale, pose.Scale, t);
                var parentScale = transform.parent.lossyScale;
                transform.localScale = new Vector3(scale.x / parentScale.x, scale.y / parentScale.y, scale.z / parentScale.z);
            }
            PresentHud(view);
            if (Inspection.CardId != 0 && Camera.main is { } camera && camera != null)
            {
                try
                {
                    BeforeCamera(camera);
                    Inspection.Render(camera);
                }
                finally { AfterCamera(camera); }
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] spectator native rendering failed: {e}");
            CoopSpectator.Close();
            CoopUi.ShowNotice("观战画面加载失败", 4f);
        }
    }

    internal static CoopSpectator.View? Sample()
    {
        var camera = Camera.main;
        if (camera == null)
            return null;
        var player = BaseMonoManager<RogueManager>.Instance?.player?.data;
        var sun = BaseMonoManager<SunManager>.Instance;
        var deck = BaseMonoManager<DeckManager>.Instance;
        var cards = new List<CoopSpectator.Card?>();
        SampledCards.Clear();
        foreach (var view in Object.FindObjectsByType<CardView>(FindObjectsSortMode.None))
        {
            if (_root != null && view.transform.IsChildOf(_root) || view.GetComponentInParent<DescriptionWindowForCard>() != null ||
                view.targetCard?.cardData is not { } data)
                continue;
            var outline = view.outlineSprite;
            int id = view.GetInstanceID();
            SampledCards[id] = view;
            cards.Add(new CoopSpectator.Card
            {
                id = id, layer = view.gameObject.layer, type = (int)data.CardType, name = data.CardName,
                faction = (int)data.Faction, hp = data.Health, maxHp = data.MaxHealth, armor = data.Defence,
                attack = data.AttackDamage, multiplier = data.AttackMultiplier, sun = data.SunCost,
                outline = outline != null && outline.enabled && outline.gameObject.activeInHierarchy,
                pose = SamplePose(view.transform),
            });
            if (cards.Count >= CoopSpectator.MaxCards)
                break;
        }
        return new CoopSpectator.View
        {
            camera = SamplePose(camera.transform), orthographic = camera.orthographic, fov = camera.fieldOfView,
            zoom = camera.orthographicSize, turn = CoopSession.LocalTurn, ready = CoopSession.WaitingExecute,
            executing = CoopSession.Executing || MyInput.CurrentHandleName == "ExecuteBattle",
            san = player?.Health ?? 0, maxSan = player?.MaxHealth ?? 0, money = player?.Money ?? 0,
            deck = player?.inventoryData?.Count ?? 0, sun = sun?.CurrentSunCount ?? 0, maxSun = sun?.MaxSunCount ?? 0,
            draw = deck?.drawPile?.CardsCount ?? 0, discard = deck?.discardPile?.CardsCount ?? 0, cards = cards,
        };
    }

    internal static SpectatorCardInspection.Details? DescribeCard(int id) =>
        id != 0 && SampledCards.TryGetValue(id, out var view) && view != null
            ? SpectatorCardInspection.Capture(id, view.GetComponentInParent<CardDriver>()) : null;

    internal static void ReceiveDescription(SpectatorCardInspection.Details? description) => Inspection.Receive(description);

    internal static void SelectAt(Vector2 point)
    {
        var camera = Camera.main;
        if (camera == null || _view == null) return;
        try
        {
            BeforeCamera(camera);
            var ray = camera.ScreenPointToRay(point);
            float distance = float.PositiveInfinity;
            int card = 0;
            CardDriver? closest = null;
            foreach (var (id, replica) in Cards)
            {
                if (!SpectatorCardInspection.Hits(replica.Driver.CardView, ray, out float depth) || depth >= distance) continue;
                distance = depth;
                card = id;
                closest = replica.Driver;
            }
            Inspection.Select(card, closest);
        }
        finally { AfterCamera(camera); }
    }

    private static CoopSpectator.Pose SamplePose(Transform transform)
    {
        var p = transform.position;
        var q = transform.rotation;
        var s = transform.lossyScale;
        return new CoopSpectator.Pose { x = p.x, y = p.y, z = p.z, qx = q.x, qy = q.y, qz = q.z, qw = q.w, sx = s.x, sy = s.y, sz = s.z };
    }

    private static void BeforeCamera(Camera camera)
    {
        if (_view == null || _modifiedCamera != null || camera != Camera.main)
            return;
        _modifiedCamera = camera;
        var transform = camera.transform;
        _originalPosition = transform.position;
        _originalRotation = transform.rotation;
        _originalOrthographic = camera.orthographic;
        _originalFov = camera.fieldOfView;
        _originalZoom = camera.orthographicSize;
        transform.SetPositionAndRotation(_cameraPosition, _cameraRotation);
        camera.orthographic = _view.orthographic;
        if (_view.orthographic)
            camera.orthographicSize = _view.zoom;
        else
            camera.fieldOfView = _view.fov;
    }

    private static void AfterCamera(Camera camera)
    {
        if (_modifiedCamera == null || _modifiedCamera != camera)
            return;
        _modifiedCamera = null;
        camera.transform.SetPositionAndRotation(_originalPosition, _originalRotation);
        camera.orthographic = _originalOrthographic;
        camera.fieldOfView = _originalFov;
        camera.orthographicSize = _originalZoom;
    }

    private static void UpdateCards(CoopSpectator.View view)
    {
        ActiveIds.Clear();
        foreach (var state in view.cards!)
        {
            if (state?.pose is not { CardValid: true } || state.layer is < 0 or > 31 ||
                !Enum.IsDefined((CardFaction)state.faction) ||
                !ConfigLoader.CardConfigsDic.TryGetValue((CardType)state.type, out var config) ||
                !ActiveIds.Add(state.id))
                continue;

            if (Cards.TryGetValue(state.id, out var replica) &&
                (replica.State.type != state.type || replica.State.faction != state.faction || replica.State.layer != state.layer))
            {
                if (Inspection.CardId == state.id) Inspection.Select(0, null);
                Destroy(replica);
                Cards.Remove(state.id);
                replica = null;
            }
            if (replica == null)
            {
                if (_root == null)
                    _root = new GameObject("Coop Spectator Cards").transform;
                CardDriver driver;
                CreatingCard = true;
                try
                {
                    driver = CardFactory.CreateCardDriver(CardFactory.CreateCard(config, (CardFaction)state.faction));
                }
                finally
                {
                    CreatingCard = false;
                }
                replica = new Replica(driver, state);
                Cards.Add(state.id, replica);
                driver.enabled = false;
                driver.transform.SetParent(_root, false);
                foreach (var collider in driver.GetComponentsInChildren<Collider>(true))
                    Object.Destroy(collider);
                foreach (var child in driver.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = state.layer;
            }
            else
            {
                var transform = replica.Driver.CardView.transform;
                replica.Position = transform.position;
                replica.Rotation = transform.rotation;
                replica.Scale = transform.lossyScale;
                replica.State = state;
            }

            var data = replica.Driver.Card.cardData;
            data.MaxHealth = Mathf.Clamp(state.maxHp, 0, 99999);
            data.Health = Mathf.Clamp(state.hp, 0, 99999);
            data.Defence = Mathf.Clamp(state.armor, 0, 999);
            data.ActualDamage = Mathf.Clamp(state.attack, 0, 99999);
            data.ActualAttackMultiplier = Mathf.Clamp(state.multiplier, 0, 999);
            data.ActualSunCost = Mathf.Clamp(state.sun, 0, 999);
            replica.Driver.CardView.SetOutlineActive(state.outline);
        }

        RemovedIds.Clear();
        foreach (var pair in Cards)
        {
            if (ActiveIds.Contains(pair.Key))
                continue;
            if (Inspection.CardId == pair.Key) Inspection.Select(0, null);
            Destroy(pair.Value);
            RemovedIds.Add(pair.Key);
        }
        foreach (int id in RemovedIds)
            Cards.Remove(id);
    }

    private static void MaskLocalCards()
    {
        foreach (var view in Object.FindObjectsOfType<CardView>())
        {
            if (_root != null && view.transform.IsChildOf(_root))
                continue;
            foreach (var renderer in view.GetComponentsInChildren<Renderer>(true))
            {
                Hidden.TryAdd(renderer, renderer.forceRenderingOff);
                renderer.forceRenderingOff = true;
            }
        }
    }

    private static void PresentHud(CoopSpectator.View view)
    {
        if (SingletonBasePanel<PlayerStatuUIRenderer>.TryGetInstance(out var player))
        {
            SetHud(player.hpText?.textComponent, $"{view.san}/{view.maxSan}");
            SetHud(player.moneyText?.textComponent, view.money.ToString());
            SetHud(player.pileText?.textComponent, view.deck.ToString());
        }
        if (SingletonBasePanel<BattleUImanager>.TryGetInstance(out var battle))
        {
            SetHud(battle.SunCountText?.text, $"{view.sun}/{view.maxSun}");
            SetHud(battle.DrawPileText?.text, view.draw.ToString());
            SetHud(battle.DiscardPileText?.text, view.discard.ToString());
            SetHud(battle.EndTurnButton?.GetComponentInChildren<TMP_Text>(),
                view.executing ? "僵尸回合" : view.ready ? "已准备" : "结束回合");
        }
    }

    private static string ReadHud(Graphic label) => label is TMP_Text tmp ? tmp.text : ((Text)label).text;

    private static void WriteHud(Graphic label, string text)
    {
        if (label is TMP_Text tmp)
            tmp.text = text;
        else
            ((Text)label).text = text;
    }

    private static void SetHud(Graphic? label, string text)
    {
        if (label == null)
            return;
        string current = ReadHud(label);
        var original = Hud.TryGetValue(label, out var previous) && current == previous.Shown
            ? previous.Original : current;
        if (current != text)
            WriteHud(label, text);
        Hud[label] = (original, text);
    }

    private static void Destroy(Replica replica)
    {
        if (replica.Driver == null)
            return;
        replica.Driver.gameObject.SetActive(false);
        Object.Destroy(replica.Driver.gameObject);
    }

    internal static void Clear()
    {
        Inspection.Clear();
        _view = null;
        if (_modifiedCamera != null)
            AfterCamera(_modifiedCamera);
        foreach (var pair in Hud)
            if (pair.Key != null && ReadHud(pair.Key) == pair.Value.Shown)
                WriteHud(pair.Key, pair.Value.Original);
        Hud.Clear();
        foreach (var pair in Hidden)
            if (pair.Key != null)
                pair.Key.forceRenderingOff = pair.Value;
        Hidden.Clear();
        foreach (var replica in Cards.Values)
            Destroy(replica);
        Cards.Clear();
        if (_root != null)
            Object.Destroy(_root.gameObject);
        _root = null;
        _maskAt = 0;
    }
}
