// HandGuide — she looks at your hand, and she takes your hand and guides it (Phase 3+ A and C).
//
//   Glance (A): when a hand starts touching her (a resting palm, a grab, a slap) she looks at it for a moment: her
//   eyes through the game's own VRMLookAtHead (its Target is pointed at the spot, then handed back to the game),
//   and her head turns part of the way (at most 25 degrees, on top of the pose, eased in and out).
//
//   Hand guide (C), during touch events ("She takes your hand"):
//     1. Offer: now and then she holds a hand out to you, palm up, between you and her chest, and looks at it.
//        Your controllers give a soft buzz. She waits up to 8 s.
//     2. Take: put a hand on hers and press grip. Her hand closes over the back of yours.
//     3. Guide: she leads your (drawn) hand onto her breast, or her butt in the butt scene, on the same side as the
//        hand she offered, in about 1.6 s, with a light buzz all the way. Follow her with your real hand: if it
//        ends up more than 40 cm from where she's leading, or you let go of grip, she lets go.
//     4. She presses your hand there for a moment (she enjoys it), then lets go and your drawn hand goes back to
//        your controller. Then she can be touched as usual.
//   Her arm is moved with two-bone IK on top of the pose (like the swat), in the late step, so it comes after the
//   Animator. Grip on a hand she's holding goes to her, not to grabs or VSVRMod2.

using System;
using System.Collections.Generic;
using UnityEngine;
using VRM;

namespace Touch
{
    partial class Body
    {
        // --- Glance --------------------------------------------------------------------------------------------------

        float glanceT = -1f, glanceLen, glanceW, nextGlance;
        Vector3 glanceAt;
        Hand glanceHand;
        VRMLookAtHead lookAt;
        bool lookAtChecked;
        Transform eyeTarget, eyePrev;
        bool eyesOurs;
        readonly HashSet<Hand> touchingPrev = new HashSet<Hand>(), touchingNow = new HashSet<Hand>();

        /// <summary>She looks at this spot (following the hand, if given) for a moment.</summary>
        public void Glance(Vector3 at, Hand follow, float seconds, bool force = false)
        {
            var s = TouchPlugin.Current;
            if (s == null || !s.LookAtHand.Value) return;
            float now = Time.unscaledTime;
            if (!force && now < nextGlance) return;
            nextGlance = now + 3f;
            glanceAt = at; glanceHand = follow; glanceLen = seconds; glanceT = 0f;
        }

        /// <summary>From Feel: which hands touch her this frame; a hand that just started gets a glance.</summary>
        void NoteTouching(Hand h)
        {
            touchingNow.Add(h);
            if (!touchingPrev.Contains(h)) Glance(h.Center, h, 1.3f);
        }

        void EndTouching()
        {
            touchingPrev.Clear();
            foreach (var h in touchingNow) touchingPrev.Add(h);
            touchingNow.Clear();
        }

        /// <summary>Head turn and eyes toward the glance spot. From ApplyFeelings, after the pose and the other reactions.</summary>
        void ApplyLook(float dt, Settings s)
        {
            bool on = glanceT >= 0f && s.LookAtHand.Value;
            if (on)
            {
                glanceT += dt;
                if (glanceHand != null && glanceHand.Active) glanceAt = glanceHand.DrawCenter;
                if (glanceT >= glanceLen) { glanceT = -1f; glanceHand = null; on = false; }
            }
            // The guide keeps her eyes on what she's doing.
            Vector3 guideLook;
            if (GuideLook(out guideLook)) { on = true; glanceAt = guideLook; }
            glanceW = Mathf.MoveTowards(glanceW, on ? 1f : 0f, dt / (on ? 0.25f : 0.5f));
            Eyes(glanceW > 0.5f && on);
            if (glanceW <= 0.001f || head == null || cupW > 0.3f) return;
            var to = glanceAt - head.position;
            if (to.sqrMagnitude < 1e-4f) return;
            var q = Quaternion.FromToRotation(headFwd, to.normalized);
            float ang; Vector3 axis;
            q.ToAngleAxis(out ang, out axis);
            if (ang > 180f) ang -= 360f;
            ang = Mathf.Clamp(ang, -25f, 25f) * Smooth01(glanceW);
            if (Mathf.Abs(ang) < 0.1f || axis.sqrMagnitude < 0.5f) return;
            Rotate(neck, axis.normalized * ang * 0.4f);
            Rotate(head, axis.normalized * ang * 0.6f);
        }

