using System;
using System.Collections.Generic;
using Game;
using Game.Cards;
using Game.Scene.Battle;
using Game.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PVZCard.Coop;

internal static partial class CoopSpectator
{
    internal struct Pose
    {
        public float x, y, z, qx, qy, qz, qw, sx, sy, sz;

        internal Pose(Transform transform)
        {
            var position = transform.position;
            var rotation = transform.rotation;
            var scale = transform.lossyScale;
            (x, y, z) = (position.x, position.y, position.z);
            (qx, qy, qz, qw) = (rotation.x, rotation.y, rotation.z, rotation.w);
            (sx, sy, sz) = (scale.x, scale.y, scale.z);
        }

        internal Vector3 Position => new(x, y, z);
        internal Quaternion Rotation => new(qx, qy, qz, qw);
        internal Vector3 Scale => new(sx, sy, sz);
        internal bool Valid => Position.sqrMagnitude < 1000000 && Scale.sqrMagnitude < 10000 &&
            qx * qx + qy * qy + qz * qz + qw * qw is > .9f and < 1.1f;

        internal static Pose Blend(Pose before, Pose after, float fraction)
        {
            var position = Vector3.Lerp(before.Position, after.Position, fraction);
            var rotation = Quaternion.Slerp(before.Rotation, after.Rotation, fraction);
            var scale = Vector3.Lerp(before.Scale, after.Scale, fraction);
            return new Pose { x = position.x, y = position.y, z = position.z,
                qx = rotation.x, qy = rotation.y, qz = rotation.z, qw = rotation.w,
                sx = scale.x, sy = scale.y, sz = scale.z };
        }
    }

    internal sealed class CardPresentation
    {
        public string name;
        public int id, layer, maxHp, hp, armor, attack, multiplier, sun;
        public CardType type;
        public CardFaction faction;
        public bool outline;
        public Pose pose;
    }

    internal sealed class BattleView
    {
        public Pose camera;
        public bool orthographic, ready, executing;
        public float fov, zoom;
        public int turn, san, maxSan, money, deck, sun, maxSun, draw, discard;
        public List<CardPresentation> cards = new();
    }

    private sealed class SpectatorCard
    {
        internal CardDriver driver;
        internal CardType type;
        internal Pose from, to;
    }

    private static readonly AccessTools.FieldRef<CardView, Card> ViewCard =
        AccessTools.FieldRefAccess<CardView, Card>("targetCard");
    private static readonly AccessTools.FieldRef<CardView, SpriteRenderer> Outline =
        AccessTools.FieldRefAccess<CardView, SpriteRenderer>("outlineSprite");
    private static readonly Dictionary<int, SpectatorCard> presentedCards = new();
    private static readonly Dictionary<int, CardView> sampledCards = new();
    private static readonly SpectatorCardInspection inspection = new();
    private static readonly Dictionary<Renderer, bool> hiddenRenderers = new();
    private static readonly Dictionary<Graphic, (string Original, string Shown)> hud = new();
    private static readonly HashSet<int> activeCards = new();
    private static Transform presentationRoot;
    private static int presentedSequence;
    private static float blendStarted;
    private static float nextMask;
    private static Camera modifiedCamera;
    private static Pose originalCamera;
    private static Pose cameraStart, renderedCamera;
    private static float originalFov, originalZoom;
    private static bool originalProjection;

    internal static void InstallPresentation()
    {
        Camera.onPreCull += BeforeCamera;
        Camera.onPostRender += AfterCamera;
        RenderPipelineManager.beginCameraRendering += BeforePipelineCamera;
        RenderPipelineManager.endCameraRendering += AfterPipelineCamera;
    }

    internal static void RemovePresentation()
    {
        Camera.onPreCull -= BeforeCamera;
        Camera.onPostRender -= AfterCamera;
        RenderPipelineManager.beginCameraRendering -= BeforePipelineCamera;
        RenderPipelineManager.endCameraRendering -= AfterPipelineCamera;
        ClearPresentation();
    }

