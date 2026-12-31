using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Chart;
using YARG.Helpers.Extensions;
using static YARG.Core.Game.ColorProfile;

namespace YARG.Menu.DrumLessons
{
    /// <summary>
    /// Shows a drum set and how the sticks and the pedals move on it.
    /// </summary>
    /// <remarks>
    /// The art is rendered without perspective, so a stick anywhere in the room looks like the same picture, only turned
    /// and shortened. That's why this needs no 3D scene.
    /// </remarks>
    public class DrumKitView : MonoBehaviour
    {
        private class Piece
        {
            public readonly FourLaneDrumPad Pad;
            public readonly string Art;
            /// <summary>The picture of the part that has the lane's color.</summary>
            public readonly string TintArt;
            /// <summary>The middle of the playing surface.</summary>
            public readonly Vector2 Position;
            /// <summary>Half the width of the playing surface.</summary>
            public readonly float Radius;

            /// <summary>Everything that the piece consists of.</summary>
            public GameObject Root;
            public Image Tint;
            public Image Glow;

            public Piece(FourLaneDrumPad pad, string art, string tintArt, Vector2 position, float radius)
            {
                Pad = pad;
                Art = art;
                TintArt = tintArt;
                Position = position;
                Radius = radius;
            }
        }

        private const string ART_PATH = "DrumLessons/";
        private const string KIT_ART_PATH = "DrumKitBuilder/";

        // All sizes and positions are in the units of the art, from the middle of the kit on the floor
        private const float UNITS_PER_METER = 400f;
        private const float ART_SCALE = 0.5f;
        private static readonly Rect StageRect = new(-640f, -330f, 1280f, 1000f);
        /// <summary>How far the camera looks down.</summary>
        private const float CAMERA_PITCH = 40f * Mathf.Deg2Rad;

        private const float STICK_WIDTH = 12f;
        /// <summary>How wide sticks are at least on the screen. Thicker than they should be if all of the kit is shown.</summary>
        private const float MIN_SHOWN_STICK_WIDTH = 10f;
        /// <summary>The width of the shadow's picture, compared to the stick's.</summary>
        private const float SHADOW_WIDTH = 2f;
        /// <summary>The part of a stick that casts a shadow. The rest is not above the pad.</summary>
        private const float SHADOW_LENGTH = 0.45f;
        /// <summary>How far the soft edge of the shadow goes past the tip, compared to its length.</summary>
        private const float SHADOW_EDGE = 0.066f;

        private const float GLOW_SIZE = 1.15f;
        private const float GLOW_FLATNESS = 0.7f;
        private const float GLOW_ALPHA = 0.8f;

        // The kick pedal, in meters
        private const float BEATER_LENGTH = 0.2f;
        private const float BEATER_WIDTH = 24f;
        private const float BEATER_REST_ANGLE = -24f * Mathf.Deg2Rad;
        private const float BEATER_HIT_ANGLE = 13f * Mathf.Deg2Rad;
        private static readonly System.Numerics.Vector3 BeaterPivot = new(0f, -0.06f, 0.245f);

        private const float HI_HAT_OPENING = 16f;

        // The part of the kit that is shown: what is played, with room for the sticks around it
        private const float MIN_WIDTH = 430f;
        private const float MARGIN_SIDE = 60f;
        private const float MARGIN_BOTTOM = 110f;
        private const float MARGIN_TOP = 70f;

        private static readonly Color RightColor = new(1f, 0.7f, 0.12f, 1f);
        private static readonly Color LeftColor = new(0.6f, 0.35f, 1f, 1f);
        private static readonly Color FootColor = new(0.3f, 0.75f, 1f, 1f);

        // From back to front
        private readonly Piece[] _pieces =
        {
            new(FourLaneDrumPad.GreenCymbal,  "Crash",     "CrashTint",    new(-302f, 360f), 91f),
            new(FourLaneDrumPad.BlueCymbal,   "Ride",      "RideTint",     new(397f, 296f),  114f),
            new(FourLaneDrumPad.Kick,         "KickBase",  "KickTint",     new(0f, 101f),    128f),
            new(FourLaneDrumPad.YellowDrum,   "RackTom",   "RackTomTint",  new(-104f, 276f), 72f),
            new(FourLaneDrumPad.BlueDrum,     "RackTom",   "RackTomTint",  new(104f, 276f),  72f),
            new(FourLaneDrumPad.YellowCymbal, "HiHatBase", null,           new(-432f, 218f), 80f),
            new(FourLaneDrumPad.RedDrum,      "Snare",     "SnareTint",    new(-225f, 127f), 84f),
            new(FourLaneDrumPad.GreenDrum,    "FloorTom",  "FloorTomTint", new(259f, 101f),  95f),
        };

        private RectTransform _transform;
        private RectTransform _kit;
        private RectTransform _hiHat;
        private RectTransform _beater;
        private RectTransform _rightStick;
        private RectTransform _leftStick;
        private RectTransform _rightShadow;
        private RectTransform _leftShadow;

        private DrumStickAnimation _animation;
        private Rect _shown;
        private HashSet<FourLaneDrumPad> _used;
        private float _stickWidth = STICK_WIDTH;

