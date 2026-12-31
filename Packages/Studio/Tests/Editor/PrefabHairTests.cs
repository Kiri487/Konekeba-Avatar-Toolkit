using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class PrefabHairTests
    {
        [Test]
        public void WithoutAuthorChainsOnlyRecognisedSkinnedBonesAreDriven()
        {
            const string path = "Assets/AutoSwayTest.prefab";
            Assert.False(System.IO.File.Exists(path));
            var model = new GameObject("Synthetic");
            GameObject copy = null;
            try
            {
                model.AddComponent<Animator>();
                var bones = new List<Transform>();
                foreach (string name in new[] { "FrontHair", "CatEar_L", "Tail", "Skirt_02", "Chest", "Earring" })
                {
                    var joint = new GameObject(name).transform;
                    joint.SetParent(model.transform, false);
                    bones.Add(joint);
                    var tip = new GameObject("end").transform;
                    tip.SetParent(joint, false);
                    tip.localPosition = Vector3.down * .08f;
                }
                model.AddComponent<SkinnedMeshRenderer>().bones = bones.ToArray();
                var asset = UnityEditor.PrefabUtility.SaveAsPrefabAsset(model, path);
                copy = Object.Instantiate(asset);
                var nodes = new Dictionary<Transform, Transform> { [asset.transform] = copy.transform };
                foreach (var src in asset.GetComponentsInChildren<Transform>())
                    if (src != asset.transform)
                        nodes.Add(src, copy.transform.Find(UnityEditor.AnimationUtility.CalculateTransformPath(src, asset.transform)));
                var hair = PrefabHair.Load(asset, nodes, copy.GetComponent<Animator>());
                Assert.NotNull(hair);
                Assert.AreEqual(4, hair.Count);
                foreach (var part in new[] { MotionPart.Hair, MotionPart.Ears, MotionPart.Tail, MotionPart.Skirt })
                    Assert.True(hair.Has(part), part.ToString());
                Assert.False(hair.Has(MotionPart.Other));
                Assert.True(hair.HasAutomatic);

                // Adding one declaration must not suppress other independent branches.
                long Id(string name)
                {
                    UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset.transform.Find(name), out string _, out long id);
                    return id;
                }
                string Chain(int id, string name, int enabled) =>
                    "--- !u!114 &" + id + "\nMonoBehaviour:\n  m_Enabled: " + enabled +
                    "\n  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}" +
                    "\n  rootTransform: {fileID: " + Id(name) + "}\n  endpointPosition: {x: 0, y: 0, z: 0}\n";
                System.IO.File.AppendAllText(path, Chain(77, "FrontHair", 1) +
                    "  ignoreTransforms:\n  - {fileID: " + Id("CatEar_L") + "}\n" + Chain(78, "Tail", 0));
                var mixed = PrefabHair.Load(asset, nodes, copy.GetComponent<Animator>());
                Assert.AreEqual(2, mixed.Count);
                Assert.True(mixed.HasSource(MotionPart.Hair, false));
                Assert.True(mixed.HasSource(MotionPart.Skirt, true));
                Assert.False(mixed.Has(MotionPart.Ears) || mixed.Has(MotionPart.Tail));
            }
            finally
            {
                if (copy) Object.DestroyImmediate(copy);
                Object.DestroyImmediate(model);
                UnityEditor.AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void ResolvedChainsAreDrivenAndExcludedChildStaysLocal()
        {
            var head = new GameObject("head").transform;
            try
            {
                var strand = new GameObject("Hair").transform;
                strand.SetParent(head, false);
                var child = new GameObject("ignored").transform;
                child.SetParent(strand, false);
                child.localPosition = Vector3.down;
                var nodes = new Dictionary<long,Transform> { [1] = strand, [2] = child };
                const string data = @"--- !u!114 &8
MonoBehaviour:
  m_Enabled: 1
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}
  rootTransform: {fileID: 1}
  ignoreTransforms:
  - {fileID: 2}
  endpointPosition: {x: 0, y: -0.1, z: 0}
  pull: 0.3
  spring: 0.6
  stiffness: 0
  gravity: 0
  immobile: 0
  radius: 0.01
  limitType: 0
";
                var safe = new HashSet<Transform>();
                var hair = PrefabHair.Read(data, nodes, head, safe);
                Assert.AreEqual(1, hair.Count);
                hair.Tick(.02f);
                head.position = Vector3.right * .1f;
                hair.Tick(.02f);
                Assert.AreNotEqual(Quaternion.identity, strand.localRotation);
                Assert.AreEqual(Quaternion.identity, child.localRotation);
                hair.Reset();
                Assert.IsNull(PrefabHair.Read(data.Replace("1661641543", "0"), nodes, head, safe));
                Assert.IsNull(PrefabHair.Read(data, nodes, head, new HashSet<Transform> { strand }));
                // Of two components on one bone the later one is used.
                var stiff = data.Replace("pull: 0.3", "pull: 1").Replace("spring: 0.6", "spring: 0") + "  immobileType: 1\n";
                float Follow(string text)
                {
                    head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var h = PrefabHair.Read(text, nodes, head, safe);
                    Assert.AreEqual(1, h.Count);
                    h.Tick(.02f);
                    head.position = Vector3.right * .1f;
                    for (int i = 0; i < 2; i++) h.Tick(.02f);
                    float angle = Quaternion.Angle(Quaternion.identity, strand.localRotation);
                    h.Reset();
                    return angle;
                }
                Assert.Less(Follow(data + stiff), Follow(stiff + data));
                Assert.Greater(Follow(stiff + data), 1);
                // World mode must ignore the head turn compensation used by the default mode.
                float Turn(string text)
                {
                    head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var h = PrefabHair.Read(text, nodes, head, safe);
                    h.Tick(.02f);
                    head.rotation = Quaternion.Euler(0, 0, 30);
                    h.Tick(.02f);
                    float angle = Quaternion.Angle(Quaternion.identity, strand.localRotation);
                    h.Reset();
                    return angle;
                }
                var held = data.Replace("immobile: 0", "immobile: 1");
                Assert.Greater(Turn(held + "  immobileType: 1\n  integrationType: 1\n  gravityFalloff: 0.8\n"), Turn(held) * 2);
                // A hinge keeps the sideways turn out, its rotated axis lets the same turn through.
                var hinge = data.Replace("limitType: 0", "limitType: 2\n  maxAngleX: 80\n  maxAngleZ: 45\n  limitRotation: {x: 0, y: 0, z: 0}")
                    .Replace("immobile: 0", "immobile: 0\n  immobileType: 1");
                Assert.Less(Turn(hinge), .1f);
                Assert.Greater(Turn(hinge.Replace("limitRotation: {x: 0, y: 0", "limitRotation: {x: 0, y: 90")), 10);
                // An inside collider pulls in a tip that an outside one would not touch.
                float Rest(string text)
                {
                    head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var h = PrefabHair.Read(text, nodes, head, safe);
                    for (int i = 0; i < 60; i++) h.Tick(.02f);
                    float angle = Quaternion.Angle(Quaternion.identity, strand.localRotation);
                    h.Reset();
                    return angle;
                }
                string Collide(string x, int inside) => data.Replace("  limitType: 0\r\n", "  limitType: 0\n") + "  colliders:\n  - {fileID: 7}\n--- !u!114 &7\nMonoBehaviour:\n" +
                    "  m_Enabled: 1\n  m_Script: {fileID: -1631200402, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}\n  rootTransform: {fileID: 4}\n" +
                    "  shapeType: 0\n  insideBounds: " + inside + "\n  radius: 0.05\n  height: 0\n  position: {x: " + x + ", y: -0.1, z: 0}\n" +
                    "  rotation: {x: 0, y: 0, z: 0, w: 1}\n  bonesAsSpheres: 0\n";
                nodes[4] = head;
                Assert.Less(Rest(Collide("0.08", 0)), .1f);
                Assert.Greater(Rest(Collide("0.08", 1)), 5);
                // The radius curve ends at the tip, so a rising curve still touches there.
                const string rising = "  radiusCurve:\n    m_Curve:\n    - serializedVersion: 3\n      time: 0\n      value: 0\n      inSlope: 1\n      outSlope: 1\n" +
                    "    - serializedVersion: 3\n      time: 1\n      value: 1\n      inSlope: 1\n      outSlope: 1\n";
                Assert.Greater(Rest(Collide("0.055", 0).Replace("  colliders:", rising + "  colliders:")), .5f);
                Assert.Less(Rest(Collide("0.055", 0).Replace("  radius: 0.01", "  radius: 0")), .1f);
                // Without an endpoint the only moving bone is the first curve sample.
                var curve = "  gravityFalloff: 0\n  pullCurve:\n    m_Curve:\n    - serializedVersion: 3\n      time: 0\n      value: 0\n" +
                    "      inSlope: 1\n      outSlope: 1\n    - serializedVersion: 3\n      time: 1\n      value: 1\n      inSlope: 1\n      outSlope: 1\n";
                var chain = data.Replace("  ignoreTransforms:\n  - {fileID: 2}\n", "").Replace("  ignoreTransforms:\r\n  - {fileID: 2}\r\n", "")
                    .Replace("y: -0.1, z: 0}", "y: 0, z: 0}") + curve;
                var grand = new GameObject("leaf").transform;
                grand.SetParent(child, false);
                grand.localPosition = Vector3.down;
                nodes[3] = grand;
                var full = PrefabHair.Read(chain, nodes, head, safe);
                Assert.AreEqual(2, full.Count);
                head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                full.Tick(.02f);
                head.rotation = Quaternion.Euler(0, 0, 30);
                for (int i = 0; i < 5; i++) full.Tick(.02f);
                Assert.Greater(Quaternion.Angle(Quaternion.identity, strand.localRotation), 1);
                for (int i = 0; i < 180; i++) full.Tick(.02f);
                Assert.Less(Quaternion.Angle(Quaternion.identity, child.localRotation), 1);
                full.Reset();
                // Author stretch hints must not change a fixed-length preview.
                float Stretched(string extra)
                {
                    head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var h = PrefabHair.Read(chain + extra, nodes, head, safe);
                    h.Tick(.02f);
                    head.position = Vector3.up * .2f;
                    for (int i = 0; i < 2; i++) h.Tick(.02f);
                    float length = child.localPosition.magnitude;
                    h.Reset();
                    Assert.AreEqual(Vector3.down, child.localPosition);
                    return length;
                }
                Assert.AreEqual(1, Stretched("  immobileType: 1\n  maxStretch: 1\n"), 1e-4f);
                Assert.AreEqual(1, Stretched("  immobileType: 1\n  maxStretch: 1\n  stretchMotion: 1\n"), 1e-4f);
                // Names do not matter, an unset root uses the carrier and inactive carriers are skipped.
                strand.name = "Tail";
                Assert.AreEqual(1, PrefabHair.Read(data, nodes, head, safe).Count);
                var direct = data.Replace("rootTransform: {fileID: 1}", "rootTransform: {fileID: 0}")
                    .Replace("  m_Enabled: 1", "  m_GameObject: {fileID: 9}\n  m_Enabled: 1");
                Assert.IsNull(PrefabHair.Read(direct, nodes, head, safe));
                nodes[9] = strand;
                Assert.AreEqual(1, PrefabHair.Read(direct, nodes, head, safe).Count);
                strand.gameObject.SetActive(false);
                Assert.IsNull(PrefabHair.Read(direct, nodes, head, safe));
                strand.gameObject.SetActive(true);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, "PhysBones skipped: 1");
                Assert.AreEqual(1, PrefabHair.Read(data.Replace("pull: 0.3", "pull: x") + direct, nodes, head, safe).Count);
                nodes.Clear();
                Assert.IsNull(PrefabHair.Read(data, nodes, head, safe));
            }
            finally { Object.DestroyImmediate(head.gameObject); }
        }

        [Test]
        public void OutermostPrefabValuesWin()
        {
            const string folder = "Assets/PrefabHairTest";
            const string script = "guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}";
            var made = new List<Object>();
            UnityEditor.AssetDatabase.CreateFolder("Assets", "PrefabHairTest");
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                long Id(Object o)
                {
                    UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string _, out long id);
                    return id;
                }
                GameObject Edit(string path, System.Func<string, string> change)
                {
                    System.IO.File.WriteAllText(path, change(System.IO.File.ReadAllText(path).Replace("\r", "")));
                    UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceUpdate);
                    return UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                }
                var part = new GameObject("part");
                made.Add(part);
                var strand = new GameObject("strand").transform;
                strand.SetParent(part.transform, false);
                var end = new GameObject("end").transform;
                end.SetParent(strand, false);
                end.localPosition = Vector3.down * .1f;
                var partAsset = UnityEditor.PrefabUtility.SaveAsPrefabAsset(part, folder + "/part.prefab");
                long owner = Id(partAsset.transform.GetChild(0).gameObject);
                var guid = UnityEditor.AssetDatabase.AssetPathToGUID(folder + "/part.prefab");
                string Wrap(string source, string name)
                {
                    var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + source + ".prefab");
                    var outer = new GameObject(name);
                    made.Add(outer);
                    outer.AddComponent<Animator>();
                    UnityEditor.PrefabUtility.InstantiatePrefab(asset, outer.transform);
                    UnityEditor.PrefabUtility.SaveAsPrefabAsset(outer, folder + "/" + name + ".prefab");
                    return folder + "/" + name + ".prefab";
                }
                string Change(string text, string source, string id, string key, string value) => text.Replace("    m_Modifications:\n",
                    "    m_Modifications:\n    - target: {fileID: " + id + ", guid: " + source + ",\n        type: 3}\n      propertyPath: " + key +
                    "\n      value: " + value + "\n      objectReference: {fileID: 0}\n");
                float Turn(GameObject asset)
                {
                    var copy = Object.Instantiate(asset);
                    made.Add(copy);
                    var copies = new Dictionary<Transform, Transform>();
                    var from = asset.GetComponentsInChildren<Transform>(true);
                    var to = copy.GetComponentsInChildren<Transform>(true);
                    for (int i = 0; i < from.Length; i++) copies[from[i]] = to[i];
                    var hair = PrefabHair.Load(asset, copies, copy.GetComponent<Animator>());
                    if (hair == null) return -1;
                    hair.Tick(.02f);
                    copy.transform.rotation = Quaternion.Euler(0, 0, 40);
                    for (int i = 0; i < 2; i++) hair.Tick(.02f);
                    float angle = Quaternion.Angle(Quaternion.identity, to[to.Length - 2].localRotation);
                    hair.Reset();
                    return angle;
                }
                var path = Wrap("part", "body");
                var top = Wrap("body", "top");
                // Added last because Unity refuses to save a Prefab whose script is missing.
                // Higher pull should reduce the lag after a turn.
                Edit(folder + "/part.prefab", text => text + "--- !u!114 &77\nMonoBehaviour:\n  m_GameObject: {fileID: " + owner +
                    "}\n  m_Enabled: 1\n  m_Script: {fileID: 1661641543, " + script + "\n  rootTransform: {fileID: 0}\n  ignoreTransforms: []\n" +
                    "  endpointPosition: {x: 0, y: 0, z: 0}\n  pull: 1\n  spring: 0\n  stiffness: 0\n  gravity: 0\n  immobile: 0\n  immobileType: 1\n  radius: 0\n  limitType: 0\n");
                float fast = Turn(Edit(path, t => t));
                float held = Turn(Edit(path, t => Change(t, guid, "77", "pull", "0.1")));
                Assert.Greater(held, fast + 1);
                // The next level overrides the value again, by the number the chain has in the middle file.
                var middle = UnityEditor.AssetDatabase.AssetPathToGUID(path);
                var instance = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(path), @"--- !u!1001 &(-?\d+)").Groups[1].Value;
                var id = ((77 ^ long.Parse(instance)) & long.MaxValue).ToString();
                Assert.AreEqual(held, Turn(Edit(top, t => t)), .1f);
                Assert.AreEqual(fast, Turn(Edit(top, t => Change(t, middle, id, "pull", "1"))), .1f);
                // What was read is kept, but a change in the innermost file is noticed through all levels.
                var inner = System.IO.File.ReadAllText(folder + "/part.prefab");
                Edit(folder + "/part.prefab", t => t.Replace("  m_Enabled: 1\n  m_Script: {fileID: 1661641543", "  m_Enabled: 0\n  m_Script: {fileID: 1661641543"));
                Assert.AreEqual(-1, Turn(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(top)));
                Edit(folder + "/part.prefab", _ => inner);
                Assert.AreEqual(fast, Turn(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(top)), .1f);
                // Disabled or removed by an outer level.
                var kept = System.IO.File.ReadAllText(path);
                Assert.AreEqual(-1, Turn(Edit(path, t => Change(t, guid, "77", "m_Enabled", "0"))));
                Assert.AreEqual(-1, Turn(Edit(path, _ => kept.Replace("m_RemovedComponents: []",
                    "m_RemovedComponents:\n    - {fileID: 77, guid: " + guid + ", type: 3}"))));
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                foreach (var o in made) Object.DestroyImmediate(o);
                UnityEditor.AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void ReadsSavedHandShapes()
        {
            var body = new GameObject("body").transform;
            try
            {
                Transform Child(Transform parent, Vector3 at)
                {
                    var t = new GameObject("t").transform;
                    t.SetParent(parent, false);
                    t.localPosition = at;
                    return t;
                }
                var hand = Child(body, Vector3.right);
                var knuckle = Child(hand, Vector3.up * .1f);
                var tip = Child(knuckle, Vector3.right * .02f);
                hand.localScale = Vector3.one * 2;
                string Part(string name, int state, int id, string size) => "  collider_" + name + ":\n    isMirrored: 1\n    state: " + state +
                    "\n    transform: {fileID: " + id + "}\n" + size + "    position: {x: 0, y: 0.05, z: 0}\n    rotation: {x: 0, y: 0, z: 0, w: 1}\n";
                var data = "--- !u!114 &5\nMonoBehaviour:\n  m_Enabled: 1\n  m_Script: {fileID: 542108242, guid: 67cc4cb7839cd3741b63733d5adf0442, type: 3}\n" +
                    Part("handL", 1, 1, "    radius: 0.03\n    height: 0.1\n") +
                    Part("handR", 2, 1, "    radius: 0.03\n    height: 0.1\n") +
                    Part("fingerIndexL", 0, 2, "    radius: 0.01\n    height: 0.04\n") +
                    Part("fingerMiddleL", 1, 2, "    radius: x\n    height: 0.04\n");
                var nodes = new Dictionary<long,Transform> { [1] = hand, [2] = tip };
                var shapes = PrefabHands.Read(data, nodes, null);
                // Disabled, damaged and missing parts are left out. Sizes stay in the units of the anchor.
                Assert.AreEqual(2, shapes.Length);
                Assert.AreSame(hand, shapes[0].anchor);
                Assert.AreEqual(.03f, shapes[0].radius, 1e-5f);
                Assert.Less(Vector3.Distance(Vector3.up * .05f, shapes[0].center), 1e-5f);
                Assert.AreSame(knuckle, shapes[1].anchor);
                Assert.Less(Vector3.Distance(Vector3.right * .02f, shapes[1].center), 1e-5f);
                Assert.Less(Vector3.Distance(Vector3.right, shapes[1].rotation * Vector3.up), 1e-4f);
                Assert.IsNull(PrefabHands.Guess(null));
                Assert.IsNull(PrefabHands.Read("--- !u!114 &5\nMonoBehaviour:\n  m_Enabled: 1\n", nodes, null));
            }
            finally { Object.DestroyImmediate(body.gameObject); }
        }
    }
}