        /// <summary>Point the game's eye target at the glance spot, or hand it back.</summary>
        void Eyes(bool look)
        {
            if (!lookAtChecked) { lookAtChecked = true; lookAt = Go != null ? Go.GetComponent<VRMLookAtHead>() : null; }
            if (lookAt == null) return;
            if (look)
            {
                if (eyeTarget == null)
                {
                    var g = new GameObject("TouchEyeTarget");
                    UnityEngine.Object.DontDestroyOnLoad(g);
                    eyeTarget = g.transform;
                }
                eyeTarget.position = glanceAt;
                if (!eyesOurs) { eyePrev = lookAt.Target; lookAt.Target = eyeTarget; eyesOurs = true; }
                else if (lookAt.Target != eyeTarget) { eyesOurs = false; eyePrev = null; } // the game set its own meanwhile: leave it
            }
            else if (eyesOurs)
            {
                if (lookAt.Target == eyeTarget) lookAt.Target = eyePrev;
                eyesOurs = false; eyePrev = null;
            }
        }

        void EndLook()
        {
            glanceT = -1f; glanceW = 0f;
            Eyes(false);
            if (eyeTarget != null) UnityEngine.Object.Destroy(eyeTarget.gameObject);
        }

        // --- Hand guide ----------------------------------------------------------------------------------------------

        enum GuideState { Idle, Offer, Meet, Lead, Press, LetGo }
        GuideState guide = GuideState.Idle;
        float guideT, guideW, nextOffer = -1f, eventSince = -1f;
        int guideArm;
        Hand guideHand;
        Zone guideZone;
        Vector3 guideFromLocal;               // where the hands met, in her hips' space
        Quaternion guideFromRotLocal;         // your hand's rotation then, in her hips' space
        Vector3 guidePos;                     // your drawn hand's palm center now (world)
        Quaternion guideRot;                  // and its rotation
        Vector3 offerPos;                     // her palm center while offering (world)
        float guideBuzz;
        string lastEvent;
        Transform[] indexProx, littleProx;

        /// <summary>She's holding a hand out (for the desktop test).</summary>
        public bool Offering { get { return guide == GuideState.Offer; } }
        /// <summary>She's busy with a hand (offering or guiding).</summary>
        public bool Guiding { get { return guide != GuideState.Idle; } }
        /// <summary>Her offered palm's center (world).</summary>
        public Vector3 OfferPos { get { return offerPos; } }
        /// <summary>Where she'll put your hand (world), or false.</summary>
        public bool GuideSpot(out Vector3 spot)
        {
            spot = Vector3.zero;
            var z = guideZone ?? PickZone(guideArm);
            if (z == null || !z.Valid) return false;
            spot = Spot(z, 0.04f);
            return true;
        }

        const float OfferWait = 8f, MeetTime = 0.35f, LeadTime = 1.6f, PressTime = 1.2f, LetGoTime = 0.6f;

