using System;
using System.Collections.Generic;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // What was set before, shown grey while nothing runs. Only what belongs to no model, and only read.
    public sealed partial class StudioWindow
    {
        // Replaced in tests.
        public static Func<FaceStore> OpenStore = () => new FaceStore(FaceStore.Local);
        (DailySettings daily, bool vowels, IReadOnlyList<Stance> still)? saved;

        // Read once, since the panel refreshes all the time. Forgotten whenever Play starts or ends.
        (DailySettings daily, bool vowels, IReadOnlyList<Stance> still) Saved
        {
            get
            {
                if (saved == null)
                {
                    var store = OpenStore();
                    var daily = store.LoadDaily();
                    saved = (daily, store.LoadVowels(VowelSet.Find(daily.language)) != null, store.LoadStill());
                }
                return saved.Value;
            }
        }

        // In the place of what a character brings with it, until there is one.
        static void Await(VisualElement parent, string text = null) =>
            Text(parent, text ?? T("載入角色後可調整。"), "description").AddToClassList("waiting");

        DailySettings Daily => Dressing ? preview.Daily : Saved.daily;
    }
}
