// Hands — the player's VR hands: where they are, how fast they move, a see-through "ghost hand" to show
// them, and controller vibration.
//
// Controller poses come from UnityEngine.XR.InputDevices and are in tracking space. VSVRMod2 builds its rig as
//   VRCameraParent -> VRCameraDolly -> VRCameraOffset (scaled by "VR Camera Scale") -> VRCamera (TrackedPoseDriver)
// so tracking space is VRCameraOffset: world pose = VRCameraOffset.TransformPoint(device pose). The scale
// carries through, so hands stay where the controllers are at any camera scale.
//
// Speed is measured from the hand's world position over the last few frames (not the controller's own
// velocity), so it already includes any rig movement and works the same for the desktop test hand.
//
// Hand frame (OpenXR grip pose as Unity reports it): +Z points forward out of the fist, +Y up out of the top
// (thumb side), the palm faces +X on the left hand and -X on the right.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.XR;

namespace Touch
{
    /// <summary>How the fingers are posed while the hand is on her.</summary>
    enum HandStyle
    {
        Free,     // from the controller's grip and trigger
        Wrap,     // holding: every finger closes until it meets her
        Cup,      // her crotch: fingers lightly curved along her, the trigger curls the middle finger in to rub
        Point,       // index finger in her (anus, mouth): the index from Hook, the rest in a loose fist, thumb along the side
        PointMiddle, // middle and ring fingers in her (pussy): both from Hook, the index bent along her lips, little finger tucked, thumb out
        Fist,     // a handful of hair: a closed fist
    }

    class Hand
    {
        public readonly string Name;
        public readonly bool Left;
        public readonly bool IsTest;
        readonly XRNode node;
        InputDevice device;

        /// <summary>Tracked and usable this frame.</summary>
        public bool Active;
        /// <summary>Middle of the palm, world space (the contact sphere's center).</summary>
        public Vector3 Center;
        /// <summary>Contact sphere radius, world space.</summary>
        public float Radius;
        /// <summary>World velocity of the palm (m/s), averaged over the last few frames.</summary>
        public Vector3 Velocity;
        public Quaternion Rotation = Quaternion.identity;
        /// <summary>Which way the palm faces (world).</summary>
        public Vector3 PalmNormal;
        /// <summary>Grip and trigger, 0-1 (analog).</summary>
        public float Grip, Trigger;
        /// <summary>Fingers curl no further than this (pinching cloth).</summary>
        public float CurlLimit = 1f;
        /// <summary>Holding something: all fingers close (around her, stopped by Surface).</summary>
        public bool Holding;
        /// <summary>What the fingers stop on when they curl (set every frame by TouchPlugin); the capsule is moved by SurfaceShift.</summary>
        public Zone Surface;
        public Vector3 SurfaceShift;
        /// <summary>Her real surface under the hand while holding (Skin.Patch): the fingers stop on it instead of Surface.</summary>
        public Skin.Patch Patch;
        public Vector3 PatchShift;
        public HandStyle Style;
        /// <summary>Holding a foot with the trigger pulled: the fingers wiggle (tickling).</summary>
        public bool Wiggle;

        // Snapping: while holding, the drawn hand sits on her skin (SnapPos/SnapRot) instead of at the controller.
        public bool SnapOn;
        public Vector3 SnapPos;
        public Quaternion SnapRot = Quaternion.identity;
        float snapW;
        /// <summary>How far the drawn hand is snapped onto her (0 at the controller .. 1 on her).</summary>
        public float SnapWeight { get { return snapW; } }
        /// <summary>Where the hand is drawn (its palm center), after snapping.</summary>
        public Vector3 DrawCenter { get { return root != null ? root.transform.position : Center; } }
        public Quaternion DrawRotation { get { return root != null ? root.transform.rotation : Rotation; } }
        /// <summary>The ghost hand's scale (1 = a 4 cm palm).</summary>
        public float Size { get { return size; } }
        /// <summary>Index fingertip with the finger straight, and the index's direction, in the hand frame at size 1.</summary>
        public Vector3 TipLocal = new Vector3(0f, 0.02f, 0.11f), TipDirLocal = Vector3.forward, MidTipLocal = new Vector3(0f, 0.005f, 0.118f), MidDirLocal = Vector3.forward;
        /// <summary>Fingertip (0 the index; 1 between the middle and ring tips) with the finger(s) straight, and the direction, in the hand frame at size 1.</summary>
        public Vector3 TipLocalOf(int digit) { return digit == 1 ? MidTipLocal : TipLocal; }
        public Vector3 DirLocalOf(int digit) { return digit == 1 ? MidDirLocal : TipDirLocal; }
        /// <summary>A finger in her: how far it curls ("come here", or hooking her mouth), 0-1; from the grip.</summary>
        public float Hook;
        /// <summary>How far Hook = 1 curls it: all the way in her mouth (a hook), less inside her (a "come here").</summary>
        public float HookMax = 1f;
        /// <summary>The index fingertip with the finger fully hooked, in the hand frame at size 1.</summary>
        public Vector3 HookTipLocal = new Vector3(0.03f, 0.02f, 0.06f);
        /// <summary>The index fingertip curled as far as c (0 straight .. 1 fully hooked), hand frame at size 1 (between the two measured ends).</summary>
        public Vector3 CurledTipLocal(float c) { return Vector3.Lerp(TipLocal, HookTipLocal, Mathf.Clamp01(c)); }
        /// <summary>After Pose: finger pads (index, middle, ring, little, thumb, palm), world; direction into what they touch; touching or not.</summary>
        public readonly Vector3[] Pads = new Vector3[6];
        public readonly Vector3[] PadInto = new Vector3[6];
        public readonly bool[] PadTouch = new bool[6];