        /// <summary>Once per frame, before the grabs: offer, take, lead, let go.</summary>
        public void GuideStep(Hand[] hands, Settings s, float dt)
        {
            float now = Time.unscaledTime;
            string ev = TouchEvents.ActiveName;
            if (ev != lastEvent) { lastEvent = ev; eventSince = now; nextOffer = now + (s.AutoContinue.Value ? 6f : UnityEngine.Random.Range(10f, 20f)); }
            bool can = s.Enabled.Value && s.TakesHand.Value && ev != null && Go != null && Go.activeInHierarchy && hips != null && chest != null;
            if (guide != GuideState.Idle) guideT += dt;

            switch (guide)
            {
                case GuideState.Idle:
                    if (!can || now < nextOffer || swatT >= 0f || Annoy > 0.4f) break;
                    bool busy = false;
                    foreach (var h in hands) if (h != null && h.Active && h.Held != null && h.Held.B == this && !s.AutoContinue.Value) busy = true;
                    if (busy) { nextOffer = now + 3f; break; }
                    BeginOffer(hands, s);
                    break;

                case GuideState.Offer:
                    if (!can) { LetGo("the scene ended"); break; }
                    offerPos = OfferPalm(guideArm);
                    if (guideT > OfferWait) { LetGo("no hand taken"); break; }
                    foreach (var h in hands)
                    {
                        if (h == null || !h.Active || h.Held != null || h.GuidedBy != null) continue;
                        bool pressed = h.Grip > GrabLogic.PressAt && !h.GripDown;
                        if (pressed && Vector3.Distance(h.Center, offerPos) < 0.11f * Scale + h.Radius) { Take(h, s); break; }
                    }
                    break;

                case GuideState.Meet:
                case GuideState.Lead:
                case GuideState.Press:
                    var gh = guideHand;
                    if (!can && guide != GuideState.Press) { LetGo("the scene ended"); break; }
                    if (gh == null || !gh.Active) { LetGo("your hand is gone"); break; }
                    if (gh.Grip < GrabLogic.LetGoAt && guide != GuideState.Press) { LetGo("you let go of her hand"); break; }
                    if (guideZone == null || !guideZone.Valid) { LetGo("the spot is gone"); break; }
                    Lead(gh, s, dt);
                    if (guide != GuideState.Press && Vector3.Distance(gh.Center, guidePos) > 0.4f) { LetGo("your hand pulled away"); break; }
                    if (guide == GuideState.Meet && guideT >= MeetTime) { guide = GuideState.Lead; guideT = 0f; }
                    else if (guide == GuideState.Lead && guideT >= LeadTime) Arrive(gh, s);
                    else if (guide == GuideState.Press && guideT >= PressTime) LetGo(null);
                    break;

                case GuideState.LetGo:
                    if (guideHand != null && guideHand.Active)
                    {
                        // Your drawn hand goes back to your controller.
                        float k = Smooth01(guideT / LetGoTime);
                        guidePos = Vector3.Lerp(guidePos, guideHand.Center, k);
                        guideRot = Quaternion.Slerp(guideRot, guideHand.Rotation, k);
                    }
                    if (guideT >= LetGoTime)
                    {
                        if (guideHand != null && guideHand.GuidedBy == this) guideHand.GuidedBy = null;
                        guideHand = null; guideZone = null;
                        guide = GuideState.Idle; guideT = 0f;
                    }
                    break;
            }
        }

        void BeginOffer(Hand[] hands, Settings s)
        {
            var cam = Camera.main;
            if (cam == null) return;
            // The arm on the side nearer to you.
            int arm = 1;
            if (upperArm[0] != null && upperArm[1] != null)
                arm = Vector3.Distance(upperArm[0].position, cam.transform.position) < Vector3.Distance(upperArm[1].position, cam.transform.position) ? 0 : 1;
            if (upperArm[arm] == null || lowerArm[arm] == null || handBone[arm] == null) { nextOffer = Time.unscaledTime + 30f; return; }
            if (PickZone(arm) == null) { nextOffer = Time.unscaledTime + 30f; return; }
            guideArm = arm; guide = GuideState.Offer; guideT = 0f;
            offerPos = OfferPalm(arm);
            foreach (var h in hands) if (h != null && h.Active) h.Buzz(0.15f * s.Haptics.Value, 0.06f);
            Voice(s, new[] { "Hmmmmm", "ASMRGiggle", "Hmmmmm" }, 1f, true);
            TouchPlugin.Log.LogInfo(string.Format("Hand guide on {0}: she holds out her {1} hand ({2}).", Go.name, arm == 0 ? "left" : "right", lastEvent));
        }

        void Take(Hand h, Settings s)
        {
            guideHand = h; h.GuidedBy = this;
            guideZone = PickZone(guideArm);
            guideFromLocal = hips.InverseTransformPoint(h.Center);
            guideFromRotLocal = Quaternion.Inverse(hips.rotation) * h.Rotation;
            guidePos = h.Center; guideRot = h.Rotation;
            guide = GuideState.Meet; guideT = 0f;
            h.Buzz(0.35f * s.Haptics.Value, 0.06f);
            TouchPlugin.Log.LogInfo(string.Format("Hand guide on {0}: she takes your {1} hand and leads it to her {2}.", Go.name, h.IsTest ? "test" : (h.Left ? "left" : "right"), guideZone != null ? guideZone.Name : "?"));
        }

