using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Pictures of outfits and expressions for the cards. A change only marks them. They are taken once the user is done,
    // so nothing that was only tried in between gets into them.
    public partial class AvatarPreview
    {
        bool pictureDue, restingDue, finished;
        // Expressions whose picture is out of date, and whether they have an older one.
        readonly Dictionary<Expression, bool> unpictured = new Dictionary<Expression, bool>();
        FaceView faceView;
        Bounds headArea;
        List<(Transform node, Vector3 position, Quaternion rotation, Vector3 scale)> standing;

        // Changes when only the picture of an outfit was taken again.
        public int PictureVersion { get; private set; }
        // Changes when a picture of an expression was taken again.
        public int ExpressionPictures { get; private set; }
        // The worn face without any expression.
        public byte[] RestingPicture { get; private set; }

        // Settings were closed, or another page was opened.
        public void FinishLook() => finished = true;

        void PictureLater() => pictureDue = restingDue = true;

        void PictureLater(Expression expression)
        {
            if (!unpictured.ContainsKey(expression)) unpictured[expression] = store.HasPicture(expression.id);
        }

        void TakePictures()
        {
            if (finished) TakePicture();
            if (Shapes == null || faceView == null || !TakeExpressionPicture()) finished = false;
        }

        void TakePicture()
        {
            if (!pictureDue || worn.Outfit == null || Parts == null || Shapes == null) return;
            pictureDue = false;
            var (picture, portrait) = Still(new List<ShapeState>(), still =>
                (PreviewCheck.Picture(still, bounds, front), PreviewCheck.Portrait(still, bounds, headArea, front)));
            if (picture == null) return;
            store.SavePicture(worn.Outfit.id, picture);
            store.SavePicture(FaceStore.FaceOf(worn.Outfit), portrait);
            PictureVersion++;
        }

        // One in each frame. What has no picture yet does not wait.
        bool TakeExpressionPicture()
        {
            bool resting = restingDue && (finished || RestingPicture == null);
            Expression expression = null;
            // Asked in every frame, so nothing is allocated.
            if (!resting)
                foreach (var waiting in unpictured)
                    if (finished || !waiting.Value) { expression = waiting.Key; break; }
            if (resting) restingDue = false;
            else if (expression == null) return false;
            else unpictured.Remove(expression);
            var picture = Still(expression?.shapes ?? new List<ShapeState>(), still => PreviewCheck.Face(still, bounds, faceView, front));
            if (picture == null) return true;
            if (resting) RestingPicture = picture;
            else store.SavePicture(expression.id, picture);
            ExpressionPictures++;
            return true;
        }

        // An older picture may show something halfway, so the next load takes a new one.
        void ForgetPictures()
        {
            foreach (var expression in unpictured.Keys) store.DeletePicture(expression.id);
            unpictured.Clear();
            (faceView, RestingPicture, standing) = (null, null, null);
            pictureDue = restingDue = finished = false;
        }

        // How the model stands right after loading. The places of clothes are settings, so they stay as they are.
        static List<(Transform, Vector3, Quaternion, Vector3)> Standing(Transform root, GarmentFit clothes) =>
            root.GetComponentsInChildren<Transform>(true).Where(t => clothes?.IsPlace(t) != true)
                .Select(t => (t, t.localPosition, t.localRotation, t.localScale)).ToList();

        // Shows a still copy in that pose, with nothing on the face but these shapes. Neither the stream nor the preview sees it,
        // and it does not matter what the model is doing. Unity draws new bones and weights only in the next frame, so meshes are baked.
        T Still<T>(List<ShapeState> states, Func<Renderer[], T> take)
        {
            // What is only being looked at does not belong in the picture.
            UncoverShapes();
            Materials?.Uncover();
            var stills = new List<GameObject>();
            var meshes = new List<Mesh>();
            var weights = Shapes.Face.Select(s => (shape: s, weight: BodyShapes.Now(s))).ToArray();
            var visemes = Shapes.Visemes.Where(v => v.skin).Select(v => (v.skin, v.index, v.rest, weight: v.skin.GetBlendShapeWeight(v.index))).ToArray();
            standing.RemoveAll(s => !s.node);
            var pose = standing.Select(s => (s.node, s.node.localPosition, s.node.localRotation, s.node.localScale)).ToArray();
            try
            {
                foreach (var (node, position, rotation, scale) in standing) Place(node, position, rotation, scale);
                foreach (var shape in Shapes.Face) BodyShapes.Force(shape, shape.Rest);
                foreach (var (skin, index, rest, _) in visemes) skin.SetBlendShapeWeight(index, rest);
                Shapes.Yield(Shapes.Closing(states, 0), Shapes.Closing(states, 1));
                foreach (var state in states)
                    if (Shapes.FindFace(state.key) is BodyShape shape) BodyShapes.Force(shape, Mathf.Clamp(state.value, 0, shape.Max));
                return take(Parts.Visible.Select(r => r is SkinnedMeshRenderer skin ? Baked(skin) : r).ToArray());
            }
            catch (InvalidDataException) { return default; }
            finally
            {
                foreach (var (shape, weight) in weights) BodyShapes.Force(shape, weight);
                foreach (var (skin, index, _, weight) in visemes) skin.SetBlendShapeWeight(index, weight);
                foreach (var (node, position, rotation, scale) in pose) Place(node, position, rotation, scale);
                foreach (var still in stills) DestroyImmediate(still);
                foreach (var mesh in meshes) DestroyImmediate(mesh);
            }

            void Place(Transform node, Vector3 position, Quaternion rotation, Vector3 scale)
            {
                node.SetLocalPositionAndRotation(position, rotation);
                node.localScale = scale;
            }

            Renderer Baked(SkinnedMeshRenderer skin)
            {
                var still = new GameObject("Picture") { hideFlags = HideFlags.HideAndDontSave };
                stills.Add(still);
                still.transform.SetParent(skin.transform, false);
                var mesh = new Mesh();
                meshes.Add(mesh);
                skin.BakeMesh(mesh, true);
                still.AddComponent<MeshFilter>().sharedMesh = mesh;
                var copy = still.AddComponent<MeshRenderer>();
                copy.sharedMaterials = skin.sharedMaterials;
                return copy;
            }
        }
    }
}
