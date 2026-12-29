using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// Draws many filled rectangles at once. Positions are measured from the bottom left.
    /// </summary>
    public class DrumSheetBars : MaskableGraphic
    {
        private readonly List<Rect> _bars = new();

        public void Clear()
        {
            _bars.Clear();
            SetVerticesDirty();
        }

        public void Add(Rect bar)
        {
            _bars.Add(bar);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var origin = rectTransform.rect.min;
            foreach (var bar in _bars)
            {
                int index = mesh.currentVertCount;
                mesh.AddVert(origin + new Vector2(bar.xMin, bar.yMin), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(bar.xMin, bar.yMax), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(bar.xMax, bar.yMax), color, Vector4.zero);
                mesh.AddVert(origin + new Vector2(bar.xMax, bar.yMin), color, Vector4.zero);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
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
        private int _size;

        public override Texture mainTexture => _font != null ? _font.material.mainTexture : base.mainTexture;

        public void Initialize(Font font)
        {
            _font = font;
            SetMaterialDirty();
        }

        public void Clear(int size)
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
            float toLocal = (float) _size / fontSize;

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