        // Grab state (driven by TouchPlugin).
        public Grab Held;
        public bool GripDown, TriggerDown;
        public bool AtHole; // the fingertip is where the trigger would put a finger in her (for the haptic tick)
        /// <summary>She is holding this hand (HandGuide): grip goes to her, and the drawn hand goes where she leads it.</summary>
        public Body GuidedBy;
        /// <summary>This hand's grip/trigger are being used to hold her: VSVRMod2 must not see them.</summary>
        public bool OwnsInput;
        public float NextRumble;
        /// <summary>Time of this hand's last slap: the follow-through doesn't count as another one.</summary>
        public float LastSlap = -10f;
        /// <summary>Render layer of the ghost hand (the menu character is drawn by a camera that only sees her layer).</summary>
        public int Layer;
        int builtLayer = -1;

        const int HistLen = 6;
        readonly Vector3[] hist = new Vector3[HistLen];
        readonly float[] histT = new float[HistLen];
        int histCount, histHead;

        GameObject root;   // at the palm center, turned to the hand frame, scaled with the hand size (1 unit = 1 m at size 1)
        Material mat;
        bool loggedFirst;

        // Desktop test motion: palm positions and grip over time.
        public struct Key
        {
            public float T; public Vector3 Pos; public float Grip, Trigger;
            public Key(float t, Vector3 p, float g) { T = t; Pos = p; Grip = g; Trigger = 0f; }
            public Key(float t, Vector3 p, float g, float trigger) { T = t; Pos = p; Grip = g; Trigger = trigger; }
        }
        readonly List<Key> testKeys = new List<Key>();
        Quaternion testRot;
        float testT = -1f;

        public Hand(string name, bool left, XRNode node, bool isTest)
        {
            Name = name; Left = left; this.node = node; IsTest = isTest;
        }

        float PalmSide { get { return Left ? 1f : -1f; } }

        /// <summary>Read the controller and place the hand. rig = VSVRMod2's VRCameraOffset.</summary>
        public void UpdateXR(Transform rig, Settings s)
        {
            device = InputDevices.GetDeviceAtXRNode(node);
            Vector3 p; Quaternion q; bool tracked;
            if (rig == null || !device.isValid
                || !device.TryGetFeatureValue(CommonUsages.devicePosition, out p)
                || !device.TryGetFeatureValue(CommonUsages.deviceRotation, out q)
                || (device.TryGetFeatureValue(CommonUsages.isTracked, out tracked) && !tracked))
            {
                SetInactive();
                return;
            }
            float g, tr;
            Grip = device.TryGetFeatureValue(CommonUsages.grip, out g) ? g : 0f;
            Trigger = device.TryGetFeatureValue(CommonUsages.trigger, out tr) ? tr : 0f;
            float scale = Mathf.Abs(rig.lossyScale.x);
            Place(rig.TransformPoint(p), rig.rotation * q, scale, s);
            if (!loggedFirst)
            {
                loggedFirst = true;
                TouchPlugin.Log.LogInfo(string.Format("{0} hand tracked: {1} via {2} (scale {3:F2}), palm at {4}.", Left ? "Left" : "Right", device.name, TouchPlugin.PathOf(rig), scale, Center.ToString("F2")));
            }
        }

