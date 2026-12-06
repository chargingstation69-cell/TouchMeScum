// Mods page in the game's Options menu — a "Mods" tab next to General/Game/UI/Save with Touch's settings.
// Changes apply at once and are saved to touch.cfg.
//
// Built from copies of the game's own pieces so it looks and clicks like the rest of the menu:
//   * the tab is a copy of the Save tab; its click logic (a PlayMaker FSM) is re-pointed at our page;
//   * the page is a copy of the Gameplay page (whose FSM only fades it in and out), emptied and refilled;
//   * sliders use the game's volume slider and section header, with the game's own logic removed;
//   * on/off settings use the game's checkbox row (General -> Graphics Settings), and every row's "?" opens the
//     game's own explanation popup with the setting's description.

using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using HutongGames.PlayMaker;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Touch
{
    public static class ModsMenu
    {
        static readonly List<KeyValuePair<string, Action<Builder>>> sections = new List<KeyValuePair<string, Action<Builder>>>();

        /// <summary>
        /// Lets another plugin add its own rows to the Mods page (call from its Awake, before the main menu loads).
        /// The callback runs once when the page is built: use b.Header / b.Slider / b.Toggle. Each setting is saved
        /// to the config file its ConfigEntry belongs to.
        /// </summary>
        public static void AddSection(string owner, Action<Builder> build)
        {
            if (build != null) sections.Add(new KeyValuePair<string, Action<Builder>>(owner, build));
        }

        const string OptionsPath = "MainMenu/Camera Canvas/MenuManager/OptionsMenu";
        const string SoundPath = "Categories/General/Scroll View/Viewport/Content/GameObject/Sound/";
        static bool failed;

        /// <summary>Adds the Mods tab once the game's Options menu exists. Safe to call repeatedly.</summary>
        public static void TryBuild(ManualLogSource log)
        {
            if (failed) return;
            var pre = GameObject.Find("Pre-Game");
            if (pre == null) return;
            var opts = pre.transform.Find(OptionsPath);
            if (opts == null) return;
            var tabs = opts.Find("Tabs");
            var cats = opts.Find("Categories");
            if (tabs == null || cats == null || tabs.Find("ModsTab") != null) return;
            try { Build(opts, tabs, cats, log); }
            catch (Exception e)
            {
                failed = true;
                log.LogError("Mods options page failed: " + e);
                var t = tabs.Find("ModsTab"); if (t != null) UnityEngine.Object.Destroy(t.gameObject);
                var c = cats.Find("Mods"); if (c != null) UnityEngine.Object.Destroy(c.gameObject);
            }
        }

        static Transform Need(Transform root, string path)
        {
            var t = root.Find(path);
            if (t == null) throw new Exception("Options menu part not found: " + path);
            return t;
        }

        static void StripLogic(GameObject g)
        {
            // Helpers first (they may depend on the FSM), then the FSMs themselves.
            foreach (var b in g.GetComponentsInChildren<MonoBehaviour>(true))
                if (b != null && !(b is PlayMakerFSM) && (b.GetType().Name.StartsWith("PlayMaker") || b.GetType().Name == "SliderManager")) UnityEngine.Object.DestroyImmediate(b);
            foreach (var f in g.GetComponentsInChildren<PlayMakerFSM>(true)) UnityEngine.Object.DestroyImmediate(f);
        }

        static void Build(Transform opts, Transform tabs, Transform cats, ManualLogSource log)
        {
            var saveTab = Need(tabs, "SaveTab");
            var uiTab = Need(tabs, "UITab");
            var savePage = Need(cats, "Save");
            var gameplay = Need(cats, "Gameplay");
            var sliderSrc = Need(opts, SoundPath + "Slider - Standard (Popup)");
            var headerSrc = Need(opts, SoundPath + "SoundAdjustment");
            var labelSrc = Need(opts, SoundPath + "Sound List");
            var otherToggles = Need(opts, "Categories/General/Scroll View/Viewport/Content/GameObject/OtherToggles");
            var toggleSrc = otherToggles.Cast<Transform>().FirstOrDefault(t => t.Find("Use") != null && t.Find("?") != null);
            if (toggleSrc == null) throw new Exception("Options menu part not found: a checkbox row under OtherToggles");
            var question = opts.parent != null ? opts.parent.Find("QuestionMarkMenu") : null;

            // Copies are made under an inactive holder so none of their scripts wake up before they are cleaned.
            var hold = new GameObject("Touch_ModsMenuHold");
            hold.SetActive(false);
            hold.transform.SetParent(opts, false);
            try
            {
                // --- tab ---------------------------------------------------------------------
                var tab = UnityEngine.Object.Instantiate(saveTab.gameObject, hold.transform, false);
                tab.name = "ModsTab";
                var tabLabel = tab.transform.Find("MenuLabelText");
                if (tabLabel != null && tabLabel.GetComponent<TMP_Text>() != null) tabLabel.GetComponent<TMP_Text>().text = "Mods";
                tab.transform.localPosition = saveTab.localPosition + (saveTab.localPosition - uiTab.localPosition);

                // --- page --------------------------------------------------------------------
                var page = UnityEngine.Object.Instantiate(gameplay.gameObject, hold.transform, false);
                page.name = "Mods";
                var content = Need(page.transform, "Scroll View (1)/Viewport/Content");
                foreach (Transform c in content.Cast<Transform>().ToList()) UnityEngine.Object.DestroyImmediate(c.gameObject);
                var cg = page.GetComponent<CanvasGroup>();
                cg.alpha = 0f; cg.interactable = false; cg.blocksRaycasts = false;
                var lp = page.transform.localPosition; lp.y = 10000f; page.transform.localPosition = lp;

                var crt = (RectTransform)content;
                // Pin the list to the top of the scroll area, full width; it grows downward.
                crt.anchorMin = new Vector2(0f, 1f); crt.anchorMax = new Vector2(1f, 1f); crt.pivot = new Vector2(0.5f, 1f);
                crt.anchoredPosition = Vector2.zero; crt.sizeDelta = new Vector2(0f, crt.sizeDelta.y);
                float width = ((RectTransform)content.parent).rect.width;
                var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
                vlg.childControlWidth = true; vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
                vlg.spacing = 2f;
                // The copied page's scroll view sits right of the frame's middle; more padding on the right centres the rows.
                vlg.padding = new RectOffset(4, 36, 6, 30);
                var fit = content.gameObject.AddComponent<ContentSizeFitter>();
                fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                var scroll = page.GetComponentInChildren<ScrollRect>(true);
                if (scroll != null)
                {
                    scroll.content = crt;
                    scroll.vertical = true; scroll.horizontal = false;
                    scroll.movementType = ScrollRect.MovementType.Clamped;
                    scroll.scrollSensitivity = 30f;
                    scroll.verticalNormalizedPosition = 1f;
                }

                var ui = new Builder { Content = content, SliderSrc = sliderSrc.gameObject, HeaderSrc = headerSrc.gameObject, LabelSrc = labelSrc.gameObject,
                    ToggleSrc = toggleSrc.gameObject, QuestionMenu = question != null ? question.gameObject : null, Width = width - 40f };
                foreach (var sec in sections)
                {
                    try { sec.Value(ui); }
                    catch (Exception e) { log.LogError("Mods page: rows from " + sec.Key + " failed: " + e); }
                }

                var watcher = page.AddComponent<ModsPage>();
                watcher.Others = new[] { "General", "Gameplay", "UI", "Save" }.Select(n => cats.Find(n)).Where(t => t != null).Select(t => t.GetComponent<CanvasGroup>()).Where(c => c != null).ToArray();
                watcher.Rows = ui.Rows;
                watcher.Log = log;

                var retarget = tab.AddComponent<ModsTab>();
                retarget.From = savePage.gameObject;
                retarget.To = page;
                retarget.Log = log;

                page.transform.SetParent(cats, false);
                tab.transform.SetParent(tabs, false);
                log.LogInfo(string.Format("Mods options page added ({0} settings, page width {1:F0}, slider {2}, checkbox row {3}, ? popup {4}).", ui.Rows.Count, width,
                    ((RectTransform)sliderSrc).rect.size, ((RectTransform)toggleSrc).rect.size, question != null ? "found" : "not found"));
            }
            finally { UnityEngine.Object.Destroy(hold); }
        }

        public class Builder
        {
            internal Transform Content;
            internal GameObject SliderSrc, HeaderSrc, LabelSrc, ToggleSrc, QuestionMenu;
            internal float Width;
            internal readonly List<Row> Rows = new List<Row>();

            public void Header(string text)
            {
                // A gap between sections, as on the game's own pages.
                if (Content.childCount > 0)
                {
                    var gap = new GameObject("Gap", typeof(RectTransform));
                    gap.transform.SetParent(Content, false);
                    gap.AddComponent<LayoutElement>().minHeight = 14f;
                }
                var h = UnityEngine.Object.Instantiate(HeaderSrc, Content, false);
                h.name = "Header " + text;
                StripLogic(h);
                var label = h.transform.Find("MenuLabelText");
                if (label != null && label.GetComponent<TMP_Text>() != null) label.GetComponent<TMP_Text>().text = text;
                var le = h.AddComponent<LayoutElement>();
                // The game's header object spans its whole section; only the bar matters here.
                le.preferredHeight = 34f;
                le.minHeight = 34f;
            }

            /// <summary>The game's "?" button, opening its explanation popup with this text.</summary>
            void Question(Transform q, string label, string explain)
            {
                if (q == null) return;
                var button = q.GetComponentInChildren<Button>(true);
                if (string.IsNullOrEmpty(explain) || QuestionMenu == null || button == null) { q.gameObject.SetActive(false); return; }
                string tag = "Touch_Mods_" + label;
                button.onClick = new Button.ButtonClickedEvent();
                var menu = QuestionMenu;
                button.onClick.AddListener(() => Explain(menu, tag, explain));
            }

            Row MakeSlider(string text, string explain, Func<float, string> format, float min, float max)
            {
                float sh = ((RectTransform)SliderSrc.transform).rect.height;
                var row = new GameObject("Row " + text, typeof(RectTransform));
                row.transform.SetParent(Content, false);
                var le = row.AddComponent<LayoutElement>();
                // As on the General page: the name, then the slider under it. The value is small, on the right.
                le.preferredHeight = 40f;

                var label = UnityEngine.Object.Instantiate(LabelSrc, row.transform, false);
                label.name = "Label";
                StripLogic(label);
                var tmp = label.GetComponent<TMP_Text>();
                tmp.text = text;
                tmp.alignment = TextAlignmentOptions.BottomLeft;
                tmp.enableWordWrapping = false;
                var lrt = (RectTransform)label.transform;
                lrt.anchorMin = new Vector2(0f, 0.5f); lrt.anchorMax = new Vector2(0.75f, 1f);
                lrt.pivot = new Vector2(0f, 0.5f);
                lrt.offsetMin = new Vector2(4f, 0f); lrt.offsetMax = Vector2.zero;

                var val = UnityEngine.Object.Instantiate(LabelSrc, row.transform, false);
                val.name = "Value";
                StripLogic(val);
                var vtmp = val.GetComponent<TMP_Text>();
                vtmp.alignment = TextAlignmentOptions.BottomRight;
                vtmp.enableWordWrapping = false;
                vtmp.fontSize = tmp.fontSize * 0.75f;
                var c = vtmp.color; c.a *= 0.7f; vtmp.color = c;
                var vrt = (RectTransform)val.transform;
                vrt.anchorMin = new Vector2(0.6f, 0.5f); vrt.anchorMax = new Vector2(1f, 1f);
                vrt.pivot = new Vector2(1f, 0.5f);
                vrt.offsetMin = Vector2.zero; vrt.offsetMax = new Vector2(-20f, 0f);

                // The "?" from the game's checkbox row, at the end of the name line.
                var qsrc = ToggleSrc.transform.Find("?");
                if (qsrc != null)
                {
                    var q = UnityEngine.Object.Instantiate(qsrc.gameObject, row.transform, false);
                    q.name = "?";
                    StripLogic(q);
                    var qrt = (RectTransform)q.transform;
                    var size = ((RectTransform)qsrc).rect.size;
                    qrt.anchorMin = qrt.anchorMax = new Vector2(1f, 0.7f);
                    qrt.pivot = new Vector2(0.5f, 0.5f);
                    qrt.anchoredPosition = new Vector2(-8f, 0f);
                    float k = size.y > 0f ? Mathf.Min(1f, 12f / (size.y * Mathf.Abs(qrt.localScale.y))) : 1f;
                    qrt.localScale = qrt.localScale * k;
                    Question(q.transform, text, explain);
                }

                var s = UnityEngine.Object.Instantiate(SliderSrc, row.transform, false);
                s.name = "Slider";
                StripLogic(s);
                var srt = (RectTransform)s.transform;
                // The game draws its slider scaled down, so size it in its own (unscaled) units.
                float scale = Mathf.Abs(srt.localScale.x) > 1e-3f ? Mathf.Abs(srt.localScale.x) : 1f;
                srt.anchorMin = srt.anchorMax = new Vector2(0f, 0.22f);
                srt.pivot = new Vector2(0f, 0.5f);
                srt.anchoredPosition = new Vector2(4f, 0f);
                srt.sizeDelta = new Vector2((Width - 16f) / scale, sh);

                var slider = s.GetComponent<Slider>();
                slider.onValueChanged = new Slider.SliderEvent();
                slider.minValue = min; slider.maxValue = max; slider.wholeNumbers = false;
                var texts = s.GetComponentsInChildren<TMP_Text>(true).Concat(new[] { vtmp }).ToArray();
                var popup = s.AddComponent<ValuePopup>();
                popup.Anim = s.GetComponent<Animator>();
                var r = new Row { Slider = slider, Texts = texts, Format = format };
                Rows.Add(r);
                return r;
            }

            public void Slider(string text, ConfigEntry<float> entry, float min, float max, Func<float, string> format)
            {
                var r = MakeSlider(text, Describe(entry), format, min, max);
                r.File = entry.ConfigFile;
                r.Read = () => entry.Value;
                r.Write = v => entry.Value = v;
                r.Default = () => (float)entry.DefaultValue;
                r.Hook();
            }

            /// <summary>An on/off setting: a copy of the game's checkbox row ("?", name, box on the right).</summary>
            public void Toggle(string text, ConfigEntry<bool> entry)
            {
                // The game's row is a 100x100 box scaled way down, its parts drawn outside it; it goes in a holder
                // of our own and is scaled so its background spans the page.
                var holder = new GameObject("Row " + text, typeof(RectTransform));
                holder.transform.SetParent(Content, false);
                var row = UnityEngine.Object.Instantiate(ToggleSrc, holder.transform, false);
                row.name = text + " / Mods";
                StripLogic(row);
                // The game's checkboxes click through colliders and FSMs; ours use the UI's own clicks.
                foreach (var col in row.GetComponentsInChildren<Component>(true).Where(x => x != null && x.GetType().Name.EndsWith("Collider")).ToList()) UnityEngine.Object.DestroyImmediate(col);
                var tweak = row.transform.Find("Tweak (off)") ?? row.transform.Find("Tweak");
                if (tweak != null) tweak.gameObject.SetActive(false);
                var label = row.transform.Find("ButtonText");
                if (label != null && label.GetComponent<TMP_Text>() != null) label.GetComponent<TMP_Text>().text = text;
                Question(row.transform.Find("?"), text, Describe(entry));
                var bg = row.transform.Find("Image");
                var rrt = (RectTransform)row.transform;
                rrt.localScale = Vector3.one;
                Vector2 lo = new Vector2(-50f, -50f), hi = new Vector2(50f, 50f);
                if (bg != null)
                {
                    // In the row's own units (world corners are useless while the Options menu is hidden: it's scaled to 0).
                    var b = (RectTransform)bg;
                    Vector2 p = b.localPosition, sc = b.localScale;
                    lo = p + Vector2.Scale(b.rect.min, sc);
                    hi = p + Vector2.Scale(b.rect.max, sc);
                }
                float s = Width / Mathf.Max(1f, hi.x - lo.x);
                rrt.anchorMin = rrt.anchorMax = new Vector2(0f, 0.5f);
                rrt.localScale = new Vector3(s, s, 1f);
                rrt.anchoredPosition = new Vector2(-lo.x * s, -(lo.y + hi.y) * 0.5f * s);
                var le = holder.AddComponent<LayoutElement>();
                le.preferredHeight = le.minHeight = (hi.y - lo.y) * s + 6f;
                // Something under the pointer must take the click: the row's background.
                if (bg != null && bg.GetComponent<Image>() != null) bg.GetComponent<Image>().raycastTarget = true;
                var check = row.transform.Find("Use/CheckboxBG (1)/Check");

                var r = new Row { Texts = new TMP_Text[0], Format = v => v > 0.5f ? "On" : "Off" };
                r.Show = v => { if (check != null) foreach (Transform ch in check) ch.gameObject.SetActive(v > 0.5f); };
                r.File = entry.ConfigFile;
                r.Read = () => entry.Value ? 1f : 0f;
                r.Write = v => entry.Value = v > 0.5f;
                r.Default = () => (bool)entry.DefaultValue ? 1f : 0f;
                row.AddComponent<ModsCheck>().Row = r;
                Rows.Add(r);
                r.Hook();
            }

            static string Describe(ConfigEntryBase entry)
            {
                return entry != null && entry.Description != null ? entry.Description.Description : null;
            }
        }

        /// <summary>Opens the game's "?" popup with our text (it looks the text up by tag in the explanation list).</summary>
        static void Explain(GameObject menu, string tag, string text)
        {
            try
            {
                var repoVar = FsmVariables.GlobalVariables.GetFsmGameObject("ExplanationRepository");
                var repo = repoVar != null ? repoVar.Value : null;
                if (repo == null) { var tools = GameObject.Find("SceneTools"); var t = tools != null ? tools.transform.Find("Repositories/ExplanationRepository") : null; repo = t != null ? t.gameObject : null; }
                if (repo == null || menu == null) return;
                System.Collections.ArrayList tags = null, texts = null, odds = null;
                foreach (var p in repo.GetComponents<PlayMakerArrayListProxy>())
                {
                    if (p.referenceName == "Tag") tags = p.arrayList;
                    else if (p.referenceName == "Explanation") texts = p.arrayList;
                    else if (p.referenceName == "StringOdds") odds = p.arrayList;
                }
                if (tags == null || texts == null) return;
                int i = tags.IndexOf(tag);
                if (i < 0) { tags.Add(tag); texts.Add(text); if (odds != null && odds.Count == tags.Count - 1) odds.Add("100"); }
                else texts[i] = text;
                var fsm = menu.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "FSM");
                if (fsm == null) return;
                fsm.FsmVariables.GetFsmString("Tag").Value = tag;
                if (menu.activeSelf) menu.SetActive(false); // restart its fade-in with the new text
                menu.SetActive(true);
            }
            catch (Exception) { }
        }
    }

    class Row
    {
        public Slider Slider;
        public TMP_Text[] Texts;
        public Func<float, string> Format;
        public Func<float> Read, Default;
        public Action<float> Write, Show;
        public ConfigFile File;
        public static Action<ConfigFile> Changed;
        bool syncing;

        public void Hook()
        {
            Sync();
            if (Slider != null) Slider.onValueChanged.AddListener(v => { if (!syncing) Set(v); });
        }

        public void Set(float v)
        {
            // Don't write the file on every slider step; ModsPage saves once the value settles.
            bool auto = File != null && File.SaveOnConfigSet;
            if (File != null) File.SaveOnConfigSet = false;
            try { Write(v); }
            finally { if (File != null) File.SaveOnConfigSet = auto; }
            ShowValue(v);
            if (Changed != null) Changed(File);
        }

        /// <summary>Put the current config value on the slider (the config may have been edited elsewhere).</summary>
        public void Sync()
        {
            syncing = true;
            float v = Read();
            if (Slider != null) Slider.value = v;
            ShowValue(v);
            syncing = false;
        }

        void ShowValue(float v) { foreach (var t in Texts) if (t != null) t.text = Format(v); if (Show != null) Show(v); }
    }

    /// <summary>Keeps the Mods page in step with the game's tabs, and saves changes.</summary>
    class ModsPage : MonoBehaviour
    {
        public CanvasGroup[] Others;
        public List<Row> Rows;
        public ManualLogSource Log;
        CanvasGroup cg;
        PlayMakerFSM fsm;
        bool shown, logged;
        float saveAt = -1f;
        readonly HashSet<ConfigFile> dirty = new HashSet<ConfigFile>();

        void Awake()
        {
            cg = GetComponent<CanvasGroup>();
            fsm = GetComponent<PlayMakerFSM>();
            Row.Changed = f => { if (f != null) dirty.Add(f); saveAt = Time.unscaledTime + 1f; };
        }

        void SaveDirty()
        {
            foreach (var f in dirty)
                try { f.Save(); } catch (Exception e) { Log.LogWarning("Couldn't save settings: " + e.Message); }
            dirty.Clear();
        }

        void LateUpdate()
        {
            bool visible = cg != null && cg.blocksRaycasts;
            if (visible && !shown)
            {
                foreach (var r in Rows) r.Sync(); // opened: show the current values
                if (!logged)
                {
                    logged = true;
                    var content = transform.Find("Scroll View (1)/Viewport/Content") as RectTransform;
                    if (content != null)
                        Log.LogInfo("Mods page layout: content " + content.rect + ", viewport " + ((RectTransform)content.parent).rect + " | " + string.Join("; ",
                            content.Cast<Transform>().Take(12).Select(t => t.name + " h=" + ((RectTransform)t).rect.height.ToString("F0") + " w=" + ((RectTransform)t).rect.width.ToString("F0") + " y=" + ((RectTransform)t).anchoredPosition.y.ToString("F0")).ToArray()));
                }
            }
            shown = visible;

            // Another tab was picked: the game fades its own pages, ours has to follow.
            if (visible && Others.Any(o => o != null && o.blocksRaycasts && o.alpha > 0.05f) && fsm != null) fsm.SendEvent("EVENT_FADEOUT");

            if (saveAt > 0f && Time.unscaledTime >= saveAt)
            {
                saveAt = -1f;
                SaveDirty();
            }
        }

        void OnDestroy() { SaveDirty(); }
    }

    /// <summary>The copied tab's click logic still opens the Save page; point it at ours once it has loaded.</summary>
    class ModsTab : MonoBehaviour
    {
        public GameObject From, To;
        public ManualLogSource Log;
        bool done;

        void LateUpdate()
        {
            if (done) return;
            int changed = 0;
            foreach (var pm in GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (pm.Fsm == null || pm.Fsm.States == null) continue;
                foreach (var st in pm.Fsm.States)
                    foreach (var a in st.Actions)
                    {
                        var se = a as HutongGames.PlayMaker.Actions.SendEvent;
                        if (se == null || se.eventTarget == null || se.eventTarget.gameObject == null || se.eventTarget.gameObject.GameObject == null) continue;
                        if (se.eventTarget.gameObject.GameObject.Value == From && se.sendEvent != null && se.sendEvent.Name == "EVENT_FADEIN") { se.eventTarget.gameObject.GameObject.Value = To; changed++; }
                    }
            }
            if (changed > 0 || Time.frameCount % 600 == 0)
            {
                done = changed > 0;
                if (done) Log.LogInfo("Mods tab now opens the Mods page (" + changed + " link" + (changed == 1 ? "" : "s") + ").");
            }
        }
    }

    /// <summary>Click on a checkbox row: flip the setting.</summary>
    class ModsCheck : MonoBehaviour, IPointerClickHandler
    {
        public Row Row;
        public void OnPointerClick(PointerEventData e)
        {
            if (Row == null || e.button != PointerEventData.InputButton.Left) return;
            Row.Set(Row.Read() > 0.5f ? 0f : 1f);
        }
    }

    /// <summary>Shows the slider's value bubble while the pointer is over it, like the game's sliders.</summary>
    class ValuePopup : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Animator Anim;
        static readonly int In = Animator.StringToHash("Value In"), Out = Animator.StringToHash("Value Out");
        public void OnPointerEnter(PointerEventData e) { if (Anim != null && Anim.isActiveAndEnabled && Anim.HasState(0, In)) Anim.Play(In); }
        public void OnPointerExit(PointerEventData e) { if (Anim != null && Anim.isActiveAndEnabled && Anim.HasState(0, Out)) Anim.Play(Out); }
    }
}
