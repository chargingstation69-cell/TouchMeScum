// Permission — what she lets you do in a session, asked for with Favor (Phase 3b).
//
//   * Three rows are added to the game's Request Favors -> Roleplay tab, as status requests: "Touch Me" (100 Favor:
//     caresses and slaps), "Hands-on" (300 Favor: grabbing and her inner thighs too) and "Intimate"
//     (500 Favor: between her legs too). They are ordinary status requests: the game keeps them in
//     SaveManager/RequestsManager's "Statuses" list, charges 100 Favor per entry and pays at Begin Session. The
//     dearer ones get their price from hidden filler entries kept next to them.
//   * When the session scene loads, Touch reads which one was bought and takes its entries back out of the list,
//     so the game's own request handling (ReactToRequests, which turns statuses into modifiers) never sees them.
//   * In the session, touching her beyond what you asked for is an offence: she minds it far more (annoyance x3),
//     the first grab makes her angry, and every few offences the next task is a punishment
//     (EventManagement.ForcedPunishment, as the game's debug Punish button sets it).
//   * Hands off: while the game's default punishment orders you to "keep your hands off" her (TouchEvents spots
//     it), she allows nothing at all, whatever was bought: any touch, slap or grab is an offence. Setting
//     "Hands off during punishment"; it applies with "Needs permission" off too.
//   * A fourth row, "Grope sesh" (200 Favor), is separate from the three: that session every task is one of the
//     touch events (TouchEvents), one after another.
//   * Outside a session (the menu character) there are no rules. With the "Needs permission" setting off there
//     are none in a session either, and the rows are hidden.