        /// <summary>Start a scripted swing (desktop testing): the hand moves from one point to another in a straight line.</summary>
        public void StartTest(Vector3 from, Vector3 to, Quaternion rot, float duration)
        {
            duration = Mathf.Max(0.02f, duration);
            StartTest(new List<Key> { new Key(0f, from, 0f), new Key(duration, to, 0f), new Key(duration + 0.5f, to, 0f) }, rot);
        }

        /// <summary>
        /// Start a scripted path (desktop testing): palm positions and grip at given times, straight lines between.
        /// With a reference the path moves with it (given in world space now, kept in its space).
        /// </summary>
        public void StartTest(List<Key> keys, Quaternion rot, Transform reference = null)
        {
            testKeys.Clear();
            testRef = reference;
            foreach (var k in keys) testKeys.Add(reference != null ? new Key(k.T, reference.InverseTransformPoint(k.Pos), k.Grip, k.Trigger) : k);
            testRot = reference != null ? Quaternion.Inverse(reference.rotation) * rot : rot;
            testT = 0f;
            ClearHistory();
        }

        Transform testRef;

        public bool TestRunning { get { return testT >= 0f; } }

        public void UpdateTest(Settings s, float dt)
        {
            if (testT < 0f || testKeys.Count == 0) { Grip = 0f; SetInactive(); return; }
            int i = 0;
            while (i < testKeys.Count - 2 && testKeys[i + 1].T <= testT) i++;
            var a = testKeys[i];
            var b = testKeys[Mathf.Min(i + 1, testKeys.Count - 1)];
            float k = b.T > a.T ? Mathf.Clamp01((testT - a.T) / (b.T - a.T)) : 1f;
            Grip = Mathf.Lerp(a.Grip, b.Grip, k);
            Trigger = Mathf.Lerp(a.Trigger, b.Trigger, k);
            var pos = Vector3.Lerp(a.Pos, b.Pos, k);
            if (testRef != null) PlacePalm(testRef.TransformPoint(pos), testRef.rotation * testRot, 1f, s);
            else if ((object)testRef != null) { testT = -1f; SetInactive(); return; } // what it moved with is gone
            else PlacePalm(pos, testRot, 1f, s);
            testT += dt;
            if (testT > testKeys[testKeys.Count - 1].T) testT = -1f;
        }

        void Place(Vector3 origin, Quaternion gripRot, float scale, Settings s)
        {
            var rot = gripRot * Quaternion.Euler(s.HandTilt.Value, 0f, 0f);
            // Palm center: a little forward of the grip point, toward the palm.
            var palm = origin + rot * (new Vector3(PalmSide * 0.012f, 0f, 0.035f) * scale);
            PlacePalm(palm, rot, scale, s);
        }

        void PlacePalm(Vector3 palm, Quaternion rot, float scale, Settings s)
        {
            Active = true;
            Rotation = rot;
            Center = palm;
            Radius = Mathf.Max(0.005f, s.HandSize.Value) * scale;
            PalmNormal = rot * new Vector3(PalmSide, 0f, 0f);
            Track(palm);
            UpdateVisual(s, scale);
        }

        void Track(Vector3 pos)
        {
            float now = Time.unscaledTime;
            hist[histHead] = pos; histT[histHead] = now;
            histHead = (histHead + 1) % HistLen;
            if (histCount < HistLen) histCount++;

            // Velocity over roughly the last 30 ms (at least one frame back).
            Velocity = Vector3.zero;
            for (int i = 2; i <= histCount; i++)
            {
                int idx = (histHead - i + HistLen * 2) % HistLen;
                float age = now - histT[idx];
                if (age <= 0f) continue;
                Velocity = (pos - hist[idx]) / age;
                if (age >= 0.03f) break;
            }
            // A jump (recentered camera, scene change) isn't a hand movement.
            if (Velocity.sqrMagnitude > 15f * 15f) { ClearHistory(); hist[0] = pos; histT[0] = now; histHead = 1; histCount = 1; Velocity = Vector3.zero; }
        }

        void ClearHistory() { histCount = 0; histHead = 0; Velocity = Vector3.zero; }

        public void SetInactive()
        {
            if (Active) ClearHistory();
            Active = false;
            Velocity = Vector3.zero;
            if (root != null && root.activeSelf) root.SetActive(false);
        }

