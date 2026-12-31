using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    // Reads the movements of an FBX file. Unity imports a copy, which is gone again afterwards.
    public static class MotionFiles
    {
        // Replaced by tests.
        public static Func<string> Pick = () => EditorUtility.OpenFilePanel(T("選擇動作檔"), "", "fbx");

        // Fails with a message for the user.
        public static List<(string name, MotionClip clip)> Read(string file)
        {
            if (!string.Equals(Path.GetExtension(file), ".fbx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T("僅支援 FBX 檔。"));
            string folder = "Assets/StudioMotion-" + Guid.NewGuid().ToString("N"), path = folder + "/motion.fbx";
            GameObject body = null;
            try
            {
                Directory.CreateDirectory(folder);
                File.Copy(file, path);
                AssetDatabase.ImportAsset(folder);
                AssetDatabase.ImportAsset(path);
                if (!(AssetImporter.GetAtPath(path) is ModelImporter importer)) throw new InvalidDataException(T("無法開啟檔案。"));
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                // Files without a model often start with the hips, which Unity would otherwise merge into the root.
                importer.preserveHierarchy = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationCompression = ModelImporterAnimationCompression.Off;
                importer.importAnimation = true;
                // The body as a whole moves with the bones, not apart from them.
                var takes = importer.defaultClipAnimations;
                if (takes.Length == 0) throw new InvalidDataException(T("檔案中沒有動作。"));
                foreach (var take in takes)
                {
                    take.lockRootRotation = take.lockRootHeightY = take.lockRootPositionXZ = true;
                    take.keepOriginalOrientation = take.keepOriginalPositionY = take.keepOriginalPositionXZ = true;
                }
                importer.clipAnimations = takes;
                importer.SaveAndReimport();

                Avatar Human()
                {
                    var found = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
                    return found && found.isValid && found.isHuman ? found : throw new InvalidDataException(T("非人形骨架，無法套用。"));
                }
                var avatar = Human();
                if (!AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentInChildren<SkinnedMeshRenderer>())
                {
                    body = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                    importer.humanDescription = MotionRest.Straighten(body.GetComponentInChildren<Animator>(), importer.humanDescription);
                    UnityEngine.Object.DestroyImmediate(body);
                    importer.SaveAndReimport();
                    avatar = Human();
                }
                var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                    .Where(c => (c.hideFlags & HideFlags.HideInHierarchy) == 0 && !c.name.StartsWith("__preview__"))
                    // Unity returns them in any order. The file has its own.
                    .OrderBy(c => Array.FindIndex(takes, t => t.name == c.name)).ToArray();
                if (clips.Length == 0) throw new InvalidDataException(T("檔案中沒有動作。"));
                body = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                body.hideFlags = HideFlags.HideAndDontSave;
                body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                using var handler = new HumanPoseHandler(avatar, body.transform);
                var found = new List<(string, MotionClip)>();
                foreach (var clip in clips)
                {
                    if (clip.length > MotionClip.MaxSeconds)
                    {
                        if (clips.Length == 1) throw new InvalidDataException(F("動作過長，上限為 {0:0} 分鐘。", MotionClip.MaxSeconds / 60));
                        continue;
                    }
                    // Those who export one movement seldom name it. The name of the file says more.
                    found.Add((clips.Length == 1 ? Path.GetFileNameWithoutExtension(file) : clip.name, Read(clip, body, handler)));
                }
                if (found.Count == 0) throw new InvalidDataException(F("所有動作皆過長，上限為 {0:0} 分鐘。", MotionClip.MaxSeconds / 60));
                return found;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new InvalidDataException(T("無法讀取檔案。"));
            }
            finally
            {
                if (body) UnityEngine.Object.DestroyImmediate(body);
                if (!AssetDatabase.DeleteAsset(folder)) FileUtil.DeleteFileOrDirectory(folder);
            }
        }

        static MotionClip Read(AnimationClip clip, GameObject body, HumanPoseHandler handler)
        {
            var poses = new List<HumanPose>();
            var feet = new List<float>();
            var animator = body.GetComponentInChildren<Animator>();
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftFoot), right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            float Between(HumanBodyBones a, HumanBodyBones b) => Vector3.Distance(animator.GetBoneTransform(a).position, animator.GetBoneTransform(b).position);
            Transform index = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal), little = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            var arm = new Vector4(Between(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm) / 2,
                Between(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), Between(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
                index && little ? Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.LeftHand).position, (index.position + little.position) / 2) : 0);
            int last = Mathf.RoundToInt(clip.length * MotionClip.Rate);
            for (int i = 0; i <= last; i++)
            {
                clip.SampleAnimation(body, last == 0 ? 0 : clip.length * i / last);
                var pose = new HumanPose();
                handler.GetHumanPose(ref pose);
                poses.Add(pose);
                feet.Add(Mathf.Min(left.position.y, right.position.y) / animator.humanScale);
            }
            return MotionClip.Create(poses, feet, arm);
        }
    }
}