    private static void BeforePipelineCamera(ScriptableRenderContext _, Camera camera) => BeforeCamera(camera);
    private static void AfterPipelineCamera(ScriptableRenderContext _, Camera camera) => AfterCamera(camera);

    private static void BeforeCamera(Camera camera)
    {
        var state = Current;
        if (modifiedCamera || !Visible || state == null || !renderedCamera.Valid || camera != Camera.main) return;
        modifiedCamera = camera;
        originalCamera = new Pose(camera.transform);
        originalProjection = camera.orthographic;
        originalFov = camera.fieldOfView;
        originalZoom = camera.orthographicSize;
        camera.transform.SetPositionAndRotation(renderedCamera.Position, renderedCamera.Rotation);
        camera.orthographic = state.orthographic;
        camera.fieldOfView = Mathf.Clamp(state.fov, 1, 179);
        camera.orthographicSize = Mathf.Clamp(state.zoom, .01f, 500);
    }

    private static void AfterCamera(Camera camera)
    {
        if (!modifiedCamera || camera != modifiedCamera) return;
        camera.transform.SetPositionAndRotation(originalCamera.Position, originalCamera.Rotation);
        camera.orthographic = originalProjection;
        camera.fieldOfView = originalFov;
        camera.orthographicSize = originalZoom;
        modifiedCamera = null;
    }

    private static BattleView SamplePresentation(CoopSession session)
    {
        var camera = Camera.main;
        if (!camera) return null;
        var player = session.LocalPlayer;
        var sun = BaseMonoManager<SunManager>.Instance;
        var deck = BaseMonoManager<DeckManager>.Instance;
        var state = new BattleView
        {
            camera = new Pose(camera.transform), orthographic = camera.orthographic,
            fov = camera.fieldOfView, zoom = camera.orthographicSize,
            ready = session.LocalReady, executing = session.Executing, turn = session.LocalTurn,
            san = player?.san ?? 0, maxSan = player?.maxSan ?? 0, money = player?.money ?? 0,
            deck = BaseMonoManager<RogueManager>.Instance?.player?.data?.inventoryData?.Count ?? 0,
            sun = sun?.CurrentSunCount ?? 0, maxSun = sun?.MaxSunCount ?? 0,
            draw = deck?.drawPile?.CardsCount ?? 0, discard = deck?.discardPile?.CardsCount ?? 0
        };
        sampledCards.Clear();
        foreach (var view in Object.FindObjectsByType<CardView>(FindObjectsSortMode.None))
        {
            if (IsPresentation(view) || view.GetComponentInParent<DescriptionWindowForCard>() ||
                ViewCard(view)?.cardData is not CardData data) continue;
            var outline = Outline(view);
            int id = view.GetInstanceID();
            sampledCards[id] = view;
            state.cards.Add(new CardPresentation
            {
                id = id, layer = view.gameObject.layer, type = data.CardType, faction = data.Faction, name = data.CardName,
                maxHp = data.MaxHealth, hp = data.Health, armor = data.Defence, attack = data.AttackDamage,
                multiplier = data.AttackMultiplier, sun = data.SunCost,
                outline = outline && outline.enabled && outline.gameObject.activeInHierarchy, pose = new Pose(view.transform)
            });
            if (state.cards.Count == MaxCards) break;
        }
        return state;
    }

    private static SpectatorCardInspection.Details DescribeCard(int id) =>
        id != 0 && sampledCards.TryGetValue(id, out var view) && view
            ? SpectatorCardInspection.Capture(id, view.GetComponentInParent<CardDriver>()) : null;

