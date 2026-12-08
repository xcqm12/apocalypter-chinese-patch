// Apocalypter Chinese Patch - BepInEx 5 plugin (C# 5 compatible)
// - TMP/legacy Text/TextMesh runtime text translation via Harmony prefixes
// - CJK font: dynamic OS font -> TMP fallback chain + legacy UI.Text font swap
// - Dictionary: BepInEx/config/zh_dict.tsv (English<TAB>zh per line, \n escape, # comment)
// - Unknown displayed English strings logged to BepInEx/config/unknown_english.txt
// - Dict file changes auto-reload (FileSystemWatcher)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Apocalypter.Chinese
{
    [BepInPlugin("apocalypter.chinesepatch", "Apocalypter Chinese Patch", "1.0.0")]
    public class ChinesePatchPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        Harmony _harmony;

        void SafePatch(Action patch) { SafePatch(patch, "patch"); }

        void SafePatch(Action patch, string label)
        {
            try { patch(); }
            catch (Exception e) { Log.LogWarning("patch failed [" + label + "]: " + e.Message); }
        }

        void PatchGui(System.Type t, string name)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(t))
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(string))
                    {
                        var target = m;
                        var prefix = StringPrefixForIndex(i);
                        SafePatch(() => _harmony.Patch(target, prefix: prefix), t.Name + "." + name + ".string");
                        break;
                    }
                    if (ps[i].ParameterType == typeof(GUIContent))
                    {
                        var target = m;
                        var prefix = ContentPrefixForIndex(i);
                        SafePatch(() => _harmony.Patch(target, prefix: prefix), t.Name + "." + name + ".content");
                        break;
                    }
                }
            }
        }

        HarmonyMethod StringPrefixForIndex(int index)
        {
            return new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslateStringPrefix" + index));
        }

        HarmonyMethod ArrayPrefixForIndex(int index)
        {
            return new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslateArrayPrefix" + index));
        }

        HarmonyMethod ContentPrefixForIndex(int index)
        {
            return new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslateContentPrefix" + index));
        }

        void Awake()
        {
            Log = Logger;
            // keep the player loop running when the game window loses focus,
            // otherwise no Update/hooks run while unfocused
            Application.runInBackground = true;
            Translator.Init();
            FontFix.Init();

            _harmony = new Harmony("apocalypter.chinesepatch");
            var trans = new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslatePrefix"));
            var onEnablePost = new HarmonyMethod(AccessTools.Method(typeof(Translator), "OnEnablePost"));

            // TMP: single virtual setter covers TextMeshProUGUI + TextMeshPro
            SafePatch(() => _harmony.Patch(AccessTools.PropertySetter(typeof(TMPro.TMP_Text), "text"), prefix: trans));
            SafePatch(() => _harmony.Patch(AccessTools.PropertySetter(typeof(Text), "text"), prefix: trans));
            SafePatch(() => _harmony.Patch(AccessTools.PropertySetter(typeof(TextMesh), "text"), prefix: trans));
            // scene-baked texts pass through OnEnable when shown -> scan them there
            SafePatch(() => _harmony.Patch(AccessTools.Method(typeof(TMPro.TextMeshProUGUI), "OnEnable"), postfix: onEnablePost), "TMPUGUI.OnEnable");
            SafePatch(() => _harmony.Patch(AccessTools.Method(typeof(TMPro.TextMeshPro), "OnEnable"), postfix: onEnablePost), "TMP.OnEnable");
            SafePatch(() => _harmony.Patch(AccessTools.Method(typeof(Graphic), "OnEnable"), postfix: onEnablePost), "Graphic.OnEnable");

            // IMGUI: choose a prefix whose parameter index matches the concrete overload.
            PatchGui(typeof(GUI), "Label");
            PatchGui(typeof(GUI), "Button");
            PatchGui(typeof(GUI), "Box");
            PatchGui(typeof(GUI), "Toggle");
            PatchGui(typeof(GUILayout), "Label");
            PatchGui(typeof(GUILayout), "Button");
            PatchGui(typeof(GUILayout), "Box");
            PatchGui(typeof(GUILayout), "Toggle");
            foreach (var c in AccessTools.GetDeclaredConstructors(typeof(GUIContent)))
            {
                var ps = c.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType != typeof(string)) continue;
                    var cc = c;
                    var prefix = StringPrefixForIndex(i);
                    SafePatch(() => _harmony.Patch(cc, prefix: prefix), "GUIContent.ctor");
                    break;
                }
            }
            // Toolbar / SelectionGrid: patch the actual string[] parameter index.
            foreach (var t in new System.Type[] { typeof(GUI), typeof(GUILayout) })
            {
                foreach (var m in AccessTools.GetDeclaredMethods(t))
                {
                    if (m.Name != "Toolbar" && m.Name != "SelectionGrid") continue;
                    var ps = m.GetParameters();
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (ps[i].ParameterType != typeof(string[])) continue;
                        var mm = m;
                        var prefix = ArrayPrefixForIndex(i);
                        SafePatch(() => _harmony.Patch(mm, prefix: prefix), t.Name + "." + m.Name);
                        break;
                    }
                }
            }

            UnityEngine.SceneManagement.SceneManager.sceneLoaded += Translator.OnSceneLoaded;

            int patched = 0;
            foreach (var m in _harmony.GetPatchedMethods()) patched++;
            Log.LogInfo("patched methods: " + patched);

            foreach (var m in AccessTools.GetDeclaredMethods(typeof(TMPro.TMP_Text)))
            {
                if (m.Name != "SetText") continue;
                var ps = m.GetParameters();
                if (ps.Length > 0 && ps[0].ParameterType == typeof(string))
                {
                    var mm = m;
                    SafePatch(() => _harmony.Patch(mm, prefix: trans));
                }
            }

            Translator.SetupWatcher();

            // drive periodic work from the plugin object itself
            // (the game destroys foreign root GameObjects during scene load)
            gameObject.AddComponent<ChinesePatchRunner>();

            Log.LogInfo("ChinesePatch ready. dict=" + Translator.DictCount + " entries");
        }
    }

    public class ChinesePatchRunner : MonoBehaviour
    {
        int _frames;

        void Update()
        {
            _frames++;
            Translator.Tick();

            if (_frames % 900 == 0) FontFix.InjectFallbacks();
            if (_frames % 600 == 0) SpriteFix.ReplaceLabels();
            if (_frames % 1200 == 0) Translator.ScanAllTexts();
        }
    }

    // Pause-menu labels are baked into RawImage textures; render Chinese over them
    // with an offscreen camera and swap the texture.
    internal static class SpriteFix
    {
        static Camera _cam;

        public static void ReplaceLabels()
        {
            if (!FontFix.Ready) return;
            try
            {
                // baked-texture menus: rebuild 'tutorial_pic' with Chinese labels
                var texs = Resources.FindObjectsOfTypeAll(typeof(Texture2D));
                Texture2D source = null;
                for (int i = 0; i < texs.Length; i++)
                {
                    var t = texs[i] as Texture2D;
                    if (t != null && t.name == "tutorial_pic") { source = t; break; }
                }
                if (source == null) return;
                if (_tutorialSource != source)
                {
                    if (_tutorialReplacement != null)
                        UnityEngine.Object.Destroy(_tutorialReplacement);
                    var composed = RenderCompositeMulti(source, BakedLabels);
                    if (composed == null) return;
                    _tutorialSource = source;
                    _tutorialReplacement = composed;
                    Translator.LogInfo("baked texture rebuilt: tutorial_pic");
                }
                // assign to rawimages displaying it
                var imgs = Resources.FindObjectsOfTypeAll(typeof(RawImage));
                for (int i = 0; i < imgs.Length; i++)
                {
                    var ri = imgs[i] as RawImage;
                    if (ri != null && ri.texture == _tutorialSource)
                        ri.texture = _tutorialReplacement;
                }
            }
            catch (Exception) { }
        }

        static Texture2D _tutorialSource;
        static Texture2D _tutorialReplacement;

        public static void InvalidateScene()
        {
            if (_tutorialReplacement != null)
            {
                var imgs = Resources.FindObjectsOfTypeAll(typeof(RawImage));
                for (int i = 0; i < imgs.Length; i++)
                {
                    var ri = imgs[i] as RawImage;
                    if (ri != null && ri.texture == _tutorialReplacement)
                        ri.texture = _tutorialSource;
                }
                UnityEngine.Object.Destroy(_tutorialReplacement);
            }
            _tutorialSource = null;
            _tutorialReplacement = null;
        }

        // label positions measured on the 1024x1024 tutorial_pic (png coords, y from top)
        // row = { text, cx, cy, patchW, patchH } — patch covers the english word
        static readonly object[][] BakedLabels = new object[][]
        {
            new object[] { "继续", 339, 55, 300, 56 },
            new object[] { "设置", 340, 138, 300, 56 },
            new object[] { "教程", 339, 222, 310, 56 },
            new object[] { "图鉴", 340, 305, 230, 56 },
            new object[] { "保存游戏", 340, 383, 350, 56 },
            new object[] { "退出到主菜单", 339, 955, 440, 58 },
        };
        static Texture2D _whiteTex;
        static Texture2D WhiteTex
        {
            get
            {
                if (_whiteTex == null)
                {
                    _whiteTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    var cols = new Color[4];
                    for (int i = 0; i < 4; i++) cols[i] = Color.white;
                    _whiteTex.SetPixels(cols);
                    _whiteTex.Apply();
                }
                return _whiteTex;
            }
        }


        const int RenderLayer = 30;

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        static Texture2D RenderCompositeMulti(Texture orig, object[][] labels)
        {
            int w = orig.width, h = orig.height;
            if (w <= 0 || h <= 0) return null;
            GameObject root = null;
            RenderTexture rt = null;
            try
            {
                root = new GameObject("CJLabelRender");
                SetLayer(root.transform, RenderLayer);
                var canvas = root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = null;
                var rootRt = root.GetComponent<RectTransform>();
                rootRt.sizeDelta = new Vector2(w, h);
                root.transform.position = new Vector3(20000f, 20000f, 0f);

                // original texture as base
                var imgGo = new GameObject("orig");
                imgGo.transform.SetParent(root.transform, false);
                SetLayer(imgGo.transform, RenderLayer);
                var rig = imgGo.AddComponent<RawImage>();
                rig.texture = orig;
                rig.raycastTarget = false;
                var imgRt = imgGo.GetComponent<RectTransform>();
                imgRt.sizeDelta = new Vector2(w, h);

                foreach (var row in labels)
                {
                    var label = (string)row[0];
                    float px = (int)row[1];
                    float py = (int)row[2]; // png coords, y from top
                    float pw = (int)row[3];
                    float ph = (int)row[4];

                    // opaque patch in button color to cover the english word
                    var patchGo = new GameObject("patch_" + label);
                    patchGo.transform.SetParent(root.transform, false);
                    SetLayer(patchGo.transform, RenderLayer);
                    var pri = patchGo.AddComponent<RawImage>();
                    pri.texture = WhiteTex;
                    pri.color = new Color(63f / 255f, 49f / 255f, 46f / 255f, 1f);
                    pri.raycastTarget = false;
                    var prRT = patchGo.GetComponent<RectTransform>();
                    prRT.anchorMin = new Vector2(0.5f, 0.5f);
                    prRT.anchorMax = new Vector2(0.5f, 0.5f);
                    prRT.pivot = new Vector2(0.5f, 0.5f);
                    prRT.sizeDelta = new Vector2(pw, ph);
                    prRT.anchoredPosition = new Vector2(px - w * 0.5f, h * 0.5f - py);

                    var txtGo = new GameObject("zh_" + label);
                    txtGo.transform.SetParent(root.transform, false);
                    SetLayer(txtGo.transform, RenderLayer);
                    var txt = txtGo.AddComponent<UnityEngine.UI.Text>();
                    txt.font = FontFix.OsFont;
                    txt.fontStyle = FontStyle.Bold;
                    txt.text = label;
                    txt.fontSize = Mathf.Max(12, (int)(h * 0.055f));
                    txt.alignment = TextAnchor.MiddleCenter;
                    txt.color = Color.white;
                    txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                    txt.verticalOverflow = VerticalWrapMode.Overflow;
                    var txtRt = txtGo.GetComponent<RectTransform>();
                    txtRt.anchorMin = new Vector2(0.5f, 0.5f);
                    txtRt.anchorMax = new Vector2(0.5f, 0.5f);
                    txtRt.pivot = new Vector2(0.5f, 0.5f);
                    txtRt.sizeDelta = new Vector2(Mathf.Min(w * 0.9f, 760f), h * 0.07f);
                    txtRt.anchoredPosition = new Vector2(px - w * 0.5f, h * 0.5f - py);
                }

                Canvas.ForceUpdateCanvases();

                if (_cam == null)
                {
                    var cgo = new GameObject("CJRenderCam");
                    SetLayer(cgo.transform, RenderLayer);
                    _cam = cgo.AddComponent<Camera>();
                    _cam.enabled = false;
                    _cam.stereoTargetEye = StereoTargetEyeMask.None;
                }
                _cam.orthographic = true;
                _cam.orthographicSize = h * 0.5f;
                _cam.transform.position = new Vector3(20000f, 20000f, -100f);
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                _cam.cullingMask = 1 << RenderLayer;
                _cam.aspect = (float)w / (float)h;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                var previousActive = RenderTexture.active;
                var previousTarget = _cam.targetTexture;
                try
                {
                    _cam.targetTexture = rt;
                    _cam.Render();
                    RenderTexture.active = rt;
                    var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    outTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    outTex.Apply();
                    return outTex;
                }
                finally
                {
                    RenderTexture.active = previousActive;
                    _cam.targetTexture = previousTarget;
                }
            }
            catch (Exception e)
            {
                Translator.LogWarn("render composite failed: " + e.Message);
                return null;
            }
            finally
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (root != null) UnityEngine.Object.Destroy(root);
            }
        }
    }

    internal static class Translator
    {
        static readonly Dictionary<string, string> Dict = new Dictionary<string, string>();
        static readonly Dictionary<int, string> Orig = new Dictionary<int, string>();
        static readonly HashSet<string> Unknown = new HashSet<string>();
        static FileSystemWatcher _watcher;
        static volatile bool _reloadQueued;
        static DateTime _lastWrite = DateTime.MinValue;
        static StreamWriter _unknownWriter;

        static string DictPath { get { return Path.Combine(BepInEx.Paths.ConfigPath, "zh_dict.tsv"); } }
        static string UnknownPath { get { return Path.Combine(BepInEx.Paths.ConfigPath, "unknown_english.txt"); } }

        public static int DictCount { get { return Dict.Count; } }

        public static void Init()
        {
            LoadDict();
            try
            {
                if (File.Exists(UnknownPath))
                {
                    foreach (var line in File.ReadAllLines(UnknownPath))
                        if (line.Length > 0) Unknown.Add(Unescape(line));
                }
            }
            catch (Exception e) { LogWarn("unknown file load failed: " + e.Message); }
            try
            {
                _unknownWriter = new StreamWriter(UnknownPath, true, Encoding.UTF8);
                _unknownWriter.AutoFlush = true;
            }
            catch (Exception e) { LogWarn("unknown writer failed: " + e.Message); }
        }

        public static void LogWarn(string s)
        {
            if (ChinesePatchPlugin.Log != null) ChinesePatchPlugin.Log.LogWarning(s);
        }

        public static void LogInfo(string s)
        {
            if (ChinesePatchPlugin.Log != null) ChinesePatchPlugin.Log.LogInfo(s);
        }

        public static void SetupWatcher()
        {
            try
            {
                _watcher = new FileSystemWatcher(BepInEx.Paths.ConfigPath, "zh_dict.tsv");
                _watcher.Changed += OnDictChanged;
                _watcher.Created += OnDictChanged;
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) { LogWarn("watcher failed: " + e.Message); }
        }

        static void OnDictChanged(object s, FileSystemEventArgs e)
        {
            if ((DateTime.UtcNow - _lastWrite).TotalMilliseconds < 750) return;
            _lastWrite = DateTime.UtcNow;
            _reloadQueued = true;
        }

        public static void Tick()
        {
            if (!_reloadQueued) return;
            _reloadQueued = false;
            LoadDict();
            int n = ReapplyKnownTexts();
            ChinesePatchPlugin.Log.LogInfo("dict reloaded: " + Dict.Count + " entries, reapplied to " + n + " texts");
        }


        static int ReapplyKnownTexts()
        {
            int count = 0;
            var tmtexts = Resources.FindObjectsOfTypeAll(typeof(TMPro.TMP_Text));
            for (int i = 0; i < tmtexts.Length; i++) count += ReapplyOne(tmtexts[i]);
            var uitexts = Resources.FindObjectsOfTypeAll(typeof(Text));
            for (int i = 0; i < uitexts.Length; i++) count += ReapplyOne(uitexts[i]);
            var tmeshes = Resources.FindObjectsOfTypeAll(typeof(TextMesh));
            for (int i = 0; i < tmeshes.Length; i++) count += ReapplyOne(tmeshes[i]);
            return count;
        }

        static int ReapplyOne(UnityEngine.Object comp)
        {
            if (comp == null) return 0;
            string original;
            if (!Orig.TryGetValue(comp.GetInstanceID(), out original)) return 0;
            SetTextDirect(comp, original);
            return 1;
        }

        static void SetTextDirect(UnityEngine.Object comp, string value)
        {
            try
            {
                var tmp = comp as TMPro.TMP_Text;
                if (tmp != null) { tmp.text = value; return; }
                var t = comp as Text;
                if (t != null) { t.text = value; return; }
                var tm = comp as TextMesh;
                if (tm != null) { tm.text = value; return; }
            }
            catch (Exception) { }
        }

        public static void LoadDict()
        {
            var nd = new Dictionary<string, string>();
            var ndLower = new Dictionary<string, string>();
            var ndPat = new Dictionary<string, string>(); // digit runs collapsed to #
            try
            {
                foreach (var raw in File.ReadAllLines(DictPath, Encoding.UTF8))
                {
                    var line = raw.TrimStart();
                    // '#' alone starts a comment, but '#'-pattern keys contain a tab and must load
                    if (line.Length == 0 || (line.StartsWith("#") && raw.IndexOf('\t') < 0)) continue;
                    int tab = raw.IndexOf('\t');
                    if (tab <= 0) continue;
                    var en = Unescape(raw.Substring(0, tab));
                    var zh = Unescape(raw.Substring(tab + 1));
                    if (en.Length == 0) continue;
                    nd[en] = zh;
                    var lower = en.ToLowerInvariant();
                    if (!ndLower.ContainsKey(lower)) ndLower[lower] = zh;
                    // Only explicit '#' keys define numeric templates. Literal keys such as
                    // Weapon 1 and Mouse0 must never collapse into a shared pattern.
                    if (en.IndexOf('#') >= 0)
                    {
                        var pat = DigitRx.Replace(lower, "#");
                        if (!ndPat.ContainsKey(pat)) ndPat[pat] = zh;
                    }
                }
            }
            catch (FileNotFoundException) { return; }
            catch (Exception e) { LogWarn("dict load failed: " + e.Message); return; }
            lock (Dict)
            {
                Dict.Clear();
                foreach (var kv in nd) Dict[kv.Key] = kv.Value;
                DictLower.Clear();
                foreach (var kv in ndLower) DictLower[kv.Key] = kv.Value;
                DictPat.Clear();
                foreach (var kv in ndPat) DictPat[kv.Key] = kv.Value;
            }
        }

        static readonly Regex DigitRx = new Regex("\\d+", RegexOptions.Compiled);
        static readonly Dictionary<string, string> DictLower = new Dictionary<string, string>();
        static readonly Dictionary<string, string> DictPat = new Dictionary<string, string>();

        // "load game 3" -> explicit dictionary key "load game #" -> "读取游戏 3"
        static bool PatternLookup(string core, out string value)
        {
            value = null;
            var lower = core.ToLowerInvariant();
            var pat = DigitRx.Replace(lower, "#");
            string zh;
            if (!DictPat.TryGetValue(pat, out zh)) return false;
            var digits = DigitRx.Matches(lower);
            int di = 0;
            var sb = new StringBuilder(zh);
            // replace '#' placeholders left to right with original digit runs
            var outSb = new StringBuilder();
            for (int i = 0; i < sb.Length; i++)
            {
                if (sb[i] == '#')
                {
                    if (di < digits.Count) { outSb.Append(digits[di].Value); di++; }
                    else outSb.Append('#');
                }
                else outSb.Append(sb[i]);
            }
            value = outSb.ToString();
            return true;
        }

        public static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            return s.Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\t", "\t");
        }

        public static string Escape(string s)
        {
            return s.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        static bool HasCjk(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= 0x3040 && c <= 0x9fff) return true; // CJK + kana
                if (c >= 0xff00 && c <= 0xffef) return true; // fullwidth
            }
            return false;
        }

        public static void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
        {
            SpriteFix.InvalidateScene();
            RecreateRunner();
        }

        // the game wipes foreign root objects on scene load; re-add our runner each time
        static void RecreateRunner()
        {
            try
            {
                if (UnityEngine.Object.FindObjectOfType(typeof(ChinesePatchRunner)) != null) return;
                var host = new GameObject("ChinesePatchRunnerHost");
                UnityEngine.Object.DontDestroyOnLoad(host);
                host.AddComponent<ChinesePatchRunner>();
            }
            catch (Exception) { }
        }

        public static void TranslateStringPrefix0(ref string __0) { __0 = Translate(__0); }
        public static void TranslateStringPrefix1(ref string __1) { __1 = Translate(__1); }
        public static void TranslateStringPrefix2(ref string __2) { __2 = Translate(__2); }
        public static void TranslateStringPrefix3(ref string __3) { __3 = Translate(__3); }
        public static void TranslateStringPrefix4(ref string __4) { __4 = Translate(__4); }

        public static void TranslateContentPrefix0(GUIContent __0) { TranslateContent(__0); }
        public static void TranslateContentPrefix1(GUIContent __1) { TranslateContent(__1); }
        public static void TranslateContentPrefix2(GUIContent __2) { TranslateContent(__2); }
        public static void TranslateContentPrefix3(GUIContent __3) { TranslateContent(__3); }
        public static void TranslateContentPrefix4(GUIContent __4) { TranslateContent(__4); }

        static void TranslateContent(GUIContent content)
        {
            if (content == null || string.IsNullOrEmpty(content.text)) return;
            content.text = Translate(content.text);
        }

        public static void TranslateArrayPrefix0(ref string[] __0) { TranslateArray(__0); }
        public static void TranslateArrayPrefix1(ref string[] __1) { TranslateArray(__1); }
        public static void TranslateArrayPrefix2(ref string[] __2) { TranslateArray(__2); }
        public static void TranslateArrayPrefix3(ref string[] __3) { TranslateArray(__3); }
        public static void TranslateArrayPrefix4(ref string[] __4) { TranslateArray(__4); }

        static void TranslateArray(string[] values)
        {
            if (values == null) return;
            for (int i = 0; i < values.Length; i++)
                if (!string.IsNullOrEmpty(values[i])) values[i] = Translate(values[i]);
        }

        public static void OnEnablePost(object __instance)
        {
            try
            {
                var uo = __instance as UnityEngine.Object;
                if (uo == null) return;
                ScanOne(uo);
            }
            catch (Exception) { }
        }

        static readonly Regex TagRx = new Regex("<[^<>]*>", RegexOptions.Compiled);
        static readonly Regex HasLetterRx = new Regex("[A-Za-z]", RegexOptions.Compiled);
        static readonly Regex IdentRx = new Regex("^[A-Za-z]+[A-Z]", RegexOptions.Compiled);

        // Harmony prefix for TMP/Text/TextMesh setters: __0 = incoming text, __instance = component
        public static void TranslatePrefix(ref string __0, object __instance)
        {
            if (string.IsNullOrEmpty(__0)) return;
            if (HasCjk(__0)) return;

            var unityObject = __instance as UnityEngine.Object;
            var original = __0;
            if (unityObject != null) Orig[unityObject.GetInstanceID()] = original;
            string t = Translate(__0);
            if (!ReferenceEquals(t, __0))
            {
                __0 = t;
                // legacy UI.Text with a latin-only font cannot render CJK -> swap to OS font
                var ut = __instance as Text;
                if (ut != null && FontFix.Ready && ut.font != FontFix.OsFont)
                    ut.font = FontFix.OsFont;
                return;
            }
            RememberUnknown(__0);
        }

        public static string Translate(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (HasCjk(s)) return s;

            var norm = s.Replace("\r\n", "\n").Replace('\r', '\n');
            string v;
            if (Dict.TryGetValue(norm, out v)) return v;

            // trimmed match, keep outer whitespace
            int ls = 0;
            while (ls < norm.Length && char.IsWhiteSpace(norm[ls])) ls++;
            int le = norm.Length;
            while (le > ls && char.IsWhiteSpace(norm[le - 1])) le--;
            var lead = norm.Substring(0, ls);
            var tail = norm.Substring(le);
            var core = norm.Substring(ls, le - ls);
            if (core.Length == 0) return s;

            string tr = null;
            if (Dict.TryGetValue(core, out v)) tr = v;
            else if (DictLower.TryGetValue(core.ToLowerInvariant(), out v)) tr = v;
            else
            {
                // rich-text-stripped match
                if (core.IndexOf('<') >= 0)
                {
                    var plain = TagRx.Replace(core, "");
                    if (Dict.TryGetValue(plain, out v) || DictLower.TryGetValue(plain.ToLowerInvariant(), out v)) tr = v;
                }
                if (tr == null && PatternLookup(core, out v)) tr = v;
            }
            if (tr == null) return s;
            return lead + tr + tail;
        }

        static void RememberUnknown(string s)
        {
            var core = s.Trim();
            if (core.Length == 0 || core.Length > 400) return;
            if (!HasLetterRx.IsMatch(core)) return;
            if (core.IndexOf(' ') < 0 && IdentRx.IsMatch(core)) return; // camelCase identifier
            if (core.IndexOf('/') >= 0 && core.IndexOf(' ') < 0) return; // path-like
            if (!Unknown.Add(core)) return;
            try
            {
                if (_unknownWriter != null)
                {
                    _unknownWriter.WriteLine(Escape(core));
                    _unknownWriter.Flush();
                }
            }
            catch (Exception) { }
        }

        public static void ScanAllTexts()
        {
            try
            {
                var tmtexts = Resources.FindObjectsOfTypeAll(typeof(TMPro.TMP_Text));
                for (int i = 0; i < tmtexts.Length; i++) ScanOne(tmtexts[i]);
                var uitexts = Resources.FindObjectsOfTypeAll(typeof(Text));
                for (int i = 0; i < uitexts.Length; i++) ScanOne(uitexts[i]);
                var tmeshes = Resources.FindObjectsOfTypeAll(typeof(TextMesh));
                for (int i = 0; i < tmeshes.Length; i++) ScanOne(tmeshes[i]);
            }
            catch (Exception e)
            {
                LogWarn("scan failed: " + e.Message);
            }
        }

        static void ScanOne(UnityEngine.Object comp)
        {
            if (comp == null) return;
            string cur = null;
            var tmp = comp as TMPro.TMP_Text;
            if (tmp != null) cur = tmp.text;
            if (cur == null) { var t = comp as Text; if (t != null) cur = t.text; }
            if (cur == null) { var tm = comp as TextMesh; if (tm != null) cur = tm.text; }
            if (cur == null || cur.Length == 0) return;
            if (HasCjk(cur)) return;

            if (Orig.ContainsKey(comp.GetInstanceID())) return; // already handled

            string tr = Translate(cur);
            if (!ReferenceEquals(tr, cur))
            {
                Orig[comp.GetInstanceID()] = cur;
                SetTextDirect(comp, tr);
            }
            else
            {
                RememberUnknown(cur);
            }
        }
    }

    internal static class FontFix
    {
        static Font _osFont;
        static TMPro.TMP_FontAsset _tmpFont;
        static bool _failed;

        public static bool Ready { get { return _osFont != null; } }
        public static Font OsFont { get { return _osFont; } }

        // IMGUI prefix for methods taking a GUIStyle: if the style font can't render CJK,
        // swap it to the OS font (static/bitmap fonts cannot show Chinese)
        static void LogWarn(string s)
        {
            if (ChinesePatchPlugin.Log != null) ChinesePatchPlugin.Log.LogWarning(s);
        }

        public static void Init()
        {
            // TTC collections (msyh/simsun) can fail TMP's LoadFontFace with Invalid_File;
            // test each candidate through FontEngine and use the first that loads
            string[] candidates = { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC" };
            string[] installed = null;
            try { installed = Font.GetOSInstalledFontNames(); } catch (Exception) { }
            foreach (var name in candidates)
            {
                if (installed != null && Array.IndexOf(installed, name) < 0)
                {
                    ChinesePatchPlugin.Log.LogInfo("font not installed, skip: " + name);
                    continue;
                }
                Font f = null;
                try
                {
                    f = Font.CreateDynamicFontFromOSFont(name, 60);
                    if (f == null) continue;
                    var fe = UnityEngine.TextCore.LowLevel.FontEngine.LoadFontFace(f, 90);
                    ChinesePatchPlugin.Log.LogInfo("font " + name + " LoadFontFace=" + fe);
                    if (fe == UnityEngine.TextCore.LowLevel.FontEngineError.Success)
                    {
                        _osFont = f;
                        break;
                    }
                }
                catch (Exception e) { LogWarn("font " + name + " failed: " + e.Message); }
                if (f != null && _osFont == null) UnityEngine.Object.Destroy(f);
            }
            if (_osFont == null)
            {
                // last resort without FontEngine validation (legacy UI.Text still needs a font)
                foreach (var name in candidates)
                {
                    if (installed != null && Array.IndexOf(installed, name) < 0) continue;
                    try
                    {
                        _osFont = Font.CreateDynamicFontFromOSFont(name, 60);
                        if (_osFont != null) break;
                    }
                    catch (Exception) { }
                }
                if (_osFont != null) LogWarn("FontEngine rejected all CJK fonts; TMP fallback disabled but legacy Text will still swap");
            }
            if (_osFont == null)
            {
                _failed = true;
                LogWarn("no CJK OS font found; font fix disabled");
                return;
            }
            ChinesePatchPlugin.Log.LogInfo("OS font in use: " + _osFont.name);
            try
            {
                // warm up dynamic font data first (OS fonts load lazily; TMP's LoadFontFace
                // reported Invalid_File when the GDI face wasn't materialized yet)
                try { _osFont.RequestCharactersInTexture("测试中文ABCabc123", 90); } catch (Exception) { }
                // 8-param overload: sampling 90pt, 9px padding, SDFAA, 1024x1024 dynamic atlas
                _tmpFont = TMPro.TMP_FontAsset.CreateFontAsset(_osFont, 90, 9,
                    UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024,
                    TMPro.AtlasPopulationMode.Dynamic, true);
                if (_tmpFont != null) _tmpFont.name = "CJKFallback";
                else LogWarn("CreateFontAsset returned null");
            }
            catch (Exception e)
            {
                LogWarn("TMP font asset creation failed: " + e);
                _tmpFont = null;
            }
            if (_tmpFont == null)
            {
                try
                {
                    _tmpFont = TMPro.TMP_FontAsset.CreateFontAsset(_osFont);
                    if (_tmpFont != null) _tmpFont.name = "CJKFallback";
                }
                catch (Exception e) { LogWarn("1-arg CreateFontAsset failed: " + e); }
            }
            if (_tmpFont == null) LogWarn("runtime TMP font asset unavailable; TMP fallback disabled");
        }

        public static void InjectFallbacks()
        {
            if (_failed || _tmpFont == null) return;
            try
            {
                var fb = TMPro.TMP_Settings.fallbackFontAssets;
                if (fb != null && !fb.Contains(_tmpFont)) fb.Add(_tmpFont);

                var fonts = Resources.FindObjectsOfTypeAll(typeof(TMPro.TMP_FontAsset));
                for (int i = 0; i < fonts.Length; i++)
                {
                    var f = fonts[i] as TMPro.TMP_FontAsset;
                    if (f == null || f == _tmpFont) continue;
                    var tbl = f.fallbackFontAssetTable;
                    if (tbl == null)
                    {
                        tbl = new List<TMPro.TMP_FontAsset>();
                        f.fallbackFontAssetTable = tbl;
                    }
                    if (!tbl.Contains(_tmpFont)) tbl.Add(_tmpFont);
                }
            }
            catch (Exception e)
            {
                LogWarn("fallback inject failed: " + e.Message);
            }
        }
    }
}
