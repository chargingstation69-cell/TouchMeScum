// Body — one character the player can touch: hit zones placed on her bones every frame, and her reactions
// (face, flinch, slap sound).
//
// Zones are spheres or capsules, sized in hip widths (distance between the two upper-leg joints) so they fit
// any model. Directions come from the bones themselves (hips -> neck is up, the upper legs/arms give left),
// so they work in any pose: standing, sitting, lying down.
//   * Butt: beside and behind her hips.
//   * Chest: around the chest spring joints (ChestPhysics.Center, or the J_Sec_*_Bust bones by name).
//   * Cheeks, head, belly, thighs and her hands from the humanoid bones.
//
// Reactions run after every other LateUpdate (see TouchPlugin's player-loop step), so they win over the
// game's own face animation and pose for the moment they play:
//   * Face: the VRM expression clips (Surprised, then Angry/Fun/Joy depending on her mood).
//   * Flinch: the spine/chest or neck/head tip away from the hit on a short damped spring.
//   * Sound: a short synthesized slap at the point of contact.

using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using UnityEngine;
using VRM;

namespace Touch
{
    enum ZoneKind { Butt, Chest, Cheek, Head, Belly, Thigh, Hand, Crotch, Neck, Hip, Foot, Anus, Mouth }

    class Zone
    {
        public string Name;
        public ZoneKind Kind;
        public bool Left;
        public Vector3 A, B;   // capsule ends (A == B for a sphere)
        public float R;
        public Vector3 Out;     // outward direction of the surface (used for the test swing and the flinch)
        public Vector3 Vel;     // how fast the zone itself moves
        public Vector3 Prev;
        public bool HasPrev, Valid;
        public float LastHit = -10f;

        public Vector3 Center { get { return (A + B) * 0.5f; } }

