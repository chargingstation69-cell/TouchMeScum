// Feelings — how she feels about being touched (Phase 3a).
//
//   * Two meters per body, 0-1: Enjoy and Annoy. Holding her gently, resting a palm on her and patting her head
//     fill Enjoy; squeezing with the trigger, pulling hard, holding on for a long time and
//     slaps fill Annoy. Both drain on their own.
//   * How fast they fill follows her mood (the game's CurrentMood) and personality sliders
//     (GlobalFlags/Personalities/*: Wrathful, Strict, Kinky, Thirsty, Moody), and the Enjoyment/Patience settings.
//   * Between slap reactions her face shows the stronger meter (Fun/Joy or Angry), and she leans toward a hand
//     she enjoys or away from one that annoys her.
//   * In a session the meters reach the game: enjoyment raises her mood the game's own way (EVENT_PLEASED to
//     Root/PleasedManager, as its MoodBonus template does; ignored while she's Angry/Furious), annoyance sends
//     EVENT_SMALLANGER (resets her to Neutral, may turn her Angry) and a swat sends EVENT_ANGER to
//     Root/AngerManager, which rolls Angry or Furious from her Wrathful/Moody sliders.
//   * Annoyed past her limit while you hold her, she swats your hand away: her nearer arm reaches for your hand
//     (2-bone IK on top of the pose), you're made to let go, a hard buzz, an angry face, and she won't let you
//     grab her again for a few seconds. The camera is never moved.

