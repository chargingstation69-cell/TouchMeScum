// Chest physics — lets a hand hold, pull and slap her breasts.
//
// If her chest has VRM spring bones (J_Sec_L/R_Bust1 and similar), those are used: a hold turns the spring joints
// toward the hand and shifts the chain's root, a slap gives the tails speed. Otherwise (the game's own girl) her
// breasts jiggle with a FIMSpace BonesStimulator on each bust bone: while a side is held or bouncing, that side's
// stimulator is paused and a small damped spring of ours moves the bones instead, then hands back when it settles.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using VRM;

namespace Touch
{
    public class ChestPhysics : MonoBehaviour
    {
        public static readonly List<ChestPhysics> Active = new List<ChestPhysics>();

        class Orig { public VRMSpringBone S; }
        readonly List<Orig> springs = new List<Orig>();
        Transform hips;
        ManualLogSource log;

        static readonly FieldInfo VerletField = typeof(VRMSpringBone).GetField("m_verlet", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static FieldInfo prevTailField, transformField;

        static float UniformScale(Transform t)
        {
            var ls = t.lossyScale;
            return Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));
        }

        void Update() { EaseRoots(); }

        /// <summary>Push one side's chest with a velocity in world space (m/s). Returns how many joints moved.</summary>
        public int Impulse(bool left, Vector3 worldVelocity)
        {
            if (bone != null)
            {
                var b = bone[left ? 0 : 1];
                if (b == null || b.Root == null || b.Root.parent == null) return 0;
                BoneBegin(b);
                b.V += b.Root.parent.InverseTransformVector(worldVelocity) * 0.6f;
                return b.Tip != null ? 2 : 1;
            }
            if (VerletField == null || hips == null) return 0;
            int n = 0;
            float dt = Mathf.Max(Time.deltaTime, 1f / 120f);
            foreach (var o in springs)
            {
                if (o.S == null) continue;
                var list = VerletField.GetValue(o.S) as IList;
                if (list == null) continue;
                foreach (var logic in list)
                {
                    if (logic == null) continue;
                    if (prevTailField == null)
                    {
                        var t = logic.GetType();
                        prevTailField = t.GetField("m_prevTail", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        transformField = t.GetField("m_transform", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (prevTailField == null || transformField == null) { log.LogWarning("Chest physics: spring bone internals not found; slaps won't move the chest."); return 0; }
                    }
                    var bone = transformField.GetValue(logic) as Transform;
                    if (bone == null || IsLeft(bone) != left) continue;
                    // The spring keeps its last and previous tail positions; moving the previous one back
                    // gives the tail that much speed on the next step.
                    var step = worldVelocity * dt;
                    if (o.S.m_center != null) step = o.S.m_center.InverseTransformVector(step);
                    prevTailField.SetValue(logic, (Vector3)prevTailField.GetValue(logic) - step);
                    n++;
                }
            }
            return n;
        }

        // --- which side a chest joint is on --------------------------------------------------------------------
        // Decided once per joint: in some poses her chest twists across the hips' midline. The name of the joint or
        // one of its parents says the side (J_Sec_L_Bust1, LeftBreast...); failing that, the side of her body it is
        // on, across the line from her right leg to her left.
        readonly Dictionary<Transform, bool> sideOf = new Dictionary<Transform, bool>();

        static int NameSide(string n)
        {
            // 1 = left, -1 = right, 0 = can't tell.
            if (n.IndexOf("left", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (n.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0) return -1;
            foreach (var tok in n.Split('_', '.', ' ', '-'))
            {
                if (tok == "L" || tok == "l") return 1;
                if (tok == "R" || tok == "r") return -1;
            }
            return 0;
        }

        bool IsLeft(Transform bone)
        {
            bool left;
            if (sideOf.TryGetValue(bone, out left)) return left;
            int s = 0;
            for (var p = bone; p != null && p != hips && s == 0; p = p.parent) s = NameSide(p.name);
            string how = "name";
            if (s == 0)
            {
                how = "position";
                var anim = GetComponent<Animator>();
                Transform lLeg = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) : null;
                Transform rLeg = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightUpperLeg) : null;
                var across = lLeg != null && rLeg != null ? lLeg.position - rLeg.position : -transform.right;
                s = Vector3.Dot(bone.position - hips.position, across) >= 0f ? 1 : -1;
            }
            left = s > 0;
            sideOf[bone] = left;
            if (log != null && sideOf.Count <= 8)
                log.LogInfo(string.Format("Chest physics: {0} is on the {1} (by {2}).", bone.name, left ? "left" : "right", how));
            return left;
        }

        static FieldInfo localRotField, boneAxisField, currentTailField;
        readonly List<object>[] sideJoints = { null, null };

        // A held side's root joint is shifted toward the hand (most of the pull, so the whole breast follows the
        // palm, not only its tip); after letting go it eases back to rest.
        const float MoveShare = 0.75f;
        readonly Dictionary<Transform, Vector3> restPos = new Dictionary<Transform, Vector3>();
        readonly Transform[] rootBone = new Transform[2];
        readonly Vector3[] rootOffset = new Vector3[2];
        readonly int[] heldFrame = { -10, -10 };

        /// <summary>Before the spring bones run: keep a held root where Hold put it, else ease it back to rest.</summary>
        void EaseRoots()
        {
            for (int i = 0; i < 2; i++)
            {
                var b = rootBone[i];
                if (b == null) continue;
                Vector3 rest;
                if (!restPos.TryGetValue(b, out rest)) continue;
                if (Time.frameCount - heldFrame[i] > 1)
                {
                    rootOffset[i] *= Mathf.Exp(-Time.unscaledDeltaTime / 0.06f);
                    if (rootOffset[i].sqrMagnitude < 1e-8f) { rootOffset[i] = Vector3.zero; rootBone[i] = null; }
                }
                b.localPosition = rest + rootOffset[i];
            }
        }

        /// <summary>One side's spring joints (root first), found once.</summary>
        List<object> Joints(bool left)
        {
            int i = left ? 0 : 1;
            if (sideJoints[i] != null) return sideJoints[i];
            var list = new List<KeyValuePair<int, object>>();
            foreach (var o in springs)
            {
                if (o.S == null) continue;
                var verlet = VerletField != null ? VerletField.GetValue(o.S) as IList : null;
                if (verlet == null) return null; // not set up yet (spring bones start on their first update)
                foreach (var logic in verlet)
                {
                    if (logic == null) continue;
                    if (transformField == null || localRotField == null)
                    {
                        var t = logic.GetType();
                        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                        prevTailField = t.GetField("m_prevTail", F);
                        transformField = t.GetField("m_transform", F);
                        currentTailField = t.GetField("m_currentTail", F);
                        localRotField = t.GetField("m_localRotation", F);
                        boneAxisField = t.GetField("m_boneAxis", F);
                        if (prevTailField == null || transformField == null || currentTailField == null || localRotField == null || boneAxisField == null)
                        {
                            log.LogWarning("Chest physics: spring bone internals not found; the chest can't be held.");
                            return sideJoints[i] = new List<object>();
                        }
                    }
                    var bone = transformField.GetValue(logic) as Transform;
                    if (bone == null || IsLeft(bone) != left) continue;
                    int depth = 0;
                    for (var p = bone; p != null; p = p.parent) depth++;
                    list.Add(new KeyValuePair<int, object>(depth, logic));
                }
            }
            var sorted = list.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
            if (sorted.Count > 0) sideJoints[i] = sorted; // nothing yet: look again next time
            return sorted;
        }

        /// <summary>
        /// A hand holds one side: pull its chest joints by worldPull (meters, from where it rests). Call every frame
        /// while holding, after the spring bones have updated (i.e. after LateUpdate). The joints turn so their tips
        /// follow the pull, and the spring is left at that pose with no speed, so letting go bounces back from there.
        /// Returns how many joints were moved.
        /// </summary>
        public int Hold(bool left, Vector3 worldPull)
        {
            if (hips == null) return 0;
            if (bone != null)
            {
                var b = bone[left ? 0 : 1];
                if (b == null || b.Root == null || b.Root.parent == null) return 0;
                BoneBegin(b);
                b.P = Vector3.ClampMagnitude(b.Root.parent.InverseTransformVector(worldPull), BoneLimit(b));
                b.V = Vector3.zero;
                b.HeldFrame = Time.frameCount;
                BoneApply(b);
                return b.Tip != null ? 2 : 1;
            }
            var joints = Joints(left);
            if (joints == null || joints.Count == 0) return 0;
            int n = 0;
            int side = left ? 0 : 1;
            for (int k = 0; k < joints.Count; k++)
            {
                var logic = joints[k];
                var bone = transformField.GetValue(logic) as Transform;
                if (bone == null || bone.parent == null) continue;
                if (k == 0)
                {
                    // The whole breast moves with the hand (the root joint shifts), not only bends about its base:
                    // turning alone can't follow a pull straight out or in, since each joint keeps its length.
                    Vector3 rest;
                    if (!restPos.TryGetValue(bone, out rest)) restPos[bone] = rest = bone.localPosition;
                    var off = bone.parent.InverseTransformVector(worldPull * MoveShare);
                    bone.localPosition = rest + off;
                    rootBone[side] = bone; rootOffset[side] = off; heldFrame[side] = Time.frameCount;
                }
                var spring = springs.First(o => o.S != null && (VerletField.GetValue(o.S) as IList).Contains(logic)).S;
                Func<Vector3, Vector3> toWorld = p => spring.m_center != null ? spring.m_center.TransformPoint(p) : p;
                Func<Vector3, Vector3> fromWorld = p => spring.m_center != null ? spring.m_center.InverseTransformPoint(p) : p;

                var axis = (Vector3)boneAxisField.GetValue(logic);
                var tailNow = toWorld((Vector3)currentTailField.GetValue(logic));
                float len = (tailNow - bone.position).magnitude;
                if (len < 1e-5f) continue;
                // Where the tip would be at rest, then moved by the pull, kept at the joint's length. The root's
                // shift already carries MoveShare of the pull; the turns add the rest.
                var restDir = bone.parent.rotation * (Quaternion)localRotField.GetValue(logic) * axis;
                float share = joints.Count == 1 ? 1f - MoveShare : (k == 0 ? 0.2f : 0.15f);
                var want = bone.position + restDir.normalized * len + worldPull * share;
                var dir = want - bone.position;
                if (dir.sqrMagnitude < 1e-10f) continue;
                want = bone.position + dir.normalized * len;
                bone.rotation = Quaternion.FromToRotation(bone.rotation * axis, dir) * bone.rotation;
                var stored = fromWorld(want);
                currentTailField.SetValue(logic, stored);
                prevTailField.SetValue(logic, stored);
                n++;
            }
            return n;
        }

        /// <summary>Let go of a held side: it springs back from where it was held, plus a push at this world velocity.</summary>
        public void Release(bool left, Vector3 worldVelocity)
        {
            if (worldVelocity.sqrMagnitude > 1e-6f) Impulse(left, Vector3.ClampMagnitude(worldVelocity, 2.5f));
        }

        /// <summary>
        /// Middle of one side's chest in world space (average of that side's joints and their tips), for hit tests.
        /// Returns false if that side has no chest joints.
        /// </summary>
        public bool Center(bool left, out Vector3 center)
        {
            center = Vector3.zero;
            if (bone != null)
            {
                var b = bone[left ? 0 : 1];
                if (b == null || b.Root == null) return false;
                center = b.Tip != null ? (b.Root.position + b.Tip.position) * 0.5f : b.Root.position;
                return true;
            }
            if (VerletField == null || hips == null) return false;
            int n = 0;
            foreach (var o in springs)
            {
                if (o.S == null) continue;
                var list = VerletField.GetValue(o.S) as IList;
                if (list == null) continue;
                foreach (var logic in list)
                {
                    if (logic == null) continue;
                    if (transformField == null)
                    {
                        var t = logic.GetType();
                        prevTailField = t.GetField("m_prevTail", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        transformField = t.GetField("m_transform", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (transformField == null) return false;
                    }
                    var bone = transformField.GetValue(logic) as Transform;
                    if (bone == null || IsLeft(bone) != left) continue;
                    center += bone.position;
                    n++;
                    // The tip of the joint (its first child, or the joint itself when it is the last one).
                    if (bone.childCount > 0) { center += bone.GetChild(0).position; n++; }
                }
            }
            if (n == 0) return false;
            center /= n;
            return true;
        }

        // --- bone mode: a chest with no spring bones ---------------------------------------------------------------
        class BoneSide
        {
            public Transform Root, Tip;
            public Vector3 RestPos, P, V; // P, V: the tip's offset and speed, in the root's parent space
            public Quaternion RestRot;
            public Behaviour[] Stim;
            public bool Moving;
            public int HeldFrame = -10;
        }
        BoneSide[] bone; // null: the chest uses spring bones

        /// <summary>
        /// Make a character's chest holdable: through its chest spring bones if it has any, else by moving the two
        /// bust bones directly.
        /// </summary>
        public static ChestPhysics AttachOwn(GameObject go, Transform hips, Transform leftBust, Transform rightBust, ManualLogSource log)
        {
            if (go == null || hips == null || leftBust == null || rightBust == null || leftBust == rightBust) return null;
            var c = go.AddComponent<ChestPhysics>();
            c.hips = hips; c.log = log;
            var own = go.GetComponentsInChildren<VRMSpringBone>(true)
                .Where(s => s != null && s.enabled && s.RootBones != null && s.RootBones.Any(b => b == leftBust || b == rightBust)).ToList();
            if (own.Count > 0)
            {
                foreach (var s in own) c.springs.Add(new Orig { S = s });
                log.LogInfo("Chest physics: " + own.Count + " chest spring bones on " + go.name + ".");
            }
            else
            {
                c.bone = new BoneSide[2];
                var notes = new List<string>();
                for (int i = 0; i < 2; i++)
                {
                    var r = i == 0 ? leftBust : rightBust;
                    Transform tip = null;
                    foreach (Transform k in r) if (k.name.IndexOf("bust", StringComparison.OrdinalIgnoreCase) >= 0) { tip = k; break; }
                    if (tip == null && r.childCount > 0) tip = r.GetChild(0);
                    var stim = r.GetComponents<Behaviour>().Concat(tip != null ? tip.GetComponents<Behaviour>() : new Behaviour[0])
                        .Where(b => b != null && b.GetType().Name == "BonesStimulator").ToArray();
                    c.bone[i] = new BoneSide { Root = r, Tip = tip, RestPos = r.localPosition, RestRot = r.localRotation, Stim = stim };
                    notes.Add(r.name + (tip != null ? "->" + tip.name : "") + (stim.Length > 0 ? " (jiggle: " + stim.Length + " stimulator)" : ""));
                }
                log.LogInfo("Chest physics (bones) on " + go.name + ": " + string.Join(", ", notes.ToArray()) + ".");
            }
            Active.Add(c);
            return c;
        }

        float BoneLimit(BoneSide s)
        {
            float sc = s.Root.parent != null ? UniformScale(s.Root.parent) : 1f;
            return 0.07f / Mathf.Max(sc, 1e-4f);
        }

        /// <summary>Take a side over from its jiggle component.</summary>
        void BoneBegin(BoneSide s)
        {
            if (s.Moving) return;
            s.Moving = true;
            foreach (var b in s.Stim) if (b != null) b.enabled = false;
        }

        void BoneEnd(BoneSide s)
        {
            s.Moving = false; s.P = s.V = Vector3.zero;
            if (s.Root != null) { s.Root.localPosition = s.RestPos; s.Root.localRotation = s.RestRot; }
            foreach (var b in s.Stim) if (b != null) b.enabled = true;
        }

        /// <summary>Put a side's bones where its offset says: the root shifts by part of it, and turns so the tip follows the rest.</summary>
        void BoneApply(BoneSide s)
        {
            var r = s.Root;
            var parent = r.parent;
            if (parent == null) return;
            r.localPosition = s.RestPos + s.P * MoveShare;
            r.localRotation = s.RestRot;
            if (s.Tip == null) return;
            var tip = s.Tip.position;
            var want = tip + parent.TransformVector(s.P * ((1f - MoveShare) * 1.1f));
            Vector3 a = tip - r.position, b = want - r.position;
            if (a.sqrMagnitude > 1e-8f && b.sqrMagnitude > 1e-8f) r.rotation = Quaternion.FromToRotation(a, b) * r.rotation;
        }

        void LateUpdate()
        {
            if (bone == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            var set = TouchPlugin.Current;
            float stiff = set != null ? Mathf.Max(0f, set.ChestStiffness.Value) : 0.75f, drag = set != null ? Mathf.Clamp01(set.ChestDrag.Value) : 0.05f;
            float w = 2f * Mathf.PI * (2.2f + 2f * stiff), zeta = 0.12f + 0.8f * drag;
            foreach (var s in bone)
            {
                if (s == null || s.Root == null || !s.Moving) continue;
                if (Time.frameCount - s.HeldFrame <= 1) { s.V = Vector3.zero; BoneApply(s); continue; }
                float lim = BoneLimit(s);
                int n = Mathf.Max(1, Mathf.CeilToInt(dt * 240f));
                float h = dt / n;
                for (int k = 0; k < n; k++)
                {
                    s.V += (-w * w * s.P - 2f * zeta * w * s.V) * h;
                    s.P += s.V * h;
                    if (s.P.magnitude > lim) { s.P = s.P.normalized * lim; s.V *= 0.5f; }
                }
                float tiny = lim * 0.004f;
                if (s.P.magnitude < tiny && s.V.magnitude < tiny * 10f) BoneEnd(s);
                else BoneApply(s);
            }
        }

        void OnDestroy()
        {
            if (bone != null) foreach (var b in bone) if (b != null && b.Moving) BoneEnd(b);
            Active.Remove(this);
        }
    }
}
