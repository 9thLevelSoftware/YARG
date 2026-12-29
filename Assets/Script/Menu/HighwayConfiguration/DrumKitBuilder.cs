using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using static YARG.Core.Chart.EliteDrumNote;
using static YARG.Core.Game.ColorProfile;

namespace YARG.Menu.HighwayConfiguration
{
    /// <summary>
    /// Lets the player lay out their real drum kit. The highway lanes are worked out from where the pieces sit.
    /// </summary>
    /// <remarks>
    /// The interface is built in code, on top of the highway configuration menu, so that the menu's prefab
    /// stays the same as upstream's.
    /// </remarks>
    public class DrumKitBuilder : MonoBehaviour
    {
        private const string LOCALIZATION_KEY = "Menu.DrumKitBuilder";

        private const int MAX_TOMS = 3;
        private const string ART_PATH = "DrumKitBuilder/";

        // The art is made for a stage of this height, and is twice the size it's shown at
        private const float ART_STAGE_HEIGHT = 648f;
        private const float ART_SCALE = 0.5f;

        private const float KICK_Y = 0.4f;
        private const float MIN_PIECE_DISTANCE = 0.08f;

        // The menu's button bar covers the bottom of the content area
        private const float BOTTOM_BAR_HEIGHT = 62f;

        private static readonly Color PanelColor = new(0.07f, 0.08f, 0.13f, 1f);
        private static readonly Color LabelColor = new(0.04f, 0.05f, 0.08f, 0.8f);
        private static readonly Color ButtonColor = new(0.2f, 0.24f, 0.36f, 1f);
        private static readonly Color ConfirmColor = new(0.09f, 0.55f, 0.42f, 1f);

        private static readonly DrumKitPieceType[] PieceTypes =
        {
            DrumKitPieceType.Snare, DrumKitPieceType.HiHat, DrumKitPieceType.RackTom,
            DrumKitPieceType.FloorTom, DrumKitPieceType.Crash, DrumKitPieceType.Ride,
        };

        private readonly struct PieceLook
        {
            /// <summary>Where the playing surface sits on the stage by default.</summary>
            public readonly float Y;
            /// <summary>How far below its playing surface the piece meets the floor. Decides what covers what.</summary>
            public readonly float Ground;
            /// <summary>Half the width of the playing surface.</summary>
            public readonly float Radius;

            public PieceLook(float y, float ground, float radius)
            {
                Y = y;
                Ground = ground;
                Radius = radius;
            }
        }

        private static readonly Dictionary<DrumKitPieceType, PieceLook> PieceLooks = new()
        {
            { DrumKitPieceType.Crash,    new(0.8f,   300f, 91f) },
            { DrumKitPieceType.Ride,     new(0.7f,   257f, 114f) },
            // Hangs in front of the kick, rather than standing on the floor
            { DrumKitPieceType.RackTom,  new(0.67f,  330f, 72f) },
            { DrumKitPieceType.HiHat,    new(0.58f,  245f, 80f) },
            { DrumKitPieceType.Snare,    new(0.44f,  184f, 84f) },
            { DrumKitPieceType.FloorTom, new(0.4f,   172f, 95f) },
            { DrumKitPieceType.Kick,     new(KICK_Y, 93f,  128f) },
        };

        // Where added pieces go, in order of preference
        private static readonly Dictionary<DrumKitPieceType, float[]> PieceSlots = new()
        {
            { DrumKitPieceType.Snare,    new[] { 0.37f, 0.3f } },
            { DrumKitPieceType.HiHat,    new[] { 0.25f, 0.18f } },
            { DrumKitPieceType.RackTom,  new[] { 0.44f, 0.56f, 0.33f } },
            { DrumKitPieceType.FloorTom, new[] { 0.65f, 0.78f, 0.9f } },
            { DrumKitPieceType.Crash,    new[] { 0.325f, 0.64f, 0.2f } },
            { DrumKitPieceType.Ride,     new[] { 0.73f, 0.84f } },
        };

        private readonly Dictionary<DrumKitPieceType, Button> _addButtons = new();
        // The part of each piece that takes the color of its lane
        private readonly Dictionary<DrumKitPiece, Image> _pieceTints = new();

