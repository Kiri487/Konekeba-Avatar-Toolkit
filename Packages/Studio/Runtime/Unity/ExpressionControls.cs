using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        readonly ExpressionMixer mixer = new ExpressionMixer();
        bool dailyDue;
        // What was on when the last model was released.
        Expression[] heldOn;
        Outfit heldFor;

        // They belong to the character and are the same in every outfit.
        public IReadOnlyList<Expression> Expressions => worn.Character?.expressions ?? (IReadOnlyList<Expression>)Array.Empty<Expression>();
        public bool IsOn(Expression expression) => mixer.IsOn(expression);
        // In the order they were switched on.
        public Expression[] ExpressionsOn => mixer.On;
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
            restingDue = true;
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
    }
}
