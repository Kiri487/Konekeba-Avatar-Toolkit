using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class GarmentPlaceTests
    {
        // Half a ball for the skull, with hair falling from its rim.
        static List<Vector3> Hair(float radius, Vector3 crown, float length = 0, float flare = 0)
        {
            var points = new List<Vector3>();
            for (int i = 0; i <= 24; i++)
                for (int k = 0; k < 48; k++)
                {
                    float down = i / 24f * Mathf.PI / 2, around = k / 48f * Mathf.PI * 2;
                    var side = new Vector3(Mathf.Sin(around), 0, Mathf.Cos(around));
                    points.Add(crown + (side * Mathf.Sin(down) + Vector3.up * (Mathf.Cos(down) - 1)) * radius);
                    if (length > 0 && side.z < 0) points.Add(crown + side * (radius + flare * i / 24) + Vector3.down * (radius + length * i / 24));
                }
            return points;
        }

        static HairShape Read(IReadOnlyList<Vector3> points, float? middle = null)
        {
            Assert.True(HairShape.Read(points, middle, out var shape));
            return shape;
        }

        [Test]
        public void HairIsReadByTheSkullItCovers()
        {
            var crown = new Vector3(0, 1.5f, .02f);
            var plain = Read(Hair(.1f, crown));
            Assert.Less(Vector3.Distance(crown, plain.Crown), .01f);
            Assert.AreEqual(.2f, plain.Width, .01f);
            Assert.AreEqual(.2f, plain.Depth, .01f);

            // Long hair that gets wider, a bun on one side and a strand that stands up change little.
            var full = Hair(.1f, crown, .5f, .15f);
            full.AddRange(Hair(.04f, crown + new Vector3(.16f, -.03f, 0)));
            for (int i = 0; i < 10; i++) full.Add(crown + new Vector3(0, .004f * i - .005f, .05f));
            var other = Read(full, 0);
            Assert.Less(Vector3.Distance(crown, other.Crown), .02f);
            Assert.AreEqual(1, HairShape.Ratio(plain, other), .1f);

            // The same hair at another size and place is found exactly.
            var moved = Read(full.Select(p => p * 1.12f + new Vector3(0, .3f, -.1f)).ToArray(), 0);
            Assert.AreEqual(1 / 1.12f, HairShape.Ratio(other, moved), .001f);
            Assert.Less(Vector3.Distance(other.Crown * 1.12f + new Vector3(0, .3f, -.1f), moved.Crown), .001f);

            Assert.False(HairShape.Read(new Vector3[0], null, out _));
            Assert.False(HairShape.Read(Enumerable.Repeat(Vector3.one, 50).ToArray(), null, out _));
            foreach (var name in new[] { "Hair_Back", "hair", "Bangs", "Ponytail", "前髪", "後ろ髪", "ヘア" }) Assert.True(HairShape.IsHair(name), name);
            foreach (var name in new[] { "Cat_Ear", "Cat_Tail", "Ears", "Outfit_Cap", "Body", "髪飾り", "ヘアピン", "獣耳" }) Assert.False(HairShape.IsHair(name), name);
        }

        [Test]
        public void BonesAreFoundWhateverTheirCase()
        {
            var model = new[] { "Hips", "Head", "Hand.L", "foot.L" };
            var plain = new BoneNames(new[] { "hips", "HEAD", "hand.l", "Foot.L", "Skirt" }, model);
            Assert.AreEqual(4, plain.Count);
            CollectionAssert.AreEqual(new[] { "Hips", "Head", "Hand.L", "foot.L", null }, new[] { "hips", "HEAD", "hand.l", "Foot.L", "Skirt" }.Select(plain.Find));
            var marked = new BoneNames(new[] { "KF_hips", "kf_Head", "KF_HAND.L" }, model);
            CollectionAssert.AreEqual(new[] { "Hips", "Head", "Hand.L" }, new[] { "KF_hips", "kf_Head", "KF_HAND.L" }.Select(marked.Find));

            // The one written in the same way is the bone, whatever else is called like it.
            var both = new BoneNames(new[] { "hips", "Hips", "Head" }, model);
            Assert.AreEqual("Hips", both.Find("Hips"));
            Assert.IsNull(both.Find("hips"));
            foreach (var other in new[] { "headphone", "forehead", "Cup" }) Assert.AreEqual(0, new BoneNames(new[] { other }, model).Count, other);
        }

        [Test]
        public void PlacesAreStoredAndDamagedOnesDoNotLoseTheWardrobe()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioPlace-" + Guid.NewGuid().ToString("N"));
            try
            {
                string Id() => Guid.NewGuid().ToString("N");
                var cup = new Garment { guid = Id(), name = "Cup", at = "RightHand", position = new Vector3(.1f, 0, -.2f), angles = Vector3.up * 30, scale = 2 };
                var outfit = new Outfit { id = Id(), name = "Outfit", guid = Id(), garments = { cup } };
                var wardrobe = new Wardrobe { characters = { new Character { id = Id(), name = "One", outfit = outfit.id, outfits = { outfit } } } };
                var store = new FaceStore(dir);
                Garment[] Again() => new FaceStore(dir).LoadWardrobe(out _).characters.Single().outfits.Single().garments.ToArray();
                Assert.True(store.SaveWardrobe(wardrobe));
                Assert.AreEqual(1, wardrobe.version, "Older versions can still read it");
                var read = Again().Single();
                Assert.AreEqual((cup.at, cup.position, cup.angles, 2f, cup.guid), (read.at, read.position, read.angles, read.Size, read.Key));

                var second = cup.Copy();
                second.id = Id();
                second.name = "Cup 2";
                outfit.garments.Add(second);
                Assert.True(store.SaveWardrobe(wardrobe));
                Assert.AreEqual(2, wardrobe.version, "Older versions would throw such a list away");
                Assert.AreEqual(2, Again().Select(g => g.Key).Distinct().Count());
                outfit.garments[1].id = "";
                Assert.False(store.SaveWardrobe(wardrobe), "Two that cannot be told apart");
                outfit.garments.RemoveAt(1);

                foreach (var broken in new Action[] { () => cup.at = "Nowhere", () => cup.at = "3", () => cup.at = "999", () => cup.scale = -1, () => cup.position = Vector3.one * 1e6f, () => cup.angles.x = float.NaN })
                {
                    (cup.at, cup.position, cup.angles, cup.scale) = ("Head", Vector3.up, Vector3.zero, 1.5f);
                    Assert.True(store.SaveWardrobe(wardrobe));
                    broken();
                    Assert.False(store.SaveWardrobe(wardrobe));
                }
                (cup.at, cup.position, cup.angles, cup.scale) = ("Head", Vector3.up, Vector3.zero, 1.5f);
                Assert.True(store.SaveWardrobe(wardrobe));
                var file = Directory.GetFiles(dir, "*.json").Single();
                File.WriteAllText(file, File.ReadAllText(file).Replace("\"scale\":1.5", "\"scale\":-4.0"));
                read = Again().Single();
                Assert.AreEqual(("Head", Vector3.zero, 1f), (read.at, read.position, read.Size));

                // A prop that lost its place stands beside the character. Clothes go back to the skeleton.
                foreach (var kind in new[] { GarmentKind.Prop, GarmentKind.Unset })
                    foreach (string lost in new[] { "", "999", "Nowhere" })
                    {
                        (cup.kind, cup.at) = (kind, "Head");
                        Assert.True(store.SaveWardrobe(wardrobe));
                        File.WriteAllText(file, File.ReadAllText(file).Replace("\"at\":\"Head\"", "\"at\":\"" + lost + "\""));
                        Assert.AreEqual(kind == GarmentKind.Prop ? Garment.Beside : "", Again().Single().at, kind + " " + lost);
                    }

                var old = JsonUtility.FromJson<Outfit>("{\"garments\":[{\"guid\":\"" + cup.guid + "\",\"name\":\"Old\"}]}").garments.Single();
                Assert.False(old.Placed || old.Moved || old.shared);
                Assert.AreEqual((cup.guid, 1f), (old.Key, old.Size));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
