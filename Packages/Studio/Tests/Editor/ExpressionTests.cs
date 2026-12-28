using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class ExpressionTests
    {
        static Expression Make(string name, bool layer = false) => new Expression { id = Guid.NewGuid().ToString("N"), name = name, layer = layer };

        [Test] public void OnlyLayersLieOnTopOfOthers()
        {
            var mixer = new ExpressionMixer();
            Expression smile = Make("Smile"), angry = Make("Angry"), blush = Make("Blush", true), tears = Make("Tears", true);
            foreach (var expression in new[] { smile, blush, tears }) mixer.Set(expression, true);
            Assert.True(mixer.IsOn(smile) && mixer.IsOn(blush) && mixer.IsOn(tears));
            mixer.Set(angry, true);
            Assert.False(mixer.IsOn(smile));
            Assert.True(mixer.IsOn(angry) && mixer.IsOn(blush) && mixer.IsOn(tears));
            mixer.Set(angry, false);
            Assert.True(mixer.IsOn(blush), "Taking one off leaves the layers");
            mixer.SetAllOff();
            mixer.Tick(1, .2f);
            Assert.False(mixer.Active);
        }

        [Test] public void PartsAreHeldWhileTheyFade()
        {
            var mixer = new ExpressionMixer();
            Expression smile = Make("Smile"), wink = Make("Wink");
            smile.noBlink = wink.noBlink = true;
            smile.noGaze = true;
            var tracked = Enumerable.Repeat(1f, FaceMotion.Size).ToArray();
            mixer.Set(smile, true);
            mixer.Tick(.1f, .2f);
            Assert.AreEqual(.5f, mixer.Free(FacePart.Blink), .001f);
            mixer.Tick(.1f, .2f);
            var values = mixer.Filter(tracked);
            Assert.AreEqual(0, values[(int)FaceChannel.EyeBlinkLeft]);
            Assert.AreEqual(0, values[(int)FaceChannel.EyeWideRight]);
            Assert.AreEqual(0, values[(int)FaceChannel.EyeLookUpLeft]);
            foreach (var free in new[] { FaceChannel.JawOpen, FaceChannel.MouthPucker, FaceChannel.BrowInnerUp, FaceChannel.CheekPuff, FaceChannel.Pitch, FaceChannel.Yaw })
                Assert.AreEqual(1, values[(int)free], free.ToString());
            Assert.True(tracked.All(v => v == 1), "The tracked values are only read");
            // Both hold the lids, so they stay still from one to the other.
            mixer.Set(wink, true);
            mixer.Tick(.05f, .2f);
            Assert.AreEqual(0, mixer.Free(FacePart.Blink), .001f);
            Assert.Greater(mixer.Free(FacePart.Gaze), 0);
            mixer.Set(wink, false);
            mixer.Tick(0, 0);
            Assert.AreEqual(1, mixer.Free(FacePart.Blink), "No fade at all switches at once");
        }

        [Test] public void StoredWithTheCharacterAndOlderFilesHaveNone()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioExpressions-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var data = new Wardrobe();
                var character = new Character { id = Guid.NewGuid().ToString("N"), name = "A" };
                var outfit = new Outfit { id = Guid.NewGuid().ToString("N"), name = "A", guid = Guid.NewGuid().ToString("N") };
                character.outfits.Add(outfit);
                character.outfit = outfit.id;
                data.characters.Add(character);
                data.character = character.id;
                var smile = Make("Smile", true);
                smile.noMouth = true;
                smile.shapes.Add(new ShapeState { key = "eye_joy", value = 0 });
                character.expressions.Add(smile);
                Assert.True(store.SaveWardrobe(data));
                var read = store.LoadWardrobe(out _).characters.Single().expressions.Single();
                Assert.AreEqual("Smile", read.name);
                Assert.True(read.layer && read.noMouth && !read.noBlink);
                Assert.AreEqual("eye_joy", read.shapes.Single().key);
                Assert.AreEqual(0, JsonUtility.FromJson<Character>("{\"name\":\"Old\"}").expressions.Count);

                smile.shapes[0].value = float.NaN;
                Assert.False(store.SaveWardrobe(data));
                smile.shapes[0].value = 50;
                character.expressions.Add(smile);
                Assert.False(store.SaveWardrobe(data), "Every one has its own id");

                var daily = DailySettings.Defaults;
                foreach (float fade in new[] { -1f, 0, .35f, 1 })
                {
                    daily.expressionFade = fade;
                    Assert.True(store.SaveDaily(daily));
                    Assert.AreEqual(fade, store.LoadDaily().expressionFade);
                }
                foreach (float fade in new[] { -2f, 1.5f, float.NaN })
                {
                    daily.expressionFade = fade;
                    Assert.False(store.SaveDaily(daily));
                }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void AnExpressionIsCopiedWhole()
        {
            var smile = Make("Smile", true);
            smile.noBrows = true;
            smile.shapes.Add(new ShapeState { key = "a", value = 30 });
            var copy = smile.Copy();
            copy.shapes[0].value = 80;
            Assert.AreEqual(30, smile.shapes[0].value);
            copy.name = "Other";
            copy.layer = false;
            copy.Take(smile);
            Assert.True(copy.layer && copy.noBrows);
            Assert.AreEqual("Other", copy.name);
            Assert.AreEqual(30, copy.shapes.Single().value);
        }
    }
}