        void Arrive(Hand h, Settings s)
        {
            guide = GuideState.Press; guideT = 0f;
            h.Buzz(0.4f * s.Haptics.Value, 0.08f);
            float em, am;
            Multipliers(s, out em, out am);
            if (s.Feelings.Value) Enjoy = Mathf.Clamp01(Enjoy + 0.2f * em);
            Voice(s, new[] { "ASMRMmmm", "MuffledMoan", "Hmmmmm" }, 1f, true);
            TouchPlugin.Log.LogInfo(string.Format("Hand guide on {0}: your hand is on her {1} ({2:F0} cm from your real hand).", Go.name, guideZone.Name, Vector3.Distance(h.Center, guidePos) * 100f));
        }

        void LetGo(string why)
        {
            if (why != null) TouchPlugin.Log.LogInfo("Hand guide on " + (Go != null ? Go.name : "?") + ": she lets go (" + why + ").");
            else TouchPlugin.Log.LogInfo(string.Format("Hand guide on {0}: done, she lets go of your hand (her wrist bent at most {1:F0} deg, arm swung at most {2:F0} deg, forearm rolled at most {3:F0} deg).", Go != null ? Go.name : "?", guideBend, guideSwing, guideTwist));
            guideBend = 0f; guideTwist = 0f; guideSwing = 0f;
            guide = GuideState.LetGo; guideT = 0f;
            nextOffer = Time.unscaledTime + (TouchPlugin.Current != null && TouchPlugin.Current.AutoContinue.Value ? 12f : UnityEngine.Random.Range(35f, 60f));
        }

        /// <summary>Where your drawn hand is this frame while she has it.</summary>
        void Lead(Hand h, Settings s, float dt)
        {
            var from = hips.TransformPoint(guideFromLocal);
            var fromRot = hips.rotation * guideFromRotLocal;
            var spot = Spot(guideZone, guide == GuideState.Press ? -0.006f : 0f);
            var endRot = h.PalmOnto(-guideZone.Out, torsoUp);
            float u = guide == GuideState.Meet ? 0f : guide == GuideState.Lead ? Smooth01(guideT / LeadTime) : 1f;
            // An arc out in front of her, so the hands don't pass through her.
            var arc = guideZone.Out * (Mathf.Sin(u * Mathf.PI) * 0.05f * Scale);
            guidePos = Vector3.Lerp(from, spot, u) + arc;
            guideRot = Quaternion.Slerp(fromRot, endRot, u);
            guideBuzz -= dt;
            if (guide == GuideState.Lead && guideBuzz <= 0f) { guideBuzz = 0.12f; h.Buzz(0.12f * s.Haptics.Value, 0.04f); }
        }

        /// <summary>A point on the zone's surface facing out, with the palm's thickness (inset &lt; 0 presses in).</summary>
        Vector3 Spot(Zone z, float extra)
        {
            float palm = 0.02f * Scale;
            return z.Center + z.Out * (z.R + palm + extra);
        }

        /// <summary>Her breast on the offering arm's side; her butt in the butt scene.</summary>
        Zone PickZone(int arm)
        {
            bool leftSide = arm == 0;
            ZoneKind kind = lastEvent == "TouchButt" ? ZoneKind.Butt : ZoneKind.Chest;
            Zone best = null;
            foreach (var z in Zones) if (z.Kind == kind && z.Left == leftSide && z.Valid) { best = z; break; }
            if (best == null) foreach (var z in Zones) if (z.Kind == ZoneKind.Chest && z.Valid) { best = z; break; }
            return best;
        }

