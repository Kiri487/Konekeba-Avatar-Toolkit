using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Studio.Validation
{
    public static class PrefabAdapter
    {
        public static MotionPart ClassifyMotion(Transform bone, Transform stop)
        {
            for (var t = bone; t && t != stop; t = t.parent)
            {
                var name = t.name.ToLowerInvariant();
                bool Match(params string[] words) => words.Any(name.Contains);
                if (Match("earring", "ear_ring", "pierce", "イヤリング", "ピアス")) return MotionPart.Other;
                if (Match("skirt", "スカート", "裙")) return MotionPart.Skirt;
                if (Match("hair", "bang", "braid", "ponytail", "twintail", "ahoge", "髪", "髮", "ヘア")) return MotionPart.Hair;
                if (Match("tail", "尻尾", "しっぽ", "尾巴")) return MotionPart.Tail;
                if (Match("mimi", "耳", "みみ", "ケモミミ") || System.Text.RegularExpressions.Regex.IsMatch(name,
                    @"(^|[^a-z]|cat|fox|dog|bunny|rabbit|wolf)ears?([^a-z]|$)")) return MotionPart.Ears;
            }
            return MotionPart.Other;
        }

        // Build a visual copy under an inactive root. Never instantiate unknown behaviours,
        // nested cameras, audio, constraints, animation events or SDK components.
        public static IAvatarBinding Create(GameObject asset, string[] mapping = null,
            Func<RuntimeAnimatorController, ExpressionBinding, bool> canPlay = null, string guid = null,
            Func<GameObject, Dictionary<Transform, Transform>, Animator, HairMotion> loadHair = null)
        {
            if (!asset) throw new NoModelException();
            var animators = asset.GetComponentsInChildren<Animator>(true);
            if (animators.Length == 0) throw new InvalidDataException("Invalid Humanoid");
            if (animators.Length > 1)
                throw new InvalidDataException("Several Animators: " + string.Join("、", animators.Take(3).Select(a => a.name)));
            var source = animators[0];
            if (!source.avatar || !source.avatar.isValid || !source.avatar.isHuman)
                throw new InvalidDataException("Invalid Humanoid");
            var root = new GameObject("Prefab Preview");
            root.SetActive(false);
            try
            {
                var nodes = new Dictionary<Transform, Transform>();
                void CopyNode(Transform src, Transform parent)
                {
                    var obj = new GameObject(src.name);
                    obj.SetActive(src.gameObject.activeSelf);
                    var dest = obj.transform;
                    dest.SetParent(parent, false);
                    dest.localPosition = src.localPosition;
                    dest.localRotation = src.localRotation;
                    dest.localScale = src.localScale;
                    nodes.Add(src, dest);
                    foreach (Transform child in src) CopyNode(child, dest);
                }
                CopyNode(asset.transform, root.transform);
                Transform Map(Transform t) => t ? nodes[t] : null;
                int ignored = CopyRenderers(nodes);

                var animator = Map(source.transform).gameObject.AddComponent<Animator>();
                animator.avatar = source.avatar;
                var shapes = ExpressionBinding.Scan(Map(asset.transform));
                var eyes = ExpressionBinding.Map(shapes, mapping);
                var note = "";
                var controller = source.runtimeAnimatorController;
                if (controller && source.enabled)
                {
                    if (canPlay != null && canPlay(controller, eyes))
                    {
                        animator.runtimeAnimatorController = controller;
                        animator.updateMode = source.updateMode;
                        animator.cullingMode = source.cullingMode;
                    }
                    else note = "Controller isolated. ";
                }
                if (ignored > 0) note += $"Skipped components: {ignored}";
                root.SetActive(true);
                return new AvatarBinding(root, animator, eyes, () => Object.Destroy(root), note,
                    string.IsNullOrEmpty(guid) ? null : "prefab-" + guid, loadHair?.Invoke(asset, nodes, animator));
            }
            catch { root.SetActive(false); Object.Destroy(root); throw; }
        }

        // Returns how many other components were left out.
        internal static int CopyRenderers(Dictionary<Transform, Transform> nodes, Action<Renderer, Renderer> copied = null)
        {
            int ignored = 0;
            Transform Map(Transform t) => t ? nodes[t] : null;
            foreach (var item in nodes)
            {
                var dest = item.Value.gameObject;
                foreach (var c in item.Key.GetComponents<Component>())
                {
                    if (c is Transform || c is Animator) continue;
                    if (c is MeshFilter f)
                    {
                        dest.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
                        continue;
                    }
                    Renderer copy;
                    if (c is SkinnedMeshRenderer s)
                    {
                        if (!s.sharedMesh) throw new InvalidDataException("Missing skin mesh: " + s.name);
                        var skin = dest.AddComponent<SkinnedMeshRenderer>();
                        skin.sharedMesh = s.sharedMesh;
                        skin.bones = s.bones.Select(Map).ToArray();
                        skin.rootBone = Map(s.rootBone);
                        skin.localBounds = s.localBounds;
                        skin.quality = s.quality;
                        skin.updateWhenOffscreen = true;
                        for (int i = 0; i < s.sharedMesh.blendShapeCount; i++)
                            skin.SetBlendShapeWeight(i, s.GetBlendShapeWeight(i));
                        copy = skin;
                    }
                    else if (c is MeshRenderer) copy = dest.AddComponent<MeshRenderer>();
                    else { ignored++; continue; }
                    var renderer = (Renderer)c;
                    copy.sharedMaterials = renderer.sharedMaterials;
                    copy.enabled = renderer.enabled;
                    copy.shadowCastingMode = renderer.shadowCastingMode;
                    copy.receiveShadows = renderer.receiveShadows;
                    copy.lightProbeUsage = renderer.lightProbeUsage;
                    copy.reflectionProbeUsage = renderer.reflectionProbeUsage;
                    copy.probeAnchor = Map(renderer.probeAnchor);
                    copy.sortingLayerID = renderer.sortingLayerID;
                    copy.sortingOrder = renderer.sortingOrder;
                    copied?.Invoke(renderer, copy);
                }
            }
            return ignored;
        }
    }
}