        // What was drawn last, to do nothing as long as nothing moves
        private double? _renderedTime;
        private Vector2 _renderedSize;

        public static DrumKitView Create(Transform parent)
        {
            var gameObject = new GameObject("Drum Kit", typeof(RectTransform)) { layer = parent.gameObject.layer };
            gameObject.transform.SetParent(parent, false);
            var view = gameObject.AddComponent<DrumKitView>();
            view.Build();
            return view;
        }

        private void Build()
        {
            _transform = (RectTransform) transform;
            gameObject.AddComponent<RectMask2D>();
            _kit = CreateRoot("Kit", _transform);

            var stage = CreateImage("Stage", ART_PATH + "Stage", _kit);
            stage.rectTransform.sizeDelta = StageRect.size;
            stage.rectTransform.anchoredPosition = StageRect.center;

            foreach (var piece in _pieces)
            {
                var root = CreateRoot(piece.Pad.ToString(), _kit);
                piece.Root = root.gameObject;
                bool hasOwnArt = piece.Pad is FourLaneDrumPad.Kick or FourLaneDrumPad.YellowCymbal;
                CreatePieceImage((hasOwnArt ? ART_PATH : KIT_ART_PATH) + piece.Art, piece.Position, root);
                if (piece.TintArt is not null)
                {
                    piece.Tint = CreatePieceImage(KIT_ART_PATH + piece.TintArt, piece.Position, root);
                }

                if (piece.Pad == FourLaneDrumPad.YellowCymbal)
                {
                    _hiHat = CreatePieceImage(ART_PATH + "HiHatTop", piece.Position, root).rectTransform;
                    piece.Tint = CreatePieceImage(KIT_ART_PATH + "HiHatTint", Vector2.zero, _hiHat);
                    piece.Tint.rectTransform.anchorMin = piece.Tint.rectTransform.anchorMax = _hiHat.pivot;
                }

                piece.Glow = CreateImage("Glow", ART_PATH + "Glow", root);
                piece.Glow.rectTransform.anchoredPosition = piece.Position;
                piece.Glow.rectTransform.sizeDelta = new Vector2(1f, GLOW_FLATNESS) * (piece.Radius * 2f * GLOW_SIZE);

                if (piece.Pad == FourLaneDrumPad.Kick)
                {
                    _beater = CreateImage("Beater", ART_PATH + "Beater", root).rectTransform;
                }
            }

            _leftShadow = CreateImage("Left Shadow", ART_PATH + "StickShadow", _kit).rectTransform;
            _rightShadow = CreateImage("Right Shadow", ART_PATH + "StickShadow", _kit).rectTransform;
            _leftStick = CreateImage("Left Stick", ART_PATH + "StickLeft", _kit).rectTransform;
            _rightStick = CreateImage("Right Stick", ART_PATH + "StickRight", _kit).rectTransform;
        }

        public void SetColors(FourLaneDrumsColors colors)
        {
            foreach (var piece in _pieces)
            {
                var fret = Enum.Parse<FourLaneDrumsFret>(piece.Pad.ToString());
                piece.Tint.color = colors.GetFretColor((int) fret).ToUnityColor();
            }
        }

        /// <summary>
        /// Shows the part of the kit that an exercise is played on.
        /// </summary>
        public void SetExercise(DrumExercise exercise)
        {
            _renderedTime = null;
            _used = new HashSet<FourLaneDrumPad>(exercise.Strokes.Select(i => i.Pad))
            {
                // A hand that isn't needed waits there
                FourLaneDrumPad.RedDrum,
            };
            var pieces = _pieces.Where(i => _used.Contains(i.Pad)).ToList();
            _shown = Rect.MinMaxRect(
                pieces.Min(i => i.Position.x - i.Radius) - MARGIN_SIDE,
                pieces.Min(i => i.Position.y - i.Radius) - MARGIN_BOTTOM,
                pieces.Max(i => i.Position.x + i.Radius) + MARGIN_SIDE,
                pieces.Max(i => i.Position.y + i.Radius * 0.8f) + MARGIN_TOP);
        }

        public void SetTempo(DrumExercise exercise, int tempo)
        {
            _animation = new DrumStickAnimation(exercise, tempo);
            _renderedTime = null;
        }

        /// <param name="time">In seconds from the start of the exercise.</param>
        public void Render(double time)
        {
            var size = _transform.rect.size;
            if (size.x <= 0f || size.y <= 0f || (time == _renderedTime && size == _renderedSize))
            {
                return;
            }

            if (size != _renderedSize || _renderedTime is null)
            {
                FitKit(size);
            }

            _renderedTime = time;
            _renderedSize = size;

            MoveStick(DrumHand.Left, _leftStick, _leftShadow, time);
            MoveStick(DrumHand.Right, _rightStick, _rightShadow, time);

            float angle = Mathf.Lerp(BEATER_REST_ANGLE, BEATER_HIT_ANGLE, _animation.GetBeater(time));
            var beater = new System.Numerics.Vector3(0f, Mathf.Sin(angle), Mathf.Cos(angle)) * BEATER_LENGTH;
            Stretch(_beater, Project(BeaterPivot), Project(BeaterPivot + beater), BEATER_WIDTH);

            foreach (var piece in _pieces)
            {
                float flash = _animation.GetFlash(piece.Pad, time, out var hand);
                var color = hand switch
                {
                    DrumHand.Right => RightColor,
                    DrumHand.Left  => LeftColor,
                    _              => FootColor,
                };
                color.a = flash * GLOW_ALPHA;
                piece.Glow.color = color;
                if (piece.Pad == FourLaneDrumPad.YellowCymbal)
                {
                    _hiHat.anchoredPosition =
                        piece.Position + new Vector2(0f, HI_HAT_OPENING * _animation.GetHiHatOpening(time));
                }
            }
        }