        private TMP_FontAsset _font;
        private RectTransform _stage;
        private RectTransform _piecesRoot;
        private RectTransform _lanes;
        private TextMeshProUGUI _lanesLabel;
        private Button _confirmButton;

        private IFretColorProvider _colors;
        private Action<DrumKitLayout> _onConfirm;
        private DrumKitLayout _kit;

        public static DrumKitBuilder Create(Transform parent, TMP_FontAsset font)
        {
            var panel = CreateImage("Drum Kit Builder", parent, PanelColor);
            SetAnchors(panel.rectTransform, Vector2.zero, Vector2.one);
            panel.rectTransform.offsetMin = new Vector2(0f, BOTTOM_BAR_HEIGHT);

            // The parent may arrange its children, which must not affect an overlay
            panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var builder = panel.gameObject.AddComponent<DrumKitBuilder>();
            builder._font = font;
            builder.Build();
            panel.gameObject.SetActive(false);
            return builder;
        }

        /// <summary>
        /// Creates the button that opens the builder, in the same style as the builder itself.
        /// </summary>
        public Button CreateOpenButton(Transform parent, Action onClick)
        {
            var button = CreateButton("Open Drum Kit Builder", parent, Localize.Key(LOCALIZATION_KEY, "Open"), ConfirmColor, onClick);
            button.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var buttonTransform = (RectTransform) button.transform;
            SetAnchors(buttonTransform, new(0.7f, 0.05f), new(0.97f, 0.14f));
            buttonTransform.anchoredPosition += new Vector2(0f, BOTTOM_BAR_HEIGHT);
            return button;
        }

        public static DrumKitLayout CreateDefaultKit()
        {
            return new DrumKitLayout
            {
                Pieces = new()
                {
                    new(DrumKitPieceType.HiHat, 0.25f),
                    new(DrumKitPieceType.Snare, 0.37f),
                    new(DrumKitPieceType.Crash, 0.325f),
                    new(DrumKitPieceType.RackTom, 0.44f),
                    new(DrumKitPieceType.RackTom, 0.56f),
                    new(DrumKitPieceType.FloorTom, 0.65f),
                    new(DrumKitPieceType.Ride, 0.73f),
                }
            };
        }

        public void Open(DrumKitLayout kit, IFretColorProvider colors, Action<DrumKitLayout> onConfirm)
        {
            // Work on a copy, so that cancelling leaves the profile alone
            _kit = kit?.Clone() ?? CreateDefaultKit();
            _colors = colors;
            _onConfirm = onConfirm;

            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            Render();
        }

        public void Close()
        {
            gameObject.SetActive(false);
        }

        private void Build()
        {
            var title = CreateText("Title", transform, Localize.Key(LOCALIZATION_KEY, "Title"), 40f);
            SetAnchors(title.rectTransform, new(0.02f, 0.9f), new(0.98f, 0.985f));

            var stage = CreateImage("Stage", transform, Color.white);
            stage.sprite = LoadArt("Stage");
            stage.gameObject.AddComponent<RectMask2D>();
            _stage = stage.rectTransform;
            SetAnchors(_stage, new(0.02f, 0.26f), new(0.77f, 0.89f));

            _piecesRoot = CreateObject("Pieces", _stage);
            SetAnchors(_piecesRoot, Vector2.zero, Vector2.one);

            var hint = CreateText("Hint", transform, Localize.Key(LOCALIZATION_KEY, "Hint"), 24f);
            SetAnchors(hint.rectTransform, new(0.785f, 0.7f), new(0.98f, 0.89f));

            for (int i = 0; i < PieceTypes.Length; i++)
            {
                var type = PieceTypes[i];
                const float HEIGHT = 0.42f;
                float top = 0.68f - i * HEIGHT / PieceTypes.Length;
                var button = CreateButton($"Add {type}", transform, "+ " + GetPieceName(type), ButtonColor, () => AddPiece(type));
                SetAnchors((RectTransform) button.transform, new(0.785f, top - HEIGHT / PieceTypes.Length + 0.01f), new(0.98f, top));
                _addButtons.Add(type, button);
            }

            // The lanes are as wide as the stage, so that they sit below their pieces
            _lanesLabel = CreateText("Lanes Label", transform, string.Empty, 24f);
            SetAnchors(_lanesLabel.rectTransform, new(0.02f, 0.205f), new(0.77f, 0.25f));

            _lanes = CreateObject("Lanes", transform);
            SetAnchors(_lanes, new(0.02f, 0.11f), new(0.77f, 0.2f));

            var cancel = CreateButton("Cancel", transform, Localize.Key(LOCALIZATION_KEY, "Cancel"), ButtonColor, Close);
            SetAnchors((RectTransform) cancel.transform, new(0.55f, 0.02f), new(0.77f, 0.09f));

            _confirmButton = CreateButton("Confirm", transform, Localize.Key(LOCALIZATION_KEY, "Confirm"), ConfirmColor, Confirm);
            SetAnchors((RectTransform) _confirmButton.transform, new(0.785f, 0.02f), new(0.98f, 0.09f));
        }

