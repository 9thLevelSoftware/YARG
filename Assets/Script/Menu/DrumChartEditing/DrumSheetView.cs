using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Chart;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// Shows a drum chart as sheet music, one page at a time.
    /// </summary>
    public class DrumSheetView : MonoBehaviour
    {
        private const string FONT_PATH = "DrumNotation/Bravura";

        private const float DEFAULT_SPACE = 13f;
        private const float MIN_SPACE = 8f;
        private const float MAX_SPACE = 24f;

        // In staff spaces
        private const float MARGIN = 1.5f;
        private const float HALF_HEAD = 0.59f;
        private const float LINE_THICKNESS = 0.12f;
        private const float CLICK_WIDTH = 0.9f;
        private const float CLICK_HEIGHT = 0.4f;

        private static readonly Color PaperColor = new(0.96f, 0.95f, 0.91f, 1f);
        private static readonly Color InkColor = new(0.08f, 0.08f, 0.1f, 1f);
        private static readonly Color ApproximateColor = new(0.78f, 0.4f, 0f, 1f);
        private static readonly Color CursorColor = new(1f, 0.2f, 0.2f, 0.7f);

        private readonly List<TextMeshProUGUI> _numbers = new();

        private RectTransform _transform;
        private DrumSheetBars _bars;
        private DrumSheetGlyphs _glyphs;
        private RectTransform _cursor;
        private TMP_FontAsset _textFont;

        private IReadOnlyList<DrumNotationMeasure> _measures;
        private uint _resolution;
        private DrumNotationLayout _layout;
        private Vector2 _size;
        private int _firstSystem;
        private float _zoom = DEFAULT_SPACE;
        private float _scale;
        // The size of a staff space on the page. A whole number of pixels, so that staff lines are evenly spaced.
        private float _space = DEFAULT_SPACE;

        private float SystemHeight => _layout.Height * _space;
        private int SystemsPerPage => Mathf.Max(1, (int) (_transform.rect.height / SystemHeight));

        public DrumChartEditorSurface Surface { get; private set; }

        public static DrumSheetView Create(Transform parent, TMP_FontAsset textFont)
        {
            var view = CreateObject<Image>("Sheet Music", parent).gameObject.AddComponent<DrumSheetView>();
            view._textFont = textFont;
            view.Build();
            return view;
        }

        private void Build()
        {
            _transform = (RectTransform) transform;
            GetComponent<Image>().color = PaperColor;
            gameObject.AddComponent<RectMask2D>();
            Surface = gameObject.AddComponent<DrumChartEditorSurface>();

            _bars = CreateObject<DrumSheetBars>("Bars", transform);
            _bars.color = InkColor;
            _bars.raycastTarget = false;
            Stretch(_bars.rectTransform);

            _glyphs = CreateObject<DrumSheetGlyphs>("Glyphs", transform);
            _glyphs.Initialize(Resources.Load<Font>(FONT_PATH));
            _glyphs.raycastTarget = false;
            Stretch(_glyphs.rectTransform);

            var cursor = CreateObject<Image>("Cursor", transform);
            cursor.color = CursorColor;
            cursor.raycastTarget = false;
            _cursor = cursor.rectTransform;
            _cursor.anchorMin = _cursor.anchorMax = Vector2.zero;
        }

        public void SetChart(InstrumentDifficulty<DrumNote> chart, SyncTrack syncTrack, uint songEnd)
        {
            _measures = DrumNotation.Create(chart, syncTrack, songEnd);
            _resolution = syncTrack.Resolution;
            _layout = null;
        }

        public void Zoom(float factor)
        {
            _zoom = Mathf.Clamp(_zoom * factor, MIN_SPACE, MAX_SPACE);
            _layout = null;
        }

        /// <summary>
        /// Moves the cursor, and turns the page if needed.
        /// </summary>
        public void Render(double tick)
        {
            var size = _transform.rect.size;
            float scale = _bars.canvas.rootCanvas.scaleFactor;
            bool isChanged = _layout is null || size != _size || scale != _scale;
            if (isChanged)
            {
                _size = size;
                _scale = scale;
                _space = Mathf.Max(1f, Mathf.Round(_zoom * scale)) / scale;
                _layout = DrumNotationLayout.Create(_measures, _resolution, Mathf.Max(1f, size.x / _space - MARGIN * 2));
            }

            int current = _layout.FindSystem(tick);
            if (current < _firstSystem || current >= _firstSystem + SystemsPerPage)
            {
                _firstSystem = current;
                isChanged = true;
            }

            if (isChanged)
            {
                RenderPage();
            }

            var system = _layout.Systems[current];
            float bottom = GetStaffY(current);
            _cursor.anchoredPosition = new Vector2(GetPageX(system.GetX(tick) + HALF_HEAD), bottom + 2.5f * _space);
            _cursor.sizeDelta = new Vector2(3f, 12f * _space);
        }

        /// <summary>
        /// The start of the line that is a number of lines away from the one at a tick.
        /// </summary>
        public uint GetLineStart(double tick, int offset)
        {
            if (_layout is null)
            {
                return (uint) tick;
            }

            int index = Mathf.Clamp(_layout.FindSystem(tick) + offset, 0, _layout.Systems.Count - 1);
            return _layout.Systems[index].Tick;
        }

        /// <summary>
        /// Finds what is at a point on the page.
        /// </summary>
        /// <param name="point">The point, measured from the bottom left.</param>
        /// <param name="note">The note there, if any.</param>
        /// <param name="tick">The time there. Not rounded.</param>
        /// <param name="pad">The pad that is written at that height.</param>
        /// <returns>False if nothing can be written there.</returns>
        public bool TryGetPosition(Vector2 point, out DrumNote note, out double tick, out FourLaneDrumPad pad)
        {
            note = null;
            tick = 0;
            pad = default;
            if (_layout is null)
            {
                return false;
            }

            int index = _firstSystem + (int) ((_transform.rect.height - point.y) / SystemHeight);
            if (index < 0 || index >= _layout.Systems.Count)
            {
                return false;
            }

            var system = _layout.Systems[index];
            float x = GetStaffX(point.x);
            float y = (point.y - GetStaffY(index)) / _space;

            float nearest = float.MaxValue;
            foreach (var head in system.Heads)
            {
                float distanceX = Mathf.Abs(head.X - x);
                float distanceY = Mathf.Abs(head.Y - y);
                if (distanceX <= CLICK_WIDTH && distanceY <= CLICK_HEIGHT && distanceX + distanceY < nearest)
                {
                    nearest = distanceX + distanceY;
                    note = head.Note;
                }
            }

            if (note is not null)
            {
                tick = note.Tick;
                pad = (FourLaneDrumPad) note.Pad;
                return true;
            }

            tick = system.GetTick(x - HALF_HEAD);
            if (DrumNotation.GetPad(Mathf.RoundToInt(y * 2f)) is not { } written)
            {
                return false;
            }

            pad = written;
            return true;
        }

        public IEnumerable<DrumNote> GetNotesIn(Vector2 start, Vector2 end)
        {
            if (_layout is null)
            {
                yield break;
            }

            var min = Vector2.Min(start, end);
            var max = Vector2.Max(start, end);
            int last = Math.Min(_layout.Systems.Count, _firstSystem + SystemsPerPage + 1);
            for (int i = _firstSystem; i < last; i++)
            {
                foreach (var head in _layout.Systems[i].Heads)
                {
                    var position = new Vector2(GetPageX(head.X), GetStaffY(i) + head.Y * _space);
                    if (position.x >= min.x && position.x <= max.x && position.y >= min.y && position.y <= max.y)
                    {
                        yield return head.Note;
                    }
                }
            }
        }

        private void RenderPage()
        {
            _bars.Clear(LINE_THICKNESS * _space);
            // Music fonts are made so that their size is four staff spaces
            _glyphs.Clear(_space * 4f);

            // One more than fits, to show that the music goes on
            int count = Math.Min(SystemsPerPage + 1, _layout.Systems.Count - _firstSystem);
            for (int i = 0; i < count; i++)
            {
                int index = _firstSystem + i;
                var system = _layout.Systems[index];
                float bottom = GetStaffY(index);
                foreach (var bar in system.Bars)
                {
                    _bars.Add(Rect.MinMaxRect(GetPageX(bar.Left), bottom + bar.Bottom * _space,
                        GetPageX(bar.Right), bottom + bar.Top * _space));
                }

                foreach (var glyph in system.Glyphs)
                {
                    _glyphs.Add(glyph.Character, new Vector2(GetPageX(glyph.X), bottom + glyph.Y * _space),
                        glyph.IsApproximate ? ApproximateColor : InkColor);
                }

                if (i == _numbers.Count)
                {
                    _numbers.Add(CreateNumber());
                }

                _numbers[i].gameObject.SetActive(true);
                _numbers[i].text = system.MeasureNumber.ToString();
                _numbers[i].fontSize = _space * 1.4f;
                _numbers[i].rectTransform.anchoredPosition = new Vector2(GetPageX(0f), bottom + 4.6f * _space);
            }

            for (int i = count; i < _numbers.Count; i++)
            {
                _numbers[i].gameObject.SetActive(false);
            }
        }

        private float GetPageX(float staffX) => (staffX + MARGIN) * _space;
        private float GetStaffX(float pageX) => pageX / _space - MARGIN;

        /// <summary>The height of the bottom staff line on the page.</summary>
        private float GetStaffY(int system)
        {
            return _transform.rect.height - (system - _firstSystem) * SystemHeight - _layout.Top * _space;
        }

        private TextMeshProUGUI CreateNumber()
        {
            var number = CreateObject<TextMeshProUGUI>("Measure", transform);
            number.font = _textFont;
            number.color = InkColor;
            number.raycastTarget = false;
            number.alignment = TextAlignmentOptions.BottomLeft;
            number.textWrappingMode = TextWrappingModes.NoWrap;
            number.rectTransform.anchorMin = number.rectTransform.anchorMax = number.rectTransform.pivot = Vector2.zero;
            number.rectTransform.sizeDelta = new Vector2(100f, 30f);
            return number;
        }

        private static T CreateObject<T>(string name, Transform parent) where T : Graphic
        {
            var gameObject = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            gameObject.transform.SetParent(parent, false);
            return gameObject.AddComponent<T>();
        }

        private static void Stretch(RectTransform rectTransform)
        {
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }
    }
}
