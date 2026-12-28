using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    // A particle at each bone tip. Only the local rotation is written to the preview.
    public sealed class HairMotion
    {
        public struct Barrier
        {
            public Transform anchor;
            public Vector3 center;
            public Quaternion rotation;
            public bool plane, inside, spheres;
            public float height, radius;

            public Vector3 Project(Vector3 pivot, Vector3 tip, float rootPadding, float padding)
            {
                if (!anchor) return tip;
                var origin = anchor.TransformPoint(center);
                var axis = anchor.rotation * rotation * Vector3.up;
                if (plane)
                {
                    if (inside) axis = -axis;
                    return tip + axis * Mathf.Max(0, padding - Vector3.Dot(tip - origin, axis));
                }
                float scale = Mathf.Abs(anchor.lossyScale.y);
                float size = radius * scale;
                float half = Mathf.Max(0, height * scale * .5f - size);
                var contact = tip;
                if (!inside && !spheres && rootPadding > 0)
                {
                    var segment = tip - pivot;
                    var nearest = origin + axis * Mathf.Clamp(Vector3.Dot(tip - origin, axis), -half, half);
                    float u = Mathf.Clamp(Vector3.Dot(nearest - pivot, segment) / Mathf.Max(1e-10f, segment.sqrMagnitude), .25f, 1);
                    contact = pivot + segment * u;
                    padding = Mathf.Lerp(rootPadding, padding, u);
                }
                var core = origin + axis * Mathf.Clamp(Vector3.Dot(contact - origin, axis), -half, half);
                var delta = contact - core;
                if (inside) return core + Vector3.ClampMagnitude(delta, Mathf.Max(0, size - padding));
                if (padding <= 0 || delta.sqrMagnitude >= (size + padding) * (size + padding)) return tip;
                var normal = delta.sqrMagnitude > 1e-10f ? delta.normalized : anchor.rotation * rotation * Vector3.right;
                return tip + normal * (size + padding) - delta;
            }
        }

        public enum Limit { None, Angle, Hinge, Polar }
        public struct Parameters
        {
            public MotionPart part;
            public float pull, spring, stiffness, gravity, immobile, falloff;
            public float radius, rootRadius;
            public Limit limit;
            public float angle, yaw;
            public Vector3 limitRotation;
            public bool hands, world, automatic;
            public Transform center;
            public Vector3 gravityDirection;
            public Barrier[] barriers;
        }

        sealed class Joint
        {
            public Transform bone;
            public Parameters settings;
            public Quaternion bind, lastFrame, axis;
            public Vector3 end, previous, tip, pivot;
            public Vector3 centerPosition;
            public Quaternion centerRotation;
            public int depth;
            public string garment;
            public bool ready, hidden;
            public Joint neighbour;
            public float spacing;
        }

        const float Step = 1f / 120;
        readonly Transform avatar;
        readonly List<Joint> joints = new List<Joint>();
        readonly HashSet<Transform> owned = new HashSet<Transform>();
        Vector3 lastRoot;
        float remainder;
        bool ready;
        public int Count => joints.Count;
        public Barrier[] Hands = new Barrier[0];
        public bool HandContact;
        public OutfitPhysics Settings;
        bool Enabled(Joint j) => !j.hidden && (!j.settings.automatic || Settings?.automaticOff != true);
        public bool CanTouch
        {
            get
            {
                if (Hands.Length == 0) return false;
                foreach (var joint in joints)
                    if (joint.settings.hands && Enabled(joint)) return true;
                return false;
            }
        }
        public bool HasAutomatic => joints.Exists(j => j.settings.automatic);
        public bool HasSource(MotionPart part, bool automatic) =>
            joints.Exists(j => j.settings.part == part && j.settings.automatic == automatic);
        public bool Has(MotionPart part) => joints.Exists(j => j.settings.part == part);

        public bool HasActive(MotionPart part)
        {
            foreach (var joint in joints)
                if (joint.settings.part == part && Enabled(joint)) return true;
            return false;
        }

        internal void ApplySettings(OutfitPhysics settings)
        {
            Settings = settings;
            if (settings?.automaticOff != true) return;
            foreach (var joint in joints)
            {
                if (!joint.settings.automatic || !joint.ready) continue;
                if (joint.bone) joint.bone.localRotation = joint.bind;
                joint.ready = false;
            }
        }

        internal void ForGarment(string guid)
        {
            foreach (var joint in joints) joint.garment = guid;
        }

        internal void ShowGarments(Outfit outfit)
        {
            if (outfit == null) return;
            var hidden = new HashSet<string>(outfit.Off);
            foreach (var joint in joints) joint.hidden = joint.garment != null && hidden.Contains(joint.garment);
        }

        public HairMotion(Transform avatar) => this.avatar = avatar;

        public void Add(Transform bone, Vector3 end, Parameters settings)
        {
            if (!bone || bone == avatar || !bone.parent || bone.TransformVector(end).sqrMagnitude < 1e-6f || !owned.Add(bone)) return;
            var joint = new Joint
            {
                bone = bone, bind = bone.localRotation, end = end, settings = settings,
                axis = Quaternion.FromToRotation(Vector3.up, end.normalized) * Quaternion.Euler(settings.limitRotation)
            };
            for (var t = bone.parent; t; t = t.parent) joint.depth++;
            if (settings.part == MotionPart.Skirt)
            {
                // Couple nearby strips at the same level within this garment only.
                foreach (var other in joints)
                {
                    if (other.settings.part != MotionPart.Skirt || other.depth != joint.depth ||
                        other.settings.automatic != settings.automatic) continue;
                    float distance = Vector3.Distance(bone.TransformPoint(end), other.bone.TransformPoint(other.end));
                    if (distance > .2f || distance <= .001f || joint.neighbour != null && distance >= joint.spacing) continue;
                    joint.neighbour = other;
                    joint.spacing = distance;
                }
            }
            Insert(joint);
        }

        void Insert(Joint joint)
        {
            int i = joints.Count;
            while (i > 0 && joints[i - 1].depth > joint.depth) i--;
            joints.Insert(i, joint);
        }

        internal void Take(HairMotion other)
        {
            if (Hands.Length == 0) Hands = other.Hands;
            foreach (var joint in other.joints)
            {
                if (!owned.Add(joint.bone))
                {
                    // A garment can share a previously inferred bone with the body.
                    if (joint.settings.automatic) continue;
                    int index = joints.FindIndex(existing => existing.bone == joint.bone);
                    if (index < 0 || !joints[index].settings.automatic) continue;
                    joints.RemoveAt(index);
                }
                Insert(joint);
            }
        }

        public void Reset()
        {
            ready = false;
            remainder = 0;
            foreach (var joint in joints)
            {
                joint.ready = false;
                if (joint.bone) joint.bone.localRotation = joint.bind;
            }
        }

        public void Tick(float seconds)
        {
            if (seconds == 0) return;
            if (!avatar || !(seconds > 0) || seconds > 1)
            {
                Reset();
                return;
            }
            // After a short stall it goes on from where it was, without catching up.
            if (seconds > .1f) seconds = Step;
            var root = avatar.position;
            if (ready && (root - lastRoot).sqrMagnitude > .25f) Reset();
            if (!ready)
            {
                lastRoot = root;
                foreach (var joint in joints) if (Enabled(joint)) Start(joint);
                ready = true;
                return;
            }
            remainder += seconds;
            while (remainder + 1e-7f >= Step)
            {
                remainder -= Step;
                foreach (var joint in joints) Solve(joint, root - lastRoot);
                lastRoot = root;
            }
        }

        static void Start(Joint j)
        {
            if (!j.bone) return;
            j.bone.localRotation = j.bind;
            j.lastFrame = j.bone.rotation;
            if (j.settings.center)
            {
                j.centerPosition = j.settings.center.position;
                j.centerRotation = j.settings.center.rotation;
            }
            j.pivot = j.bone.position;
            j.previous = j.tip = j.bone.TransformPoint(j.end);
            j.ready = true;
        }

        void Solve(Joint j, Vector3 rootDelta)
        {
            var bone = j.bone;
            if (!bone) return;
            var p = j.settings;
            var tune = Settings == null ? Sway.Default : Settings.parts[(int)p.part];
            if (!Enabled(j) || !bone.gameObject.activeInHierarchy || tune.amount == 0)
            {
                if (j.ready) bone.localRotation = j.bind;
                j.ready = false;
                return;
            }
            // With a reference center, carry both Verlet samples in that frame.
            if (j.ready && p.center)
            {
                var rotation = p.center.rotation * Quaternion.Inverse(j.centerRotation);
                var position = p.center.position;
                j.previous = position + rotation * (j.previous - j.centerPosition);
                j.tip = position + rotation * (j.tip - j.centerPosition);
                j.pivot = position + rotation * (j.pivot - j.centerPosition);
                j.lastFrame = rotation * j.lastFrame;
                j.centerPosition = position;
                j.centerRotation = p.center.rotation;
            }
            var frame = bone.parent.rotation * j.bind;
            var pivot = bone.position;
            if (!j.ready || (pivot - j.pivot).sqrMagnitude > .25f || Quaternion.Angle(frame, j.lastFrame) > 90)
            {
                Start(j);
                return;
            }

            var rest = bone.parent.TransformVector(j.bind * Vector3.Scale(j.end, bone.localScale));
            float length = rest.magnitude;
            if (length < .0001f) { j.ready = false; return; }
            var carried = pivot + frame * Quaternion.Inverse(j.lastFrame) * (j.tip - j.pivot);
            var follow = p.world ? j.tip + rootDelta * p.immobile : Vector3.Lerp(j.tip, carried, p.immobile);
            var start = Vector3.LerpUnclamped(carried, follow, tune.amount);

            // Damped Verlet step. Author values are hints for our own frequency and damping ranges.
            float omega = (9 + 24 * p.pull + 8 * p.stiffness) * tune.speed;
            float drag = Mathf.Exp(-2 * omega * Step * Mathf.Lerp(1, .38f, p.spring) * tune.damping);
            var velocity = Vector3.ClampMagnitude(j.tip - j.previous, length * .28f) * drag;
            var down = p.gravityDirection == Vector3.zero ? Vector3.down : p.gravityDirection;
            var gravity = Vector3.ClampMagnitude(down * p.gravity + Vector3.down * tune.gravity, 1);
            float tilt = .5f * (1 - Vector3.Dot(rest / length, gravity.normalized));
            var target = pivot + rest + gravity * (length * Mathf.Lerp(1, tilt, p.falloff));
            var next = start + velocity + (target - start) * (omega * omega * Step * Step);
            var neighbour = j.neighbour;
            if (neighbour != null && neighbour.ready && neighbour.bone && Enabled(neighbour))
            {
                var separation = next - neighbour.tip;
                next -= (separation - Vector3.ClampMagnitude(separation, j.spacing)) * .2f;
            }

            var direction = LimitDirection(p, frame * j.axis, rest / length, next - pivot, tune.angle);
            var tip = pivot + direction * length;
            var before = tip;
            if (Settings == null || !Settings.collisionsOff)
            {
                float scale = Mathf.Abs(bone.lossyScale.y);
                Project(p.barriers, pivot, ref tip, p, scale);
                if (HandContact && p.hands) Project(Hands, pivot, ref tip, p, scale);
                if (tip != before)
                {
                    direction = LimitDirection(p, frame * j.axis, rest / length, tip - pivot, tune.angle);
                    tip = pivot + direction * length;
                }
            }
            // Projection must never inject a new outward velocity on the next step.
            j.previous = tip != before ? tip : start;
            j.tip = tip;
            j.lastFrame = frame;
            j.pivot = pivot;
            bone.rotation = Quaternion.FromToRotation(rest, direction) * frame;
        }

        static void Project(Barrier[] shapes, Vector3 pivot, ref Vector3 tip, Parameters p, float scale)
        {
            if (shapes == null) return;
            foreach (var shape in shapes)
                tip = shape.Project(pivot, tip, p.rootRadius * scale, p.radius * scale);
        }

        static Vector3 LimitDirection(Parameters p, Quaternion axis, Vector3 rest, Vector3 offset, float factor)
        {
            if (offset.sqrMagnitude < 1e-12f) return rest;
            float degrees = p.limit == Limit.None ? 85 : p.angle;
            float angle = Mathf.Min(179, degrees * factor) * Mathf.Deg2Rad;
            var forward = p.limit == Limit.None ? rest : axis * Vector3.up;
            var direction = offset.normalized;
            if (p.limit == Limit.Hinge || p.limit == Limit.Polar)
            {
                var right = axis * Vector3.right;
                var flat = Vector3.ProjectOnPlane(direction, right).normalized;
                if (flat == Vector3.zero) flat = forward;
                direction = p.limit == Limit.Hinge ? flat :
                    Vector3.RotateTowards(flat, direction, p.yaw * factor * Mathf.Deg2Rad, 0);
            }
            return Vector3.RotateTowards(forward, direction, angle, 0);
        }
    }
}
