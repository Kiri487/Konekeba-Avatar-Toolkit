"""python bake.py <folder> <StanceData.cs>

Reads the unpacked Mesh2Motion clips (CC0) and writes the few numbers a stance needs.
Every clip is one slow breath, so two moments of it are enough: breathed out and breathed in.
Everything is in Unity axes, seen from the body. Lengths are in leg lengths.
"""
import json
import sys

import numpy as np

# Stance, clip, breathed out and in (share of the clip), and how far the chest is turned at last.
# The clips stand half sideways, which is too much for a character who looks at the camera.
CLIPS = [("Natural", "idle-subtle", .5, 0, 8), ("HandOnHip", "idle-listening", .5, 0, 8), ("ArmsFolded", "idle-foldarms", .25, 0, 8),
         ("Seated", "sitting-idle", 0, .5, 0)]
# Only back and arms come from these. LegChain folds the legs of each model by their own size.
SEATED = {"Seated"}
# Both hands do the same here, so both arms are held the same way: the mean of the two.
EVEN = {"Seated"}
# The clips belong to a broad fighter. Shares of the original that remain, so that any character can stand like this:
# feet apart, toes turned out, knees bent, back bent forward, hips tilted sideways. Then how far the elbows sink,
# in degrees.
SOFTER = {"Natural": (.35, .4, .45, .4, 1, 0), "HandOnHip": (.35, .5, .45, .3, .3, 12), "ArmsFolded": (.2, .3, .4, .3, 1, 25), "Seated": (0, 0, 0, .2, 1, 0)}
# The clips make fists here. These hands take the relaxed fingers of the natural stance instead.
RELAXED = {("HandOnHip", "r"), ("ArmsFolded", "l"), ("ArmsFolded", "r"), ("Seated", "l"), ("Seated", "r")}
# An open hand lies on the hip: where the fingers point and where the palm looks, seen from the chest.
OPEN_PALM = {("HandOnHip", "r"): ((-.1, -.55, .83), (-1, 0, 0))}
# The elbow turns back by this many degrees around the line from shoulder to wrist. The hand stays.
ELBOW_BACK = {("HandOnHip", "r"): 32}
FINGERS = ("thumb", "index", "middle", "ring", "pinky")


def mul(a, b):
    x, y, z, w = a
    X, Y, Z, W = b
    return np.array([w*X + x*W + y*Z - z*Y, w*Y - x*Z + y*W + z*X, w*Z + x*Y - y*X + z*W, w*W - x*X - y*Y - z*Z])


def inv(q): return np.array([-q[0], -q[1], -q[2], q[3]])
def rot(q, v): return mul(mul(q, np.append(v, 0)), inv(q))[:3]
def about_y(degrees): return np.array([0, np.sin(np.radians(degrees)/2), 0, np.cos(np.radians(degrees)/2)])
def unit(v): return v/np.linalg.norm(v)


def yaw(q):
    f = rot(q, np.array([0, 0, 1.]))
    return np.degrees(np.arctan2(f[0], f[2]))


def look(forward, up):
    """Quaternion.LookRotation"""
    z = unit(forward)
    x = unit(np.cross(up, z))
    m = np.stack([x, np.cross(z, x), z], 1)
    values, vectors = np.linalg.eigh(np.array([
        [m[0, 0]-m[1, 1]-m[2, 2], m[0, 1]+m[1, 0], m[0, 2]+m[2, 0], m[2, 1]-m[1, 2]],
        [m[0, 1]+m[1, 0], m[1, 1]-m[0, 0]-m[2, 2], m[1, 2]+m[2, 1], m[0, 2]-m[2, 0]],
        [m[0, 2]+m[2, 0], m[1, 2]+m[2, 1], m[2, 2]-m[0, 0]-m[1, 1], m[1, 0]-m[0, 1]],
        [m[2, 1]-m[1, 2], m[0, 2]-m[2, 0], m[1, 0]-m[0, 1], np.trace(m)]]))
    return vectors[:, np.argmax(values)]