        private void Confirm()
        {
            Close();
            _onConfirm(_kit);
        }

        private void AddPiece(DrumKitPieceType type)
        {
            _kit.Pieces.Add(new DrumKitPiece(type, FindSlot(type)));
            Render();
        }

        /// <summary>
        /// Finds the first usual place for a piece that nothing else is in, or the most open one if they're all taken.
        /// </summary>
        private float FindSlot(DrumKitPieceType type)
        {
            var slots = PieceSlots[type];
            return slots.Where(i => DistanceToNearest(i) >= MIN_PIECE_DISTANCE)
                .DefaultIfEmpty(slots.OrderByDescending(DistanceToNearest).First())
                .First();

            float DistanceToNearest(float x)
            {
                var position = new Vector2(x, PieceLooks[type].Y);
                return _kit.Pieces
                    .Select(i => Vector2.Distance(position, new Vector2(i.X, i.Y ?? PieceLooks[i.Type].Y)))
                    .DefaultIfEmpty(1f)
                    .Min();
            }
        }

        private void RemovePiece(DrumKitPiece piece)
        {
            _kit.Pieces.Remove(piece);
            Render();
        }

        private bool CanAdd(DrumKitPieceType type)
        {
            // More than this would have no notes of their own in any chart
            return type switch
            {
                DrumKitPieceType.RackTom or DrumKitPieceType.FloorTom =>
                    _kit.Pieces.Count(i => i.Type is DrumKitPieceType.RackTom or DrumKitPieceType.FloorTom) < MAX_TOMS,
                DrumKitPieceType.Crash => _kit.Pieces.Count(i => i.Type == type) < 2,
                _                      => _kit.Pieces.All(i => i.Type != type)
            };
        }

        private void Render()
        {
            _piecesRoot.DestroyChildren();
            _pieceTints.Clear();

            // The kick is always there, but takes no part in the layout
            var kick = CreatePieceImage(DrumKitPieceType.Kick, new Vector2(0.5f, KICK_Y), out var kickTint);
            kick.raycastTarget = false;
            kickTint.color = _colors.GetFretColor((int) FourLaneDrumsFret.Kick).ToUnityColor();

            foreach (var piece in _kit.Pieces.Where(i => i.Type != DrumKitPieceType.Kick))
            {
                CreatePiece(piece);
            }
            SortPieces();

            foreach (var (type, button) in _addButtons)
            {
                SetInteractable(button, CanAdd(type));
            }

            RenderLanes();
        }

        private void RenderLanes()
        {
            _lanes.DestroyChildren();

            var ordering = _kit.BuildProDrumsOrdering();
            SetInteractable(_confirmButton, ordering.Length > 0);

            // Pro Drums charts only have one crash
            bool sharesCrash = _kit.Pieces.Count(i => i.Type == DrumKitPieceType.Crash) > 1;
            _lanesLabel.text = Localize.Key(LOCALIZATION_KEY, sharesCrash ? "LanesSharedCrash" : "Lanes");

            if (ordering.Length > 0)
            {
                ColorPieces(ordering);
            }

            for (int i = 0; i < ordering.Length; i++)
            {
                var spec = DrumsHighwaySpecs.PRO_DRUMS_SPECS[ordering[i]];
                var lane = CreateImage($"Lane {i}", _lanes, _colors.GetFretColor(spec.ColorIndex).ToUnityColor());
                SetAnchors(lane.rectTransform, new((float) i / ordering.Length, 0f), new((i + 1f) / ordering.Length, 1f));
                lane.rectTransform.offsetMin = new Vector2(4f, 0f);
                lane.rectTransform.offsetMax = new Vector2(-4f, 0f);

                var label = CreateText("Name", lane.transform, Localize.Key(LOCALIZATION_KEY, "Lane", ordering[i]), 24f);
                label.color = Color.black;
                SetAnchors(label.rectTransform, Vector2.zero, Vector2.one);
            }
        }

