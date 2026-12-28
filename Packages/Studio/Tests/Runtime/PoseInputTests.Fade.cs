using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator PartsFadeInBothPicturesAndEndExactly()
        {
            var originalModel = AvatarPreview.OpenModel;
            var originalPrefab = AvatarPreview.OpenPrefab;
            var transport = AvatarOutput.OpenSender;
            var dir = Path.Combine(Path.GetTempPath(), "StudioFade-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic fade");
            var host = new GameObject("Fade");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var red = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
            var blue = new Material(red) { color = Color.blue };
            RenderTexture game = null;
            Texture2D read = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                void Cube(string name, Material material, Vector3 place, Vector3 size)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = name;
                    cube.transform.SetParent(source.transform, false);
                    cube.transform.localPosition = place;
                    cube.transform.localScale = size;
                    cube.GetComponent<Renderer>().sharedMaterial = material;
                }
                Cube("Body", red, Vector3.zero, new Vector3(.4f, 2, .4f));
                // Above the body, so a flipped picture is noticed from any side.
                Cube("Hat", blue, new Vector3(0, 1.4f, 0), Vector3.one * .4f);
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenModel = _ => PrefabAdapter.Create(source, guid: guid);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                preview.Clock = 100;
                RenderTexture sent = null;
                AvatarOutput.OpenSender = (go, texture) => { sent = texture; return new FakeSender(); };
                host.SetActive(true);
                yield return null;
                yield return null;
                // The source stands in the same scene and would show behind the loaded copy.
                source.SetActive(false);
                Assert.True(preview.StartOutput());
                var body = host.GetComponent<Camera>();
                body.clearFlags = CameraClearFlags.SolidColor;
                body.backgroundColor = Color.clear;
                game = new RenderTexture(320, 180, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                read = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);

                Color32[] Pixels(RenderTexture from)
                {
                    var active = RenderTexture.active;
                    var flat = RenderTexture.GetTemporary(from.width, from.height, 0,
                        RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(from, flat);
                    RenderTexture.active = flat;
                    read.Reinitialize(from.width, from.height);
                    read.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
                    RenderTexture.active = active;
                    RenderTexture.ReleaseTemporary(flat);
                    return read.GetPixels32();
                }
                Color32[] Game()
                {
                    body.targetTexture = game;
                    body.Render();
                    body.targetTexture = null;
                    return Pixels(game);
                }
                IEnumerator Settle()
                {
                    int frames = preview.Output.Frames + 2;
                    double end = Time.realtimeSinceStartupAsDouble + 3;
                    while (preview.Output.Frames < frames && Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                int Apart(Color32[] a, Color32[] b) => a.Zip(b, (x, y) => Mathf.Max(Mathf.Abs(x.r - y.r),
                    Mathf.Abs(x.g - y.g), Mathf.Abs(x.b - y.b), Mathf.Abs(x.a - y.a))).Max();
                // Alpha is stored directly, so it shows the weight without any color conversion.
                float Hat(Color32[] now, Color32[] with, Color32[] without)
                {
                    int at = Enumerable.Range(0, with.Length).First(i => with[i].b == 255 && with[i].a == 255 &&
                        without[i].a == 0 && i > 4 && with[i - 4].b == 255 && with[i + 4].b == 255);
                    return now[at].a / 255f;
                }

                yield return Settle();
                var hat = preview.Parts.Items.Single(p => p.Name == "Hat");
                Color32[] outWith = Pixels(sent), gameWith = Game();

                // The first picture still equals the old one.
                Assert.True(preview.ShowPart(hat, false));
                Assert.True(preview.Fading);
                Assert.False(hat.Shown);
                yield return Settle();
                Assert.LessOrEqual(Apart(outWith, Pixels(sent)), 1);
                Assert.LessOrEqual(Apart(gameWith, Game()), 1);

                preview.Clock = 100.15;
                yield return Settle();
                Color32[] outHalf = Pixels(sent), gameHalf = Game();
                Assert.False(preview.Hands.Left.Hand.root.GetComponentsInChildren<Renderer>(true)
                    .Single(r => r.name == "Hat").enabled, "Visibility returns after each picture");

                preview.Clock = 100.4;
                yield return Settle();
                Color32[] outWithout = Pixels(sent), gameWithout = Game();
                Assert.False(preview.Fading);
                Assert.AreEqual(.5f, Hat(outHalf, outWith, outWithout), .02f);
                Assert.AreEqual(.5f, Hat(gameHalf, gameWith, gameWithout), .02f);
                Assert.Zero(Hat(outWithout, outWith, outWithout));
                for (int i = 0; i < outWith.Length; i++)
                    if (outWith[i].r == 255 && outWithout[i].r == 255 && outWith[i].a == 255 && outWith[i].b == 0)
                        Assert.GreaterOrEqual(Mathf.Min(outHalf[i].r, outHalf[i].a), 254, "Unchanged areas must not dim");

                // Undoing a change halfway continues from the same picture.
                preview.ShowPart(hat, true);
                yield return Settle();
                preview.Clock = 100.5;
                yield return Settle();
                float shown = Hat(Pixels(sent), outWith, outWithout);
                Assert.That(shown, Is.InRange(.1f, .4f));
                preview.ShowPart(hat, false);
                yield return Settle();
                Assert.AreEqual(shown, Hat(Pixels(sent), outWith, outWithout), .02f);

                // Switched off, changes are immediate and the choice is kept.
                preview.FadeOutfits = false;
                Assert.False(preview.Fading);
                Assert.True(preview.Store.LoadDaily().fadeOff);
                preview.ShowPart(hat, true);
                Assert.False(preview.Fading);
                yield return Settle();
                Assert.Zero(Apart(outWith, Pixels(sent)));

                // Closing the output or the model in the middle leaves nothing behind.
                preview.FadeOutfits = true;
                preview.ShowPart(hat, false);
                yield return Settle();
                Game();
                Assert.AreEqual(2, Resources.FindObjectsOfTypeAll<Camera>().Count(c => c.name == "Outfit fade"));
                preview.StopOutput();
                yield return null;
                Assert.AreEqual(1, Resources.FindObjectsOfTypeAll<Camera>().Count(c => c.name == "Outfit fade"));
                preview.enabled = false;
                yield return null;
                Assert.Zero(Resources.FindObjectsOfTypeAll<Camera>().Count(c => c.name == "Outfit fade"));
            }
            finally
            {
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarOutput.OpenSender = transport;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(red);
                UnityEngine.Object.Destroy(blue);
                UnityEngine.Object.Destroy(game);
                UnityEngine.Object.Destroy(read);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