def load(path):
    data = json.load(open(path))
    nodes = data["nodes"]
    tracks = {(t["n"], t["k"]): t for t in data["tracks"]}
    end = max(t["t"][-1] for t in data["tracks"])

    def value(name, kind, rest, time):
        t = tracks.get((name, kind))
        if time is None or not t: return np.array(rest, float)
        i = max(0, int(np.searchsorted(t["t"], time, side="right"))-1)
        a = np.array(t["v"][i], float)
        if t["i"] == "STEP" or i+1 >= len(t["t"]): return a
        b = np.array(t["v"][i+1], float)
        if kind == "rotation" and a @ b < 0: b = -b
        v = a+(b-a)*np.clip((time-t["t"][i])/(t["t"][i+1]-t["t"][i]), 0, 1)
        return unit(v) if kind == "rotation" else v

    def pose(share):
        time = None if share is None else share*end
        done = {}

        def get(name):
            if name not in done:
                n = nodes[name]
                t, r = value(name, "translation", n["t"], time), value(name, "rotation", n["r"], time)
                if n["p"]:
                    pt, pr = get(n["p"])
                    t, r = pt+rot(pr, t), mul(pr, r)
                done[name] = t, r
            return done[name]

        # glTF looks the same way but counts x to the other side.
        return {n: (get(n)[0]*[-1, 1, 1], unit(get(n)[1]*[1, -1, -1, 1])) for n in nodes}
    return pose


def less_bent(q, share, tilt=1):
    """Unity turns about z, then x, then y. x bends the back, z tilts to the side."""
    f = rot(q, np.array([0, 0, 1.]))
    turn, pitch = np.arctan2(f[0], f[2]), -np.arcsin(np.clip(f[1], -1, 1))
    about_x = lambda a: np.array([np.sin(a/2), 0, 0, np.cos(a/2)])
    yawed = about_y(np.degrees(turn))
    roll = mul(inv(mul(yawed, about_x(pitch))), q)
    return mul(mul(yawed, about_x(pitch*share)), unit(np.append(roll[:3]*tilt, roll[3])))


def hand_frame(p, side):
    fingers = (p("index_01")+p("pinky_01"))/2-p("hand")
    return look(fingers, np.cross(p("index_01")-p("pinky_01"), fingers)*-side)


def finger_points(p, palm):
    return [rot(inv(palm), p(f"{f}_{joint}")-p("hand"))*10 for f in FINGERS for joint in ("01", "02", "03", "04_leaf")]


def flatter(points, share):
    """Fingers that lie on something. The thumb stays."""
    out = list(points)
    for f in range(4, 20, 4):
        for i in range(f+1, f+4):
            step = points[i]-points[i-1]
            out[i] = out[i-1]+unit(step*[1, share, 1])*np.linalg.norm(step)
    return out


def even(arms):
    """Mirrors the arms into each other. Each is upper, lower, palm and points."""
    flip = np.array([-1, 1, 1])
    (a, b, _, _), (upper, lower, palm, points) = arms
    upper, lower = unit(a*flip+upper), unit(b*flip+lower)
    return [(upper*flip, lower*flip, palm*[1, -1, -1, 1], [v*flip for v in points]), (upper, lower, palm, points)]