        /// <summary>
        /// Gives each piece the color of its lane. This can change as pieces move past each other.
        /// </summary>
        private void ColorPieces(DrumsHighwayItem[] ordering)
        {
            foreach (var lane in _kit.BuildLanes())
            {
                var item = lane.Pads.Select(GetProDrumsItem).Where(i => ordering.Contains(i)).DefaultIfEmpty(ordering[0]).First();
                var spec = DrumsHighwaySpecs.PRO_DRUMS_SPECS[item];
                _pieceTints[lane.Piece].color = _colors.GetFretColor(spec.ColorIndex).ToUnityColor();
            }
        }

        private void CreatePiece(DrumKitPiece piece)
        {
            var look = PieceLooks[piece.Type];
            var image = CreatePieceImage(piece.Type, new Vector2(piece.X, piece.Y ?? look.Y), out var tint);
            _pieceTints.Add(piece, tint);

            // Only the piece itself can be grabbed, not the empty space or shadow around it
            image.alphaHitTestMinimumThreshold = 0.9f;
            image.gameObject.AddComponent<DrumKitPieceHandle>().Initialize(piece, () =>
            {
                SortPieces();
                RenderLanes();
            });

            var center = image.rectTransform.pivot;
            var background = CreateImage("Name", image.transform, LabelColor);
            background.raycastTarget = false;
            background.rectTransform.anchorMin = background.rectTransform.anchorMax = center;
            background.rectTransform.anchoredPosition = new Vector2(0f, -look.Radius * 0.4f);
            var label = CreateText("Label", background.transform, GetPieceName(piece.Type), 22f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            SetAnchors(label.rectTransform, new(0.06f, 0f), new(0.94f, 1f));
            background.rectTransform.sizeDelta = new Vector2(look.Radius * 1.4f, 28f);

            var remove = CreateButton("Remove", image.transform, "X", ButtonColor, () => RemovePiece(piece));
            var removeTransform = (RectTransform) remove.transform;
            // In the middle, where neither the edge of the stage nor a neighboring piece covers it
            removeTransform.anchorMin = removeTransform.anchorMax = center;
            removeTransform.anchoredPosition = new Vector2(0f, look.Radius * 0.5f);
            removeTransform.sizeDelta = new Vector2(32f, 32f);
        }

        private Image CreatePieceImage(DrumKitPieceType type, Vector2 position, out Image tint)
        {
            var sprite = LoadArt(type.ToString());
            var image = CreateImage(type.ToString(), _piecesRoot, Color.white);
            image.sprite = sprite;

            // The pivot is the middle of the playing surface
            var rectTransform = image.rectTransform;
            rectTransform.pivot = sprite.pivot / sprite.rect.size;
            rectTransform.sizeDelta = sprite.rect.size * ART_SCALE;
            rectTransform.localScale = Vector3.one * GetStageScale();
            rectTransform.anchorMin = rectTransform.anchorMax = position;
            rectTransform.anchoredPosition = Vector2.zero;

            tint = CreateImage("Tint", rectTransform, Color.white);
            tint.sprite = LoadArt(type + "Tint");
            tint.raycastTarget = false;
            SetAnchors(tint.rectTransform, Vector2.zero, Vector2.one);
            return image;
        }

        private float GetStageScale()
        {
            Canvas.ForceUpdateCanvases();
            return _stage.rect.height / ART_STAGE_HEIGHT;
        }

        /// <summary>
        /// Draws the pieces from back to front, by where they meet the floor.
        /// </summary>
        private void SortPieces()
        {
            var pieces = _piecesRoot.Cast<RectTransform>().OrderByDescending(GetDepth).ToList();
            for (int i = 0; i < pieces.Count; i++)
            {
                pieces[i].SetSiblingIndex(i);
            }
        }

        private static float GetDepth(RectTransform piece)
        {
            var type = Enum.Parse<DrumKitPieceType>(piece.name);
            float depth = piece.anchorMin.y * ART_STAGE_HEIGHT - PieceLooks[type].Ground;

            // The kick is big enough to hide a drum completely, so only cymbal stands can go behind it
            if (type is not (DrumKitPieceType.Kick or DrumKitPieceType.Crash or DrumKitPieceType.Ride))
            {
                depth = Mathf.Min(depth, KICK_Y * ART_STAGE_HEIGHT - PieceLooks[DrumKitPieceType.Kick].Ground - 1f);
            }
            return depth;
        }

        private static Sprite LoadArt(string name)
        {
            return Resources.Load<Sprite>(ART_PATH + name);
        }

        private static DrumsHighwayItem GetProDrumsItem(EliteDrumPad pad)
        {
            return pad switch
            {
                EliteDrumPad.Snare                              => DrumsHighwayItem.Red,
                EliteDrumPad.HiHat or EliteDrumPad.HatPedal     => DrumsHighwayItem.YellowCymbal,
                EliteDrumPad.Ride                               => DrumsHighwayItem.BlueCymbal,
                EliteDrumPad.LeftCrash or EliteDrumPad.RightCrash => DrumsHighwayItem.GreenCymbal,
                EliteDrumPad.Tom1                               => DrumsHighwayItem.YellowDrum,
                EliteDrumPad.Tom2                               => DrumsHighwayItem.BlueDrum,
                EliteDrumPad.Tom3                               => DrumsHighwayItem.GreenDrum,
                _                                               => DrumsHighwayItem.Kick
            };
        }

        private static void SetInteractable(Button button, bool interactable)
        {
            button.interactable = interactable;
            button.GetComponentInChildren<TextMeshProUGUI>().alpha = interactable ? 1f : 0.3f;
        }

        private static string GetPieceName(DrumKitPieceType type)
        {
            return Localize.Key(LOCALIZATION_KEY, "Piece", type);
        }

        private static RectTransform CreateObject(string name, Transform parent)
        {
            var rectTransform = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rectTransform.gameObject.layer = parent.gameObject.layer;
            rectTransform.SetParent(parent, false);
            return rectTransform;
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var image = CreateObject(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private TextMeshProUGUI CreateText(string name, Transform parent, string text, float maxSize)
        {
            var label = CreateObject(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.text = text;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = maxSize;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        private Button CreateButton(string name, Transform parent, string text, Color color, Action onClick)
        {
            var image = CreateImage(name, parent, color);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());

            var label = CreateText("Label", image.transform, text, 26f);
            SetAnchors(label.rectTransform, new(0.06f, 0.1f), new(0.94f, 0.9f));
            return button;
        }

        private static void SetAnchors(RectTransform rectTransform, Vector2 min, Vector2 max)
        {
            rectTransform.anchorMin = min;
            rectTransform.anchorMax = max;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }
    }

    /// <summary>
    /// Moves a kit piece around the stage as it is dragged.
    /// </summary>
    public class DrumKitPieceHandle : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        private static readonly Vector2 Min = new(0.07f, 0.25f);
        private static readonly Vector2 Max = new(0.93f, 0.88f);

        private RectTransform _transform;
        private DrumKitPiece _piece;
        private Vector2 _grabOffset;
        private Action _onMoved;

        public void Initialize(DrumKitPiece piece, Action onMoved)
        {
            _transform = (RectTransform) transform;
            _piece = piece;
            _onMoved = onMoved;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _grabOffset = GetPointerPosition(eventData) - _transform.anchorMin;
        }

        public void OnDrag(PointerEventData eventData)
        {
            var position = GetPointerPosition(eventData) - _grabOffset;
            position = Vector2.Max(Min, Vector2.Min(Max, position));

            _piece.X = position.x;
            _piece.Y = position.y;
            _transform.anchorMin = _transform.anchorMax = position;
            _onMoved();
        }

        private Vector2 GetPointerPosition(PointerEventData eventData)
        {
            var stage = (RectTransform) _transform.parent;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(stage, eventData.position,
                eventData.pressEventCamera, out var point);
            return (point - stage.rect.min) / stage.rect.size;
        }
    }
}
