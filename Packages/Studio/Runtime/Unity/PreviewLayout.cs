using UnityEngine;

namespace Studio.Validation
{
    // The model fills the view with a small margin.
    public readonly struct PreviewLayout
    {
        public readonly Rect Body;
        public readonly float HalfHeight;

        public PreviewLayout(float width, float height, Vector2 size)
        {
            var view = new Vector2(Mathf.Max(1, width), Mathf.Max(1, height));
            size = Vector2.Max(size, Vector2.one * .001f);
            float pixels = Mathf.Min(view.x / size.x, view.y / size.y) / 1.10f;
            HalfHeight = view.y / (2 * pixels);
            var span = size * pixels;
            Body = new Rect((view - span) / 2, span);
        }
    }

    public partial class AvatarPreview
    {
        public float PreviewFps => fps;
        public bool HasLeftBlink => blink?.HasLeft == true;
        public bool HasRightBlink => blink?.HasRight == true;
        public bool HasBothBlink => blink != null && (blink.Combined || blink.Separate);

        Vector3 pan;
        float yaw, pitch, zoom = 1;
        int dragButton = -1;
        Vector2 press, previousMouse;
        bool dragging, middleClicked;
        float lastClick;

        void ResetView()
        {
            pan = Vector3.zero;
            yaw = pitch = 0;
            zoom = 1;
            CancelGesture();
        }

        void CancelGesture()
        {
            dragButton = -1;
            middleClicked = false;
        }

        protected void OnApplicationFocus(bool focused)
        {
            if (!focused) CancelGesture();
        }

        protected void HandleViewInput(Event e)
        {
            var point = e.mousePosition;
            if (e.type == EventType.MouseDown || e.type == EventType.ScrollWheel)
            {
                var pixel = new Vector2(point.x, Screen.height - point.y);
                if (!body.pixelRect.Contains(pixel))
                {
                    CancelGesture();
                    return;
                }
                if (e.type == EventType.ScrollWheel)
                {
                    zoom = Mathf.Clamp(zoom * Mathf.Exp(e.delta.y * .05f), .1f, 4f);
                    middleClicked = false;
                }
                else
                {
                    if (e.button != 0 && e.button != 2) return;
                    if (e.button == 2 && middleClicked && Time.unscaledTime - lastClick <= .35f &&
                        (point - press).sqrMagnitude <= 25)
                        ResetView();
                    else
                    {
                        dragButton = e.button;
                        press = previousMouse = point;
                        dragging = middleClicked = false;
                    }
                }
            }
            else if (e.type == EventType.MouseDrag && e.button == dragButton)
            {
                if (dragging || (point - press).sqrMagnitude >= 9)
                {
                    dragging = true;
                    var delta = point - previousMouse;
                    previousMouse = point;
                    if (dragButton == 0)
                    {
                        yaw = (yaw + delta.x * .3f) % 360;
                        pitch = Mathf.Clamp(pitch - delta.y * .3f, -85, 85);
                    }
                    else
                    {
                        float units = 2 * body.orthographicSize / Mathf.Max(1, body.pixelHeight);
                        pan += body.transform.rotation * new Vector3(-delta.x, delta.y, 0) * units;
                    }
                }
            }
            else if (e.type == EventType.MouseUp && e.button == dragButton)
            {
                middleClicked = dragButton == 2 && !dragging;
                if (middleClicked) lastClick = Time.unscaledTime;
                dragButton = -1;
            }
            else return;
            e.Use();
        }

        void FramePreview()
        {
            FrameBody(body, new PreviewLayout(Screen.width, Screen.height, BodySize), Screen.height,
                zoom, Quaternion.Euler(pitch, yaw, 0), pan);
        }

        // Sitting down takes the camera along, so the face stays where it is in the picture.
        float Lowered => TrackingFace?.Rig.Legs.Lowered ?? 0;
        Bounds Follow(Bounds area) => new Bounds(area.center + Vector3.up * Lowered, area.size);

        // A model may face away from world Z. Project the measured box onto camera right.
        Vector2 BodySize => new Vector2(
            Mathf.Abs(front.z) * bounds.size.x + Mathf.Abs(front.x) * bounds.size.z, bounds.size.y);

        void FrameBody(Camera camera, PreviewLayout layout, float height,
            float zoom, Quaternion turn, Vector3 pan)
        {
            camera.orthographicSize = layout.HalfHeight * zoom;
            var orbit = Quaternion.LookRotation(-front) * turn;
            camera.transform.SetPositionAndRotation(bounds.center + Vector3.up * Lowered + pan - orbit * Vector3.forward * 4, orbit);
        }

    }
}
