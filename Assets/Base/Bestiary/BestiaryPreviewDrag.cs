using UnityEngine;
using UnityEngine.EventSystems;

namespace Base.Bestiary
{
    /// <summary>
    /// Lets players click and drag horizontally on the specimen RawImage to spin the 3D enemy model.
    /// </summary>
    public sealed class BestiaryPreviewDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IEndDragHandler
    {
        [SerializeField] private BestiaryModelPreview preview;
        [SerializeField, Min(0.05f)] private float dragSensitivity = 0.55f;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || preview == null) return;
            preview.SetDragging(true);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || preview == null) return;
            preview.RotateManually(-eventData.delta.x * dragSensitivity);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || preview == null) return;
            preview.SetDragging(false);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (preview == null) return;
            preview.SetDragging(false);
        }
    }
}
