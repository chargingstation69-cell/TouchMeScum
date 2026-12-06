// Body parts — the zones added after the first set (crotch, neck, hips, feet) and what touching each part does.
//
//   * Crotch: between her legs, in front. Needs Intimate. Rubbing it pleases her a lot (less over clothes), with
//     moans. Can be cupped (grab).
//   * Neck: a light touch tickles (giggle, she shrugs toward it). Holding it is off unless "Neck holding" is on.
//   * Hips: grab one or both and pull to sway her hips (the pelvis tips and shifts, her upper body stays).
//   * Feet: a slow hand massages (she likes it), a quick one tickles: she giggles and pulls the foot away;
//     tickling on and on gets annoying.
//   * Thighs (existing zone): can be grabbed; her inner thigh needs Hands-on and pleases her more the higher it is.
//   * Cheeks (existing zone): a palm resting on her cheek makes her look at you; both cheeks, fully.
//   * Hair (the Head zone): your hands push her hair physics (spring bone colliders on the hands); a grab takes a
//     handful and her head tilts after your pull (annoying unless she's kinky).
//
// Sounds (giggles, moans) are the game's own ASMR recordings, played at her head (TouchEvents.Voice).

using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using UnityEngine;
using VRM;

namespace Touch
{
    partial class Body
    {
        readonly Transform[] foot = new Transform[2], toes = new Transform[2];
        PlayMakerFSM clothes;
        float nextClothesFind;

        void FindPartBones()
        {
            Func<HumanBodyBones, Transform> b = h => anim.GetBoneTransform(h);
            foot[0] = b(HumanBodyBones.LeftFoot); foot[1] = b(HumanBodyBones.RightFoot);
            toes[0] = b(HumanBodyBones.LeftToes); toes[1] = b(HumanBodyBones.RightToes);
        }

        /// <summary>Is she dressed below (the game's ClothesManager on her Body)? False when unknown.</summary>
        bool Clothed()
        {
            if (clothes == null && Time.unscaledTime >= nextClothesFind)
            {
                nextClothesFind = Time.unscaledTime + 5f;
                var bt = Go.transform.Find("Body");
                if (bt != null) foreach (var f in bt.GetComponents<PlayMakerFSM>()) if (f.FsmName == "ClothesManager") { clothes = f; break; }
            }
            if (clothes == null) return false;
            var c = clothes.FsmVariables.GetFsmBool("Clothed");
            return c != null && c.Value;
        }

        /// <summary>Place a zone added in the second set. Called from Place.</summary>
        void PlacePart(Zone z, float s, Settings set)
        {
            int i = z.Left ? 0 : 1;
            Vector3 side = z.Left ? left : -left;
            switch (z.Kind)
            {
                case ZoneKind.Crotch:
                    {
                        var mid = (upperLeg[0].position + upperLeg[1].position) * 0.5f;
                        z.A = z.B = mid - torsoUp * (0.32f * s) + torsoFwd * (0.20f * s);
                        z.R = 0.20f * s;
                        z.Out = (torsoFwd * 0.75f - torsoUp * 0.65f).normalized;
                        break;
                    }
                case ZoneKind.Neck:
                    {
                        if (neck == null || head == null) { z.Valid = false; break; }
                        z.A = neck.position + chestFwd * (0.12f * s);
                        z.B = Vector3.Lerp(neck.position, head.position, 0.6f) + headFwd * (0.12f * s);
                        z.R = 0.20f * s;
                        z.Out = chestFwd;
                        break;
                    }
                case ZoneKind.Hip:
                    {
                        z.A = z.B = hips.position + side * (0.62f * s) - torsoUp * (0.02f * s);
                        z.R = 0.26f * s;
                        z.Out = side;
                        break;
                    }
                case ZoneKind.Foot:
                    {
                        if (foot[i] == null) { z.Valid = false; break; }
                        var a = foot[i].position;
                        var b = toes[i] != null ? toes[i].position : a + Vector3.ProjectOnPlane(torsoFwd, Vector3.up).normalized * (0.5f * s);
                        z.A = a; z.B = b + (b - a).normalized * (0.15f * s);
                        z.R = 0.22f * s;
                        var o = Vector3.Cross(b - a, side).normalized;
                        if (Vector3.Dot(o, Vector3.up) < 0f) o = -o;
                        z.Out = o;
                        break;
                    }
                case ZoneKind.Anus: PlaceAnus(z, s); break;
                case ZoneKind.Mouth: PlaceMouth(z, s); break;
                default: z.Valid = false; break;
            }
        }

