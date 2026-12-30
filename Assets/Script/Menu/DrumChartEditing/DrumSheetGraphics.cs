using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// Draws many filled rectangles at once. Positions are measured from the bottom left. Edges are moved to the nearest
    /// pixel, and every rectangle is at least a pixel thick, since thinner ones can fall between pixels and disappear.
    /// </summary>
    public class DrumSheetBars : MaskableGraphic
    {
        private readonly List<Rect> _bars = new();

        private float _lineThickness;

        /// <param name="lineThickness">How thick the thinnest lines are.</param>
        public void Clear(float lineThickness)
        {
            _bars.Clear();
            _lineThickness = lineThickness;
            SetVerticesDirty();
        }

        public void Add(Rect bar)
        {
            _bars.Add(bar);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (canvas == null)
            {
                return;
            }

            var origin = rectTransform.rect.min;
            var root = canvas.rootCanvas;
            var rootTransform = (RectTransform) root.transform;
            float scale = root.scaleFactor;

            // From the bottom left corner of the screen to the bottom left corner of this
            Vector2 corner = rootTransform.InverseTransformPoint(rectTransform.TransformPoint(origin));
            corner -= rootTransform.rect.min;

            foreach (var bar in _bars)
            {
                var (left, right) = Snap(bar.xMin, bar.xMax, corner.x);
                var (bottom, top) = Snap(bar.yMin, bar.yMax, corner.y);
                int index = mesh.currentVertCount;
                mesh.AddVert(origin + new Vector2(left, bottom), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(left, top), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(right, top), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(right, bottom), color, Vector4.zero);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
            }

            float GetPixels(float thickness) => Mathf.Max(1f, Mathf.Round(thickness * scale));

            (float Start, float End) Snap(float start, float end, float offset)
            {
                float first = Mathf.Round((start + offset) * scale);
                float last = first + GetPixels(end - start);
                if (end - start > _lineThickness * 8f)
                {
                    // Long ones end at the far side of a line, like beams at the last stem
                    last = Mathf.Round((end + offset - _lineThickness) * scale) + GetPixels(_lineThickness);
                }

                return (first / scale - offset, last / scale - offset);
            }
        }
    }

    /// <summary>
    /// Draws many characters of a font at once, each at its own place. Positions are measured from the bottom left.
    /// </summary>
    public class DrumSheetGlyphs : MaskableGraphic
    {
        private readonly List<(char Character, Vector2 Position, Color Color)> _glyphs = new();

        private Font _font;
        private float _size;

        public override Texture mainTexture => _font != null ? _font.material.mainTexture : base.mainTexture;

        public void Initialize(Font font)
        {
            _font = font;
            SetMaterialDirty();
        }

        public void Clear(float size)
        {
            _glyphs.Clear();
            _size = size;
            SetVerticesDirty();
        }

        public void Add(char character, Vector2 position, Color glyphColor)
        {
            _glyphs.Add((character, position, glyphColor));
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            Font.textureRebuilt += OnTextureRebuilt;
        }

        protected override void OnDisable()
        {
            Font.textureRebuilt -= OnTextureRebuilt;
            base.OnDisable();
        }

        private void OnTextureRebuilt(Font font)
        {
            if (font != _font || CanvasUpdateRegistry.IsRebuildingGraphics() || CanvasUpdateRegistry.IsRebuildingLayout())
            {
                return;
            }

            SetAllDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_font == null || _glyphs.Count == 0 || _size <= 0)
            {
                return;
            }

            // Characters are drawn as large as they appear on screen, to keep them sharp
            float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
            int fontSize = Mathf.Max(1, Mathf.RoundToInt(_size * scale));
            float toLocal = _size / fontSize;

            // All at once, since requesting more later can move the ones already there
            var characters = new HashSet<char>();
            foreach (var glyph in _glyphs)
            {
                characters.Add(glyph.Character);
            }
            _font.RequestCharactersInTexture(string.Concat(characters), fontSize);

            var origin = rectTransform.rect.min;
            foreach (var (character, position, glyphColor) in _glyphs)
            {
                if (!_font.GetCharacterInfo(character, out var info, fontSize))
                {
                    continue;
                }

                var min = origin + position + new Vector2(info.minX, info.minY) * toLocal;
                var max = origin + position + new Vector2(info.maxX, info.maxY) * toLocal;
                int index = mesh.currentVertCount;
                mesh.AddVert(min, glyphColor, info.uvBottomLeft);
                mesh.AddVert(new Vector2(min.x, max.y), glyphColor, info.uvTopLeft);
                mesh.AddVert(max, glyphColor, info.uvTopRight);
                mesh.AddVert(new Vector2(max.x, min.y), glyphColor, info.uvBottomRight);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
            }
        }
    }
}
