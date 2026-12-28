using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        readonly ExpressionMixer mixer = new ExpressionMixer();
        // Expressions whose picture is out of date, and whether they have an older one.
        readonly Dictionary<Expression, bool> unpictured = new Dictionary<Expression, bool>();
        double expressionPictureDue;
        FaceView faceView;
        bool restingDue;
        bool dailyDue;
        // What was on when the last model was released.
        Expression[] heldOn;
        Outfit heldFor;

        // They belong to the character and are the same in every outfit.
        public IReadOnlyList<Expression> Expressions => worn.Character?.expressions ?? (IReadOnlyList<Expression>)Array.Empty<Expression>();
        public bool IsOn(Expression expression) => mixer.IsOn(expression);
        // In the order they were switched on.
        public Expression[] ExpressionsOn => mixer.On;
        // The worn face without any expression.
        public byte[] RestingPicture { get; private set; }
        public byte[] Picture(Expression expression) => store?.LoadPicture(expression.id);
        bool Knows(Expression expression) => !reload && Shapes != null && worn.Character?.expressions.Contains(expression) == true;

        // Seconds from one face to another, for all expressions.
        public static float FadeIn(DailySettings daily) => daily.expressionFade == 0 ? .2f : Mathf.Max(0, daily.expressionFade);
        public float ExpressionFade
        {
            get => FadeIn(daily);
            set
            {
                if (float.IsNaN(value) || value == ExpressionFade) return;
                daily.expressionFade = value <= 0 ? -1 : Mathf.Min(value, 1);
                dailyDue = true;
                SaveLater();
            }
        }

        public void ShowExpression(Expression expression, bool on)
        {
            if (Knows(expression)) mixer.Set(expression, on);
        }

        public void ClearExpressions() => mixer.SetAllOff();

        public Expression AddExpression(string name)
        {
            if (reload || worn.Character == null || Shapes == null) return null;
            var expression = new Expression { id = Guid.NewGuid().ToString("N"), name = NewExpressionName(name, null) };
            worn.Character.expressions.Add(expression);
            PictureLater(expression);
            SaveWardrobe();
            return expression;
        }

        string NewExpressionName(string name, Expression except) =>
            Wardrobe.NewName(name, worn.Character.expressions.Where(e => e != except).Select(e => e.name));

        public void Rename(Expression expression, string name)
        {
            if (!Knows(expression) || string.IsNullOrWhiteSpace(name)) return;
            expression.name = NewExpressionName(name, expression);
            SaveWardrobe();
        }

        public void Move(Expression expression, int index)
        {
            if (!Knows(expression)) return;
            var list = worn.Character.expressions;
            list.Remove(expression);
            list.Insert(Mathf.Clamp(index, 0, list.Count), expression);
            SaveWardrobe();
        }

        public bool Remove(Expression expression)
        {
            if (!Knows(expression) || !Discard(worn.Character.expressions, expression)) return false;
            mixer.Set(expression, false);
            unpictured.Remove(expression);
            store.DeletePicture(expression.id);
            ApplyHotkeys();
            return true;
        }

        // Every change shows at once and is written once it rests.
        public void Edit(Expression expression, Action<Expression> change)
        {
            if (!Knows(expression)) return;
            change(expression);
            if (!expression.layer && mixer.IsOn(expression)) mixer.Exclude(expression);
            PictureLater(expression);
            SaveLater();
        }

        void PictureLater(Expression expression)
        {
            if (!unpictured.ContainsKey(expression)) unpictured[expression] = store.HasPicture(expression.id);
            expressionPictureDue = Time.unscaledTimeAsDouble + .5;
        }

        void RestingPictureLater()
        {
            restingDue = true;
            expressionPictureDue = Time.unscaledTimeAsDouble + .5;
        }

        // Other clothes on the same model keep the expression. Another model starts without any.
        void ResumeExpressions()
        {
            if (heldOn != null && heldFor != null && worn.Outfit?.SameBase(heldFor) == true)
                mixer.Resume(heldOn.Where(Expressions.Contains));
            (heldOn, heldFor) = (null, null);
        }

        // Faces that a VRM file brings along become expressions once. They can then be changed or removed.
        void TakePresets()
        {
            var character = worn.Character;
            if (character == null || Shapes == null) return;
            FollowFaceMap();
            RestingPictureLater();
            var presets = (model as AvatarBinding)?.Presets;
            if (!character.presets && presets?.Count > 0)
            {
                character.presets = true;
                foreach (var preset in presets)
                {
                    var expression = preset.Copy();
                    expression.shapes.RemoveAll(s => Shapes.FindFace(s.key) == null);
                    if (expression.shapes.Count == 0) continue;
                    expression.id = Guid.NewGuid().ToString("N");
                    expression.name = NewExpressionName(preset.name, null);
                    // Closing the eyes twice would push the lids into the face.
                    expression.noBlink = Mathf.Max(Shapes.Closing(expression.shapes, 0), Shapes.Closing(expression.shapes, 1)) > .5f;
                    character.expressions.Add(expression);
                }
                SaveWardrobe();
            }
            foreach (var expression in character.expressions)
                if (!store.HasPicture(expression.id)) PictureLater(expression);
        }

        void CopyExpressions(Character from, Character to)
        {
            to.presets = from.presets;
            foreach (var expression in from.expressions)
            {
                var copy = expression.Copy();
                copy.id = Guid.NewGuid().ToString("N");
                to.expressions.Add(copy);
                var picture = Picture(expression);
                if (picture != null) store.SavePicture(copy.id, picture);
            }
        }

        // Takes a still copy of the face, so neither the stream nor the preview sees it. Rendering the model itself
        // would also come too late, because Unity draws new weights only in the next frame.
        void TakeExpressionPictures()
        {
            if ((unpictured.Count == 0 && !restingDue) || Shapes == null || faceView == null || Time.unscaledTimeAsDouble < expressionPictureDue) return;
            // Better a picture with a turned head than none at all.
            bool posed = TrackingFace.Active || Hands?.Manual == true;
            bool resting = restingDue && (!posed || RestingPicture == null);
            var expression = resting ? null : unpictured.FirstOrDefault(e => !posed || !e.Value).Key;
            if (resting) restingDue = false;
            else if (expression == null) return;
            else unpictured.Remove(expression);
            var states = expression?.shapes ?? new List<ShapeState>();
            var stills = new List<GameObject>();
            var meshes = new List<Mesh>();
            var renderers = Parts.Visible.ToList();
            var before = Shapes.Face.Select(s => (shape: s, weight: BodyShapes.Now(s))).ToArray();
            try
            {
                foreach (var shape in Shapes.Face) BodyShapes.Force(shape, shape.Rest);
                Shapes.Yield(Shapes.Closing(states, 0), Shapes.Closing(states, 1));
                foreach (var state in states)
                    if (Shapes.FindFace(state.key) is BodyShape shape) BodyShapes.Force(shape, Mathf.Clamp(state.value, 0, shape.Max));
                foreach (var skin in Shapes.Face.SelectMany(s => s.Targets).Select(t => t.skin).Distinct())
                {
                    if (!renderers.Remove(skin)) continue;
                    var still = new GameObject("Expression picture") { hideFlags = HideFlags.HideAndDontSave };
                    stills.Add(still);
                    still.transform.SetParent(skin.transform, false);
                    var mesh = new Mesh();
                    meshes.Add(mesh);
                    skin.BakeMesh(mesh, true);
                    still.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var copy = still.AddComponent<MeshRenderer>();
                    copy.sharedMaterials = skin.sharedMaterials;
                    renderers.Add(copy);
                }
                Restore();
                var picture = PreviewCheck.Face(renderers.ToArray(), bounds, faceView, front);
                if (picture == null) return;
                if (resting) RestingPicture = picture;
                else store.SavePicture(expression.id, picture);
                ExpressionPictures++;
            }
            catch (InvalidDataException) { }
            finally
            {
                Restore();
                foreach (var still in stills) DestroyImmediate(still);
                foreach (var mesh in meshes) DestroyImmediate(mesh);
            }

            void Restore() { foreach (var (shape, weight) in before) BodyShapes.Force(shape, weight); }
        }

        // Changes when a picture of an expression was taken again.
        public int ExpressionPictures { get; private set; }
    }
}