        /// <summary>Is this a place on her inner thigh (and how high up, 0 knee .. 1 groin)? For the Thigh zone.</summary>
        float InnerThigh(Zone z, Vector3 p)
        {
            if (z.Kind != ZoneKind.Thigh) return 0f;
            var ab = z.B - z.A;
            float t = Mathf.Clamp01(Vector3.Dot(p - z.A, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            var axis = z.A + ab * t;
            var inward = z.Left ? -left : left; // toward the other leg
            var off = p - axis;
            if (Vector3.Dot(off.normalized, inward) < 0.35f) return 0f;
            return 1f - t; // A is the hip end
        }

        /// <summary>What a hand on a zone needs from her (TouchMe, HandsOn, Intimate).</summary>
        public int Need(Zone z, Vector3 handAt, bool holding)
        {
            if (z.Kind == ZoneKind.Crotch || z.Kind == ZoneKind.Anus) return Permission.Intimate;
            if (z.Kind == ZoneKind.Mouth) return holding ? Permission.Intimate : Permission.TouchMe; // a finger in her mouth; a palm on it is just a touch
            if (z.Kind == ZoneKind.Thigh && InnerThigh(z, handAt) > 0.4f) return Permission.HandsOn;
            return holding ? Permission.HandsOn : Permission.TouchMe;
        }

        // --- Feelings per part -------------------------------------------------------------------------------------

        float tickle, nextVoice, cupL, cupR, cupW;
        Vector3 hipPull, hipPullS, hairPull, hairPullS;
        readonly Vector3[] footAngle = new Vector3[2], footSpeed = new Vector3[2];
        readonly float[] lastFootFlinch = { -10f, -10f };
        bool neckTickledPrev;

        /// <summary>
        /// A palm resting on or moving over a zone (not holding): how much she enjoys (he) and minds (ha) it per
        /// second, and any reaction it sets off. speed = the hand's speed over her skin.
        /// </summary>
        void FeelRest(Zone z, Hand h, float speed, Settings s, ref float he, ref float ha)
        {
            float now = Time.unscaledTime;
            switch (z.Kind)
            {
                case ZoneKind.Head: // stroking her hair
                    if (speed > 0.05f) he += 0.03f;
                    break;
                case ZoneKind.Cheek:
                    he += 0.02f;
                    if (z.Left) cupL = 1f; else cupR = 1f;
                    break;
                case ZoneKind.Neck:
                    if (speed > 0.08f)
                    {
                        tickle += Time.unscaledDeltaTime;
                        he += 0.03f;
                        if (!neckTickledPrev) { Giggle(s, z, h); }
                        neckTickledPrev = true;
                    }
                    else { he += 0.02f; neckTickledPrev = false; }
                    break;
                case ZoneKind.Foot:
                    if (speed > 0.15f)
                    {
                        // Tickling.
                        tickle += Time.unscaledDeltaTime;
                        he += 0.03f;
                        int i = z.Left ? 0 : 1;
                        if (now - lastFootFlinch[i] > 1.2f)
                        {
                            lastFootFlinch[i] = now;
                            FootFlinch(i, h.Center, s);
                            Giggle(s, z, h);
                        }
                    }
                    else he += 0.04f; // a massage
                    break;
                case ZoneKind.Thigh:
                    {
                        float inner = InnerThigh(z, h.Center);
                        he += 0.03f * inner + (speed > 0.05f ? 0.02f : 0f) * (1f + inner);
                        if (inner > 0.6f) Voice(s, new[] { "Hmmmmm", "ASMRMmmm" }, 0.25f);
                        break;
                    }
                case ZoneKind.Hip:
                    he += 0.01f;
                    break;
                case ZoneKind.Crotch:
                    {
                        float rub = speed > 0.04f ? 1f : 0.4f;
                        he += (0.08f + 0.10f * rub) * (Clothed() ? 0.6f : 1f);
                        Voice(s, new[] { "MuffledMoan", "MuffledMoan", "ASMRMmmm", "Hmmmmm", "Uhhh" }, 0.35f + 0.4f * rub);
                        break;
                    }
                case ZoneKind.Anus:
                    {
                        // Rubbing her there: a surprise at first, pleasing if she's kinky.
                        float kinky = Personality("Kinky");
                        float rub = speed > 0.04f ? 1f : 0.4f;
                        he += (0.03f + 0.08f * kinky) * rub;
                        ha += 0.03f * (1f - kinky);
                        Voice(s, new[] { "Hmmmmm", "Uhhh", "ASMRGasp", "MuffledMoan" }, 0.3f + 0.3f * rub);
                        break;
                    }
            }
        }

        /// <summary>The same for a hand holding a zone (grabbed): on top of the general holding enjoyment/annoyance.</summary>
        void FeelHold(Grab g, Hand h, Settings s, ref float he, ref float ha)
        {
            switch (g.Z.Kind)
            {
                case ZoneKind.Head: // a handful of hair
                    {
                        float kinky = Personality("Kinky");
                        ha += 0.06f * (1f - kinky) + 0.10f * g.Stretch;
                        he += 0.05f * kinky;
                        hairPull = g.Pull;
                        break;
                    }
                case ZoneKind.Neck:
                    {
                        float kinky = Personality("Kinky");
                        he += 0.04f * kinky;
                        ha += 0.05f * (1f - kinky) + 0.12f * g.Stretch;
                        break;
                    }
                case ZoneKind.Hip:
                    he += 0.02f;
                    hipPull += g.Pull;
                    break;
                case ZoneKind.Butt: // her hips follow the hand a little
                    hipPull += g.Pull * 0.6f;
                    break;
                case ZoneKind.Foot:
                    FeelFoot(g, h, s, ref he, ref ha);
                    break;
                case ZoneKind.Thigh:
                    he += 0.04f * InnerThigh(g.Z, h.Center);
                    break;
                case ZoneKind.Crotch:
                    {
                        // Cupped; the trigger curls the middle finger in to rub her (through her clothes if she has them on).
                        float rub = Mathf.InverseLerp(0.2f, 1f, h.Trigger);
                        he += (0.10f + 0.12f * rub) * (Clothed() ? 0.6f : 1f);
                        Voice(s, new[] { "MuffledMoan", "ASMRMmmm", "Uhhh", "ASMRGasp" }, 0.5f + 0.4f * rub);
                        // Her hips press into your hand when she likes it (grinding a little), pull back when she doesn't.
                        float want = Mathf.Clamp(Enjoy - Annoy * 1.5f, -1f, 1f);
                        hipPull += torsoFwd * (0.010f * want) + (want > 0.3f ? torsoFwd * (0.006f * want * Mathf.Sin(Time.unscaledTime * 2.2f)) : Vector3.zero);
                        break;
                    }
            }
        }

        /// <summary>Once per Feel, before the hands: reset what the hands set this frame.</summary>
        void BeginParts()
        {
            cupL = cupR = 0f;
            hipPull = hairPull = Vector3.zero;
        }

        /// <summary>Once per Feel, after the hands.</summary>
        void EndParts(float dt, Settings s, ref float a)
        {
            // Tickling on and on gets annoying (less so when she's playful).
            string m = Mood();
            bool playful = m.IndexOf("Mischievous", StringComparison.OrdinalIgnoreCase) >= 0;
            if (tickle > 4f) a += (playful ? 0.03f : 0.08f);
            tickle = Mathf.Max(0f, tickle - dt * 0.5f);
            float cupTarget = Mathf.Clamp01((cupL + cupR) * 0.5f + (cupL > 0f || cupR > 0f ? 0.25f : 0f));
            cupW = Mathf.MoveTowards(cupW, cupTarget, dt / (cupTarget > cupW ? 0.5f : 0.8f));
            float k = 1f - Mathf.Exp(-dt / 0.15f);
            hipPullS = Vector3.Lerp(hipPullS, hipPull, k);
            hairPullS = Vector3.Lerp(hairPullS, hairPull, k);
            SmoothFeet(k);
        }

        void Giggle(Settings s, Zone z, Hand h)
        {
            Voice(s, new[] { "ASMRGiggle", "ASMRGiggle", "SMOTHERAUDIO/ASMRGiggle" }, 1f, true);
            Look("Joy", 1.2f, s);
            // A shrug toward the touch (neck) or a little jolt (feet).
            if (z.Kind == ZoneKind.Neck)
            {
                var to = Vector3.ProjectOnPlane(h.Center - (neck != null ? neck.position : head.position), headUp);
                if (to.sqrMagnitude > 1e-6f) headSpeed += Vector3.Cross(headUp, -to.normalized) * 6f * Mathf.Max(0.3f, s.Flinch.Value) * (2f * Mathf.PI * 2.6f);
            }
        }

        /// <summary>A sound from her (the game's ASMR clips) at her head, now and then: chance per call, gap 2.5-5 s.</summary>
        void Voice(Settings s, string[] kinds, float chance, bool now = false)
        {
            float t = Time.unscaledTime;
            if (t < nextVoice && !now) return;
            if (now && t < nextVoice - 3.5f) return; // even an instant one not on top of the last
            if (UnityEngine.Random.value > chance) { nextVoice = t + 0.8f; return; }
            if (TouchEvents.Voice(kinds, head != null ? head.position : Go.transform.position)) nextVoice = t + UnityEngine.Random.Range(2.5f, 5f);
        }

        /// <summary>A short look on her face (no surprise first).</summary>
        void Look(string expr, float len, Settings s)
        {
            if (!s.Reactions.Value || reactT >= 0f) return;
            if (expressions == null) FindExpressions();
            reactFirst = null; reactThen = expr;
            reactPower = Mathf.Clamp01(s.Expression.Value) * 0.9f;
            reactLen = len; reactT = 0f;
            peakTorso = peakHead = peakFaceValue = 0f; peakFace = "-";
        }

        void FootFlinch(int i, Vector3 handAt, Settings s)
        {
            if (foot[i] == null || lowerLeg[i] == null) return;
            var leg = (foot[i].position - lowerLeg[i].position).normalized;
            var away = Vector3.ProjectOnPlane(foot[i].position - handAt, leg);
            if (away.sqrMagnitude < 1e-6f) away = -torsoFwd;
            footSpeed[i] += Vector3.Cross(leg, away.normalized) * 14f * Mathf.Max(0.3f, s.Flinch.Value) * (2f * Mathf.PI * 2.2f);
        }

        // --- On top of the pose ------------------------------------------------------------------------------------

        /// <summary>Hip sway, hair pull, looking at you when her face is cupped, foot flinches. From ApplyFeelings.</summary>
        void ApplyParts(float dt, Settings s)
        {
            // Hips: the pelvis shifts and tips toward the pull, the upper body stays upright.
            if (hipPullS.sqrMagnitude > 1e-7f && hips != null)
            {
                var lat = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(hipPullS, torsoUp), 0.05f);
                hips.position += lat * 0.8f;
                float roll = Mathf.Clamp(Vector3.Dot(lat, left) * 220f, -10f, 10f);
                var tip = torsoFwd * -roll;
                Rotate(hips, tip);
                Rotate(spine != null && spine != hips ? spine : null, -tip * 0.9f);
            }
            ApplyMouthPull(dt);
            // Hair pulled: her head tilts after it.
            if (hairPullS.sqrMagnitude > 1e-7f && head != null)
            {
                var lat = Vector3.ProjectOnPlane(hairPullS, headUp);
                var tilt = Vector3.ClampMagnitude(Vector3.Cross(headUp, lat) * 300f, 15f);
                Rotate(neck, tilt * 0.4f);
                Rotate(head, tilt * 0.6f);
            }
            // Face cupped: she looks at you.
            var cam = Camera.main;
            if (cupW > 0.01f && head != null && cam != null)
            {
                var to = cam.transform.position - head.position;
                if (to.sqrMagnitude > 1e-4f)
                {
                    var q = Quaternion.FromToRotation(headFwd, to.normalized);
                    float ang; Vector3 axis;
                    q.ToAngleAxis(out ang, out axis);
                    if (ang > 180f) ang -= 360f;
                    ang = Mathf.Clamp(ang, -35f, 35f) * cupW * 0.85f;
                    if (Mathf.Abs(ang) > 0.1f && axis.sqrMagnitude > 0.5f)
                    {
                        Rotate(neck, axis.normalized * ang * 0.4f);
                        Rotate(head, axis.normalized * ang * 0.6f);
                    }
                }
            }
            ApplyFootPull();
            // Feet pulled away when tickled.
            for (int i = 0; i < 2; i++)
            {
                if (footAngle[i].sqrMagnitude < 1e-6f && footSpeed[i].sqrMagnitude < 1e-4f) continue;
                Spring(ref footAngle[i], ref footSpeed[i], 2f * Mathf.PI * 2.2f, 0.5f, dt, 25f);
                Rotate(lowerLeg[i], footAngle[i] * 0.7f);
                Rotate(foot[i], footAngle[i] * 0.3f);
            }
        }

        // --- Your hands push her hair -------------------------------------------------------------------------------

        static bool IsChest(string n) { n = n.ToLowerInvariant(); return n.Contains("bust") || n.Contains("breast") || n.Contains("boob"); }

        static GameObject[] handCols;
        static VRMSpringBoneColliderGroup[] handGroups;
        float nextHairCheck;
        int hairSprings;

        /// <summary>Spring bone colliders that follow the hands (one per hand), shared by every body.</summary>
        public static void MoveHandColliders(IList<Hand> hands, Settings s)
        {
            if (handCols == null)
            {
                handCols = new GameObject[hands.Count];
                handGroups = new VRMSpringBoneColliderGroup[hands.Count];
                for (int i = 0; i < hands.Count; i++)
                {
                    handCols[i] = new GameObject("Touch hand collider " + i);
                    UnityEngine.Object.DontDestroyOnLoad(handCols[i]);
                    handGroups[i] = handCols[i].AddComponent<VRMSpringBoneColliderGroup>();
                    handGroups[i].Colliders = new[] { new VRMSpringBoneColliderGroup.SphereCollider { Offset = Vector3.zero, Radius = 0.04f } };
                }
            }
            for (int i = 0; i < hands.Count && i < handCols.Length; i++)
            {
                var h = hands[i];
                bool on = h != null && h.Active && s.Enabled.Value && s.HairPush.Value;
                handCols[i].transform.position = on ? h.Center : new Vector3(0f, -10000f, 0f);
                handGroups[i].Colliders[0].Radius = on ? h.Radius * 1.1f : 0.001f;
            }
        }

        /// <summary>Let the hand colliders push her hair (every spring bone chain but the chest's). Checked every few seconds.</summary>
        void HairColliders(Settings s)
        {
            if (handGroups == null || Time.unscaledTime < nextHairCheck) return;
            nextHairCheck = Time.unscaledTime + 3f;
            int n = 0;
            foreach (var sp in Go.GetComponentsInChildren<VRMSpringBone>(true))
            {
                if (sp == null || sp.RootBones == null || sp.RootBones.Any(b => b != null && IsChest(b.name))) continue;
                var groups = sp.ColliderGroups ?? new VRMSpringBoneColliderGroup[0];
                if (groups.Contains(handGroups[0])) { n++; continue; }
                sp.ColliderGroups = groups.Concat(handGroups).ToArray();
                n++;
            }
            if (n != hairSprings)
            {
                hairSprings = n;
                TouchPlugin.Log.LogInfo("Touch: hands push " + n + " spring bone chains (hair etc.) on " + Go.name + ".");
            }
        }
    }
}
