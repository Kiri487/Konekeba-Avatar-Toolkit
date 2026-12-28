using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Studio.Validation
{
    public static class PreviewAnimation
    {
        // Only play reviewed, disjoint shape curves in the isolated preview.
        public static bool Safe(RuntimeAnimatorController runtime, ExpressionBinding eyes)
        {
            if (!(runtime is AnimatorController controller)) return false;
            bool Plain(AnimatorStateMachine machine) =>
                machine && machine.behaviours.Length == 0 &&
                machine.states.All(x => x.state && x.state.behaviours.Length == 0) &&
                machine.stateMachines.All(x => Plain(x.stateMachine));
            return controller.layers.All(x => !x.iKPass && Plain(x.stateMachine)) &&
                controller.animationClips.All(clip => SafeClip(clip, eyes));
        }

        public static bool SafeClip(AnimationClip clip, ExpressionBinding eyes)
        {
            const string prefix = "blendShape.";
            return clip && !clip.humanMotion && clip.events.Length == 0 &&
                AnimationUtility.GetObjectReferenceCurveBindings(clip).Length == 0 &&
                AnimationUtility.GetCurveBindings(clip).All(b => b.type == typeof(SkinnedMeshRenderer) &&
                    b.propertyName.StartsWith(prefix, StringComparison.Ordinal) &&
                    !eyes.Owns(b.propertyName.Substring(prefix.Length)));
        }
    }
}