using System;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Touch
{
    partial class Body
    {
        public float Enjoy, Annoy;
        float pleaseBank, nextPlease, nextAnger, noGrabUntil;
        bool annoyedSent, offTouchPrev;
        Vector3 leanAngle;
        float feelFace; string feelExpr; bool feelFaceOn;
        // Swat: her arm (0 left, 1 right) reaching for a hand.
        float swatT = -1f; int swatArm; Vector3 swatTarget; Hand swatHand;
        float lastLogEnjoy, lastLogAnnoy; static int feelLogs;
        // Her voice outside touch events (Phase 3+ A).
        float enjoySample, nextEnjoySample; bool annoyVoiced;
        readonly System.Collections.Generic.Dictionary<Hand, float> prevTrig = new System.Collections.Generic.Dictionary<Hand, float>();

        /// <summary>She just swatted a hand away and won't be grabbed for a moment.</summary>
        public bool GrabBlocked { get { return Time.unscaledTime < noGrabUntil; } }

        static float Personality(string name)
        {
            try
            {
                var v = FsmVariables.GlobalVariables.FindFsmFloat("GlobalFlags/Personalities/" + name);
                return v != null ? Mathf.Clamp01(v.Value / 100f) : 0f;
            }
            catch { return 0f; }
        }

        /// <summary>Rate multipliers from her mood and personality (and the settings).</summary>
        void Multipliers(Settings s, out float enjoyMul, out float annoyMul)
        {
            string m = Mood();
            Func<string, bool> has = w => m.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
            if (has("Furious")) { enjoyMul = 0.1f; annoyMul = 3f; }
            else if (has("Angry")) { enjoyMul = 0.3f; annoyMul = 2f; }
            else if (has("Mischievous") || has("Thirsty")) { enjoyMul = 1.6f; annoyMul = 0.5f; }
            else if (has("Pleased")) { enjoyMul = 1.5f; annoyMul = 0.6f; }
            else if (has("Happy")) { enjoyMul = 1.2f; annoyMul = 0.8f; }
            else if (has("Sad") || has("Unhappy")) { enjoyMul = 0.7f; annoyMul = 1.3f; }
            else { enjoyMul = 1f; annoyMul = 1f; }
            float moody = 0.8f + 0.5f * Personality("Moody");
            enjoyMul *= moody * (1f + 0.6f * Personality("Kinky") + 0.4f * Personality("Thirsty")) * Mathf.Max(0f, s.Enjoyment.Value);
            annoyMul *= moody * (0.6f + 0.8f * Personality("Wrathful")) * (1f + 0.4f * Personality("Strict")) / Mathf.Max(0.1f, s.Patience.Value);
        }

        /// <summary>Update the meters from what the hands are doing, and act on them. Call once per frame before ApplyReactions.</summary>
        public void Feel(float dt, Hand[] hands, Settings s)
        {
            if (!s.Feelings.Value || dt <= 0f) { Enjoy = Annoy = 0f; return; }
            dt = Mathf.Min(dt, 0.05f);
            float now = Time.unscaledTime;
            float e = 0f, a = 0f;
            Vector3 handSum = Vector3.zero; int handCount = 0;
            Hand holder = null;
            Zone offTouch = null;
            int offNeed = Permission.TouchMe;
            BeginParts();
            bool squeezed = false;
            foreach (var h in hands)
            {
                if (h == null || !h.Active) continue;
                if (h.GuidedBy != null) { if (h.GuidedBy == this) { e += 0.06f; handSum += h.DrawCenter; handCount++; } continue; } // holding hands
                var g = h.Held;
                if (g != null && g.B == this)
                {
                    holder = holder ?? h;
                    float he, ha;
                    if (g.Finger) { he = ha = 0f; FeelFinger(g, h, s, ref he, ref ha); }
                    else
                    {
                        // Rough = squeezing with the trigger, or pulling past half the stretch limit. A full grip is
                        // just holding (most people press the grip all the way). On her crotch the trigger rubs and
                        // on a foot it tickles: not rough.
                        float trig = g.Z.Kind == ZoneKind.Crotch || g.Z.Kind == ZoneKind.Foot ? 0f : h.Trigger;
                        float was; prevTrig.TryGetValue(h, out was); prevTrig[h] = trig;
                        if (trig > 0.6f && was <= 0.6f && Permission.Allows(Need(g.Z, h.Center, true))) squeezed = true;
                        float rough = Mathf.Clamp01(trig * 0.8f + Mathf.Max(0f, g.Stretch - 0.4f) / 0.6f * 0.6f);
                        he = 0.10f * (1f - rough);
                        ha = 0.025f + 0.30f * rough;
                    }
                    if (!g.Finger) ha += Mathf.Clamp((now - g.Start - 8f) * 0.01f, 0f, 0.08f); // holding on and on
                    if (!g.Finger) FeelHold(g, h, s, ref he, ref ha);
                    if (!Permission.Allows(Need(g.Z, h.Center, true))) { he *= 0.3f; ha = ha * 3f + 0.1f; } // she didn't say you could
                    e += he; a += ha;
                    handSum += h.Center; handCount++;
                    NoteTouching(h);
                }
                else if (g == null && h.Surface != null && Zones.Contains(h.Surface)
                         && (h.Velocity - h.Surface.Vel).magnitude < 0.5f)
                {
                    // A palm resting on her (or stroking slowly).
                    float d = Vector3.Distance(h.Center, h.Surface.Closest(h.Center)) - h.Surface.R;
                    if (d < h.Radius * 0.6f)
                    {
                        float he = h.Surface.Kind == ZoneKind.Head ? 0.09f : 0.05f, ha = 0f;
                        int need = Need(h.Surface, h.Center, false);
                        if (Permission.Allows(need)) FeelRest(h.Surface, h, (h.Velocity - h.Surface.Vel).magnitude, s, ref he, ref ha);
                        else { he *= 0.3f; ha += 0.12f; offTouch = h.Surface; offNeed = need; }
                        e += he; a += ha;
                        handSum += h.Center; handCount++;
                        NoteTouching(h);
                    }
                }
            }

            // A hand on her without permission: an offence when it starts.
            if (offTouch != null && !offTouchPrev && Permission.Offence((offNeed >= Permission.Intimate ? "touching her intimately (" : "touching her (") + offTouch.Name + ")", false)) Scold(s);
            offTouchPrev = offTouch != null;
            EndTouching();
            EndParts(dt, s, ref a);
            TouchEvents.Touching(handCount > 0, holder != null);

            float em, am;
            Multipliers(s, out em, out am);
            e *= em; a *= am;
            Enjoy = Mathf.Clamp01(Enjoy + (e - 0.035f - 0.05f * Annoy) * dt);
            Annoy = Mathf.Clamp01(Annoy + (a - 0.045f) * dt);

            // Lean toward a hand she enjoys, away from one that annoys her.
            var target = Vector3.zero;
            if (handCount > 0 && chest != null && s.Lean.Value > 0f)
            {
                var to = Vector3.ProjectOnPlane(handSum / handCount - chest.position, torsoUp);
                if (to.sqrMagnitude > 1e-6f) target = Vector3.Cross(torsoUp, to.normalized) * ((Enjoy * 4f - Annoy * 6f) * s.Lean.Value);
            }
            leanAngle = Vector3.Lerp(leanAngle, target, 1f - Mathf.Exp(-dt / 0.6f));

            // The game's mood.
            bool game = s.MoodEffects.Value && GameMood.InSession;
            if (e > 0f) pleaseBank += e * dt;
            if (game && pleaseBank >= 1f && now >= nextPlease)
            {
                pleaseBank = 0f; nextPlease = now + 30f;
                GameMood.Please(0.5f);
                TouchPlugin.Log.LogInfo(string.Format("Feelings on {0}: she enjoyed that (enjoy {1:F2}): mood up.", Go.name, Enjoy));
            }
            if (Annoy < 0.3f) annoyedSent = false;
            if (game && !annoyedSent && Annoy >= 0.6f && now >= nextAnger)
            {
                annoyedSent = true; nextAnger = now + 30f;
                GameMood.Anger("EVENT_SMALLANGER");
                TouchPlugin.Log.LogInfo(string.Format("Feelings on {0}: she's getting annoyed (annoy {1:F2}): small anger.", Go.name, Annoy));
            }

            FeelVoice(s, now, handCount, squeezed, offTouch != null);
            PaybackStep(dt, s, handCount > 0, offTouch != null);

            // Past her limit: swat the hand away.
            if (holder != null && Annoy >= 1f && s.SlapAway.Value && swatT < 0f) { if (Guiding) LetGoNow(); Swat(holder, s, game); }

            if (feelLogs < 40 && (Mathf.Abs(Enjoy - lastLogEnjoy) > 0.25f || Mathf.Abs(Annoy - lastLogAnnoy) > 0.25f))
            {
                feelLogs++;
                lastLogEnjoy = Enjoy; lastLogAnnoy = Annoy;
                TouchPlugin.Log.LogInfo(string.Format("Feelings on {0}: enjoy {1:F2}, annoy {2:F2} (mood '{3}', rates x{4:F2} / x{5:F2}).", Go.name, Enjoy, Annoy, Mood(), em, am));
            }
        }

        /// <summary>Her voice outside touch events: mmm while she enjoys it more and more, a gasp at a squeeze, uhh when annoyed.</summary>
        void FeelVoice(Settings s, float now, int handCount, bool squeezed, bool offTouch)
        {
            if (TouchEvents.Active) return; // the event's own ASMR answers your hands
            if (squeezed) Voice(s, new[] { "ASMRGasp" }, 0.8f, true);
            if (Annoy < 0.3f) annoyVoiced = false;
            if (Annoy >= 0.5f && !annoyVoiced) { annoyVoiced = true; Voice(s, new[] { "Uhhh" }, 1f, true); }
            if (now < nextEnjoySample) return;
            bool rising = Enjoy > enjoySample + 0.02f;
            enjoySample = Enjoy; nextEnjoySample = now + 1.5f;
            if (handCount > 0 && rising && Enjoy > 0.3f && Annoy < 0.3f && !offTouch) Voice(s, new[] { "ASMRMmmm", "Hmmmmm", "ASMRMmmm" }, 0.35f);
            else if (handCount > 0 && Annoy > 0.6f) Voice(s, new[] { "Uhhh" }, 0.2f);
        }

        /// <summary>A slap landed: annoyance (or, in a playful mood, a little enjoyment from a light butt slap).</summary>
        public void OnSlap(Zone z, float strength, Settings s)
        {
            bool intimate = z.Kind == ZoneKind.Crotch || z.Kind == ZoneKind.Anus;
            bool offence = !Permission.Allows(intimate ? Permission.Intimate : Permission.TouchMe);
            TouchEvents.Slapped();
            Glance(z.Center, null, 1.0f, true);
            if (offence && Permission.Offence("slapping her " + z.Name, false)) Scold(s);
            if (!s.Feelings.Value) return;
            float em, am;
            Multipliers(s, out em, out am);
            string m = Mood();
            bool playful = m.IndexOf("Mischievous", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("Thirsty", StringComparison.OrdinalIgnoreCase) >= 0;
            float a = 0.10f + 0.32f * strength;
            if (z.Kind == ZoneKind.Cheek || z.Kind == ZoneKind.Mouth || z.Kind == ZoneKind.Head) a *= 1.8f;
            else if (z.Kind == ZoneKind.Neck) a *= 1.5f;
            else if (intimate) a *= 2f - 1.2f * Personality("Kinky");
            else if (z.Kind == ZoneKind.Foot) a *= 0.8f;
            else if (z.Kind == ZoneKind.Butt)
            {
                a *= 1f - 0.5f * Personality("Kinky");
                if (playful) { a *= 0.5f; if (strength < 0.7f) { Enjoy = Mathf.Clamp01(Enjoy + 0.15f * em); if (!offence && !TouchEvents.Active) Voice(s, new[] { "ASMRGiggle" }, 1f, true); } }
            }
            if (offence) { a *= 3f; Enjoy *= 0.5f; }
            Annoy = Mathf.Clamp01(Annoy + a * am);
        }

        /// <summary>A hand just took hold of her.</summary>
        public void OnGrab(Zone z, Settings s)
        {
            TouchEvents.Grabbed();
            int need = z.Kind == ZoneKind.Crotch || z.Kind == ZoneKind.Anus || z.Kind == ZoneKind.Mouth ? Permission.Intimate : Permission.HandsOn;
            if (Permission.Allows(need)) return;
            if (Permission.Offence(z.Kind == ZoneKind.Mouth ? "putting a finger in her mouth" : (need >= Permission.Intimate ? "touching her intimately (" : "grabbing her (") + z.Name + ")", true)) Scold(s);
            if (s.Feelings.Value) Annoy = Mathf.Clamp01(Annoy + 0.25f);
        }

        void Swat(Hand h, Settings s, bool game)
        {
            float now = Time.unscaledTime;
            GrabLogic.Release(h, h.Held, s, true);
            h.Buzz(0.9f * s.Haptics.Value, 0.15f);
            noGrabUntil = now + 3f;
            Annoy = 0.6f;
            Scold(s);
            if (game) GameMood.Anger("EVENT_ANGER");

            // Her nearer arm, if your hand is within reach of it.
            int arm = -1; float best = float.MaxValue;
            for (int i = 0; i < 2; i++)
            {
                if (upperArm[i] == null || lowerArm[i] == null || handBone[i] == null) continue;
                float reach = (Vector3.Distance(upperArm[i].position, lowerArm[i].position) + Vector3.Distance(lowerArm[i].position, handBone[i].position)) * 1.3f;
                float d = Vector3.Distance(upperArm[i].position, h.Center);
                if (d < reach && d < best) { best = d; arm = i; }
            }
            if (arm >= 0) { swatT = 0f; swatArm = arm; swatHand = h; swatTarget = h.Center; }
            // She pulls away too.
            if (chest != null)
            {
                var away = Vector3.ProjectOnPlane(chest.position - h.Center, torsoUp);
                if (away.sqrMagnitude > 1e-6f) torsoSpeed += Vector3.Cross(torsoUp, away.normalized) * 8f * (2f * Mathf.PI * 2.6f) * Mathf.Max(0.3f, s.Flinch.Value);
            }
            PlaySlap(h.Center, 0.55f, s);
            TouchPlugin.Log.LogInfo(string.Format("Feelings on {0}: she swatted your hand away ({1}){2}; no grabbing for 3 s.", Go.name,
                arm < 0 ? "out of reach of her arms" : (arm == 0 ? "left arm" : "right arm"), game ? ", anger" : ""));
        }

        /// <summary>A plain angry look (no surprise first).</summary>
        void Scold(Settings s)
        {
            if (!s.Reactions.Value) return;
            if (expressions == null) FindExpressions();
            reactFirst = null; reactThen = "Angry";
            reactPower = Mathf.Clamp01(s.Expression.Value);
            reactLen = 1.8f; reactT = 0f;
            peakTorso = peakHead = peakFaceValue = 0f; peakFace = "-";
        }

        /// <summary>Lean, swat and the feelings face, on top of the pose. Called from ApplyReactions.</summary>
        void ApplyFeelings(float dt, Settings s)
        {
            ApplyParts(dt, s);
            if (leanAngle.sqrMagnitude > 1e-4f)
            {
                Rotate(spine, leanAngle * 0.5f);
                Rotate(chest != spine ? chest : null, leanAngle * 0.5f);
            }

            if (swatT >= 0f)
            {
                swatT += dt;
                const float reachT = 0.16f, holdT = 0.14f, backT = 0.45f;
                if (swatT < reachT && swatHand != null && swatHand.Active) swatTarget = swatHand.Center;
                float w = swatT < reachT ? Smooth01(swatT / reachT) : swatT < reachT + holdT ? 1f : 1f - Smooth01((swatT - reachT - holdT) / backT);
                if (swatT >= reachT + holdT + backT) { swatT = -1f; swatHand = null; }
                else
                {
                    var a = upperArm[swatArm]; var b = lowerArm[swatArm]; var c = handBone[swatArm];
                    if (a != null && b != null && c != null)
                    {
                        var through = swatTarget + (swatTarget - a.position).normalized * 0.04f; // follow through the hand
                        TwoBone(a, b, c, through, b.position - torsoUp * 0.15f, w);
                    }
                }
            }

            ApplyGuide(dt, s);
            ApplyLook(dt, s);

            // Face: the stronger meter, between slap reactions.
            if (!s.Reactions.Value || reactT >= 0f) return;
            string expr = null; float weight = 0f;
            if (Annoy > 0.15f && Annoy >= Enjoy * 0.8f) { expr = "Angry"; weight = Annoy; }
            else if (Enjoy > 0.1f) { expr = Enjoy > 0.7f ? "Joy" : "Fun"; weight = Enjoy; }
            float targetFace = expr != null ? Mathf.Clamp01(weight) : 0f;
            if (expr != null) feelExpr = expr;
            feelFace = Mathf.MoveTowards(feelFace, targetFace, dt / 0.4f);
            if (feelFace <= 0.01f || feelExpr == null)
            {
                if (feelFaceOn) { RestoreFace(); feelFaceOn = false; }
                return;
            }
            if (expressions == null) FindExpressions();
            float p = feelFace * 0.85f * Mathf.Clamp01(s.Expression.Value);
            if (face != null && faceSuppress != null)
                foreach (var k in faceSuppress) Write(face, k, v => v * (1f - 0.85f * p));
            System.Collections.Generic.List<Shape> list;
            if (expressions.TryGetValue(feelExpr, out list))
                foreach (var sh in list)
                {
                    if (sh.R == null) continue;
                    float target = sh.Weight;
                    Write(sh.R, sh.Index, v => Mathf.Lerp(v, target, p));
                }
            feelFaceOn = true;
        }

        static float Smooth01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>Two-bone IK: turn a (shoulder) and b (elbow) so c (hand) reaches target, elbow bending toward pole; w blends from the pose.</summary>
        static void TwoBone(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole, float w)
        {
            if (w <= 0f) return;
            var ap = a.position; var bp = b.position; var cp = c.position;
            float la = Vector3.Distance(ap, bp), lb = Vector3.Distance(bp, cp);
            if (la < 1e-4f || lb < 1e-4f) return;
            var toT = target - ap;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
            var dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : (cp - ap).normalized;
            var bendAxis = Vector3.Cross(dir, pole - ap);
            if (bendAxis.sqrMagnitude < 1e-8f) bendAxis = Vector3.Cross(dir, Vector3.up);
            bendAxis.Normalize();
            float angA = Mathf.Acos(Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f)) * Mathf.Rad2Deg;
            var elbow = ap + Quaternion.AngleAxis(angA, bendAxis) * dir * la;
            a.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(bp - ap, elbow - ap), w) * a.rotation;
            bp = b.position; cp = c.position;
            var reach = ap + dir * d;
            b.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(cp - bp, reach - bp), w) * b.rotation;
        }
    }

    /// <summary>The session's mood machinery (only exists in a session).</summary>
    static class GameMood
    {
        static PlayMakerFSM anger, pleased;
        static float nextFind;

        public static bool InSession
        {
            get
            {
                if (anger != null && pleased != null) return true;
                if (Time.unscaledTime < nextFind) return false;
                nextFind = Time.unscaledTime + 2f;
                var a = GameObject.Find("Root/AngerManager");
                var p = GameObject.Find("Root/PleasedManager");
                anger = a != null ? a.GetComponent<PlayMakerFSM>() : null;
                pleased = p != null ? p.GetComponent<PlayMakerFSM>() : null;
                return anger != null && pleased != null;
            }
        }

        /// <summary>Raise her mood like the game's MoodBonus (5-15 x Moody x multiplier; nothing while Angry/Furious).</summary>
        public static void Please(float multiplier)
        {
            if (!InSession) return;
            Fsm.EventData.FloatData = multiplier;
            pleased.SendEvent("EVENT_PLEASED");
        }

        /// <summary>EVENT_SMALLANGER, EVENT_ANGER or EVENT_LARGEANGER to the AngerManager.</summary>
        public static void Anger(string ev)
        {
            if (!InSession) return;
            anger.SendEvent(ev);
        }
    }
}