        /// <summary>A short controller vibration. amplitude 0-1, duration in seconds.</summary>
        public void Buzz(float amplitude, float duration)
        {
            if (IsTest || !device.isValid || amplitude <= 0f) return;
            HapticCapabilities caps;
            if (device.TryGetHapticCapabilities(out caps) && !caps.supportsImpulse) return;
            device.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), Mathf.Max(0.005f, duration));
        }

        public void Destroy()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            if (mat != null) UnityEngine.Object.Destroy(mat);
        }

        // --- Ghost hand -------------------------------------------------------------------------------------
        //
        // The rigged hand model TouchHands.glb (next to Touch.dll; "Free Pack - VR Hands (Rigged)" by PolyOne Studio,
        // CC-BY-4.0) when it loads, otherwise a hand made of capsules. Either way each finger is a chain of 3 joints
        // and a tip, posed here: index from the trigger, the other fingers from the grip, the thumb from both;
        // while holding her every finger closes until it meets her (Surface), so the hand wraps around her.

        static readonly string[] FingerNames = { "Index", "Middle", "Ring", "Pinky", "Thumb" };
        // Joint bends at a full curl (degrees) and the relaxed curl of an untouched hand.
        static readonly float[][] FullBend = { new[] { 70f, 95f, 65f }, new[] { 70f, 95f, 65f }, new[] { 70f, 95f, 65f }, new[] { 70f, 95f, 65f }, new[] { 30f, 25f, 45f } };
        static readonly float[] RestCurl = { 0.10f, 0.13f, 0.16f, 0.20f, 0.12f };
        const float FingerHalf = 0.0085f; // finger half-thickness at size 1 (m)

        Transform[][] joints;     // [finger][0..2]
        Transform[] tips;         // [finger]
        Quaternion[][] restRot;   // joints' rest local rotations
        Vector3[][] curlAxis;     // joints' local axes that bend the finger toward the palm
        readonly float[] curl = new float[5];
        float size = 1f;

        void UpdateVisual(Settings s, float scale)
        {
            if (root == null) Build();
            bool show = s.ShowHands.Value || IsTest;
            // Kept placed even when hidden: the finger pads still make the dents.
            if (root.activeSelf != show) root.SetActive(show);
            if (builtLayer != Layer) { builtLayer = Layer; foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer; }
            var c = mat.color; c.a = Mathf.Clamp01(s.HandOpacity.Value); mat.color = c;
            // Built around a 4 cm palm-half-thickness hand; scale with the hand size setting.
            size = scale * Mathf.Max(0.005f, s.HandSize.Value) / 0.04f;
            root.transform.localScale = Vector3.one * size;
            root.transform.rotation = Rotation;
            root.transform.position = Center;
        }

        /// <summary>Pose the fingers for this frame (after grabs are decided and Surface is set) and find the finger pads.</summary>
        public void Pose(float dt)
        {
            for (int i = 0; i < 6; i++) PadTouch[i] = false;
            if (!Active || root == null) return;
            // Snap onto her (eased in quickly, out a little slower), else where the controller is.
            snapW = Mathf.MoveTowards(snapW, SnapOn ? 1f : 0f, dt / (SnapOn ? 0.10f : 0.15f));
            float sw = snapW * snapW * (3f - 2f * snapW);
            if (sw > 0f) root.transform.SetPositionAndRotation(Vector3.Lerp(Center, SnapPos, sw), Quaternion.Slerp(Rotation, SnapRot, sw));
            else root.transform.SetPositionAndRotation(Center, Rotation);
            var palmN = root.transform.rotation * new Vector3(PalmSide, 0f, 0f);
            bool surface = Patch != null && Patch.Count > 0 || Surface != null && Surface.Valid;
            var style = Holding ? (Style == HandStyle.Free ? HandStyle.Wrap : Style) : HandStyle.Free;
            bool stopOnHer = style != HandStyle.Point && style != HandStyle.PointMiddle && style != HandStyle.Fist;
            int inHer = style == HandStyle.Point ? 0 : style == HandStyle.PointMiddle ? 1 : -1; // the finger in her (and the ring finger with the middle)
            float t = Time.unscaledTime;
            for (int f = 0; f < 5; f++)
            {
                float target;
                switch (style)
                {
                    case HandStyle.Wrap:
                        if (Wiggle) target = f == 4 ? 0.5f : 0.45f + 0.35f * Mathf.Sin(t * 15f + f * 1.4f);
                        else target = f == 4 ? 0.75f : 1f;
                        break;
                    case HandStyle.Cup:
                        // Fingers gently curved along her; the middle one curls in (and rubs) with the trigger.
                        if (f == 1) target = 0.25f + 0.55f * Trigger + (Trigger > 0.2f ? 0.12f * Mathf.Sin(t * 16f) * Trigger : 0f);
                        else target = f == 4 ? 0.15f : 0.28f;
                        break;
                    case HandStyle.Point:
                        // Index in her; the others in a loose fist, the thumb resting along the side.
                        target = f == 0 ? Hook * HookMax : f == 4 ? 0.3f : f == 1 ? 0.72f : f == 2 ? 0.78f : 0.84f;
                        break;
                    case HandStyle.PointMiddle:
                        // Middle and ring fingers in her; index and little finger tucked in, thumb out toward her front.
                        target = f == 1 || f == 2 ? Hook * HookMax : f == 4 ? 0.05f : f == 0 ? 0.75f : 0.85f;
                        break;
                    case HandStyle.Fist:
                        target = f == 4 ? 0.7f : 0.92f;
                        break;
                    default:
                        if (f == 0) target = Trigger;
                        else if (f == 4) target = Mathf.Max(Grip, Trigger) * 0.8f;
                        else target = Grip;
                        break;
                }
                bool fingerIn = f == inHer || (inHer == 1 && f == 2);
                target = fingerIn ? Mathf.Clamp01(target) : Mathf.Min(Mathf.Max(target, style == HandStyle.Free ? RestCurl[f] : 0f), CurlLimit);
                curl[f] = Mathf.MoveTowards(curl[f], target, dt / (Wiggle ? 0.03f : 0.07f));
                float cf = curl[f];
                if (fingerIn) SetHookCurl(f, cf, inHer == 1); else SetCurl(f, cf);
                if (surface && stopOnHer && Penetrates(f))
                {
                    PadTouch[f] = true;
                    SetCurl(f, 0f);
                    if (Penetrates(f)) SetCurl(f, Mathf.Min(cf, RestCurl[f] * 0.5f)); // the hand is already in her: stay flat
                    else
                    {
                        // Curl as far as it goes without passing into her.
                        float lo = 0f, hi = cf;
                        for (int it = 0; it < 7; it++)
                        {
                            float mid = (lo + hi) * 0.5f;
                            SetCurl(f, mid);
                            if (Penetrates(f)) hi = mid; else lo = mid;
                        }
                        SetCurl(f, lo);
                    }
                }
                var seg = tips[f].position - joints[f][2].position;
                var side = PalmSideOf(f, 2, seg);
                Pads[f] = joints[f][2].position + seg * 0.6f + side * (FingerHalf * size);
                PadInto[f] = surface ? Into(Pads[f], side) : side;
            }
            Pads[5] = root.transform.position + palmN * (0.012f * size);
            PadInto[5] = surface ? Into(Pads[5], palmN) : palmN;
            PadTouch[5] = surface && Holding;
        }

        /// <summary>The finger in her curls mostly at its two outer joints: a "come here" curl, or a hook.</summary>
        /// <param name="together">Middle and ring: turned sideways at the knuckle so they lie against each other.</param>
        void SetHookCurl(int f, float c, bool together = false)
        {
            for (int k = 0; k < 3; k++)
            {
                var rest = restRot[f][k];
                if (k == 0 && together && togetherRot != null && (f == 1 || f == 2)) rest = rest * togetherRot[f];
                joints[f][k].localRotation = rest * Quaternion.AngleAxis(HookBend[k] * c, curlAxis[f][k]);
            }
        }

        Quaternion[] togetherRot; // per finger, local to its knuckle: the sideways turn that closes the middle-ring gap

        static readonly float[] HookBend = { 12f, 85f, 60f };

        void SetCurl(int f, float c)
        {
            for (int k = 0; k < 3; k++)
                joints[f][k].localRotation = restRot[f][k] * Quaternion.AngleAxis(FullBend[f][k] * c, curlAxis[f][k]);
        }

        /// <summary>The palm side of a finger segment, world (perpendicular to it, in the plane the finger bends in).</summary>
        Vector3 PalmSideOf(int f, int k, Vector3 seg)
        {
            var axis = joints[f][k].rotation * curlAxis[f][k];
            var side = Vector3.Cross(axis, seg);
            return side.sqrMagnitude > 1e-12f ? side.normalized : PalmNormal.normalized;
        }

        /// <summary>Would the palm side of finger f be inside her (deeper than a few mm)?</summary>
        bool Penetrates(int f)
        {
            float sink = 0.004f * size, half = FingerHalf * size;
            for (int k = 0; k < 3; k++)
            {
                var a = joints[f][k].position;
                var b = k < 2 ? joints[f][k + 1].position : tips[f].position;
                var p = b + PalmSideOf(f, k, b - a) * half;
                if (Patch != null && Patch.Count > 0) { if (Patch.Outside(p, PatchShift) < -sink) return true; continue; }
                var q = p - SurfaceShift;
                if (Vector3.Distance(q, Surface.Closest(q)) < Surface.R - sink) return true;
            }
            return false;
        }

        Vector3 Into(Vector3 p, Vector3 fallback)
        {
            if (Patch != null && Patch.Count > 0)
            {
                Vector3 at, n;
                return Patch.Nearest(p, PatchShift, out at, out n) ? -n : fallback;
            }
            if (Surface == null) return fallback;
            var q = p - SurfaceShift;
            var d = Surface.Closest(q) - q;
            return d.sqrMagnitude > 1e-10f ? d.normalized : fallback;
        }

        void Build()
        {
            root = new GameObject("Touch hand " + Name);
            UnityEngine.Object.DontDestroyOnLoad(root);
            if (!BuildModel()) BuildCapsules();

            // Rest pose and the bend axis of each finger: toward the palm, across the finger.
            var palm = new Vector3(PalmSide, 0f, 0f); // root is still at the origin with no turn or scale here
            restRot = new Quaternion[5][]; curlAxis = new Vector3[5][];
            for (int f = 0; f < 5; f++)
            {
                restRot[f] = new Quaternion[3]; curlAxis[f] = new Vector3[3];
                var d = (joints[f][1].position - joints[f][0].position).normalized;
                var axis = Vector3.Cross(d, palm);
                axis = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.up;
                for (int k = 0; k < 3; k++)
                {
                    restRot[f][k] = joints[f][k].localRotation;
                    curlAxis[f][k] = Quaternion.Inverse(joints[f][k].rotation) * axis;
                }
            }
            // Where the fingertips are with the fingers straight, for putting them in her: the index alone, and the
            // middle and ring together (between their tips, along their average direction).
            SetCurl(0, 0f); SetCurl(1, 0f); SetCurl(2, 0f);
            TipLocal = tips[0].position;
            TipDirLocal = (tips[0].position - joints[0][0].position).normalized;
            // The model spreads its fingers a little; in her, middle and ring lie side by side. Turn each about the
            // palm normal at its knuckle so the tips end a finger's thickness apart (touching).
            togetherRot = new Quaternion[5];
            for (int f = 0; f < 5; f++) togetherRot[f] = Quaternion.identity;
            {
                var m = (tips[1].position + tips[2].position) * 0.5f;
                var across = Vector3.ProjectOnPlane(tips[1].position - tips[2].position, palm);
                if (across.sqrMagnitude > 1e-10f)
                {
                    across.Normalize();
                    float halfGap = FingerHalf * 0.95f;
                    for (int f = 1; f <= 2; f++)
                    {
                        var b = joints[f][0].position;
                        var want = m + across * (f == 1 ? halfGap : -halfGap);
                        float ang = Vector3.SignedAngle(Vector3.ProjectOnPlane(tips[f].position - b, palm), Vector3.ProjectOnPlane(want - b, palm), palm);
                        var world = joints[f][0].rotation;
                        togetherRot[f] = Quaternion.Inverse(world) * Quaternion.AngleAxis(ang, palm) * world;
                    }
                }
                float before = Vector3.Distance(tips[1].position, tips[2].position);
                SetHookCurl(1, 0f, true); SetHookCurl(2, 0f, true);
                TouchPlugin.Log.LogInfo(string.Format("{0} hand: middle and ring tips {1:F1} cm apart, {2:F1} cm when together.",
                    Left ? "Left" : "Right", before * 100f, Vector3.Distance(tips[1].position, tips[2].position) * 100f));
            }
            MidTipLocal = (tips[1].position + tips[2].position) * 0.5f;
            MidDirLocal = ((tips[1].position - joints[1][0].position).normalized + (tips[2].position - joints[2][0].position).normalized).normalized;
            SetHookCurl(0, 1f);
            HookTipLocal = tips[0].position;
            SetCurl(0, RestCurl[0]); SetCurl(1, RestCurl[1]); SetCurl(2, RestCurl[2]);
        }

        /// <summary>The hand turned so its palm faces 'into' (world, unit) with the fingers along fwd (made flat to her).</summary>
        public Quaternion PalmOnto(Vector3 into, Vector3 fwd)
        {
            fwd = Vector3.ProjectOnPlane(fwd, into);
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.ProjectOnPlane(Rotation * Vector3.forward, into);
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.ProjectOnPlane(Vector3.up, into);
            fwd.Normalize();
            var x = into * PalmSide; // the palm faces +X * PalmSide
            return Quaternion.LookRotation(fwd, Vector3.Cross(fwd, x));
        }

        /// <summary>Build the ghost hand now (its fingertip offsets are measured then).</summary>
        public void EnsureBuilt() { if (root == null) Build(); }

        /// <summary>The controller's pointing fingertip (world): where the index (0) or middle (1) tip would be, straight, at the controller pose.</summary>
        public Vector3 PointTip(int digit)
        {
            return Center + Rotation * (TipLocalOf(digit) * size);
        }

        static GameObject template;
        static Texture templateTex;
        static bool templateTried;

        static GameObject Template()
        {
            if (templateTried) return template;
            templateTried = true;
            var path = Path.Combine(Path.GetDirectoryName(typeof(Hand).Assembly.Location), "TouchHands.glb");
            if (!File.Exists(path)) { TouchPlugin.Log.LogInfo("No " + path + ": using capsule hands."); return null; }
            try
            {
                var ctx = new UniGLTF.ImporterContext();
                ctx.ParseGlb(File.ReadAllBytes(path));
                ctx.Load();
                template = ctx.Root;
                template.SetActive(false);
                template.name = "Touch hand model";
                UnityEngine.Object.DontDestroyOnLoad(template);
                foreach (var a in template.GetComponentsInChildren<Animation>(true)) UnityEngine.Object.DestroyImmediate(a);
                foreach (var a in template.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(a);
                var smr = template.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var m = smr != null ? smr.sharedMaterial : null;
                templateTex = m != null ? m.mainTexture : null;
                TouchPlugin.Log.LogInfo(string.Format("Hand model {0} loaded: mesh {1} ({2} bones), texture {3}.", Path.GetFileName(path),
                    smr != null ? smr.name : "none", smr != null ? smr.bones.Length : 0, templateTex != null ? templateTex.width + "x" + templateTex.height : "none"));
            }
            catch (Exception e)
            {
                TouchPlugin.Log.LogWarning("Hand model " + path + " failed to load, using capsule hands: " + e.Message);
                if (template != null) UnityEngine.Object.Destroy(template);
                template = null;
            }
            return template;
        }

        bool BuildModel()
        {
            var t = Template();
            if (t == null) return false;
            var model = UnityEngine.Object.Instantiate(t);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            var all = model.GetComponentsInChildren<Transform>(true);
            string me = Left ? "J_Left_" : "J_Right_", other = Left ? "J_Right_0" : "J_Left_0";
            Func<string, Transform> find = n => all.FirstOrDefault(x => x.name.StartsWith(me + n, StringComparison.Ordinal));
            var hand = find("Hand_");
            var otherArm = all.FirstOrDefault(x => x.name.StartsWith(other, StringComparison.Ordinal));
            var smr = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            joints = new Transform[5][]; tips = new Transform[5];
            bool ok = hand != null && smr != null;
            for (int f = 0; f < 5 && ok; f++)
            {
                joints[f] = new Transform[3];
                for (int k = 0; k < 3; k++) { joints[f][k] = find("Hand" + FingerNames[f] + (k + 1)); ok &= joints[f][k] != null; }
                tips[f] = find("Hand" + FingerNames[f] + "4");
                ok &= tips[f] != null;
            }
            if (!ok)
            {
                TouchPlugin.Log.LogWarning("Hand model: " + me + "* bones not found, using capsule hands.");
                UnityEngine.Object.Destroy(model);
                return false;
            }
            model.SetActive(true);
            // The file has both hands in one mesh: fold the other one away.
            if (otherArm != null) otherArm.localScale = Vector3.zero;
            smr.enabled = true; // UniGLTF leaves imported renderers off until shown
            smr.updateWhenOffscreen = true;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.receiveShadows = false;

            // Fit it to the hand frame: wrist to middle knuckle 9.5 cm, fingers along +Z, thumb side +Y, palm center at the origin.
            float len = Vector3.Distance(hand.position, joints[1][0].position);
            if (len > 1e-6f) model.transform.localScale *= 0.095f / len;
            var fwd = (joints[1][0].position - hand.position).normalized;
            var up = Vector3.ProjectOnPlane(joints[0][0].position - joints[3][0].position, fwd).normalized;
            var turn = Quaternion.Inverse(Quaternion.LookRotation(fwd, up));
            model.transform.SetPositionAndRotation(turn * model.transform.position, turn * model.transform.rotation);
            var knuckles = (joints[0][0].position + joints[1][0].position + joints[2][0].position + joints[3][0].position) * 0.25f;
            var palmCenter = Vector3.Lerp(hand.position, knuckles, 0.55f);
            model.transform.position -= palmCenter;
            knuckles -= palmCenter;

            mat = MakeMaterial(templateTex);
            var mats = smr.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            smr.sharedMaterials = mats;
            // Check: the thumb's base should sit on the palm side of the knuckle line.
            float thumbSide = Vector3.Dot(joints[4][0].position - knuckles, new Vector3(PalmSide, 0f, 0f));
            TouchPlugin.Log.LogInfo(string.Format("Ghost hand {0}: model fitted (measured wrist-knuckle {4:F4} at scale {5}), now wrist-knuckle {6:F3} m, wrist at {7}, " +
                "thumb base {1:F3} m to the palm side{2}, mesh bounds {8}, shader {3}.", Name, thumbSide,
                thumbSide < 0f ? " (palm may face the wrong way!)" : "", mat.shader.name, len, model.transform.lossyScale.ToString("F4"),
                Vector3.Distance(hand.position, joints[1][0].position), hand.position.ToString("F3"), smr.bounds.size.ToString("F3")));
            return true;
        }

        static Material MakeMaterial(Texture tex)
        {
            Material m;
            var std = Shader.Find("Standard");
            if (std != null && std.isSupported)
            {
                // Standard in Fade mode, writing depth so the hand doesn't show through itself.
                m = new Material(std);
                m.SetFloat("_Mode", 2f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 1);
                m.DisableKeyword("_ALPHATEST_ON");
                m.EnableKeyword("_ALPHABLEND_ON");
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                m.SetFloat("_Glossiness", 0.25f);
                m.SetFloat("_Metallic", 0f);
                m.color = new Color(1f, 1f, 1f, 0.35f);
            }
            else
            {
                var sh = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Unlit/Color");
                m = new Material(sh) { color = new Color(1f, 0.92f, 0.88f, 0.35f) };
            }
            m.name = "Touch hand";
            if (tex != null) m.mainTexture = tex;
            m.renderQueue = 3100;
            return m;
        }

        // Fallback hand made of capsules: palm 8.5 cm wide, 10 cm long; same joints as the model.
        static readonly float[] FingerY = { 0.028f, 0.009f, -0.010f, -0.028f };
        static readonly float[] FingerLen = { 0.075f, 0.082f, 0.076f, 0.060f };

        void BuildCapsules()
        {
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
            mat = new Material(shader) { name = "Touch hand", color = new Color(1f, 0.86f, 0.80f, 0.35f) };
            mat.renderQueue = 3100;
            TouchPlugin.Log.LogInfo("Ghost hand " + Name + " (capsules) uses shader " + (shader != null ? shader.name : "none") + ".");
            // Origin = palm center; the wrist is 5 cm back.
            Part(PrimitiveType.Sphere, root.transform, Vector3.zero, Quaternion.identity, new Vector3(0.028f, 0.085f, 0.10f));
            joints = new Transform[5][]; tips = new Transform[5];
            for (int f = 0; f < 5; f++)
            {
                bool thumb = f == 4;
                var lens = thumb ? new[] { 0.030f, 0.028f, 0.024f } : new[] { FingerLen[f] * 0.45f, FingerLen[f] * 0.30f, FingerLen[f] * 0.25f };
                float w = thumb ? 0.022f : 0.019f;
                joints[f] = new Transform[3];
                var parent = root.transform;
                for (int k = 0; k < 3; k++)
                {
                    var j = new GameObject(FingerNames[f] + (k + 1)).transform;
                    j.SetParent(parent, false);
                    if (k == 0)
                    {
                        j.localPosition = thumb ? new Vector3(PalmSide * 0.006f, 0.035f, -0.025f) : new Vector3(0f, FingerY[f], 0.043f);
                        j.localRotation = thumb ? Quaternion.Euler(-50f, PalmSide * 20f, 0f) : Quaternion.Euler(-(FingerY[f] * 120f), 0f, 0f);
                    }
                    else j.localPosition = new Vector3(0f, 0f, lens[k - 1]);
                    // Capsules are 2 units tall along Y: turn them to lie along Z, overlapping at the joints.
                    Part(PrimitiveType.Capsule, j, new Vector3(0f, 0f, lens[k] * 0.5f), Quaternion.Euler(90f, 0f, 0f), new Vector3(w, (lens[k] + w) * 0.5f, w));
                    joints[f][k] = j;
                    parent = j;
                }
                var tip = new GameObject(FingerNames[f] + "Tip").transform;
                tip.SetParent(parent, false);
                tip.localPosition = new Vector3(0f, 0f, lens[2]);
                tips[f] = tip;
            }
        }

        void Part(PrimitiveType type, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var g = GameObject.CreatePrimitive(type);
            var col = g.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = rot;
            g.transform.localScale = scale;
            var r = g.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }
}
