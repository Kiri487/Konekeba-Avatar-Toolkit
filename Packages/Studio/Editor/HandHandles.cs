using UnityEditor;
using UnityEngine;

namespace Studio.Validation
{
    [InitializeOnLoad]
    static class HandHandles
    {
        static HandHandles()
        {
            SceneView.duringSceneGui -= Draw;
            SceneView.duringSceneGui += Draw;
        }

        static void Draw(SceneView view)
        {
            if (!Application.isPlaying || !view.drawGizmos) return;
            var preview = Object.FindObjectOfType<AvatarPreview>();
            var h = preview ? preview.Hands : null;
            if (h == null || !h.DebugDraw) return;
            if (h.Tracking)
            {
                DrawWrist(h.Left, Color.cyan);
                DrawWrist(h.Right, new Color(1f,.65f,.2f));
                return;
            }
            DrawArm(h.Left, Color.cyan, "L", -1);
            DrawArm(h.Right, new Color(1f,.65f,.2f), "R", 1);
        }

        static void DrawWrist(HumanoidHands.Arm arm, Color color)
        {
            using (new Handles.DrawingScope(arm.Limited ? Color.red : color))
            {
                Handles.DrawPolyLine(arm.Upper.position, arm.Lower.position, arm.Hand.position);
                Handles.DrawWireCube(arm.WristTarget, Vector3.one * (.045f * arm.Reach));
                Handles.DrawDottedLine(arm.Hand.position, arm.WristTarget, 3);
            }
        }

        static void DrawArm(HumanoidHands.Arm arm, Color color, string side, int sign)
        {
            if (!arm.Target || !arm.Hand) return;
            using (new Handles.DrawingScope(color))
            {
                float s = arm.Reach;
                var point = arm.Target.position;
                var grip = point + Vector3.right * (sign * s * .14f);
                Handles.Label(grip + Vector3.up * (.035f * s), side + " target");
                Handles.DrawDottedLine(grip, point, 3);
                Handles.DrawWireCube(point, Vector3.one * (.045f * s));
                EditorGUI.BeginChangeCheck();
                var next = Handles.FreeMoveHandle(grip, s * .035f, Vector3.zero, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(arm.Target, "Move IK target");
                    arm.Target.position += next - grip;
                }
                Handles.DrawWireDisc(arm.Hand.position, SceneView.currentDrawingSceneView.camera.transform.forward, s * .03f);
                Handles.DrawLine(arm.Hand.position, arm.Palm);
                Handles.SphereHandleCap(0, arm.Palm, Quaternion.identity, s * .035f, EventType.Repaint);
                Handles.DrawLine(arm.Palm, arm.Palm + arm.Normal * (.11f * s));
                Handles.DrawPolyLine(arm.Upper.position, arm.Lower.position, arm.Hand.position);
                Handles.DrawLine(arm.Lower.position, arm.Lower.position + arm.Bend * (.2f * s));
                Handles.color = new Color(color.r, color.g, color.b, .35f);
                Handles.DrawWireDisc(arm.Upper.position, Vector3.forward, s);
                Handles.DrawWireDisc(arm.Upper.position, Vector3.right, s);
                Handles.DrawWireDisc(arm.Upper.position, Vector3.up, s);
            }
        }
    }
}
