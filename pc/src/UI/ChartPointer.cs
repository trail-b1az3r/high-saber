// Tells where a picture is pointed at, every frame while it is. Needs a picture that can be pointed at (raycastTarget).
using System;
using HighSaber.PC.Server;
using HMUI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace HighSaber.PC.UI {
    internal class ChartPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        /// The part of the way from the left edge to the right one. Null when it is no longer pointed at
        internal Action<float?> Moved;
        private PointerEventData _pointer;

        public void OnPointerEnter(PointerEventData data) => _pointer = data;
        public void OnPointerExit(PointerEventData data) => Leave();
        private void OnDisable() => Leave();

        private void Leave() {
            if (_pointer == null) return;
            _pointer = null;
            Moved?.Invoke(null);
        }

        private void Update() {
            // The game keeps one of these for each pointer and changes it every frame
            if (_pointer == null || !_pointer.pointerCurrentRaycast.isValid) return;
            var canvas = GetComponentInParent<UnityEngine.Canvas>();
            if (canvas == null) return;
            var screen = canvas.rootCanvas.transform;
            var bent = GetComponentInParent<CurvedCanvasSettings>();
            // The place is on the bent screen, and the picture is laid out on a flat one
            var at = screen.InverseTransformPoint(_pointer.pointerCurrentRaycast.worldPosition);
            var flat = screen.TransformPoint(new Vector3(BentCurve.Flat(at.x, at.z, bent != null ? bent.radius : 0), at.y, 0));
            var shape = (RectTransform)transform;
            Moved?.Invoke((shape.InverseTransformPoint(flat).x - shape.rect.xMin) / shape.rect.width);
        }
    }
}