        private void MoveStick(DrumHand hand, RectTransform stick, RectTransform shadow, double time)
        {
            var pose = _animation.GetStick(hand, time);
            Stretch(stick, Project(pose.Butt), Project(pose.Tip), _stickWidth);

            var tip = new System.Numerics.Vector3(pose.Tip.X, pose.Tip.Y, pose.PadHeight);
            var butt = new System.Numerics.Vector3(pose.Butt.X, pose.Butt.Y, pose.PadHeight);
            var length = (butt - tip) * SHADOW_LENGTH;
            Stretch(shadow, Project(tip + length), Project(tip - length * SHADOW_EDGE), _stickWidth * SHADOW_WIDTH);
        }

        /// <summary>
        /// Zooms in on the part of the kit that is played.
        /// </summary>
        private void FitKit(Vector2 size)
        {
            float width = Mathf.Max(MIN_WIDTH, _shown.width, _shown.height * size.x / size.y);
            // Not past the edges of the stage, unless what is played wouldn't fit otherwise
            width = Mathf.Min(width, StageRect.width, Mathf.Max(_shown.width, StageRect.height * size.x / size.y));
            var half = new Vector2(width, width * size.y / size.x) / 2f;
            var center = new Vector2(
                Mathf.Clamp(_shown.center.x, StageRect.xMin + half.x, StageRect.xMax - half.x),
                half.y * 2f > StageRect.height
                    ? StageRect.center.y
                    : Mathf.Clamp(_shown.center.y, StageRect.yMin + half.y, StageRect.yMax - half.y));

            float scale = size.x / width;
            _kit.localScale = new Vector3(scale, scale, 1f);
            _kit.anchoredPosition = -center * scale;
            _stickWidth = Mathf.Max(STICK_WIDTH, MIN_SHOWN_STICK_WIDTH / scale);

            // Pieces that aren't played and would be cut off only distract
            foreach (var piece in _pieces)
            {
                var distance = piece.Position - center;
                bool fits = Mathf.Abs(distance.x) + piece.Radius <= half.x && Mathf.Abs(distance.y) + piece.Radius <= half.y;
                piece.Root.SetActive(fits || _used.Contains(piece.Pad));
            }

            // The kick carries these, so without it they would float
            bool hasKick = _pieces.First(i => i.Pad == FourLaneDrumPad.Kick).Root.activeSelf;
            foreach (var piece in _pieces)
            {
                if (!hasKick && piece.Pad is (FourLaneDrumPad.YellowDrum or FourLaneDrumPad.BlueDrum) && !_used.Contains(piece.Pad))
                {
                    piece.Root.SetActive(false);
                }
            }
        }

        private static Image CreatePieceImage(string art, Vector2 position, Transform parent)
        {
            var image = CreateImage(art, art, parent);
            var sprite = image.sprite;
            // The pivot is the middle of the playing surface
            image.rectTransform.pivot = sprite.pivot / sprite.rect.size;
            image.rectTransform.sizeDelta = sprite.rect.size * ART_SCALE;
            image.rectTransform.anchoredPosition = position;
            return image;
        }

        /// <summary>
        /// Creates an object without a size, so that what is in it is placed from its middle.
        /// </summary>
        private static RectTransform CreateRoot(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            gameObject.transform.SetParent(parent, false);
            var rectTransform = (RectTransform) gameObject.transform;
            rectTransform.sizeDelta = Vector2.zero;
            return rectTransform;
        }

        private static Image CreateImage(string name, string art, Transform parent)
        {
            var image = CreateRoot(name, parent).gameObject.AddComponent<Image>();
            image.sprite = Resources.Load<Sprite>(art);
            image.raycastTarget = false;
            return image;
        }

        /// <summary>
        /// Lays a picture from one point to another.
        /// </summary>
        private static void Stretch(RectTransform image, Vector2 start, Vector2 end, float width)
        {
            var line = end - start;
            image.anchoredPosition = (start + end) / 2f;
            image.sizeDelta = new Vector2(line.magnitude, width);
            image.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg);
        }

        /// <summary>Where the camera sees a point.</summary>
        private static Vector2 Project(System.Numerics.Vector3 point)
        {
            float height = point.Y * Mathf.Sin(CAMERA_PITCH) + point.Z * Mathf.Cos(CAMERA_PITCH);
            return new Vector2(point.X, height) * UNITS_PER_METER;
        }
    }
}
