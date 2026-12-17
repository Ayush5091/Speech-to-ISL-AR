using ISL.Speech;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ISL
{
    /// <summary>World-space showcase controls selected using a controller ray.</summary>
    public sealed class QuestShowcaseHud : MonoBehaviour
    {
        public QuestShowcase Showcase;
        public SpeechInput Speech;
        TMP_Text status, transcript;
        LineRenderer pointer;
        Canvas canvas;
        Canvas captionCanvas;
        TMP_Text caption;
        QuestConversation conversation;
        QuestShowcaseButton[] buttons;
        QuestShowcaseButton hovered;
        bool panelPlaced, dragging;
        float dragDistance;
        Vector3 dragOffset;
        public Transform PanelTransform => canvas != null ? canvas.transform : null;
        public bool IsPanelPlaced => panelPlaced;
        public bool IsDragging => dragging;
        void Start()
        {
            if (Showcase == null) Showcase = GetComponent<QuestShowcase>();
            var root = new GameObject("Quest controls", typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(transform, false);
            canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)root.transform).sizeDelta = new Vector2(780, 510);
            root.transform.localScale = Vector3.one * .0012f;
            var image = root.AddComponent<Image>(); image.color = new Color(.025f,.045f,.08f,.95f);
            Label(root.transform, "ISL INTERPRETER", new Vector2(0,220), new Vector2(720,42), 32);
            status = Label(root.transform, Showcase.Status, new Vector2(0,155), new Vector2(720,84), 23);
            transcript = Label(root.transform, "A: listen | B: stop | Y: recenter | Grip: move panel", new Vector2(0,77), new Vector2(720,64), 22);
            Button(root.transform, "Place ahead", -245, 5, Showcase.PlaceAhead);
            Button(root.transform, "Listen / finish", 0, 5, OnMicrophone);
            Button(root.transform, "Stop signing", 245, 5, () => Showcase.Translator?.StopSigning());
            Button(root.transform, "Height -", -245, -70, () => { Showcase.SetHeight(Showcase.PersonHeight-.05f); Showcase.SetStatus("Height " + Showcase.PersonHeight.ToString("F2") + " m"); });
            Button(root.transform, "Swap side", 0, -70, Showcase.SwapSide);
            Button(root.transform, "Height +", 245, -70, () => { Showcase.SetHeight(Showcase.PersonHeight+.05f); Showcase.SetStatus("Height " + Showcase.PersonHeight.ToString("F2") + " m"); });
            Button(root.transform, "Language", -245,-145, () => { if (Speech == null || Speech.IsListening) return; Speech.Language=SpeechLanguages.Next(Speech.Language); Speech.PrepareLanguageModel(); Showcase.SetStatus(SpeechLanguages.Name(Speech.Language)+" selected"); });
            Button(root.transform, "Speech mode", 0,-145, () => { if (Speech == null || Speech.IsListening) return; Speech.PreferOffline=!Speech.PreferOffline; Showcase.SetStatus(Speech.PreferOffline ? "Offline speech selected" : "System speech selected; may use internet"); });
            Button(root.transform, "Recenter panel", 245,-145, RecenterPanel);
            Button(root.transform, "Detect / lock", 0,-220, ToggleDetection);
            Button(root.transform, "Auto conversation", -245,-220, () => { if (conversation != null) conversation.SetAutomatic(true); });
            Button(root.transform, "Hide controls", 245,-220, () => { EndPanelDrag(); canvas.gameObject.SetActive(false); });
            buttons = root.GetComponentsInChildren<QuestShowcaseButton>(true);
            Showcase.StatusChanged += OnStatus;
            Showcase.MicrophoneRequested += OnMicrophone;
            Showcase.DetectionToggleRequested += ToggleDetection;
            Showcase.RecenterRequested += RecenterPanel;
            if (Speech != null) { Speech.OnError += OnSpeechError; Speech.OnListeningStarted += OnListening; Speech.OnFinalResult += OnTranscript; Speech.OnPartialResult += OnTranscript; }
            if (Showcase.Translator != null) Showcase.Translator.OnTranslationError += OnStatus;
            var line = new GameObject("Controller pointer"); line.transform.SetParent(transform,false);
            pointer=line.AddComponent<LineRenderer>(); pointer.positionCount=2; pointer.startWidth=.004f; pointer.endWidth=.002f;
            var shader=Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null) pointer.sharedMaterial = new Material(shader) { color = Color.cyan };
            // XR poses often still contain (0,0,0) in Start. Hide until tracking settles.
            root.SetActive(false);
            var badge = new GameObject("Conversation status", typeof(RectTransform), typeof(Canvas));
            badge.transform.SetParent(transform, false);
            captionCanvas = badge.GetComponent<Canvas>(); captionCanvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)badge.transform).sizeDelta = new Vector2(650, 105);
            badge.transform.localScale = Vector3.one * .001f;
            badge.AddComponent<UnityEngine.UI.Image>().color = new Color(.025f,.045f,.08f,.85f);
            caption = Label(badge.transform, Showcase.Status, Vector2.zero, new Vector2(630,100), 21);
            badge.SetActive(false);
            if (Speech != null)
            {
                conversation = gameObject.AddComponent<QuestConversation>();
                conversation.Showcase = Showcase; conversation.Speech = Speech;
            }
        }
        public void RecenterPanel()
        {
            if (canvas == null || Showcase.Head == null || !HeadPoseReady()) return;
            var forward=Vector3.ProjectOnPlane(Showcase.Head.forward,Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            canvas.transform.position=Showcase.Head.position+forward*1.25f+Vector3.down*.25f;
            canvas.transform.rotation=Quaternion.LookRotation(forward);
            canvas.gameObject.SetActive(true);
            panelPlaced = true;
            dragging = false;
        }
        bool HeadPoseReady()
        {
            var head = Showcase.Head;
            float floor = head.parent != null ? head.parent.position.y : 0;
            if (head.position.y - floor < .35f) return false;
            if (!UnityEngine.XR.XRSettings.isDeviceActive) return true;
            var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
            return device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && tracked;
        }
        void Update()
        {
            if (pointer==null || Showcase.Head==null) return;
            if (!panelPlaced)
            {
                RecenterPanel();
                // Product launches without a dashboard covering the person.
                if (panelPlaced) canvas.gameObject.SetActive(false);
            }
            if (HeadPoseReady())
            {
                captionCanvas.gameObject.SetActive(!canvas.gameObject.activeSelf);
                var forward = Vector3.ProjectOnPlane(Showcase.Head.forward, Vector3.up).normalized;
                if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
                captionCanvas.transform.SetPositionAndRotation(Showcase.Head.position + forward * 1.5f + Vector3.down * .5f, Quaternion.LookRotation(forward));
            }
            bool tracked = Showcase.TryControllerRay(out var ray);
            pointer.SetPosition(0,ray.origin);
            bool overButton = TryGetButtonHit(ray, out var button, out var buttonHit);
            SetHovered(overButton ? button : null);
            pointer.SetPosition(1, overButton ? buttonHit : ray.GetPoint(3));
            bool grip = Showcase.IsRightGripHeld();
            Vector2 stick = Showcase.RightStick();
            if (tracked && grip && panelPlaced)
            {
                canvas.gameObject.SetActive(true);
                if (!dragging) BeginPanelDrag(ray);
                DragPanel(ray, stick.y * Time.unscaledDeltaTime);
            }
            else EndPanelDrag();
            if (panelPlaced && canvas.gameObject.activeSelf && !dragging && Vector3.Distance(canvas.transform.position,Showcase.Head.position)>3f) RecenterPanel();
        }
        public void BeginPanelDrag(Ray ray)
        {
            if (!panelPlaced) return;
            dragDistance = Mathf.Clamp(Vector3.Dot(canvas.transform.position - ray.origin, ray.direction), .6f, 2.3f);
            dragOffset = canvas.transform.position - ray.GetPoint(dragDistance);
            dragging = true;
        }
        public void DragPanel(Ray ray, float distanceDelta = 0)
        {
            if (!dragging || Showcase.Head == null) return;
            dragDistance = Mathf.Clamp(dragDistance + distanceDelta, .6f, 2.3f);
            var position = ray.GetPoint(dragDistance) + dragOffset;
            // Keep the controls reachable, including when the controller is lowered.
            position.y = Mathf.Clamp(position.y, Showcase.Head.position.y - .65f, Showcase.Head.position.y + .5f);
            canvas.transform.position = position;
            var forward = position - Showcase.Head.position; forward.y = 0;
            if (forward.sqrMagnitude > .01f) canvas.transform.rotation = Quaternion.LookRotation(forward);
        }
        public void EndPanelDrag() => dragging = false;
        public bool TryGetButtonHit(Ray ray, out QuestShowcaseButton button, out Vector3 point)
        {
            button = null; point = default;
            if (canvas == null || !canvas.gameObject.activeInHierarchy || buttons == null) return false;
            float nearest = 6f;
            foreach (var candidate in buttons)
            {
                if (candidate == null || !candidate.gameObject.activeInHierarchy) continue;
                var rect = (RectTransform)candidate.transform;
                if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distance) || distance > nearest) continue;
                var hit = ray.GetPoint(distance);
                Vector3 local = rect.InverseTransformPoint(hit);
                if (!rect.rect.Contains(new Vector2(local.x, local.y))) continue;
                nearest = distance; button = candidate; point = hit;
            }
            return button != null;
        }
        public bool TrySelectButton(Ray ray)
        {
            if (TryGetButtonHit(ray, out var button, out _))
            {
                SetHovered(button);
                button.Activate();
                return true;
            }
            // Consume clicks on empty panel space; never drop the avatar behind it.
            if (canvas == null || !canvas.gameObject.activeInHierarchy) return false;
            var rect = (RectTransform)canvas.transform;
            return new Plane(rect.forward, rect.position).Raycast(ray, out float distance) && distance < 6f &&
                rect.rect.Contains((Vector2)rect.InverseTransformPoint(ray.GetPoint(distance)));
        }
        void SetHovered(QuestShowcaseButton button)
        {
            if (hovered == button) return;
            if (hovered != null) hovered.GetComponent<UnityEngine.UI.Image>().color = new Color(.08f,.22f,.32f,1);
            hovered = button;
            if (hovered != null) hovered.GetComponent<UnityEngine.UI.Image>().color = new Color(.1f,.5f,.6f,1);
            if (pointer != null) { pointer.startColor = pointer.endColor = hovered != null ? Color.green : Color.cyan; }
        }
        void OnDisable() => EndPanelDrag();
        public void ToggleDetection()
        {
            Showcase.FollowDetectedPerson=!Showcase.FollowDetectedPerson;
            Showcase.SetStatus(Showcase.FollowDetectedPerson ? "Looking for a fully visible person; keep their head and feet in view." : "Position locked. Right trigger selects a new floor position.");
        }
        void OnStatus(string value) { if(status!=null) status.text=value; if(caption!=null) caption.text=value; }
        void OnTranscript(string value) { if(transcript!=null) transcript.text=value; }
        void OnSpeechError(SpeechError error) => OnStatus(error == SpeechError.Unavailable
            ? "No Android speech service on this headset. Live recognition needs a supported speech engine; samples are not microphone input."
            : SpeechInput.Describe(error));
        void OnListening() => OnStatus(Speech.IsMock ? "EDITOR MOCK: no real microphone recognition" : "Listening in "+SpeechLanguages.Name(Speech.Language)+". Speak, then pause to sign.");
        void OnMicrophone()
        {
            if (Speech == null) { OnStatus("Speech input is not configured."); return; }
            if (conversation != null) conversation.SetAutomatic(false, false);
            if (!Speech.IsListening)
            {
                if (!Showcase.HasPlacement) Showcase.PlaceAhead();
                Showcase.Translator?.StopSigning();
            }
            Speech.Toggle();
        }
        void OnDestroy()
        {
            if (Showcase!=null) { Showcase.StatusChanged-=OnStatus; Showcase.MicrophoneRequested-=OnMicrophone; Showcase.DetectionToggleRequested-=ToggleDetection; Showcase.RecenterRequested-=RecenterPanel; if(Showcase.Translator!=null) Showcase.Translator.OnTranslationError-=OnStatus; }
            if (Speech!=null) { Speech.OnError-=OnSpeechError; Speech.OnListeningStarted-=OnListening; Speech.OnFinalResult-=OnTranscript; Speech.OnPartialResult-=OnTranscript; }
            if(pointer!=null && pointer.sharedMaterial!=null) Destroy(pointer.sharedMaterial);
        }
        static TMP_Text Label(Transform parent,string text,Vector2 position,Vector2 size,int fontSize)
        {
            var go=new GameObject("Label",typeof(RectTransform),typeof(TextMeshProUGUI)); go.transform.SetParent(parent,false);
            var rect=(RectTransform)go.transform; rect.anchoredPosition=position; rect.sizeDelta=size;
            var label=go.GetComponent<TextMeshProUGUI>(); label.text=text; label.fontSize=fontSize; label.color=Color.white; label.alignment=TextAlignmentOptions.Center; label.raycastTarget=false;
            return label;
        }
        static void Button(Transform parent,string text,float x,float y,System.Action action)
        {
            var go=new GameObject(text,typeof(RectTransform),typeof(Image),typeof(BoxCollider),typeof(QuestShowcaseButton)); go.transform.SetParent(parent,false);
            var rect=(RectTransform)go.transform; rect.sizeDelta=new Vector2(225,60); rect.anchoredPosition=new Vector2(x,y);
            go.GetComponent<Image>().color=new Color(.08f,.22f,.32f,1);
            go.GetComponent<BoxCollider>().size=new Vector3(225,60,15);
            go.GetComponent<QuestShowcaseButton>().Click=action;
            Label(go.transform,text,Vector2.zero,new Vector2(217,56),23);
        }
    }
}
