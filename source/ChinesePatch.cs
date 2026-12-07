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

        void PatchGui(System.Type t, string name, HarmonyMethod trans, HarmonyMethod styleFix)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(t))
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                if (ps.Length < 2) continue;
                if (ps[1].ParameterType != typeof(string) && ps[1].ParameterType != typeof(GUIContent)) continue;
                var mm = m;
                var hasStyle = ps.Length > 2 && ps[2].ParameterType == typeof(GUIStyle);
                var label = t.Name + "." + name + (hasStyle ? ".style" : "");
                SafePatch(() =>
                {
                    if (hasStyle)
                        _harmony.Patch(mm, prefix: styleFix);
                    _harmony.Patch(mm, prefix: trans);
                }, label);
            }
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

            // IMGUI (the game draws some menus via OnGUI)
            var guiTrans = new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslatePrefix"));
            var guiStyle = new HarmonyMethod(AccessTools.Method(typeof(FontFix), "StyleFontPrefix"));
            PatchGui(typeof(GUI), "Label", guiTrans, guiStyle);
            PatchGui(typeof(GUI), "Button", guiTrans, guiStyle);
            PatchGui(typeof(GUI), "Box", guiTrans, guiStyle);
            PatchGui(typeof(GUI), "Toggle", guiTrans, guiStyle);
            PatchGui(typeof(GUILayout), "Label", guiTrans, guiStyle);
            PatchGui(typeof(GUILayout), "Button", guiTrans, guiStyle);
            PatchGui(typeof(GUILayout), "Box", guiTrans, guiStyle);
            PatchGui(typeof(GUILayout), "Toggle", guiTrans, guiStyle);
            // GUIContent ctors: covers everything GUIContent-based
            foreach (var c in AccessTools.GetDeclaredConstructors(typeof(GUIContent)))
            {
                var ps = c.GetParameters();
                if (ps.Length > 0 && ps[0].ParameterType == typeof(string))
                {
                    var cc = c;
                    SafePatch(() => _harmony.Patch(cc, prefix: guiTrans), "GUIContent.ctor");
                }
            }
            // DrawTexture interception: many menus draw words as textures
            var drawTexSwap = new HarmonyMethod(AccessTools.Method(typeof(SpriteFix), "DrawTextureSwap"));
            foreach (var t in new System.Type[] { typeof(GUI), typeof(Graphics) })
            {
                foreach (var m in AccessTools.GetDeclaredMethods(t))
                {
                    if (m.Name != "DrawTexture") continue;
                    var ps = m.GetParameters();
                    if (ps.Length < 2 || ps[1].ParameterType != typeof(Texture)) continue;
                    var mm = m;
                    var lbl = t.Name + ".DrawTexture";
                    SafePatch(() => _harmony.Patch(mm, prefix: drawTexSwap), lbl + ".swap");
                }
            }
            // Toolbar / SelectionGrid: string[] variants + style font swap
            var arrTrans = new HarmonyMethod(AccessTools.Method(typeof(Translator), "TranslateArrayPrefix"));
            var sf2 = new HarmonyMethod(AccessTools.Method(typeof(FontFix), "StyleFontPrefix"));
            var sf3 = new HarmonyMethod(AccessTools.Method(typeof(FontFix), "StyleFontPrefix3"));
            var sf4 = new HarmonyMethod(AccessTools.Method(typeof(FontFix), "StyleFontPrefix4"));
            foreach (var t in new System.Type[] { typeof(GUI), typeof(GUILayout) })
            {
                foreach (var m in AccessTools.GetDeclaredMethods(t))
                {
                    if (m.Name != "Toolbar" && m.Name != "SelectionGrid") continue;
                    var ps = m.GetParameters();
                    int styleIdx = -1;
                    bool hasArr = false;
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (ps[i].ParameterType == typeof(string[])) hasArr = true;
                        if (ps[i].ParameterType == typeof(GUIStyle)) styleIdx = i;
                    }
                    if (!hasArr) continue;
                    var mm = m;
                    var lbl = t.Name + "." + m.Name;
                    SafePatch(() => _harmony.Patch(mm, prefix: arrTrans), lbl);
                    if (styleIdx == 2)
                        SafePatch(() => _harmony.Patch(mm, prefix: sf2), lbl + ".f2");
                    else if (styleIdx == 3)
                        SafePatch(() => _harmony.Patch(mm, prefix: sf3), lbl + ".f3");
                    else if (styleIdx == 4)
                        SafePatch(() => _harmony.Patch(mm, prefix: sf4), lbl + ".f4");
                }
            }

            Application.logMessageReceived += Translator.OnUnityLog;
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
        int _beat;
        int _nextBeatFrames = 300;
        int _invokes;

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

        public static void DrawTextureSwap(ref Texture __1)
        {
            try
            {
                if (__1 == null) return;
                Texture2D swap;
                if (SwapMap.TryGetValue(__1, out swap)) __1 = swap;
            }
            catch (Exception) { }
        }

        public static readonly Dictionary<Texture, Texture2D> SwapMap = new Dictionary<Texture, Texture2D>();

        static string Sanitize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            return sb.ToString();
        }

        // render any texture into a readable RGBA copy via an offscreen camera
        public static Texture2D RenderToReadable(Texture orig)
        {
            int w = orig.width, h = orig.height;
            if (w <= 0 || h <= 0 || w > 4096 || h > 4096) return null;
            GameObject root = null;
            RenderTexture rt = null;
            try
            {
                root = new GameObject("CJTexRead");
                SetLayer(root.transform, RenderLayer);
                var canvas = root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var rootRt = root.GetComponent<RectTransform>();
                rootRt.sizeDelta = new Vector2(w, h);
                root.transform.position = new Vector3(10000f, 10000f, 0f);

                var imgGo = new GameObject("t");
                imgGo.transform.SetParent(root.transform, false);
                SetLayer(imgGo.transform, RenderLayer);
                var rig = imgGo.AddComponent<RawImage>();
                rig.texture = orig;
                rig.raycastTarget = false;
                var imgRt = imgGo.GetComponent<RectTransform>();
                imgRt.sizeDelta = new Vector2(w, h);

                Canvas.ForceUpdateCanvases();

                if (_cam == null)
                {
                    var cgo = new GameObject("CJRenderCam");
                    SetLayer(cgo.transform, RenderLayer);
                    _cam = cgo.AddComponent<Camera>();
                    _cam.enabled = false;
                }
                _cam.orthographic = true;
                _cam.orthographicSize = h * 0.5f;
                _cam.transform.position = new Vector3(10000f, 10000f, -100f);
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                _cam.cullingMask = 1 << RenderLayer;
                _cam.aspect = (float)w / (float)h;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                _cam.targetTexture = rt;
                _cam.Render();
                RenderTexture.active = rt;
                var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                outTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                outTex.Apply();
                RenderTexture.active = null;
                _cam.targetTexture = null;
                return outTex;
            }
            catch (Exception) { return null; }
            finally
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (root != null) UnityEngine.Object.Destroy(root);
            }
        }

        // instant ground-truth dump of all RawImages (triggered via dict reload)
        public static void DumpRawImages()
        {
            try
            {
                var sb = new StringBuilder();
                var imgs = Resources.FindObjectsOfTypeAll(typeof(RawImage));
                foreach (RawImage ri in imgs)
                {
                    if (ri == null) continue;
                    var tr = ri.transform;
                    var chain = tr.name;
                    var t = tr.parent;
                    int depth = 0;
                    while (t != null && depth < 4)
                    {
                        chain = t.name + "/" + chain;
                        t = t.parent;
                        depth++;
                    }
                    string tex = ri.texture != null ? ri.texture.name + " " + ri.texture.width + "x" + ri.texture.height : "<null>";
                    var uv = ri.uvRect;
                    var rect = ri.rectTransform != null ? ri.rectTransform.rect : new Rect(0, 0, 0, 0);
                    sb.AppendLine((ri.gameObject.activeInHierarchy ? "1" : "0") + "\t" + chain + "\t" + tex + "\tuv=" + uv.ToString("F2") + "\trect=" + rect.width.ToString("F0") + "x" + rect.height.ToString("F0"));
                }
                var savedPng = new HashSet<string>();
                foreach (RawImage ri2 in imgs)
                {
                    try
                    {
                        if (ri2 == null || ri2.texture == null || !ri2.gameObject.activeInHierarchy) continue;
                        string texKey = ri2.texture.name + " " + ri2.texture.width + "x" + ri2.texture.height;
                        if (!savedPng.Add(texKey) || savedPng.Count > 40) continue;
                        Texture2D readable = null;
                        var rtSrc = ri2.texture as RenderTexture;
                        if (rtSrc != null)
                        {
                            var prev = RenderTexture.active;
                            RenderTexture.active = rtSrc;
                            var tmp = new Texture2D(rtSrc.width, rtSrc.height, TextureFormat.RGBA32, false);
                            tmp.ReadPixels(new Rect(0, 0, rtSrc.width, rtSrc.height), 0, 0);
                            tmp.Apply();
                            RenderTexture.active = prev;
                            readable = tmp;
                        }
                        else
                        {
                            readable = RenderToReadable(ri2.texture);
                        }
                        if (readable != null)
                        {
                            var tr2 = ri2.transform;
                            var chain = tr2.name;
                            var tp = tr2.parent;
                            int d2 = 0;
                            while (tp != null && d2 < 3) { chain = tp.name + "_" + chain; tp = tp.parent; d2++; }
                            var safe = chain.Replace("/", "_");
                            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
                            if (safe.Length > 60) safe = safe.Substring(0, 60);
                            File.WriteAllBytes(Path.Combine(BepInEx.Paths.ConfigPath, "ri_" + safe + ".png"), readable.EncodeToPNG());
                        }
                    }
                    catch (Exception) { }
                }
                File.WriteAllText(Path.Combine(BepInEx.Paths.ConfigPath, "rawimage_dump.txt"), sb.ToString(), Encoding.UTF8);
                Translator.LogInfo("rawimage dump written: " + imgs.Length);
            }
            catch (Exception e) { Translator.LogWarn("rawimage dump failed: " + e.Message); }
        }

        static int _rlCalls;
        public static void ReplaceLabels()
        {
            if (!FontFix.Ready) return;
            try
            {
                // baked-texture menus: rebuild 'tutorial_pic' with Chinese labels
                var texs = Resources.FindObjectsOfTypeAll(typeof(Texture2D));
                int matches = 0;
                for (int i = 0; i < texs.Length; i++)
                {
                    var t = texs[i] as Texture2D;
                    if (t == null || t.name != "tutorial_pic") continue;
                    matches++;
                    int id = t.GetInstanceID();
                    if (BakedDone.Contains(id)) continue;
                    BakedDone.Add(id);
                    var composed = RenderCompositeMulti(t, BakedLabels);
                    if (composed == null) { BakedDone.Remove(id); continue; }
                    BakedTex[id] = composed;
                    try { File.WriteAllBytes(Path.Combine(BepInEx.Paths.ConfigPath, "zh_tutorial_pic.png"), composed.EncodeToPNG()); } catch (Exception) { }
                    Translator.LogInfo("baked texture rebuilt: tutorial_pic #" + id);
                }
                if (_rlCalls < 2)
                {
                    _rlCalls++;
                    Translator.LogInfo("ReplaceLabels call #" + _rlCalls + " texs=" + texs.Length + " matches=" + matches);
                }
                // assign to rawimages displaying it
                var imgs = Resources.FindObjectsOfTypeAll(typeof(RawImage));
                for (int i = 0; i < imgs.Length; i++)
                {
                    var ri = imgs[i] as RawImage;
                    if (ri == null || ri.texture == null) continue;
                    Texture2D swapped;
                    if (BakedTex.TryGetValue(ri.texture.GetInstanceID(), out swapped) && ri.texture != swapped)
                        ri.texture = swapped;
                    Texture2D swap2;
                    if (SwapMap.TryGetValue(ri.texture, out swap2) && ri.texture != swap2)
                        ri.texture = swap2;
                }
            }
            catch (Exception) { }
        }

        static readonly HashSet<int> BakedDone = new HashSet<int>();
        static readonly Dictionary<int, Texture2D> BakedTex = new Dictionary<int, Texture2D>();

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
                _cam.clearFlags = CameraClearFlags.Nothing;
                _cam.cullingMask = 1 << RenderLayer;
                _cam.aspect = (float)w / (float)h;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                _cam.targetTexture = rt;
                _cam.Render();
                RenderTexture.active = rt;
                var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                outTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                outTex.Apply();
                RenderTexture.active = null;
                _cam.targetTexture = null;
                return outTex;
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
        static readonly Dictionary<UnityEngine.Object, string> Orig = new Dictionary<UnityEngine.Object, string>();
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
            if ((DateTime.UtcNow - _lastWrite).TotalMilliseconds < 500) return;
            _lastWrite = DateTime.UtcNow;
            _reloadQueued = true;
        }

        public static void Tick()
        {
            if (!_reloadQueued) return;
            _reloadQueued = false;
            LoadDict();
            int n = 0;
            var keys = new List<UnityEngine.Object>(Orig.Keys);
            foreach (var k in keys)
            {
                if (k == null) { Orig.Remove(k); continue; }
                string orig;
                if (!Orig.TryGetValue(k, out orig)) continue;
                SetTextDirect(k, orig);
                n++;
            }
            ChinesePatchPlugin.Log.LogInfo("dict reloaded: " + Dict.Count + " entries, reapplied to " + n + " texts");
        }


        static void DumpTextOne(StringBuilder sb, string kind, GameObject go, string text)
        {
            if (go == null) return;
            var tr = go.transform;
            var chain = tr.name;
            var t = tr.parent;
            int depth = 0;
            while (t != null && depth < 4)
            {
                chain = t.name + "/" + chain;
                t = t.parent;
                depth++;
            }
            sb.AppendLine((go.activeInHierarchy ? "1" : "0") + "	" + kind + "	" + chain + "	" + Escape(text));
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
                    var pat = DigitRx.Replace(lower, "#");
                    if (!ndPat.ContainsKey(pat)) ndPat[pat] = zh;
                }
            }
            catch (FileNotFoundException) { }
            catch (Exception e) { LogWarn("dict load failed: " + e.Message); }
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

        // "load game 3" -> pat "load game #" -> "读取游戏 #/读取游戏 3"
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

        // diagnostic: log first TMP setter calls to prove patch liveness
        static int _setterLogs;
        public static void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
        {
            if (ChinesePatchPlugin.Log != null)
                ChinesePatchPlugin.Log.LogInfo("sceneLoaded: " + s.name + " mode=" + m);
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

        // IMGUI Toolbar/SelectionGrid draw text from string[] arrays
        public static void TranslateArrayPrefix(object[] __args)
        {
            if (__args == null) return;
            for (int i = 0; i < __args.Length; i++)
            {
                var s = __args[i] as string;
                if (string.IsNullOrEmpty(s)) continue;
                string t = Translate(s);
                if (!ReferenceEquals(t, s)) __args[i] = t;
            }
        }

        public static void OnEnablePost(object __instance)
        {
            try
            {
                var uo = __instance as UnityEngine.Object;
                if (uo == null) return;
                var tmp = __instance as TMPro.TMP_Text;
                if (tmp != null) { ScanOne(uo); if (_setterLogs < 25) { _setterLogs++; ChinesePatchPlugin.Log.LogInfo("TMP.OnEnable '" + uo.name + "' text=" + tmp.text); } return; }
                ScanOne(uo);
            }
            catch (Exception) { }
        }

        public static void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception)
            {
                if (ChinesePatchPlugin.Log != null)
                    ChinesePatchPlugin.Log.LogWarning("[unity] " + condition + " @ " + stackTrace.Split('\n')[0]);
            }
        }

        static readonly Regex TagRx = new Regex("<[^<>]*>", RegexOptions.Compiled);

        // Harmony prefix for TMP/Text/TextMesh setters: __0 = incoming text, __instance = component
        public static void TranslatePrefix(ref string __0, object __instance)
        {
            if (string.IsNullOrEmpty(__0)) return;
            if (HasCjk(__0)) return;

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

        static readonly Regex IdentRx = new Regex("^[A-Za-z]+[A-Z]", RegexOptions.Compiled);
        static readonly Regex HasLetterRx = new Regex("[A-Za-z]", RegexOptions.Compiled);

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

            if (Orig.ContainsKey(comp)) return; // already handled

            string tr = Translate(cur);
            if (!ReferenceEquals(tr, cur))
            {
                Orig[comp] = cur;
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
        public static void StyleFontPrefix(GUIStyle __2) { StyleFont(__2); }
        public static void StyleFontPrefix3(GUIStyle __3) { StyleFont(__3); }
        public static void StyleFontPrefix4(GUIStyle __4) { StyleFont(__4); }

        public static void StyleFont(GUIStyle style)
        {
            try
            {
                if (!Ready || style == null) return;
                if (style.font != null && !style.font.dynamic)
                    style.font = _osFont;
            }
            catch (Exception) { }
        }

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