using System;
using System.Collections;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Touch
{
    static class Permission
    {
        public const int None = 0, TouchMe = 1, HandsOn = 2, Intimate = 3;
        const int Grope = 4; // not a permission level: its own row
        const string TouchName = "Touch Me", HandsName = "Hands-on", IntimateName = "Intimate";
        public const string GropeName = "Grope sesh";
        static readonly string[] Names = { null, TouchName, HandsName, IntimateName, GropeName };
        static readonly int[] Costs = { 0, 100, 300, 500, 200 };
        static string Filler(int level, int k) { return Names[level] + " +" + (100 * k); }
        static int FillerCount(int level) { return Costs[level] / 100 - 1; }
        // Rows are cloned from the Status category (whose rows work through the Statuses list) but shown in the
        // Roleplay tab: this version of the menu has no tab for the Status category.
        const string TemplatePath = "MainMenu/Camera Canvas/MenuManager/RequestsMenu/Categories/Status/Scroll View (1)/Viewport/Content/OutfitRequests";
        const string RowsPath = "MainMenu/Camera Canvas/MenuManager/RequestsMenu/Categories/Roleplay/Roleplay Requests";

        /// <summary>What she allows this session (everything when there are no rules).</summary>
        public static int Level = Intimate;
        /// <summary>A session with rules is running.</summary>
        public static bool Ruled;
        public static int Offences;
        /// <summary>Grope sesh was bought for this session: every task is a touch event.</summary>
        public static bool GropeSesh;
        static bool angered;
        static float lastOffence = -10f;

        static Settings S;
        static float nextCheck;
        static readonly GameObject[] rows = new GameObject[5];
        static readonly bool[] had = new bool[5];
        static bool explained;

        public static void Install(Settings s)
        {
            S = s;
            SceneManager.sceneLoaded += (scene, mode) => { if (scene.name == "SessionScene") BeginSession(); };
            SceneManager.sceneUnloaded += scene => { if (scene.name == "SessionScene") EndSession(); };
        }

        /// <summary>Does she allow this (TouchMe for caresses and slaps, HandsOn for grabs)?</summary>
        /// <summary>Seconds since the last offence.</summary>
        public static float SinceOffence { get { return Time.unscaledTime - lastOffence; } }

        public static bool Allows(int need) { return !NoTouching && (!Ruled || Math.Max(Level, granted) >= need); }

        /// <summary>Her punishment orders you to keep your hands off her: nothing is allowed while it lasts.</summary>
        public static bool NoTouching { get; private set; }
        static float noTouchSince;
        static int noTouchOffences;

        public static void SetNoTouching(bool on, string why)
        {
            if (on == NoTouching) return;
            NoTouching = on;
            float now = Time.unscaledTime;
            if (on) { noTouchSince = now; noTouchOffences = 0; TouchPlugin.Log.LogInfo("Touch permission: hands off (" + why + "): any touch is an offence until it's over."); }
            else TouchPlugin.Log.LogInfo(string.Format("Touch permission: hands off over ({0}, {1:F0} s, {2} offences).", why, now - noTouchSince, noTouchOffences));
        }

        static int granted;
        /// <summary>A touch event lets you do more than you asked for, while it lasts (None to end it).</summary>
        public static void Grant(int level) { granted = level; }

        public static string Name(int level) { return level >= TouchMe && level <= Intimate ? Names[level] : "nothing"; }

        // --- Menu ----------------------------------------------------------------------------------------------------

        /// <summary>Keep the request rows in the menu and the Hands-on price right. Cheap; call every frame.</summary>
        public static void Update()
        {
            if (S == null || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.25f;
            try { MenuStep(); TestStep(); }
            catch (Exception e) { TouchPlugin.Log.LogError("Touch permission menu: " + e); nextCheck = Time.unscaledTime + 10f; }
        }

        static void MenuStep()
        {
            bool rules = S.NeedPermission.Value, grope = S.TouchEvents.Value;
            if (rows[1] == null || rows[2] == null || rows[3] == null || rows[Grope] == null) AddRows();
            for (int l = 1; l <= 3; l++) if (rows[l] != null && rows[l].activeSelf != rules) rows[l].SetActive(rules);
            if (rows[Grope] != null && rows[Grope].activeSelf != grope) rows[Grope].SetActive(grope);
            if (Ruled || GropeSesh) return; // in a session the list is the game's

            var list = Statuses();
            if (list == null) return;
            var has = new bool[5];
            for (int l = 1; l <= Grope; l++) has[l] = list.Contains(Names[l]);
            bool changed = false;
            if (!rules && (has[1] || has[2] || has[3])) { Strip(list, 1, 3); changed = true; has[1] = has[2] = has[3] = false; }
            if (!grope && has[Grope]) { Strip(list, Grope, Grope); changed = true; has[Grope] = false; }
            // Only one: each includes the ones below it. The one just ticked wins.
            if ((has[1] ? 1 : 0) + (has[2] ? 1 : 0) + (has[3] ? 1 : 0) > 1)
            {
                int keep = 0;
                for (int l = 1; l <= 3; l++) if (has[l] && !had[l]) keep = l;
                if (keep == 0) for (int l = 3; l >= 1; l--) if (has[l]) { keep = l; break; }
                for (int l = 1; l <= 3; l++) if (has[l] && l != keep) { list.Remove(Names[l]); has[l] = false; }
                changed = true;
            }
            // Filler entries for the price.
            for (int l = 2; l <= Grope; l++)
                for (int k = 1; k <= FillerCount(l); k++)
                {
                    string f = Filler(l, k);
                    bool there = list.Contains(f);
                    if (has[l] && !there) { list.Add(f); changed = true; }
                    else if (!has[l] && there) { while (list.Contains(f)) list.Remove(f); changed = true; }
                }
            for (int l = 1; l <= Grope; l++) had[l] = has[l];
            if (changed) Recost();
        }

        /// <summary>Clone a status row of the Request Favors menu for Touch Me and Hands-on (before its FSMs start,
        /// so they read the new names: label = part 0, cost label = part 2, click sends "Status:" + part 0).</summary>
        static void AddRows()
        {
            var pre = GameObject.Find("Pre-Game");
            var rowsT = pre != null ? pre.transform.Find(RowsPath) : null;
            var templates = pre != null ? pre.transform.Find(TemplatePath) : null;
            if (rowsT == null || templates == null) return;
            AddExplanations();
            for (int l = 1; l <= Grope; l++) rows[l] = Row(rowsT, templates, Names[l], Costs[l]);
            TouchPlugin.Log.LogInfo("Touch: added '" + TouchName + "' (100), '" + HandsName + "' (300), '" + IntimateName + "' (500) and '" + GropeName + "' (200) to Request Favors -> Roleplay.");
        }

        static GameObject Row(Transform rows, Transform templates, string label, int cost)
        {
            string name = label + " / Status:" + label + " / " + cost;
            var have = rows.Find(name);
            if (have != null) return have.gameObject;
            Transform template = null;
            foreach (Transform c in templates) if (c.name.Contains("/ Status:")) { template = c; break; }
            if (template == null) return null;
            // Instantiate inactive so no FSM wakes up before the rename.
            bool was = template.gameObject.activeSelf;
            template.gameObject.SetActive(false);
            var row = UnityEngine.Object.Instantiate(template.gameObject, rows, false);
            template.gameObject.SetActive(was);
            row.name = name;
            row.transform.SetAsLastSibling();
            row.SetActive(true);
            return row;
        }

        /// <summary>Text for the rows' "?" buttons (ExplanationRepository rows keyed by the label).</summary>
        static void AddExplanations()
        {
            if (explained) return;
            var tools = GameObject.Find("SceneTools");
            var repo = tools != null ? tools.transform.Find("Repositories/ExplanationRepository") : null;
            if (repo == null) return;
            ArrayList tags = null, texts = null, odds = null;
            foreach (var p in repo.GetComponents<PlayMakerArrayListProxy>())
            {
                if (p.referenceName == "Tag") tags = p.arrayList;
                else if (p.referenceName == "Explanation") texts = p.arrayList;
                else if (p.referenceName == "StringOdds") odds = p.arrayList;
            }
            if (tags == null || texts == null || odds == null || tags.Count != texts.Count || tags.Count != odds.Count) return;
            Action<string, string> add = (tag, text) =>
            {
                if (tags.Contains(tag)) return;
                tags.Add(tag); texts.Add(text); odds.Add("100");
            };
            add(TouchName, "[SUCCUNAME] lets you touch her this session: caress her, stroke her hair, cup her face, tickle her and slap her. Grabbing her still needs Hands-on. Touching her without asking is an offence, and she punishes repeat offenders.");
            add(HandsName, "[SUCCUNAME] lets you get hands-on this session: grab and hold her breasts, butt, hips, thighs (inner thighs too), feet and hair, squeeze, as well as everything Touch Me allows. Between her legs still needs Intimate. Touching her without asking is an offence, and she punishes repeat offenders.");
            add(IntimateName, "[SUCCUNAME] lets you touch her intimately this session: between her legs too, as well as everything Hands-on allows. Touching her without asking is an offence, and she punishes repeat offenders.");
            add(GropeName, "A whole session of [SUCCUNAME] offering herself to your hands: every task is one of her touch rewards, one after another. She shows you her breasts, smothers you with them, bends over, bounces them in your hands, lets you grab her butt and squats over you, close to you and whispering in your ears.");
            explained = true;
        }

        static GameObject requests;
        static ArrayList Statuses()
        {
            if (requests == null) requests = GameObject.Find("SaveManager/RequestsManager");
            if (requests == null) return null;
            foreach (var p in requests.GetComponents<PlayMakerArrayListProxy>())
                if (p.referenceName == "Statuses") return p.arrayList;
            return null;
        }

        /// <summary>Was Grope sesh bought (read before the session takes the entries out)?</summary>
        public static bool GropeBought()
        {
            if (GropeSesh) return true;
            var list = Statuses();
            return list != null && list.Contains(GropeName);
        }

        static void Strip(ArrayList list, int from = 1, int to = Grope)
        {
            for (int l = from; l <= to; l++)
            {
                while (list.Contains(Names[l])) list.Remove(Names[l]);
                for (int k = 1; k <= FillerCount(l); k++) { var f = Filler(l, k); while (list.Contains(f)) list.Remove(f); }
            }
        }

        /// <summary>Have RequestsManager add up the cost again (EVENT_HairChange runs its cost chain with no toggle).</summary>
        static void Recost()
        {
            if (requests == null) return;
            foreach (var f in requests.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "FSM") { f.SendEvent("EVENT_HairChange"); return; }
        }

        // --- Session -------------------------------------------------------------------------------------------------

        static void BeginSession()
        {
            Offences = 0; angered = false; lastOffence = -100f; granted = None; NoTouching = false;
            Payback.Reset();
            var list = Statuses();
            int level = None;
            if (list != null)
            {
                if (list.Contains(IntimateName)) level = Intimate;
                else if (list.Contains(HandsName)) level = HandsOn;
                else if (list.Contains(TouchName)) level = TouchMe;
                GropeSesh = list.Contains(GropeName) && S.TouchEvents.Value;
                Strip(list); // the game's request handling never sees them
            }
            for (int l = 0; l < had.Length; l++) had[l] = false;
            Ruled = S.NeedPermission.Value;
            Level = Ruled ? level : Intimate;
            TouchPlugin.Log.LogInfo(Ruled ? "Touch permission this session: " + Name(level) + "." : "Touch permission: no rules this session (Needs permission is off).");
            if (GropeSesh) TouchPlugin.Log.LogInfo("Touch: Grope sesh this session: every task is a touch event.");
            if (S.PunishTest.Value && S.AutoContinue.Value) { testPunish = true; testForced = 0; TouchPlugin.Log.LogInfo("Touch: punishment test: every task will be the default punishment."); }
        }

        static void EndSession()
        {
            if (Ruled) TouchPlugin.Log.LogInfo("Touch permission: session over.");
            Ruled = false; Level = Intimate; Offences = 0; granted = None; GropeSesh = false; NoTouching = false; testPunish = false;
        }

        /// <summary>You touched her beyond what she allows. Returns true when it counted (at most one every 2 s).</summary>
        public static bool Offence(string what, bool grab)
        {
            float now = Time.unscaledTime;
            if (now - lastOffence < 2f) return false;
            lastOffence = now;
            Offences++;
            if (NoTouching) noTouchOffences++;
            bool game = S.MoodEffects.Value && GameMood.InSession;
            bool angerNow = grab && !angered && game;
            if (angerNow) { angered = true; GameMood.Anger("EVENT_ANGER"); }
            int limit = Mathf.RoundToInt(S.PunishAfter.Value);
            bool punish = limit > 0 && Offences >= limit && GameMood.InSession;
            TouchPlugin.Log.LogInfo(string.Format("Touch permission: offence {0} ({1}; she allows {2}){3}{4}.", Offences, what, NoTouching ? "nothing: hands off during her punishment" : Name(Math.Max(Level, granted)),
                angerNow ? ", anger" : "", punish ? ", punishment next" : ""));
            if (punish) { Offences = 0; Punish(); }
            return true;
        }

        static bool testPunish;
        static int testForced;

        /// <summary>Punishment test (debug): keep EventManagement.ForcedPunishment on through the session (the game
        /// clears it at session start and when a task is confirmed), so every task is a punishment.</summary>
        public static void TestStep()
        {
            if (!testPunish) return;
            var em = GameObject.Find("Root/GeneralCanvas/EventManager");
            if (em == null) return;
            foreach (var f in em.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "EventManagement")
                {
                    var v = f.FsmVariables.GetFsmBool("ForcedPunishment");
                    if (v == null || v.Value) return;
                    v.Value = true;
                    if (testForced++ < 10) TouchPlugin.Log.LogInfo("Touch: punishment test: ForcedPunishment set (" + testForced + ").");
                    return;
                }
        }

        static void Punish()
        {
            var em = GameObject.Find("Root/GeneralCanvas/EventManager");
            if (em == null) return;
            foreach (var f in em.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "EventManagement")
                {
                    var v = f.FsmVariables.GetFsmBool("ForcedPunishment");
                    if (v != null) v.Value = true;
                    return;
                }
        }
    }
}
