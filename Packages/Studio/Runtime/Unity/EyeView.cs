using UnityEngine;

namespace Studio
{
    public sealed class EyeView : MonoBehaviour
    {
        public Transform Left, Right;
        public void Apply(Tracking tracking)
        {
            var scale = Left.localScale;
            scale.y = 1 - tracking.Left;
            Left.localScale = scale;
        }
    }
}
