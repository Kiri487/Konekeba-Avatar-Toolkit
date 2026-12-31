using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Studio.Validation
{
    // Stored as a factor or in seconds, shown in whole percent or milliseconds.
    sealed class UnitSlider : Slider
    {
        public const float Percent = 100, Milliseconds = 1000;
        readonly float scale;

        // The range and what is written are stored values.
        public UnitSlider(string title, string id, float min, float max, Action<float> write, float scale = Percent)
            : base(title, min * scale, max * scale)
        {
            this.scale = scale;
            name = id;
            showInputField = true;
            AddToClassList("shape");
            this.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (!float.IsNaN(e.newValue)) write(Mathf.Clamp(Mathf.Round(e.newValue) / scale, min, max));
            });
        }

        public void Show(float stored)
        {
            float shown = Mathf.Round(stored * scale);
            if (value != shown) SetValueWithoutNotify(shown);
        }
    }
}