        /// <summary>Her offered palm: in front of her chest toward you, a little to the arm's side and below, within reach.</summary>
        Vector3 OfferPalm(int arm)
        {
            var cam = Camera.main;
            var toCam = cam != null ? Vector3.ProjectOnPlane(cam.transform.position - chest.position, torsoUp) : torsoFwd;
            toCam = toCam.sqrMagnitude > 1e-4f ? toCam.normalized : torsoFwd;
            var side = arm == 0 ? chestLeft : -chestLeft;
            var p = chest.position + (toCam * 0.30f + side * 0.10f - torsoUp * 0.14f) * Scale;
            var sh = upperArm[arm].position;
            float reach = (Vector3.Distance(sh, lowerArm[arm].position) + Vector3.Distance(lowerArm[arm].position, handBone[arm].position)) * 0.9f + 0.04f * Scale;
            var d = p - sh;
            if (d.magnitude > reach) p = sh + d.normalized * reach;
            return p;
        }

        bool GuideLook(out Vector3 at)
        {
            at = Vector3.zero;
            switch (guide)
            {
                case GuideState.Offer: at = offerPos; return true;
                case GuideState.Meet: case GuideState.Lead: case GuideState.Press: at = guidePos; return true;
                default: return false;
            }
        }

        /// <summary>Her arm: reaching out (offer), or her hand on the back of yours (guiding). From ApplyFeelings.</summary>
        float guideBend, guideTwist, guideSwing;