def bake(name, pose, share, chest_yaw, softer, relaxed):
    apart, toes, knees, back_bend, tilt, elbows = softer
    rest, now = pose(None), pose(share)
    turn = about_y(chest_yaw-yaw(mul(pose(0)["spine_03"][1], inv(rest["spine_03"][1]))))
    delta = lambda n: mul(turn, mul(now[n][1], inv(rest[n][1])))
    centre = (rest["thigh_l"][0]+rest["thigh_r"][0])/2
    at = lambda n: centre+rot(turn, now[n][0]-centre)
    length = np.linalg.norm(rest["thigh_l"][0]-rest["calf_l"][0])+np.linalg.norm(rest["calf_l"][0]-rest["foot_l"][0])
    shift = ((at("thigh_l")+at("thigh_r"))/2-centre)/length*[1, knees, 1]*(name not in SEATED)
    out = [*shift, *less_bent(delta("pelvis"), .5, tilt), *less_bent(delta("spine_03"), back_bend)]
    for s, side in (("l", -1), ("r", 1)):
        hip, knee, ankle = at("thigh_"+s), at("calf_"+s), at("foot_"+s)
        step = (ankle-rest["foot_"+s][0])/length
        line = unit(ankle-hip)
        pole = (knee-hip)-line*((knee-hip) @ line)
        if name in SEATED:
            out += [0, 0, 0, 0]
            continue
        out += [step[0]*apart, step[2]*apart, yaw(delta("foot_"+s))*toes, np.degrees(np.arctan2(pole[0], pole[2]))*toes]
    arms = []
    back = inv(mul(now["spine_03"][1], inv(rest["spine_03"][1])))
    for s, side in (("l", -1), ("r", 1)):
        p = lambda n: rot(back, now[n+"_"+s][0])
        wrist = p("hand")
        palm = hand_frame(p, side)
        points = finger_points(p, palm)
        if (name, s) in RELAXED: points = [v*[side, 1, 1] for v in relaxed]
        if (name, s) in OPEN_PALM: palm, points = look(*map(np.array, OPEN_PALM[name, s])), flatter(points, .3)
        if name in SEATED: points = flatter(points, .5)
        upper = unit(p("lowerarm")-p("upperarm"))
        down = np.array([0, -1., 0])
        between = np.arccos(upper @ down)
        # The other arm hangs down already.
        sink = min(np.radians(elbows), between) if between > .8 else 0
        upper = (np.sin(between-sink)*upper+np.sin(sink)*down)/np.sin(between)
        lower = unit(wrist-p("lowerarm"))
        if (name, s) in ELBOW_BACK:
            a, b = (np.linalg.norm(p(n)-p("lowerarm")) for n in ("upperarm", "hand"))
            reach = upper*a+lower*b
            half = np.radians(ELBOW_BACK[name, s])/2
            # Around the way down, a positive turn takes the right elbow back and the left one forward.
            elbow = rot(np.append(unit(reach)*np.sin(half*-side), np.cos(half)), upper*a)
            upper, lower = unit(elbow), unit(reach-elbow)
        arms.append((upper, lower, palm, points))
    for upper, lower, palm, points in even(arms) if name in EVEN else arms:
        out += [*upper, *lower, *palm]
        for v in points: out += [*v]
    return out


folder, target = sys.argv[1:]
lines = []
natural = load(f"{folder}/idle-subtle.json")(.5)
right = lambda n: natural[n+"_r"][0]
relaxed = finger_points(right, hand_frame(right, 1))
for name, clip, breathed_out, breathed_in, chest_yaw in CLIPS:
    pose = load(f"{folder}/{clip}.json")
    planted = bake(name, pose, breathed_out, chest_yaw, SOFTER[name], relaxed)
    for label, share in (("Out", breathed_out), ("In", breathed_in)):
        values = bake(name, pose, share, chest_yaw, SOFTER[name], relaxed)
        # The feet do not slide with the breath, only the knees move.
        for foot in (11, 15): values[foot:foot+3] = planted[foot:foot+3]
        numbers = [f"{v:.4f}".rstrip("0").rstrip(".") for v in values]
        numbers = ["0" if n == "-0" else n + ("f" if "." in n else "") for n in numbers]
        body = "\n".join("            " + ", ".join(numbers[i:i+16]) + "," for i in range(0, len(numbers), 16))
        lines.append(f"        public static readonly float[] {name}{label} =\n        {{\n{body}\n        }};")
        print(name, label, len(numbers), *numbers[:19], "|", *numbers[19:29], "|", *numbers[89:99])
open(target, "w", encoding="utf-8", newline="\n").write(
    "namespace Studio.Validation\n{\n    // Written by Tools/StanceBake from CC0 motions of Mesh2Motion. See ThirdPartyNotices.txt.\n"
    "    // The order of the numbers is the one StancePose reads.\n    static class StanceData\n    {\n"
    + "\n\n".join(lines) + "\n    }\n}\n")
