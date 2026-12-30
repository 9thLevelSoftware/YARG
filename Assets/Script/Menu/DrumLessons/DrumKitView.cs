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
        private const float SHADOW_WIDTH = 24f;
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
            _kit = new GameObject("Kit", typeof(RectTransform)) { layer = gameObject.layer }.GetComponent<RectTransform>();
            _kit.SetParent(_transform, false);
            _kit.sizeDelta = Vector2.zero;

            var stage = CreateImage("Stage", ART_PATH + "Stage");
            stage.rectTransform.sizeDelta = StageRect.size;
            stage.rectTransform.anchoredPosition = StageRect.center;

            foreach (var piece in _pieces)
            {
                bool hasOwnArt = piece.Pad is FourLaneDrumPad.Kick or FourLaneDrumPad.YellowCymbal;
                CreatePieceImage((hasOwnArt ? ART_PATH : KIT_ART_PATH) + piece.Art, piece.Position);
                if (piece.TintArt is not null)
                {
                    piece.Tint = CreatePieceImage(KIT_ART_PATH + piece.TintArt, piece.Position);
                }

                if (piece.Pad == FourLaneDrumPad.Kick)
                {
                    _beater = CreateImage("Beater", ART_PATH + "Beater").rectTransform;
                }
                else if (piece.Pad == FourLaneDrumPad.YellowCymbal)
                {
                    _hiHat = CreatePieceImage(ART_PATH + "HiHatTop", piece.Position).rectTransform;
                    piece.Tint = CreatePieceImage(KIT_ART_PATH + "HiHatTint", Vector2.zero);
                    piece.Tint.rectTransform.SetParent(_hiHat, false);
                    piece.Tint.rectTransform.anchorMin = piece.Tint.rectTransform.anchorMax = _hiHat.pivot;
                }

                piece.Glow = CreateImage("Glow", ART_PATH + "Glow");
                piece.Glow.rectTransform.anchoredPosition = piece.Position;
                piece.Glow.rectTransform.sizeDelta = new Vector2(1f, GLOW_FLATNESS) * (piece.Radius * 2f * GLOW_SIZE);
            }

            _leftShadow = CreateImage("Left Shadow", ART_PATH + "StickShadow").rectTransform;
            _rightShadow = CreateImage("Right Shadow", ART_PATH + "StickShadow").rectTransform;
            _leftStick = CreateImage("Left Stick", ART_PATH + "StickLeft").rectTransform;
            _rightStick = CreateImage("Right Stick", ART_PATH + "StickRight").rectTransform;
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
            var used = new HashSet<FourLaneDrumPad>(exercise.Strokes.Select(i => i.Pad))
            {
                // A hand that isn't needed waits there
                FourLaneDrumPad.RedDrum,
            };
            var pieces = _pieces.Where(i => used.Contains(i.Pad)).ToList();
            _shown = Rect.MinMaxRect(
                pieces.Min(i => i.Position.x - i.Radius) - MARGIN_SIDE,
                pieces.Min(i => i.Position.y - i.Radius) - MARGIN_BOTTOM,
                pieces.Max(i => i.Position.x + i.Radius) + MARGIN_SIDE,
                pieces.Max(i => i.Position.y + i.Radius * 0.8f) + MARGIN_TOP);
        }

        public void SetTempo(DrumExercise exercise, int tempo)
        {
            _animation = new DrumStickAnimation(exercise, tempo);
        }

        /// <param name="time">In seconds from the start of the exercise.</param>
        public void Render(double time)
        {
            FitKit();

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
                    _              => Color.white,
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
            Stretch(stick, Project(pose.Butt), Project(pose.Tip), STICK_WIDTH);

            var tip = new System.Numerics.Vector3(pose.Tip.X, pose.Tip.Y, pose.PadHeight);
            var butt = new System.Numerics.Vector3(pose.Butt.X, pose.Butt.Y, pose.PadHeight);
            var length = (butt - tip) * SHADOW_LENGTH;
            Stretch(shadow, Project(tip + length), Project(tip - length * SHADOW_EDGE), SHADOW_WIDTH);
        }

        /// <summary>
        /// Zooms in on the part of the kit that is played.
        /// </summary>
        private void FitKit()
        {
            var size = _transform.rect.size;
            if (size.x <= 0f || size.y <= 0f)
            {
                return;
            }

            float width = Mathf.Max(MIN_WIDTH, _shown.width, _shown.height * size.x / size.y);
            // Never past the edges of the stage
            width = Mathf.Min(width, StageRect.width, StageRect.height * size.x / size.y);
            var half = new Vector2(width, width * size.y / size.x) / 2f;
            var center = new Vector2(
                Mathf.Clamp(_shown.center.x, StageRect.xMin + half.x, StageRect.xMax - half.x),
                Mathf.Clamp(_shown.center.y, StageRect.yMin + half.y, StageRect.yMax - half.y));

            float scale = size.x / width;
            _kit.localScale = new Vector3(scale, scale, 1f);
            _kit.anchoredPosition = -center * scale;
        }

        private Image CreatePieceImage(string art, Vector2 position)
        {
            var image = CreateImage(art, art);
            var sprite = image.sprite;
            // The pivot is the middle of the playing surface
            image.rectTransform.pivot = sprite.pivot / sprite.rect.size;
            image.rectTransform.sizeDelta = sprite.rect.size * ART_SCALE;
            image.rectTransform.anchoredPosition = position;
            return image;
        }

        private Image CreateImage(string name, string art)
        {
            var gameObject = new GameObject(name, typeof(RectTransform)) { layer = _kit.gameObject.layer };
            gameObject.transform.SetParent(_kit, false);
            var image = gameObject.AddComponent<Image>();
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
