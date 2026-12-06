// Contract checkboxes for the touch scenes, so players pick which ones they get.
//
//   * Seven kinks are added to the game's toggle tables (TogggleInfo, ListOfToggles) and explanations (MenuExplanations)
//     as they are read: Touch Breasts, Touch Smother, Touch Bend Over, Touch Bouncy, Touch Butt, Touch Squat, and
//     Touch Worship (the Grope sesh worship tasks, which also need their own worship kink).
//   * Their checkbox rows are clones of the contract editor's Smothering row (the same trick as ABDLUnlock: a row
//     reads its flag from its own object name, "<Display> / <Internal>", when it starts), inserted after it.
//   * Each touch event's task row requires its kink (EventRequiredFeatures), so the game itself leaves out the ones
//     that aren't ticked, in the contract or in the session's toggle revisions.
//   * Existing saves have none of them ticked, which would take every touch scene away. So once per install they are
//     ticked for the player: added to GlobalFlags/OwnedKinks after the save has loaded, before their rows are made.
//     That's done ("Contract scenes ticked" = true) once the save file holds one of them, or once the player unticks
//     them all. From then on the contract decides.
//   * "Contract checkboxes" = false: no rows, and the touch events don't need a kink (as before).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Touch
{
    static class Contract
    {
        public class Item { public string Display, Internal, Explain; }

        public const string Breasts = "TouchBreasts", Smother = "TouchSmother", BendOver = "TouchBendOver", Bouncy = "TouchBouncy",
            Butt = "TouchButt", Squat = "TouchSquat", Worship = "TouchWorship";

        // Internal names without spaces, none a part of another kink's name (the game matches some flags by substring).
        public static readonly Item[] Items =
        {
            new Item { Display = "Touch Breasts", Internal = Breasts, Explain = "Touch mod: as a reward she cups her breasts and lets you touch them." },
            new Item { Display = "Touch Smother", Internal = Smother, Explain = "Touch mod: as a reward she presses her breasts to your face, your hands on them. Needs Smothering too." },
            new Item { Display = "Touch Bend Over", Internal = BendOver, Explain = "Touch mod: as a reward she bends over and lets you get your hands on her." },
            new Item { Display = "Touch Bouncy", Internal = Bouncy, Explain = "Touch mod: as a reward she bounces her breasts in your hands." },
            new Item { Display = "Touch Butt", Internal = Butt, Explain = "Touch mod: as a reward she shows you her butt and lets you grab it." },
            new Item { Display = "Touch Squat", Internal = Squat, Explain = "Touch mod: as a reward she squats over you and lets you put your hands on her." },
            new Item { Display = "Touch Worship", Internal = Worship, Explain = "Touch mod, Grope sesh only: worship her feet, armpits, butt, breasts, belly, thighs or crotch with your hands on her. Each also needs its worship kink." },
        };

        /// <summary>The row the new checkboxes are cloned from and put after.</summary>
        const string Template = "Smothering";

        static Settings S;
        public static bool On { get { return S != null && S.ContractToggles.Value; } }

        public static void Install(Settings s, HarmonyLib.Harmony h)
        {
            S = s;
            h.Patch(HarmonyLib.AccessTools.Method(typeof(ReadTextAsset), "OnEnter"),
                postfix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(Contract), "ReadTextPostfix")));
        }

        // --- Toggle tables -----------------------------------------------------------------------------------------

        static readonly HashSet<string> reported = new HashSet<string>();

        static void ReadTextPostfix(ReadTextAsset __instance)
        {
            try
            {
                if (!On || __instance.textAsset == null || __instance.content == null) return;
                string name = __instance.textAsset.name, text = __instance.content.Value;
                if (string.IsNullOrEmpty(text)) return;
                IEnumerable<string> rows;
                switch (name)
                {
                    // Flag,Interactions,Rename Toy,SinglePart,Status,Task Edging Behaviors,Task Layer Behaviors,Task Rate Multiplier,Task Type Modification,FlagType,Display Flag
                    // (as the game's worship kinks: task-only, no interactions)
                    case "TogggleInfo": rows = Items.Select(i => i.Display + ",0,0,0,0,0,0,0,0,Kink," + i.Display); break;
                    // Toggle,Internal Name,Toy or Kink
                    case "ListOfToggles": rows = Items.Select(i => i.Display + "," + i.Internal + ",Kink"); break;
                    // Tag,Explanation (under both names: the game looks some up by display name, some by internal)
                    case "MenuExplanations": rows = Items.SelectMany(i => new[] { i.Display + "," + Csv(i.Explain), i.Internal + "," + Csv(i.Explain) }); break;
                    default: return;
                }
                string patched = Append(text, rows);
                if (patched == text) return;
                __instance.content.Value = patched;
                if (reported.Add(name)) TouchPlugin.Log.LogInfo("Touch contract: added the touch scene kinks to " + name + ".");
            }
            catch (Exception e) { TouchPlugin.Log.LogError("Touch contract: couldn't patch a toggle table: " + e); }
        }

        /// <summary>Append rows whose first field isn't there yet.</summary>
        static string Append(string text, IEnumerable<string> rows)
        {
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var have = new HashSet<string>(text.Replace("\r\n", "\n").Split('\n').Select(First));
            var sb = new StringBuilder(text.TrimEnd('\r', '\n'));
            bool any = false;
            foreach (var r in rows)
                if (have.Add(First(r))) { sb.Append(nl).Append(r); any = true; }
            if (!any) return text;
            if (text.EndsWith("\n")) sb.Append(nl);
            return sb.ToString();
        }

        static string First(string line) { int i = line.IndexOf(','); return (i < 0 ? line : line.Substring(0, i)).Trim(); }
        static string Csv(string v) { return v.IndexOfAny(new[] { ',', '"' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v; }

        // --- Which kinks are on ------------------------------------------------------------------------------------

        static List<string> Split(string list)
        {
            return (list ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        static FsmString Global(string name) { return FsmVariables.GlobalVariables.FindFsmString(name); }

        /// <summary>The kinks on for the coming/current session (GlobalFlags/Kinks), or the contract's if that's empty.</summary>
        public static List<string> SessionKinks()
        {
            var k = Global("GlobalFlags/Kinks");
            var list = Split(k != null ? k.Value : null);
            if (list.Count > 0) return list;
            var o = Global("GlobalFlags/OwnedKinks");
            return Split(o != null ? o.Value : null);
        }

        // --- Per frame ---------------------------------------------------------------------------------------------

        static float nextDefaults = 20f, nextScan = 15f, start = -1f;
        static bool added;
        static readonly List<Transform> rowParents = new List<Transform>();

        public static void Update()
        {
            if (!On) return;
            float now = Time.realtimeSinceStartup;
            if (start < 0f) start = now;
            if (SceneManager.GetSceneByName("SessionScene").isLoaded) return; // the contract is a main-menu thing
            try { if (now >= nextDefaults) { nextDefaults = now + 5f; Defaults(); } }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Touch contract: default check failed: " + e.Message); nextDefaults = now + 60f; }
            // Rows only once the defaults are in OwnedKinks (they read it when they start), or after 90 s for a new player.
            if (now < nextScan || !(added || S.ContractTicked.Value || now - start > 90f)) return;
            nextScan = now + 3f;
            try { ScanRows(); }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Touch contract: row cloning failed: " + e); nextScan = now + 60f; }
        }

        /// <summary>Tick every touch scene once per install (see the top of the file).</summary>
        static void Defaults()
        {
            if (S.ContractTicked.Value) return;
            var owned = Global("GlobalFlags/OwnedKinks");
            if (owned == null || string.IsNullOrEmpty(owned.Value)) return; // not loaded yet, or no contract yet
            var list = Split(owned.Value);
            bool any = Items.Any(i => list.Contains(i.Internal));
            string saved = SavedKinks();
            if (saved != null && Items.Any(i => Split(saved).Contains(i.Internal)))
            {
                S.ContractTicked.Value = true;
                TouchPlugin.Log.LogInfo("Touch contract: the save has the touch scene kinks; the contract decides from now on.");
                return;
            }
            if (!added)
            {
                added = true;
                if (any) return;
                owned.Value = string.Join(", ", list.Concat(Items.Select(i => i.Internal)).ToArray()) + ", ";
                TouchPlugin.Log.LogInfo("Touch contract: ticked every touch scene (" + string.Join(", ", Items.Select(i => i.Display).ToArray()) + "); untick the ones you don't want in Contract -> Kinks.");
                return;
            }
            if (!any)
            {
                S.ContractTicked.Value = true;
                TouchPlugin.Log.LogInfo("Touch contract: every touch scene was unticked; leaving them off.");
            }
        }

        /// <summary>String_OwnedKinks as saved in SaveFile.es3 (the game's own key and settings), or null.</summary>
        static string SavedKinks()
        {
            try
            {
                var settings = new ES3Settings(ES3.EncryptionType.AES, "VSPassword1");
                if (!ES3.FileExists("SaveFile.es3", settings) || !ES3.KeyExists("String_OwnedKinks", "SaveFile.es3", settings)) return null;
                return ES3.Load<string>("String_OwnedKinks", "SaveFile.es3", settings);
            }
            catch (Exception e)
            {
                if (reported.Add("es3")) TouchPlugin.Log.LogWarning("Touch contract: couldn't read the save's kinks: " + e.Message);
                return null;
            }
        }

        // --- Checkbox rows -----------------------------------------------------------------------------------------

        static void ScanRows()
        {
            rowParents.RemoveAll(t => t == null);
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t == null || t.parent == null || t.gameObject.scene.name == null) continue;
                if (DisplayName(t.name) != Template || !t.parent.name.Contains("Toggles") || rowParents.Contains(t.parent)) continue;
                rowParents.Add(t.parent);
                var names = new List<string>();
                for (int i = 0; i < t.parent.childCount; i++) names.Add(DisplayName(t.parent.GetChild(i).name));
                TouchPlugin.Log.LogInfo("Touch contract: " + Template + " row found under " + Path(t.parent) + " (" + string.Join(", ", names.ToArray()) + ").");
            }
            foreach (var p in rowParents) AddRows(p);
        }

        static void AddRows(Transform parent)
        {
            Transform template = null;
            var present = new HashSet<string>();
            for (int i = 0; i < parent.childCount; i++)
            {
                var ch = parent.GetChild(i);
                string d = DisplayName(ch.name);
                present.Add(d);
                if (d == Template) template = ch;
            }
            if (template == null) return;
            int at = template.GetSiblingIndex();
            foreach (var item in Items)
            {
                if (present.Contains(item.Display)) { at = IndexOf(parent, item.Display); continue; }
                string name = template.name.Contains(" / ") ? item.Display + " / " + item.Internal : item.Display;
                // Clone under an inactive holder, so the row's FSMs only start once it has its new name.
                var holder = new GameObject("TouchContractHolder");
                holder.SetActive(false);
                var clone = UnityEngine.Object.Instantiate(template.gameObject, holder.transform, false);
                clone.name = name;
                clone.transform.SetParent(parent, false);
                clone.transform.SetSiblingIndex(++at);
                UnityEngine.Object.Destroy(holder);
                TouchPlugin.Log.LogInfo("Touch contract: added row '" + name + "' under " + parent.parent?.name + "/" + parent.name + ".");
            }
        }

        static int IndexOf(Transform parent, string display)
        {
            for (int i = 0; i < parent.childCount; i++)
                if (DisplayName(parent.GetChild(i).name) == display) return i;
            return parent.childCount - 1;
        }

        static string DisplayName(string objectName)
        {
            int i = objectName.IndexOf(" / ");
            return (i < 0 ? objectName : objectName.Substring(0, i)).Trim();
        }

        static string Path(Transform t)
        {
            string p = t.name;
            for (int n = 0; t.parent != null && n < 6; n++) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }
    }
}