        public Vector3 Closest(Vector3 p)
        {
            var ab = B - A;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-8f) return A;
            float t = Mathf.Clamp01(Vector3.Dot(p - A, ab) / len2);
            return A + ab * t;
        }
    }

    partial class Body
    {
        public readonly GameObject Go;
        public readonly List<Zone> Zones = new List<Zone>();
        readonly Animator anim;
        readonly Transform hips, spine, chest, neck, head, leftEye, rightEye;
        readonly Transform[] upperLeg = new Transform[2], lowerLeg = new Transform[2], upperArm = new Transform[2], handBone = new Transform[2], middle = new Transform[2], lowerArm = new Transform[2];
        Transform[] bust = new Transform[2];
        ChestPhysics chestPhys;
        float nextOwnChest;
        public float HipWidth;
        Vector3 torsoUp, torsoFwd, left, chestUp, chestFwd, chestLeft, headUp, headFwd, headLeft;
        Vector3 headLocalUp, headLocalFwd;
        bool headAxesSet, loggedFrame;

        // Contact state per hand (index) and zone.
        public readonly Dictionary<int, bool[]> Inside = new Dictionary<int, bool[]>();

        public Body(GameObject go)
        {
            Go = go;
            anim = go.GetComponent<Animator>();
            Func<HumanBodyBones, Transform> b = h => anim.GetBoneTransform(h);
            hips = b(HumanBodyBones.Hips);
            spine = b(HumanBodyBones.Spine);
            chest = b(HumanBodyBones.UpperChest) ?? b(HumanBodyBones.Chest) ?? spine;
            neck = b(HumanBodyBones.Neck);
            head = b(HumanBodyBones.Head);
            leftEye = b(HumanBodyBones.LeftEye); rightEye = b(HumanBodyBones.RightEye);
            upperLeg[0] = b(HumanBodyBones.LeftUpperLeg); upperLeg[1] = b(HumanBodyBones.RightUpperLeg);
            lowerLeg[0] = b(HumanBodyBones.LeftLowerLeg); lowerLeg[1] = b(HumanBodyBones.RightLowerLeg);
            upperArm[0] = b(HumanBodyBones.LeftUpperArm); upperArm[1] = b(HumanBodyBones.RightUpperArm);
            lowerArm[0] = b(HumanBodyBones.LeftLowerArm); lowerArm[1] = b(HumanBodyBones.RightLowerArm);
            handBone[0] = b(HumanBodyBones.LeftHand); handBone[1] = b(HumanBodyBones.RightHand);
            middle[0] = b(HumanBodyBones.LeftMiddleProximal); middle[1] = b(HumanBodyBones.RightMiddleProximal);
            FindPartBones();

            foreach (var side in new[] { true, false })
                Zones.AddRange(new[] { Z("Butt", ZoneKind.Butt, side), Z("Chest", ZoneKind.Chest, side), Z("Cheek", ZoneKind.Cheek, side), Z("Thigh", ZoneKind.Thigh, side), Z("Hand", ZoneKind.Hand, side),
                    Z("Hip", ZoneKind.Hip, side), Z("Foot", ZoneKind.Foot, side) });
            Zones.Add(Z("Head", ZoneKind.Head, false));
            Zones.Add(Z("Belly", ZoneKind.Belly, false));
            Zones.Add(Z("Crotch", ZoneKind.Crotch, false));
            Zones.Add(Z("Neck", ZoneKind.Neck, false));
            Zones.Add(Z("Anus", ZoneKind.Anus, false));
            Zones.Add(Z("Mouth", ZoneKind.Mouth, false));
            // Smaller, more specific zones win when they overlap bigger ones.
            Zones.Sort((x, y) => Priority(x.Kind).CompareTo(Priority(y.Kind)));
        }

        public ChestPhysics ChestPhys { get { return chestPhys; } }
        public Transform HipsBone { get { return hips; } }
        public Transform ChestBone { get { return chest; } }
        public Vector3 Up { get { return torsoUp; } }
        public Transform HeadBone { get { return head; } }
        public Vector3 HeadUp { get { return headUp; } }
        public Vector3 HeadFwd { get { return headFwd; } }
        public Vector3 HeadLeft { get { return headLeft; } }

        public bool Usable { get { return Go != null && anim != null && anim.isHuman && hips != null && upperLeg[0] != null && upperLeg[1] != null && (neck != null || head != null); } }

        static Zone Z(string name, ZoneKind kind, bool left)
        {
            bool sided = kind != ZoneKind.Head && kind != ZoneKind.Belly && kind != ZoneKind.Crotch && kind != ZoneKind.Neck && kind != ZoneKind.Anus && kind != ZoneKind.Mouth;
            return new Zone { Name = sided ? name + (left ? "L" : "R") : name, Kind = kind, Left = left };
        }

        static int Priority(ZoneKind k)
        {
            switch (k)
            {
                case ZoneKind.Cheek: return 0;
                case ZoneKind.Crotch: return 0;
                case ZoneKind.Anus: return 0;
                case ZoneKind.Mouth: return 0;
                case ZoneKind.Hand: return 1;
                case ZoneKind.Foot: return 1;
                case ZoneKind.Neck: return 1;
                case ZoneKind.Chest: return 2;
                case ZoneKind.Butt: return 3;
                case ZoneKind.Head: return 4;
                case ZoneKind.Hip: return 2; // sits inside the side of the big butt sphere: check it first
                case ZoneKind.Thigh: return 6;
                default: return 7;
            }
        }

        public int ZoneIndex(Zone z) { return Zones.IndexOf(z); }

        /// <summary>The bone a mark on this zone's skin moves with.</summary>
        public Transform AnchorBone(Zone z)
        {
            int i = z.Left ? 0 : 1;
            switch (z.Kind)
            {
                case ZoneKind.Butt: return hips;
                case ZoneKind.Chest:
                    if (bust[i] == null) bust[i] = FindBust(z.Left);
                    return bust[i] != null && bust[i].gameObject.activeInHierarchy ? bust[i] : chest;
                case ZoneKind.Cheek:
                case ZoneKind.Mouth:
                case ZoneKind.Head: return head ?? neck;
                case ZoneKind.Belly: return spine ?? hips;
                case ZoneKind.Thigh: return upperLeg[i];
                case ZoneKind.Crotch: return hips;
                case ZoneKind.Anus: return hips;
                case ZoneKind.Hip: return hips;
                case ZoneKind.Neck: return neck ?? head;
                case ZoneKind.Foot: return foot[i] ?? lowerLeg[i];
                default: return handBone[i];
            }
        }

        /// <summary>Extra movement of this zone's skin on top of its bone, world (none here).</summary>
        public Vector3 SkinShift(Zone z) { return Vector3.zero; }

        Transform FindBust(bool left)
        {
            string tag = left ? "_L_Bust1" : "_R_Bust1";
            foreach (var t in Go.GetComponentsInChildren<Transform>(false))
                if (t.name.EndsWith(tag, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        /// <summary>Recompute every zone from the current pose. False if she can't be touched right now.</summary>
        public bool Refresh(float dt)
        {
            if (Go == null || !Go.activeInHierarchy || !Usable) return false;
            if (chestPhys == null) chestPhys = Go.GetComponent<ChestPhysics>();
            if (chestPhys == null && Time.unscaledTime >= nextOwnChest)
            {
                // Her chest: through its spring bones if it has any, else her bust bones.
                nextOwnChest = Time.unscaledTime + 2f;
                Transform lb = FindBust(true), rb = FindBust(false);
                if (lb != null && rb != null)
                    try { chestPhys = ChestPhysics.AttachOwn(Go, hips, lb, rb, TouchPlugin.Log); }
                    catch (Exception e) { TouchPlugin.Log.LogWarning("Touch: chest physics failed: " + e.Message); nextOwnChest = Time.unscaledTime + 30f; }
            }
            if (TouchPlugin.Current != null) HairColliders(TouchPlugin.Current);

            Vector3 lul = upperLeg[0].position, rul = upperLeg[1].position;
            float s = Vector3.Distance(lul, rul);
            if (s < 1e-3f) return false;
            HipWidth = s;
            var top = neck != null ? neck.position : head.position;
            torsoUp = (top - hips.position).normalized;
            left = Vector3.ProjectOnPlane(lul - rul, torsoUp).normalized;
            torsoFwd = Vector3.Cross(torsoUp, left); // her front (Unity is left-handed: up x left = forward)

            chestUp = torsoUp;
            if (chest != null && neck != null && (neck.position - chest.position).sqrMagnitude > 1e-6f) chestUp = (neck.position - chest.position).normalized;
            chestLeft = upperArm[0] != null && upperArm[1] != null ? Vector3.ProjectOnPlane(upperArm[0].position - upperArm[1].position, chestUp).normalized : left;
            if (chestLeft.sqrMagnitude < 0.5f) chestLeft = left;
            chestFwd = Vector3.Cross(chestUp, chestLeft);

            // Head axes: taken from the head bone, calibrated once against the upper body's directions.
            if (head != null)
            {
                if (!headAxesSet)
                {
                    headLocalUp = head.InverseTransformDirection(chestUp);
                    headLocalFwd = head.InverseTransformDirection(chestFwd);
                    headAxesSet = true;
                }
                headUp = head.TransformDirection(headLocalUp).normalized;
                headFwd = Vector3.ProjectOnPlane(head.TransformDirection(headLocalFwd), headUp).normalized;
                headLeft = Vector3.Cross(headFwd, headUp); // forward x up = left in a left-handed frame
            }

            foreach (var z in Zones) Place(z, s);

            float inv = dt > 1e-5f ? 1f / dt : 0f;
            foreach (var z in Zones)
            {
                if (!z.Valid) { z.HasPrev = false; continue; }
                var c = z.Center;
                z.Vel = z.HasPrev && inv > 0f ? (c - z.Prev) * inv : Vector3.zero;
                if (z.Vel.sqrMagnitude > 100f) z.Vel = Vector3.zero; // teleport
                z.Prev = c; z.HasPrev = true;
            }

            if (!loggedFrame)
            {
                loggedFrame = true;
                TouchPlugin.Log.LogInfo(string.Format("Touch zones on {0}: hip width {1:F3} m, front {2} (root forward {3}), chest physics {4}, bust bones {5}/{6}.",
                    TouchPlugin.PathOf(Go.transform), s, torsoFwd.ToString("F2"), Go.transform.forward.ToString("F2"),
                    chestPhys != null ? "yes" : "no",
                    FindBust(true) != null ? FindBust(true).name : "-", FindBust(false) != null ? FindBust(false).name : "-"));
            }
            return true;
        }

        void Place(Zone z, float s)
        {
            int i = z.Left ? 0 : 1;
            Vector3 side = z.Left ? left : -left;
            z.Valid = true;
            switch (z.Kind)
            {
                case ZoneKind.Butt:
                    {
                        Vector3 c;
                        c = hips.position - torsoFwd * (0.25f * s) + side * (0.42f * s) - torsoUp * (0.30f * s);
                        z.A = z.B = c; z.R = 0.48f * s;
                        z.Out = (-torsoFwd * 0.95f + side * 0.3f).normalized;
                        break;
                    }
                case ZoneKind.Chest:
                    {
                        Vector3 c = Vector3.zero; bool ok = chestPhys != null && chestPhys.Center(z.Left, out c);
                        if (!ok)
                        {
                            if (bust[i] == null) bust[i] = FindBust(z.Left);
                            if (bust[i] != null && bust[i].gameObject.activeInHierarchy)
                            {
                                c = bust[i].position;
                                if (bust[i].childCount > 0) c = (c + bust[i].GetChild(0).position) * 0.5f;
                            }
                            else if (chest != null)
                                c = chest.position + chestFwd * (0.45f * s) + (z.Left ? chestLeft : -chestLeft) * (0.42f * s) - chestUp * (0.15f * s);
                            else { z.Valid = false; break; }
                        }
                        z.A = z.B = c; z.R = 0.38f * s;
                        z.Out = (chestFwd * 0.95f + (z.Left ? chestLeft : -chestLeft) * 0.3f).normalized;
                        break;
                    }
                case ZoneKind.Cheek:
                    {
                        if (head == null) { z.Valid = false; break; }
                        Vector3 hs = z.Left ? headLeft : -headLeft;
                        Vector3 c;
                        if (leftEye != null && rightEye != null)
                        {
                            var eyes = (leftEye.position + rightEye.position) * 0.5f;
                            c = eyes - headUp * (0.28f * s) - headFwd * (0.05f * s) + hs * (0.30f * s);
                        }
                        else c = head.position + headUp * (0.35f * s) + headFwd * (0.32f * s) + hs * (0.30f * s);
                        z.A = z.B = c; z.R = 0.20f * s;
                        z.Out = (hs * 0.8f + headFwd * 0.6f).normalized;
                        break;
                    }
                case ZoneKind.Head:
                    {
                        if (head == null) { z.Valid = false; break; }
                        z.A = z.B = head.position + headUp * (0.55f * s) - headFwd * (0.05f * s);
                        z.R = 0.58f * s;
                        z.Out = (headUp * 0.9f - headFwd * 0.2f).normalized;
                        break;
                    }
                case ZoneKind.Belly:
                    {
                        var top = chest != null ? chest.position : hips.position + torsoUp * s;
                        var mid = Vector3.Lerp(hips.position, top, 0.45f);
                        z.A = z.B = mid + torsoFwd * (0.18f * s);
                        z.R = 0.55f * s;
                        z.Out = torsoFwd;
                        break;
                    }
                case ZoneKind.Thigh:
                    {
                        if (lowerLeg[i] == null) { z.Valid = false; break; }
                        Vector3 a = upperLeg[i].position, b = lowerLeg[i].position;
                        z.A = Vector3.Lerp(a, b, 0.25f);
                        z.B = Vector3.Lerp(a, b, 0.85f);
                        z.R = 0.42f * s;
                        z.Out = (side * 0.7f + torsoFwd * 0.7f).normalized;
                        break;
                    }
                case ZoneKind.Hand:
                    {
                        if (handBone[i] == null) { z.Valid = false; break; }
                        Vector3 a = handBone[i].position;
                        Vector3 b = middle[i] != null ? middle[i].position : a + (lowerArm[i] != null ? (a - lowerArm[i].position).normalized : -torsoUp) * (0.45f * s);
                        z.A = a; z.B = b;
                        z.R = 0.22f * s;
                        z.Out = torsoUp;
                        break;
                    }
                default:
                    PlacePart(z, s, TouchPlugin.Current);
                    break;
            }
        }

        // --- Reactions ----------------------------------------------------------------------------------------

        class Shape { public SkinnedMeshRenderer R; public int Index; public float Weight; }
        Dictionary<string, List<Shape>> expressions;
        SkinnedMeshRenderer face;
        Mesh faceMesh; // the face mesh the shape indices belong to: a model switch can swap it under the same renderer
        List<int> faceSuppress;
        string reactFirst, reactThen;
        float reactT = -1f, reactLen, reactPower;

        Vector3 torsoAngle, torsoSpeed, headAngle, headSpeed; // rotation vectors (degrees), world space
        AudioSource audio;
        static AudioClip slapClip;

        void FindExpressions()
        {
            expressions = new Dictionary<string, List<Shape>>(StringComparer.OrdinalIgnoreCase);
            var ft = Go.transform.Find("Face");
            face = ft != null ? ft.GetComponent<SkinnedMeshRenderer>() : null;
            faceMesh = face != null ? face.sharedMesh : null;
            var proxy = Go.GetComponent<VRMBlendShapeProxy>();
            var clips = proxy != null && proxy.BlendShapeAvatar != null ? proxy.BlendShapeAvatar.Clips.Where(c => c != null).ToList() : new List<BlendShapeClip>();
            Func<Func<BlendShapeClip, bool>, string, List<Shape>> take = (pick, meshName) =>
            {
                var clip = clips.FirstOrDefault(pick);
                var list = new List<Shape>();
                if (clip != null && clip.Values != null)
                    foreach (var v in clip.Values)
                    {
                        var t = string.IsNullOrEmpty(v.RelativePath) ? null : Go.transform.Find(v.RelativePath);
                        var r = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                        if (r != null && r.sharedMesh != null && v.Index >= 0 && v.Index < r.sharedMesh.blendShapeCount) list.Add(new Shape { R = r, Index = v.Index, Weight = v.Weight });
                    }
                if (list.Count == 0 && face != null && face.sharedMesh != null && meshName != null)
                {
                    // No clip: use a VRoid face shape with that name directly.
                    for (int k = 0; k < face.sharedMesh.blendShapeCount; k++)
                    {
                        var n = face.sharedMesh.GetBlendShapeName(k);
                        if (n.IndexOf("ALL_", StringComparison.OrdinalIgnoreCase) >= 0 && n.EndsWith(meshName, StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(new Shape { R = face, Index = k, Weight = 100f });
                            break;
                        }
                    }
                }
                return list;
            };
            expressions["Surprised"] = take(c => string.Equals(c.BlendShapeName, "Surprised", StringComparison.OrdinalIgnoreCase), "Surprised");
            expressions["Angry"] = take(c => c.Preset == BlendShapePreset.Angry, "Angry");
            expressions["Fun"] = take(c => c.Preset == BlendShapePreset.Fun, "Fun");
            expressions["Joy"] = take(c => c.Preset == BlendShapePreset.Joy, "Joy");
            expressions["Sorrow"] = take(c => c.Preset == BlendShapePreset.Sorrow, "Sorrow");

            // While she reacts, the game's other VRoid expression shapes are faded down so the two don't mix.
            faceSuppress = new List<int>();
            if (face != null && face.sharedMesh != null)
            {
                var mine = new HashSet<int>(expressions.Values.SelectMany(l => l).Where(x => x.R == face).Select(x => x.Index));
                for (int k = 0; k < face.sharedMesh.blendShapeCount; k++)
                {
                    var n = face.sharedMesh.GetBlendShapeName(k);
                    if (!mine.Contains(k) && (n.Contains("Fcl_ALL_") || n.Contains("Fcl_BRW_") || n.Contains("Fcl_EYE_") || n.Contains("Fcl_MTH_"))) faceSuppress.Add(k);
                }
            }
            TouchPlugin.Log.LogInfo("Touch reactions on " + Go.name + ": " + string.Join(", ", expressions.Select(kv => kv.Key + " " + kv.Value.Count + " shapes").ToArray())
                + ", " + faceSuppress.Count + " other face shapes faded while reacting.");
        }

        static string Mood()
        {
            try
            {
                var v = FsmVariables.GlobalVariables.FindFsmString("CurrentMood");
                return v != null ? v.Value ?? "" : "";
            }
            catch { return ""; }
        }

        /// <summary>She was slapped: strength 0-1, dir = the hand's direction of travel (world), at = contact point.</summary>
        public void React(Zone z, float strength, Vector3 dir, Vector3 at, Settings s, bool faceOnly = false)
        {
            if (!s.Reactions.Value) return;
            if (expressions != null && FaceChanged()) { written.Clear(); expressions = null; }
            if (expressions == null) FindExpressions();
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : -z.Out;

            // Face: surprise first, then a mood-dependent look.
            string mood = Mood();
            bool angryMood = mood.IndexOf("Angry", StringComparison.OrdinalIgnoreCase) >= 0 || mood.IndexOf("Furious", StringComparison.OrdinalIgnoreCase) >= 0;
            bool happyMood = mood.IndexOf("Happy", StringComparison.OrdinalIgnoreCase) >= 0 || mood.IndexOf("Pleased", StringComparison.OrdinalIgnoreCase) >= 0
                || mood.IndexOf("Mischievous", StringComparison.OrdinalIgnoreCase) >= 0 || mood.IndexOf("Thirsty", StringComparison.OrdinalIgnoreCase) >= 0;
            string then;
            if (z.Kind == ZoneKind.Cheek || z.Kind == ZoneKind.Mouth || z.Kind == ZoneKind.Head || z.Kind == ZoneKind.Neck) then = strength > 0.35f || angryMood ? "Angry" : "Sorrow";
            else if (angryMood) then = "Angry";
            else if (happyMood) then = strength > 0.7f ? "Joy" : "Fun";
            else then = strength > 0.65f ? "Angry" : "Fun";
            reactFirst = strength > 0.2f ? "Surprised" : null;
            reactThen = then;
            reactPower = Mathf.Clamp01(s.Expression.Value) * Mathf.Lerp(0.55f, 1f, strength);
            reactLen = Mathf.Lerp(1.0f, 1.9f, strength);
            reactT = 0f;
            peakTorso = peakHead = peakFaceValue = 0f; peakFace = "-";
            if (faceOnly) return; // a look, no flinch or slap sound

            // Flinch: the body part tips away from the hit.
            float f = s.Flinch.Value * Mathf.Lerp(0.3f, 1f, strength);
            float omega = 2f * Mathf.PI * 2.6f;
            switch (z.Kind)
            {
                case ZoneKind.Cheek:
                case ZoneKind.Mouth:
                    headSpeed += (Vector3.Cross(headUp, dir) * 10f + Vector3.Cross(headFwd, dir) * 22f) * f * omega;
                    break;
                case ZoneKind.Head:
                    headSpeed += Vector3.Cross(headUp, dir) * 12f * f * omega;
                    break;
                case ZoneKind.Neck:
                    headSpeed += Vector3.Cross(headUp, dir) * 8f * f * omega;
                    break;
                case ZoneKind.Foot:
                    {
                        int fi = z.Left ? 0 : 1;
                        if (foot[fi] != null && lowerLeg[fi] != null)
                        {
                            var leg = (foot[fi].position - lowerLeg[fi].position).normalized;
                            footSpeed[fi] += Vector3.Cross(leg, Vector3.ProjectOnPlane(dir, leg).normalized) * 16f * f * (2f * Mathf.PI * 2.2f);
                        }
                        break;
                    }
                case ZoneKind.Butt:
                case ZoneKind.Thigh:
                case ZoneKind.Hip:
                case ZoneKind.Crotch:
                case ZoneKind.Anus:
                    // Hips pushed forward: the back arches and the upper body goes the other way.
                    torsoSpeed -= Vector3.Cross(torsoUp, dir) * (z.Kind == ZoneKind.Butt ? 9f : 4f) * f * omega;
                    break;
                case ZoneKind.Chest:
                case ZoneKind.Belly:
                    torsoSpeed += Vector3.Cross(torsoUp, dir) * 10f * f * omega;
                    break;
                case ZoneKind.Hand:
                    break;
            }

            PlaySlap(at, strength, s);
        }

        void PlaySlap(Vector3 at, float strength, Settings s)
        {
            float vol = Mathf.Clamp01(s.Volume.Value);
            if (vol <= 0f) return;
            if (slapClip == null) slapClip = MakeSlapClip();
            if (audio == null)
            {
                var g = new GameObject("Touch slap sound");
                g.transform.SetParent(Go.transform, false);
                audio = g.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;
                audio.minDistance = 0.4f;
                audio.maxDistance = 10f;
                audio.rolloffMode = AudioRolloffMode.Logarithmic;
                audio.dopplerLevel = 0f;
            }
            audio.transform.position = at;
            audio.pitch = UnityEngine.Random.Range(0.9f, 1.1f) * Mathf.Lerp(1.08f, 0.95f, strength);
            audio.PlayOneShot(slapClip, vol * Mathf.Lerp(0.35f, 1f, strength));
        }

        /// <summary>A short slap: a sharp noise burst over a soft low thump.</summary>
        static AudioClip MakeSlapClip()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.22f);
            var data = new float[n];
            var rng = new System.Random(1234);
            float lp = 0f, hpPrev = 0f, hpOut = 0f, peak = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.55f;                    // soften the very top end
                hpOut = 0.97f * (hpOut + lp - hpPrev); hpPrev = lp; // remove rumble
                float crack = hpOut * Mathf.Exp(-t / 0.016f) * (t < 0.0015f ? t / 0.0015f : 1f);
                float thump = Mathf.Sin(2f * Mathf.PI * 150f * t) * Mathf.Exp(-t / 0.03f) * 0.45f;
                float tail = hpOut * Mathf.Exp(-t / 0.06f) * 0.12f;
                data[i] = crack + thump + tail;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            if (peak > 0f) for (int i = 0; i < n; i++) data[i] *= 0.9f / peak;
            var clip = AudioClip.Create("Touch slap", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Apply the running reactions on top of the final pose. Runs after every LateUpdate.</summary>
        public void ApplyReactions(float dt, Settings s)
        {
            if (Go == null || !Go.activeInHierarchy || dt <= 0f) return;
            dt = Mathf.Min(dt, 0.05f);

            // Flinch springs.
            float omega = 2f * Mathf.PI * 2.6f, zeta = 0.45f;
            Spring(ref torsoAngle, ref torsoSpeed, omega, zeta, dt, 14f);
            Spring(ref headAngle, ref headSpeed, omega, zeta, dt, 22f);
            if (torsoAngle.sqrMagnitude > 1e-4f)
            {
                Rotate(spine, torsoAngle * 0.45f);
                Rotate(chest != spine ? chest : null, torsoAngle * 0.55f);
            }
            if (headAngle.sqrMagnitude > 1e-4f)
            {
                Rotate(neck, headAngle * 0.35f);
                Rotate(head, headAngle * 0.65f);
            }

            ApplyFeelings(dt, s);

            if (reactT >= 0f)
            {
                peakTorso = Mathf.Max(peakTorso, torsoAngle.magnitude);
                peakHead = Mathf.Max(peakHead, headAngle.magnitude);
            }

            // Face.
            if (reactT >= 0f && expressions != null)
            {
                reactT += dt;
                const float surpriseEnd = 0.35f, cross = 0.25f, release = 0.6f;
                float total = reactLen + release;
                if (reactT >= total)
                {
                    reactT = -1f;
                    RestoreFace();
                    if (reactionLogs < 3)
                    {
                        reactionLogs++;
                        TouchPlugin.Log.LogInfo(string.Format("Reaction on {0}: {1} -> {2}, peak face {3}, peak flinch torso {4:F1} deg, head {5:F1} deg.",
                            Go.name, reactFirst ?? "-", reactThen, peakFace, peakTorso, peakHead));
                    }
                    return;
                }
                float env = Mathf.Clamp01(reactT / 0.06f) * (reactT > reactLen ? 1f - (reactT - reactLen) / release : 1f);
                float firstW = reactFirst == null ? 0f : 1f - Mathf.Clamp01((reactT - surpriseEnd) / cross);
                float thenW = reactFirst == null ? 1f : Mathf.Clamp01((reactT - surpriseEnd) / cross);
                float p = env * reactPower;

                if (face != null && faceSuppress != null)
                    foreach (var k in faceSuppress) Write(face, k, b => b * (1f - 0.85f * p));
                var targets = new Dictionary<KeyValuePair<SkinnedMeshRenderer, int>, float>();
                Action<string, float> add = (name, weight) =>
                {
                    List<Shape> list;
                    if (name == null || !expressions.TryGetValue(name, out list)) return;
                    foreach (var sh in list)
                    {
                        var key = new KeyValuePair<SkinnedMeshRenderer, int>(sh.R, sh.Index);
                        float cur; targets.TryGetValue(key, out cur);
                        targets[key] = cur + sh.Weight * Mathf.Max(0f, weight);
                    }
                };
                add(reactFirst, firstW);
                add(reactThen, thenW);
                foreach (var kv in targets)
                {
                    if (!HasShape(kv.Key.Key, kv.Key.Value)) continue;
                    float target = kv.Value;
                    float v = Write(kv.Key.Key, kv.Key.Value, b => Mathf.Lerp(b, target, p));
                    if (v > 1f && v >= peakFaceValue) { peakFaceValue = v; peakFace = kv.Key.Key.sharedMesh.GetBlendShapeName(kv.Key.Value) + "=" + v.ToString("F0"); }
                }
            }
        }

        // The game may or may not set a face shape every frame. Remember what it had before we changed it, and
        // blend from that, so our own writes never pile up and the face goes back to the game's value afterwards.
        class Written { public float Base, Value; }
        readonly Dictionary<KeyValuePair<SkinnedMeshRenderer, int>, Written> written = new Dictionary<KeyValuePair<SkinnedMeshRenderer, int>, Written>();
        float peakTorso, peakHead, peakFaceValue;
        string peakFace = "-";
        static int reactionLogs;

        bool FaceChanged()
        {
            var ft = Go != null ? Go.transform.Find("Face") : null;
            var r = ft != null ? ft.GetComponent<SkinnedMeshRenderer>() : null;
            return r != face || (r != null && r.sharedMesh != faceMesh);
        }

        static bool HasShape(SkinnedMeshRenderer r, int index)
        {
            return r != null && r.sharedMesh != null && index >= 0 && index < r.sharedMesh.blendShapeCount;
        }

        float Write(SkinnedMeshRenderer r, int index, Func<float, float> f)
        {
            if (!HasShape(r, index)) return 0f;
            var key = new KeyValuePair<SkinnedMeshRenderer, int>(r, index);
            float cur = r.GetBlendShapeWeight(index);
            Written w;
            bool ours = written.TryGetValue(key, out w) && Mathf.Abs(cur - w.Value) < 0.01f;
            float b = ours ? w.Base : cur;
            float v = Mathf.Clamp(f(b), 0f, 100f);
            if (Mathf.Abs(v - cur) > 1e-4f) r.SetBlendShapeWeight(index, v);
            if (w == null) written[key] = w = new Written();
            w.Base = b; w.Value = v;
            return v;
        }

        void RestoreFace()
        {
            foreach (var kv in written)
            {
                var r = kv.Key.Key;
                if (!HasShape(r, kv.Key.Value)) continue;
                if (Mathf.Abs(r.GetBlendShapeWeight(kv.Key.Value) - kv.Value.Value) < 0.01f) r.SetBlendShapeWeight(kv.Key.Value, kv.Value.Base);
            }
            written.Clear();
        }

        static void Spring(ref Vector3 x, ref Vector3 v, float omega, float zeta, float dt, float max)
        {
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt * 240f), 1, 12);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                v += (-omega * omega * x - 2f * zeta * omega * v) * h;
                x += v * h;
            }
            if (x.magnitude > max) x = x.normalized * max;
            if (x.sqrMagnitude < 1e-6f && v.sqrMagnitude < 1e-4f) { x = Vector3.zero; v = Vector3.zero; }
        }

        static void Rotate(Transform t, Vector3 angleVec)
        {
            if (t == null) return;
            float a = angleVec.magnitude;
            if (a < 1e-3f) return;
            t.rotation = Quaternion.AngleAxis(a, angleVec / a) * t.rotation;
        }

        public void Destroy()
        {
            try { EndGuide(); EndLook(); DestroyLips(); EndMouth(); } catch { }
            if (audio != null) UnityEngine.Object.Destroy(audio.gameObject);
        }
    }
}
