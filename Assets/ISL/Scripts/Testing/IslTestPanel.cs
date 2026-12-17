using System;
using System.Collections;
using System.IO;
using System.Linq;
using ISL.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ISL.Testing
{
    /// <summary>Runtime test demonstration. NUnit remains confined to test assemblies.</summary>
    [DisallowMultipleComponent]
    public sealed class IslTestPanel : MonoBehaviour
    {
        IslHudController _hud;
        GameObject _canvasRoot, _panel;
        RectTransform _safeArea, _content;
        TMP_FontAsset _font;
        TMP_Text _summary, _notice;
        Button _run, _export;
        ScrollRect _scroll;
        Coroutine _routine;
        Rect _lastSafeArea;
        Vector2Int _lastSize;
        readonly Color _ink = new Color(0.91f, 0.94f, 0.98f);

        public bool IsOpen => _panel != null && _panel.activeSelf;
        public bool IsRunning => _routine != null;
        public IslTestReport LastReport { get; private set; }

        void Start()
        {
            _hud = GetComponent<IslHudController>();
            if (_hud == null) { enabled = false; return; }
            _font = _hud.StatusLabel != null ? _hud.StatusLabel.font : TMP_Settings.defaultFontAsset;
            BuildUi();
        }

        void Update()
        {
            if (_safeArea == null) return;
            if (_lastSafeArea == Screen.safeArea && _lastSize == new Vector2Int(Screen.width, Screen.height)) return;
            _lastSafeArea = Screen.safeArea;
            _lastSize = new Vector2Int(Screen.width, Screen.height);
            _safeArea.anchorMin = new Vector2(_lastSafeArea.xMin / Mathf.Max(1, Screen.width), _lastSafeArea.yMin / Mathf.Max(1, Screen.height));
            _safeArea.anchorMax = new Vector2(_lastSafeArea.xMax / Mathf.Max(1, Screen.width), _lastSafeArea.yMax / Mathf.Max(1, Screen.height));
        }

        public void SetOpen(bool open)
        {
            if (_panel == null) return;
            _panel.SetActive(open);
            if (open && LastReport == null && !IsRunning) RunTests();
        }

        public void RunTests()
        {
            if (IsRunning || _content == null || !isActiveAndEnabled) return;
            _routine = StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            _run.interactable = false;
            _export.interactable = false;
            _notice.text = "Running real assertions. Device checks are snapshots; rerun after permissions or tracking change.";
            foreach (Transform child in _content) Destroy(child.gameObject);
            LastReport = new IslTestReport
            {
                generatedUtc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion,
                platform = Application.platform.ToString(), scene = gameObject.scene.name
            };
            _summary.text = "Running...";
            // Always yield before completing so the coroutine handle has been assigned.
            yield return null;
            foreach (var test in IslTestSuite.CreateCases())
            {
                AddResult(test.Run());
                yield return null;
            }
            foreach (var result in IslSceneChecks.Capture(_hud))
            {
                AddResult(result);
                yield return null;
            }
            _routine = null;
            _run.interactable = true;
            _export.interactable = true;
            _notice.text = "Complete. PASS = assertion met; WAIT = not ready; SKIP = unavailable here. This does not certify sign or speech accuracy.";
            _scroll.verticalNormalizedPosition = 1f;
        }

        void AddResult(IslTestResult result)
        {
            LastReport.results.Add(result);
            var label = Label(_content, result.id, 25);
            label.text = "[" + result.status + "] " + result.id + "  " + result.name + "\n" + result.category +
                "\nExpected: " + Display(result.expected) + "\nActual: " + Display(result.actual) +
                (result.category.StartsWith("Unit") ? "\nTime: " + result.milliseconds.ToString("F2") + " ms" : "");
            label.color = result.status == "PASS" ? new Color(0.55f, 0.94f, 0.73f) :
                result.status == "FAIL" ? new Color(1f, 0.58f, 0.57f) :
                result.status == "WAIT" ? new Color(1f, 0.82f, 0.43f) : new Color(0.66f, 0.73f, 0.82f);
            label.gameObject.AddComponent<LayoutElement>().minHeight = 150;
            var results = LastReport.results;
            _summary.text = results.Count + " checks  |  " + results.Count(r => r.status == "PASS") + " pass  |  " +
                results.Count(r => r.status == "FAIL") + " fail  |  " + results.Count(r => r.status == "WAIT") + " wait  |  " +
                results.Count(r => r.status == "SKIP") + " skip";
        }

        static string Display(string value) => string.IsNullOrEmpty(value) ? "(empty)" : value;

        public string ExportReport()
        {
            if (LastReport == null || IsRunning) return null;
            try
            {
                var directory = Path.Combine(Application.persistentDataPath, "TestReports");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "isl-tests-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(LastReport, true));
                _notice.text = "Report saved: " + path;
                Debug.Log("[ISL Tests] Report saved: " + path);
                return path;
            }
            catch (Exception exception)
            {
                _notice.text = "Could not export report: " + exception.Message;
                return null;
            }
        }

        void OnDisable()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
                if (_notice != null) _notice.text = "Run interrupted. Rerun to get a complete report.";
                LastReport = null;
                if (_run != null) _run.interactable = true;
                if (_export != null) _export.interactable = false;
            }
            if (_canvasRoot != null) _canvasRoot.SetActive(false);
        }

        void OnEnable() { if (_canvasRoot != null) _canvasRoot.SetActive(true); }
        void OnDestroy() { if (_canvasRoot != null) Destroy(_canvasRoot); }

        void BuildUi()
        {
            // Separate overlay canvas prevents existing HUD anchors/scaling from constraining this panel.
            _canvasRoot = new GameObject("ISL Testing Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_canvasRoot, gameObject.scene);
            var canvas = _canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 1000;
            var scaler = _canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0f;
            _safeArea = Rect(_canvasRoot.transform, "Safe Area");
            Stretch(_safeArea);

            var toggle = MakeButton(_safeArea, "Tests", () => SetOpen(!IsOpen));
            Place(toggle.GetComponent<RectTransform>(), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-210, -110), new Vector2(-24, -30));

            var panel = Rect(_safeArea, "Testing Panel");
            _panel = panel.gameObject;
            Stretch(panel);
            panel.offsetMin = new Vector2(18, 18);
            panel.offsetMax = new Vector2(-18, -18);
            panel.gameObject.AddComponent<Image>().color = new Color(0.035f, 0.055f, 0.09f, 0.985f);

            var title = Label(panel, "Title", 38);
            title.text = "AR / ISL TEST LAB";
            Place(title.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(28, -82), new Vector2(-28, -20));
            _summary = Label(panel, "Summary", 26);
            Place(_summary.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(28, -158), new Vector2(-28, -88));

            var buttons = Rect(panel, "Actions");
            Place(buttons, new Vector2(0, 1), Vector2.one, new Vector2(28, -250), new Vector2(-28, -168));
            var row = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 14;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = true;
            _run = MakeButton(buttons, "Run tests", RunTests);
            _export = MakeButton(buttons, "Export JSON", () => ExportReport());
            _export.interactable = false;
            MakeButton(buttons, "Close", () => SetOpen(false));

            _notice = Label(panel, "Notice", 23);
            Place(_notice.rectTransform, Vector2.zero, new Vector2(1, 0), new Vector2(28, 20), new Vector2(-28, 146));
            var viewport = Rect(panel, "Results");
            Stretch(viewport);
            viewport.offsetMin = new Vector2(28, 164);
            viewport.offsetMax = new Vector2(-28, -276);
            viewport.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.10f, 0.15f);
            viewport.gameObject.AddComponent<RectMask2D>();
            _scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.viewport = viewport;
            _scroll.scrollSensitivity = 45;
            _content = Rect(viewport, "Content");
            _content.anchorMin = new Vector2(0, 1);
            _content.anchorMax = Vector2.one;
            _content.pivot = new Vector2(0.5f, 1);
            _content.sizeDelta = Vector2.zero;
            var layout = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 18, 18);
            layout.spacing = 26;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll.content = _content;
            _panel.SetActive(false);
            Update();
        }

        TMP_Text Label(Transform parent, string name, float size)
        {
            var label = Rect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = size;
            label.color = _ink;
            label.richText = false;
            label.raycastTarget = false;
            label.overflowMode = TextOverflowModes.Overflow;
            return label;
        }

        Button MakeButton(Transform parent, string caption, UnityEngine.Events.UnityAction action)
        {
            var rect = Rect(parent, caption);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.13f, 0.27f, 0.39f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(action);
            var label = Label(rect, "Label", 29);
            label.text = caption;
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 20;
            label.fontSizeMax = 29;
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(10, 4);
            label.rectTransform.offsetMax = new Vector2(-10, -4);
            return button;
        }

        static RectTransform Rect(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        static void Stretch(RectTransform rect) => Place(rect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        static void Place(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
        }
    }
}
