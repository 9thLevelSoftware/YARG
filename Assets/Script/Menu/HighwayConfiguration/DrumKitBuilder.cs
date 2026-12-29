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
        private const float PIECE_SIZE = 110f;

        private static readonly Color PanelColor = new(0.07f, 0.08f, 0.13f, 1f);
        private static readonly Color StageColor = new(0.12f, 0.14f, 0.21f, 1f);
        private static readonly Color ButtonColor = new(0.2f, 0.24f, 0.36f, 1f);
        private static readonly Color ConfirmColor = new(0.09f, 0.55f, 0.42f, 1f);

        private static readonly DrumKitPieceType[] PieceTypes =
        {
            DrumKitPieceType.Snare, DrumKitPieceType.HiHat, DrumKitPieceType.RackTom,
            DrumKitPieceType.FloorTom, DrumKitPieceType.Crash, DrumKitPieceType.Ride,
        };

        // How far up the stage each piece is drawn. Only the horizontal position matters for the lanes.
        private static readonly Dictionary<DrumKitPieceType, float> PieceHeights = new()
        {
            { DrumKitPieceType.Crash, 0.82f },
            { DrumKitPieceType.Ride, 0.7f },
            { DrumKitPieceType.RackTom, 0.52f },
            { DrumKitPieceType.HiHat, 0.4f },
            { DrumKitPieceType.Snare, 0.2f },
            { DrumKitPieceType.FloorTom, 0.2f },
        };

        private readonly Dictionary<DrumKitPieceType, Button> _addButtons = new();
        private readonly List<GameObject> _pieceObjects = new();

        private TMP_FontAsset _font;
        private Sprite _drumShape;
        private Sprite _cymbalShape;
        private RectTransform _stage;
        private RectTransform _lanes;
        private Button _confirmButton;

        private IFretColorProvider _colors;
        private Action<DrumKitLayout> _onConfirm;
        private DrumKitLayout _kit;

        public static DrumKitBuilder Create(Transform parent, TMP_FontAsset font, Sprite drumShape, Sprite cymbalShape)
        {
            var panel = CreateImage("Drum Kit Builder", parent, PanelColor);
            SetAnchors(panel.rectTransform, Vector2.zero, Vector2.one);

            // The parent may arrange its children, which must not affect an overlay
            panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var builder = panel.gameObject.AddComponent<DrumKitBuilder>();
            builder._font = font;
            builder._drumShape = drumShape;
            builder._cymbalShape = cymbalShape;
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
            SetAnchors((RectTransform) button.transform, new(0.7f, 0.05f), new(0.97f, 0.14f));
            return button;
        }

        public static DrumKitLayout CreateDefaultKit()
        {
            return new DrumKitLayout
            {
                Pieces = new()
                {
                    new(DrumKitPieceType.HiHat, 0.08f),
                    new(DrumKitPieceType.Snare, 0.25f),
                    new(DrumKitPieceType.Crash, 0.3f),
                    new(DrumKitPieceType.RackTom, 0.43f),
                    new(DrumKitPieceType.RackTom, 0.58f),
                    new(DrumKitPieceType.FloorTom, 0.76f),
                    new(DrumKitPieceType.Ride, 0.9f),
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
            SetAnchors(title.rectTransform, new(0.03f, 0.91f), new(0.97f, 0.99f));

            var hint = CreateText("Hint", transform, Localize.Key(LOCALIZATION_KEY, "Hint"), 24f);
            SetAnchors(hint.rectTransform, new(0.03f, 0.84f), new(0.97f, 0.91f));

            var stage = CreateImage("Stage", transform, StageColor);
            _stage = stage.rectTransform;
            SetAnchors(_stage, new(0.03f, 0.37f), new(0.97f, 0.83f));

            for (int i = 0; i < PieceTypes.Length; i++)
            {
                var type = PieceTypes[i];
                float width = 0.94f / PieceTypes.Length;
                var button = CreateButton($"Add {type}", transform, "+ " + GetPieceName(type), ButtonColor, () => AddPiece(type));
                SetAnchors((RectTransform) button.transform, new(0.03f + i * width, 0.28f), new(0.03f + (i + 1) * width - 0.01f, 0.35f));
                _addButtons.Add(type, button);
            }

            var lanesLabel = CreateText("Lanes Label", transform, Localize.Key(LOCALIZATION_KEY, "Lanes"), 24f);
            SetAnchors(lanesLabel.rectTransform, new(0.03f, 0.22f), new(0.97f, 0.27f));

            _lanes = CreateObject("Lanes", transform);
            SetAnchors(_lanes, new(0.03f, 0.11f), new(0.97f, 0.215f));

            var cancel = CreateButton("Cancel", transform, Localize.Key(LOCALIZATION_KEY, "Cancel"), ButtonColor, Close);
            SetAnchors((RectTransform) cancel.transform, new(0.55f, 0.02f), new(0.75f, 0.09f));

            _confirmButton = CreateButton("Confirm", transform, Localize.Key(LOCALIZATION_KEY, "Confirm"), ConfirmColor, Confirm);
            SetAnchors((RectTransform) _confirmButton.transform, new(0.77f, 0.02f), new(0.97f, 0.09f));
        }

        private void Confirm()
        {
            Close();
            _onConfirm(_kit);
        }

        private void AddPiece(DrumKitPieceType type)
        {
            _kit.Pieces.Add(new DrumKitPiece(type, 0.5f));
            Render();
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
            foreach (var pieceObject in _pieceObjects)
            {
                Destroy(pieceObject);
            }
            _pieceObjects.Clear();

            foreach (var piece in _kit.Pieces)
            {
                if (piece.Type != DrumKitPieceType.Kick)
                {
                    _pieceObjects.Add(CreatePiece(piece));
                }
            }

            foreach (var (type, button) in _addButtons)
            {
                button.interactable = CanAdd(type);
            }

            RenderLanes();
        }

        private void RenderLanes()
        {
            _lanes.DestroyChildren();

            var ordering = _kit.BuildProDrumsOrdering();
            _confirmButton.interactable = ordering.Length > 0;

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

        private GameObject CreatePiece(DrumKitPiece piece)
        {
            bool isCymbal = piece.Type is DrumKitPieceType.HiHat or DrumKitPieceType.Crash or DrumKitPieceType.Ride;

            var image = CreateImage(piece.Type.ToString(), _stage, GetPieceColor(piece.Type));
            image.sprite = isCymbal ? _cymbalShape : _drumShape;
            image.preserveAspect = true;
            image.rectTransform.sizeDelta = new Vector2(PIECE_SIZE, PIECE_SIZE);
            image.gameObject.AddComponent<DrumKitPieceHandle>().Initialize(piece, PieceHeights[piece.Type], RenderLanes);

            var label = CreateText("Name", image.transform, GetPieceName(piece.Type), 22f);
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            label.rectTransform.sizeDelta = new Vector2(PIECE_SIZE * 1.4f, 30f);

            var remove = CreateButton("Remove", image.transform, "X", ButtonColor, () => RemovePiece(piece));
            var removeTransform = (RectTransform) remove.transform;
            removeTransform.anchorMin = removeTransform.anchorMax = Vector2.one;
            removeTransform.sizeDelta = new Vector2(32f, 32f);

            return image.gameObject;
        }

        private Color GetPieceColor(DrumKitPieceType type)
        {
            var fret = type switch
            {
                DrumKitPieceType.Snare    => FourLaneDrumsFret.RedDrum,
                DrumKitPieceType.HiHat    => FourLaneDrumsFret.YellowCymbal,
                DrumKitPieceType.Ride     => FourLaneDrumsFret.BlueCymbal,
                DrumKitPieceType.Crash    => FourLaneDrumsFret.GreenCymbal,
                DrumKitPieceType.RackTom  => FourLaneDrumsFret.YellowDrum,
                DrumKitPieceType.FloorTom => FourLaneDrumsFret.GreenDrum,
                _                         => FourLaneDrumsFret.Kick
            };
            return _colors.GetFretColor((int) fret).ToUnityColor();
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
            SetAnchors(label.rectTransform, Vector2.zero, Vector2.one);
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
    /// Moves a kit piece left and right as it is dragged.
    /// </summary>
    public class DrumKitPieceHandle : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        private const float EDGE = 0.04f;

        private RectTransform _transform;
        private DrumKitPiece _piece;
        private float _height;
        private float _grabOffset;
        private Action _onMoved;

        public void Initialize(DrumKitPiece piece, float height, Action onMoved)
        {
            _transform = (RectTransform) transform;
            _piece = piece;
            _height = height;
            _onMoved = onMoved;
            Place();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _grabOffset = GetPointerX(eventData) - _piece.X;
        }

        public void OnDrag(PointerEventData eventData)
        {
            _piece.X = Mathf.Clamp(GetPointerX(eventData) - _grabOffset, EDGE, 1f - EDGE);
            Place();
            _onMoved();
        }

        private float GetPointerX(PointerEventData eventData)
        {
            var stage = (RectTransform) _transform.parent;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(stage, eventData.position,
                eventData.pressEventCamera, out var point);
            return (point.x - stage.rect.xMin) / stage.rect.width;
        }

        private void Place()
        {
            _transform.anchorMin = _transform.anchorMax = new Vector2(_piece.X, _height);
            _transform.anchoredPosition = Vector2.zero;
        }
    }
}