        void ApplyGuide(float dt, Settings s)
        {
            bool on = guide == GuideState.Offer || guide == GuideState.Meet || guide == GuideState.Lead || guide == GuideState.Press;
            guideW = Mathf.MoveTowards(guideW, on ? 1f : 0f, dt / (on ? 0.6f : 0.45f));
            if (guideW <= 0.001f || swatT >= 0f) return;
            int i = guideArm;
            var a = upperArm[i]; var b = lowerArm[i]; var c = handBone[i];
            if (a == null || b == null || c == null) return;
            float w = Smooth01(guideW);
            var side = i == 0 ? chestLeft : -chestLeft;

            Vector3 palm, wantFingers, wantNormal;
            if (guide == GuideState.Offer || guideHand == null)
            {
                // Palm up, fingers toward you.
                palm = offerPos;
                var cam = Camera.main;
                wantFingers = cam != null ? Vector3.ProjectOnPlane(cam.transform.position - palm, torsoUp) : torsoFwd;
                if (wantFingers.sqrMagnitude < 1e-4f) wantFingers = torsoFwd;
                wantFingers.Normalize();
                wantNormal = torsoUp;
            }
            else
            {
                // On the back of your hand, her palm facing the same way as yours.
                var yourPalm = guideRot * new Vector3(guideHand.Left ? 1f : -1f, 0f, 0f);
                palm = guidePos - yourPalm * (0.03f * guideHand.Size);
                wantFingers = guideRot * Vector3.forward;
                wantNormal = yourPalm;
            }
            // Her fingers carry on from her own forearm, laid flat in the palm's plane, so her wrist stays nearly
            // straight however your hand is turned (forcing them along yours bent her hand back over the wrist).
            // First pass: from her shoulder toward the palm; second pass: along the forearm the first pass gave.
            float handLen = 0.045f * Scale;
            var pole = b.position - torsoUp * 0.15f + side * 0.1f;
            var reachDir = Vector3.ProjectOnPlane(palm - a.position, wantNormal);
            if (reachDir.sqrMagnitude > 1e-4f * Scale * Scale) wantFingers = reachDir.normalized;
            TwoBone(a, b, c, palm - wantFingers * handLen, pole, w);
            var fore = c.position - b.position;
            if (fore.sqrMagnitude > 1e-8f)
            {
                fore.Normalize();
                // A palm facing along the forearm would need the wrist bent past 90 deg: tilt the palm so the wrist
                // bends at most 40 deg (her palm then isn't quite flat on yours).
                float th = Vector3.Angle(fore, wantNormal);
                var u = Vector3.ProjectOnPlane(wantNormal, fore);
                if (u.sqrMagnitude > 1e-6f && Mathf.Abs(th - 90f) > 40f)
                {
                    u.Normalize();
                    float t2 = Mathf.Clamp(th, 50f, 130f) * Mathf.Deg2Rad;
                    wantNormal = fore * Mathf.Cos(t2) + u * Mathf.Sin(t2);
                }
                var along = Vector3.ProjectOnPlane(fore, wantNormal);
                if (along.sqrMagnitude > 1e-6f)
                {
                    wantFingers = along.normalized;
                    TwoBone(a, b, c, palm - wantFingers * handLen, pole, w);
                }
            }

            // Turn her hand onto the wanted frame. Turning the palm over is shared out so no joint's skin wraps:
            //   - first her whole arm swings about the shoulder-wrist line (the elbow moves; the shoulder takes it),
            //     up to 45 deg;
            //   - then her forearm bone rolls, at most 25 deg (more pinches the elbow: the rig has no twist bones);
            //   - the wrist takes what's left.
            Vector3 f, n;
            if (!HandFrame(i, out f, out n)) return;
            var want = Quaternion.LookRotation(wantFingers, Vector3.ProjectOnPlane(wantNormal, wantFingers).sqrMagnitude > 1e-6f ? wantNormal : torsoUp);
            float tw = TwistAbout(want * Quaternion.Inverse(Quaternion.LookRotation(f, n)), c.position - b.position);
            var reach = c.position - a.position;
            var foreAxis = (c.position - b.position).normalized;
            if (reach.sqrMagnitude > 1e-8f)
            {
                float along = Vector3.Dot(reach.normalized, foreAxis);
                if (Mathf.Abs(along) > 0.3f)
                {
                    float swing = Mathf.Clamp(tw / along, -45f, 45f) * w;
                    var handRot = c.rotation;
                    a.rotation = Quaternion.AngleAxis(swing, reach.normalized) * a.rotation; // the wrist is on the axis: it stays put
                    c.rotation = Quaternion.AngleAxis(swing, reach.normalized) * handRot;      // the hand turns with the arm
                    if (guide != GuideState.Offer) guideSwing = Mathf.Max(guideSwing, Mathf.Abs(swing));
                }
            }
            if (HandFrame(i, out f, out n))
            {
                tw = TwistAbout(want * Quaternion.Inverse(Quaternion.LookRotation(f, n)), c.position - b.position);
                float roll = Mathf.Clamp(tw, -25f, 25f) * w;
                var axis = (c.position - b.position);
                if (axis.sqrMagnitude > 1e-8f && Mathf.Abs(roll) > 0.01f)
                {
                    var handRot = c.rotation;
                    b.rotation = Quaternion.AngleAxis(roll, axis.normalized) * b.rotation; // about the forearm's own line: the wrist stays put
                    c.rotation = handRot;
                    if (guide != GuideState.Offer) guideTwist = Mathf.Max(guideTwist, Mathf.Abs(roll));
                }
            }
            if (!HandFrame(i, out f, out n)) return;
            c.rotation = Quaternion.Slerp(Quaternion.identity, want * Quaternion.Inverse(Quaternion.LookRotation(f, n)), w) * c.rotation;
            OpenFingers(i, w);
            // How far her wrist bends (forearm to fingers), for the log.
            if (guide != GuideState.Offer && HandFrame(i, out f, out n)) guideBend = Mathf.Max(guideBend, Vector3.Angle(c.position - b.position, f));
            // Once per guide, mid-press: where her hand really ended up (the pictures' camera can't tell depth).
            if (guide == GuideState.Press && !pressLogged && guideT > 0.5f && guideZone != null)
            {
                pressLogged = true;
                var cam = Camera.main;
                TouchPlugin.Log.LogInfo(string.Format("Hand guide on {0}: mid-press her {1} hand is {2:F1} cm from her palm's target, {3:F1} cm from {4}'s middle, {5:F1} cm from her head; target {6:F1} cm from her shoulder; camera {7:F2} m from her chest.",
                    Go.name, i == 0 ? "left" : "right", Vector3.Distance(c.position, palm - wantFingers * handLen) * 100f, Vector3.Distance(c.position, guideZone.Center) * 100f, guideZone.Name,
                    head != null ? Vector3.Distance(c.position, head.position) * 100f : -1f, Vector3.Distance(palm, a.position) * 100f, cam != null && chest != null ? Vector3.Distance(cam.transform.position, chest.position) : -1f));
            }
            if (guide != GuideState.Press) pressLogged = false;
        }
        bool pressLogged;

