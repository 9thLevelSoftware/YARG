using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// A screen that is built in code and covers a menu, so that the menu's prefab stays the same as upstream's.
    /// </summary>
    public abstract class DrumOverlay : MonoBehaviour
    {
        // The menu's button bar covers the bottom of the content area
        private const float BOTTOM_BAR_HEIGHT = 108f;
        // Above the canvases of the music library, which go up to 106, and below dialogs and toasts
        private const int SORTING_ORDER = 107;

        protected static readonly Color PanelColor = new(0.07f, 0.08f, 0.13f, 1f);
        protected static readonly Color ButtonColor = new(0.2f, 0.24f, 0.36f, 1f);
        protected static readonly Color SelectedColor = new(0.85f, 0.55f, 0.1f, 1f);
        protected static readonly Color ConfirmColor = new(0.09f, 0.55f, 0.42f, 1f);

        protected TMP_FontAsset Font { get; private set; }

        protected static T Create<T>(string name, Transform parent, TMP_FontAsset font) where T : DrumOverlay
        {
            var panel = CreateImage(name, parent, PanelColor);
            SetAnchors(panel.rectTransform, Vector2.zero, Vector2.one);
            panel.rectTransform.offsetMin = new Vector2(0f, BOTTOM_BAR_HEIGHT);

            // The parent may arrange its children, which must not affect an overlay
            panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var canvas = panel.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = SORTING_ORDER;
            panel.gameObject.AddComponent<GraphicRaycaster>();

            panel.gameObject.SetActive(false);
            var overlay = panel.gameObject.AddComponent<T>();
            overlay.Font = font;
            return overlay;
        }

        protected void Show()
        {
            transform.SetAsLastSibling();
            gameObject.SetActive(true);

            // Unity ignores this on a canvas that isn't active in a scene yet
            var canvas = GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = SORTING_ORDER;
        }

        protected static void SetInteractable(Button button, bool interactable)
        {
            button.interactable = interactable;
            button.GetComponentInChildren<TextMeshProUGUI>().alpha = interactable ? 1f : 0.3f;
        }

        protected static RectTransform CreateObject(string name, Transform parent)
        {
            var rectTransform = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rectTransform.gameObject.layer = parent.gameObject.layer;
            rectTransform.SetParent(parent, false);
            return rectTransform;
        }

        protected static Image CreateImage(string name, Transform parent, Color color)
        {
            var image = CreateObject(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        protected TextMeshProUGUI CreateText(string name, Transform parent, string text, float maxSize)
        {
            var label = CreateObject(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = Font;
            label.text = text;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = maxSize;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        protected Button CreateButton(string name, Transform parent, string text, Color color, Action onClick)
        {
            var image = CreateImage(name, parent, color);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            // Otherwise the space bar would also press the button that was clicked last
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                EventSystem.current.SetSelectedGameObject(null);
                onClick();
            });

            var label = CreateText("Label", image.transform, text, 26f);
            SetAnchors(label.rectTransform, new(0.06f, 0.1f), new(0.94f, 0.9f));
            return button;
        }

        protected static void SetAnchors(RectTransform rectTransform, Vector2 min, Vector2 max)
        {
            rectTransform.anchorMin = min;
            rectTransform.anchorMax = max;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }
    }
}