    private static void UpdateInspection(Vector2? point)
    {
        var camera = Camera.main;
        if (!camera || !renderedCamera.Valid) return;
        try
        {
            BeforeCamera(camera);
            int id = 0;
            CardDriver closest = null;
            if (point is { } position)
            {
                var ray = camera.ScreenPointToRay(position);
                float distance = float.PositiveInfinity;
                foreach (var pair in presentedCards)
                {
                    var driver = pair.Value.driver;
                    if (!SpectatorCardInspection.Hits(driver.CardView, ray, out float depth) || depth >= distance) continue;
                    distance = depth;
                    id = pair.Key;
                    closest = driver;
                }
            }
            inspection.Select(id, closest);
            inspection.Render(camera);
        }
        finally { AfterCamera(camera); }
    }

    private static bool IsPresentation(CardView view) => presentationRoot && view.transform.IsChildOf(presentationRoot);

    private static void UpdatePresentation(float now)
    {
        var state = Current;
        if (presentedSequence != ReceivedSequence)
        {
            cameraStart = presentedSequence == 0 ? state.camera : renderedCamera;
            UpdateCards(state);
            presentedSequence = ReceivedSequence;
            blendStarted = now;
        }
        if (now >= nextMask)
        {
            nextMask = now + StateInterval;
            MaskLocalCards();
        }
        float t = Mathf.Clamp01((now - blendStarted) / StateInterval);
        renderedCamera = Pose.Blend(cameraStart, state.camera, t);
        foreach (var card in presentedCards.Values)
        {
            var transform = card.driver.CardView.transform;
            transform.SetPositionAndRotation(Vector3.Lerp(card.from.Position, card.to.Position, t),
                Quaternion.Slerp(card.from.Rotation, card.to.Rotation, t));
            var scale = Vector3.Lerp(card.from.Scale, card.to.Scale, t);
            var parentScale = transform.parent.lossyScale;
            transform.localScale = new Vector3(scale.x / parentScale.x, scale.y / parentScale.y, scale.z / parentScale.z);
        }
        PresentHud(state);
        UpdateInspection(CoopUI.PointerOverPanels ? null : (Vector2?)Input.mousePosition);
    }