        /// <summary>Signed angle (degrees) of the part of rotation q that turns about axis.</summary>
        static float TwistAbout(Quaternion q, Vector3 axis)
        {
            if (axis.sqrMagnitude < 1e-10f) return 0f;
            axis.Normalize();
            if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            float p = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            return 2f * Mathf.Atan2(p, q.w) * Mathf.Rad2Deg;
        }

        Transform[][][] fingerBones; // [arm][finger][proximal, intermediate, distal]

        /// <summary>
        /// Her fingers open, nearly straight with a soft curl, instead of the animation's curl (a fist on your hand).
        /// Each finger bone is turned so the next joint lies along the hand, bent a little toward the palm.
        /// </summary>
        void OpenFingers(int i, float w)
        {
            if (fingerBones == null)
            {
                fingerBones = new Transform[2][][];
                var names = new[] { "Index", "Middle", "Ring", "Little" };
                for (int arm = 0; arm < 2; arm++)
                {
                    fingerBones[arm] = new Transform[names.Length][];
                    for (int k = 0; k < names.Length; k++)
                    {
                        var chain = new Transform[3];
                        var parts = new[] { "Proximal", "Intermediate", "Distal" };
                        for (int j = 0; j < 3; j++)
                        {
                            HumanBodyBones hb;
                            if (Enum.TryParse((arm == 0 ? "Left" : "Right") + names[k] + parts[j], out hb)) chain[j] = anim.GetBoneTransform(hb);
                        }
                        fingerBones[arm][k] = chain;
                    }
                }
            }
            Vector3 f, n;
            if (!HandFrame(i, out f, out n)) return;
            float[] curl = { 0.12f, 0.22f }; // toward the palm, per joint (proximal, intermediate)
            foreach (var chain in fingerBones[i])
                for (int j = 0; j < 2; j++)
                {
                    Transform bone = chain[j], next = chain[j + 1];
                    if (bone == null || next == null) continue;
                    var have = next.position - bone.position;
                    var wantDir = (f + n * curl[j]).normalized;
                    if (have.sqrMagnitude < 1e-10f) continue;
                    bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(have, wantDir), w) * bone.rotation;
                }
        }

        /// <summary>Her hand's finger direction and palm normal (world), from the finger bones.</summary>
        bool HandFrame(int i, out Vector3 fingers, out Vector3 normal)
        {
            fingers = normal = Vector3.zero;
            if (indexProx == null)
            {
                indexProx = new[] { anim.GetBoneTransform(HumanBodyBones.LeftIndexProximal), anim.GetBoneTransform(HumanBodyBones.RightIndexProximal) };
                littleProx = new[] { anim.GetBoneTransform(HumanBodyBones.LeftLittleProximal), anim.GetBoneTransform(HumanBodyBones.RightLittleProximal) };
            }
            var c = handBone[i];
            if (c == null || middle[i] == null || indexProx[i] == null || littleProx[i] == null) return false;
            fingers = middle[i].position - c.position;
            var across = indexProx[i].position - littleProx[i].position;
            if (fingers.sqrMagnitude < 1e-8f || across.sqrMagnitude < 1e-8f) return false;
            fingers.Normalize();
            // Humanoid T-pose facing +Z: left fingers -X, right +X, index toward +Z; the palms face down.
            normal = Vector3.Cross(fingers, across).normalized * (i == 0 ? -1f : 1f);
            return normal.sqrMagnitude > 0.5f;
        }

        /// <summary>After GrabLogic.PlaceHand: a hand she's holding is drawn where she leads it.</summary>
        public static void PlaceGuided(Hand h)
        {
            var b = h.GuidedBy;
            if (b == null || !h.Active) return;
            h.SnapOn = true;
            h.SnapPos = b.guidePos;
            h.SnapRot = b.guideRot;
            h.Patch = null;
            h.Style = HandStyle.Free;
        }

        /// <summary>Drop the guide at once (she swats instead).</summary>
        void LetGoNow() { if (guide != GuideState.Idle && guide != GuideState.LetGo) LetGo("she swats instead"); }

        void EndGuide()
        {
            if (guideHand != null && guideHand.GuidedBy == this) guideHand.GuidedBy = null;
            guideHand = null; guide = GuideState.Idle; guideW = 0f;
        }
    }
}
