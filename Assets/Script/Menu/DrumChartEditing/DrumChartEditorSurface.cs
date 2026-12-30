using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// Reports clicks and drags as positions within its rectangle, measured from the bottom left.
    /// </summary>
    public class DrumChartEditorSurface : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private Vector2 _start;

        public Action<Vector2> Clicked;
        /// <summary>The start and end of a drag that is still going.</summary>
        public Action<Vector2, Vector2> Dragging;
        public Action<Vector2, Vector2> Dragged;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && !eventData.dragging)
            {
                Clicked?.Invoke(GetPoint(eventData, eventData.position));
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            // Unity only calls it a drag once the pointer has moved some way
            _start = GetPoint(eventData, eventData.pressPosition);
        }

        public void OnDrag(PointerEventData eventData)
        {
            Dragging?.Invoke(_start, GetPoint(eventData, eventData.position));
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            Dragged?.Invoke(_start, GetPoint(eventData, eventData.position));
        }

        private Vector2 GetPoint(PointerEventData eventData, Vector2 screenPosition)
        {
            var rectTransform = (RectTransform) transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPosition,
                eventData.pressEventCamera, out var point);
            return point - rectTransform.rect.min;
        }
    }
}