    private static void UpdateCards(BattleView state)
    {
        activeCards.Clear();
        foreach (var data in state.cards)
        {
            if (data == null || !data.pose.Valid || data.layer is < 0 or > 31 ||
                !ConfigLoader.CardConfigsDic.TryGetValue(data.type, out var config) ||
                !activeCards.Add(data.id)) continue;
            presentedCards.TryGetValue(data.id, out var card);
            if (card != null && card.type != data.type)
            {
                ReturnCard(card);
                card = null;
            }
            if (card == null)
            {
                if (!presentationRoot) presentationRoot = new GameObject("Coop Spectator Cards").transform;
                var driver = CardFactory.CreateCardDriver(CardFactory.CreateCard(config));
                driver.transform.SetParent(presentationRoot, false);
                driver.enabled = false;
                foreach (var collider in driver.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                foreach (var child in driver.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = data.layer;
                card = new SpectatorCard { driver = driver, type = data.type, from = data.pose, to = data.pose };
                presentedCards[data.id] = card;
            }
            else
            {
                card.from = new Pose(card.driver.CardView.transform);
                card.to = data.pose;
            }
            var visualData = card.driver.Card.cardData;
            visualData.Faction = data.faction;
            visualData.MaxHealth = Mathf.Clamp(data.maxHp, 0, 99999);
            visualData.Health = Mathf.Clamp(data.hp, 0, 99999);
            visualData.Defence = Mathf.Clamp(data.armor, 0, 999);
            visualData.ActualDamage = Mathf.Clamp(data.attack, 0, 99999);
            visualData.ActualAttackMultiplier = Mathf.Clamp(data.multiplier, 0, 999);
            visualData.ActualSunCost = Mathf.Clamp(data.sun, 0, 999);
            card.driver.CardView.SetOutlineActive(data.outline);
        }

        var removed = new List<int>();
        foreach (var pair in presentedCards)
        {
            if (activeCards.Contains(pair.Key)) continue;
            ReturnCard(pair.Value);
            removed.Add(pair.Key);
        }
        foreach (int id in removed) presentedCards.Remove(id);
    }

    private static void MaskLocalCards()
    {
        foreach (var view in Object.FindObjectsByType<CardView>(FindObjectsSortMode.None))
        {
            if (IsPresentation(view)) continue;
            foreach (var renderer in view.GetComponentsInChildren<Renderer>())
            {
                if (!hiddenRenderers.ContainsKey(renderer)) hiddenRenderers.Add(renderer, renderer.forceRenderingOff);
                renderer.forceRenderingOff = true;
            }
        }
    }

    private static void PresentHud(BattleView state)
    {
        if (SingletonBasePanel<PlayerStatuUIRenderer>.TryGetInstance(out var player))
        {
            SetHud(RollText(player, "hpText"), $"{state.san}/{state.maxSan}");
            SetHud(RollText(player, "moneyText"), state.money.ToString());
            SetHud(RollText(player, "pileText"), state.deck.ToString());
        }
        if (SingletonBasePanel<BattleUImanager>.TryGetInstance(out var battle))
        {
            SetHud(AnimatedLabel(battle.SunCountText), $"{state.sun}/{state.maxSun}");
            SetHud(AnimatedLabel(battle.DrawPileText), state.draw.ToString());
            SetHud(AnimatedLabel(battle.DiscardPileText), state.discard.ToString());
            var button = battle.EndTurnButton;
            if (button)
                SetHud(button.GetComponentInChildren<TMP_Text>(), state.executing ? "僵尸回合" : state.ready ? "已准备" : "结束回合");
        }
    }

    private static readonly System.Reflection.FieldInfo NumberLabel = AccessTools.Field(typeof(TextNumberRollEffect), "textComponent");
    private static readonly AccessTools.FieldRef<AnimatedText, Text> AnimatedTextLabel =
        AccessTools.FieldRefAccess<AnimatedText, Text>("text");
    private static Text AnimatedLabel(AnimatedText animated) => animated ? AnimatedTextLabel(animated) : null;
    private static TMP_Text RollText(PlayerStatuUIRenderer player, string member)
    {
        var effect = AccessTools.Field(typeof(PlayerStatuUIRenderer), member)?.GetValue(player);
        return effect == null ? null : (TMP_Text)NumberLabel.GetValue(effect);
    }

    private static void SetHud(Graphic label, string value)
    {
        if (!label) return;
        if (!hud.TryGetValue(label, out var before) || ReadText(label) != before.Shown)
            before.Original = ReadText(label);
        if (ReadText(label) != value) WriteText(label, value);
        hud[label] = (before.Original, value);
    }

    private static string ReadText(Graphic label) => label is TMP_Text tmp ? tmp.text : ((Text)label).text;

    private static void WriteText(Graphic label, string value)
    {
        if (label is TMP_Text tmp) tmp.text = value;
        else ((Text)label).text = value;
    }

    private static void ReturnCard(SpectatorCard card)
    {
        if (!card.driver) return;
        card.driver.gameObject.SetActive(false);
        Object.Destroy(card.driver.gameObject);
    }

    private static void ClearPresentation()
    {
        if (modifiedCamera) AfterCamera(modifiedCamera);
        inspection.Clear();
        foreach (var pair in hud)
            if (pair.Key && ReadText(pair.Key) == pair.Value.Shown) WriteText(pair.Key, pair.Value.Original);
        foreach (var pair in hiddenRenderers)
            if (pair.Key) pair.Key.forceRenderingOff = pair.Value;
        foreach (var card in presentedCards.Values) ReturnCard(card);
        if (presentationRoot)
        {
            Object.Destroy(presentationRoot.gameObject);
            presentationRoot = null;
        }
        hud.Clear();
        hiddenRenderers.Clear();
        presentedCards.Clear();
        presentedSequence = 0;
        cameraStart = renderedCamera = default;
        nextMask = 0;
    }
}
