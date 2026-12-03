// Kings of Cricket — builds uGUI at runtime (no prefab wiring needed). Portrait reference 1080x1920.
// Brand palette: deep navy + gold, matching the Phase 1 web game.
using System;
using KingsOfCricket.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KingsOfCricket.UI
{
    public static class UIFactory
    {
        public static readonly Color Navy = new Color(.05f, .08f, .18f, .92f);
        public static readonly Color NavyLight = new Color(.12f, .17f, .32f, .95f);
        public static readonly Color Gold = new Color(1f, .78f, .18f);
        public static readonly Color Green = new Color(.18f, .75f, .38f);
        public static readonly Color Red = new Color(.9f, .25f, .25f);
        public static readonly Color Blue = new Color(.25f, .5f, .95f);
        public static readonly Color TextC = new Color(.95f, .96f, 1f);
        public static readonly Color Muted = new Color(.65f, .7f, .82f);

        static Font _font;
        static Sprite _round, _circle;
        public static Font Font => _font != null ? _font : (_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
        public static Sprite Round => _round != null ? _round : (_round = MaterialLibrary.RoundedSprite());
        public static Sprite Circle => _circle != null ? _circle : (_circle = MaterialLibrary.CircleSprite());

        public static Canvas Canvas(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 10;
            var s = go.AddComponent<CanvasScaler>();
            s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            s.referenceResolution = new Vector2(1080, 1920);
            s.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem));
                // Unity 6 projects default to the new Input System; use its UI module when present.
                var newModule = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
                if (newModule != null) es.AddComponent(newModule);
                else es.AddComponent<StandaloneInputModule>();
            }
            return c;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin = default, Vector2 offsetMax = default)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
            return rt;
        }

        /// <summary>Anchored box: anchor point (0..1), pivot same as anchor, fixed size, offset in reference pixels.</summary>
        public static RectTransform Box(string name, Transform parent, Vector2 anchor, Vector2 size, Vector2 pos)
        {
            var rt = Rect(name, parent, anchor, anchor);
            rt.pivot = anchor; rt.sizeDelta = size; rt.anchoredPosition = pos;
            return rt;
        }

        public static Image Panel(RectTransform rt, Color c, bool rounded = true)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.color = c;
            if (rounded) { img.sprite = Round; img.type = Image.Type.Sliced; }
            return img;
        }

        public static Text Label(Transform parent, string text, int size, Color c, TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Bold)
        {
            var rt = Rect("Text", parent, Vector2.zero, Vector2.one);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font; t.text = text; t.fontSize = size; t.color = c; t.alignment = align; t.fontStyle = style;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            var sh = rt.gameObject.AddComponent<Shadow>(); sh.effectColor = new Color(0, 0, 0, .55f); sh.effectDistance = new Vector2(2, -2);
            return t;
        }

        public static Button Button(Transform parent, string name, string text, Color bg, Vector2 anchor, Vector2 size, Vector2 pos, Action onClick, int fontSize = 40)
        {
            var rt = Box(name, parent, anchor, size, pos);
            var img = Panel(rt, bg);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors; colors.pressedColor = new Color(.75f, .75f, .75f); colors.disabledColor = new Color(.5f, .5f, .5f, .5f); b.colors = colors;
            Label(rt, text, fontSize, TextC);
            if (onClick != null) b.onClick.AddListener(() => onClick());
            return b;
        }

        public static void SetButtonText(Button b, string text) { var t = b.GetComponentInChildren<Text>(); if (t != null) t.text = text; }

        public static InputField Input(Transform parent, string name, string placeholder, Vector2 anchor, Vector2 size, Vector2 pos, bool password = false)
        {
            var rt = Box(name, parent, anchor, size, pos);
            var img = Panel(rt, new Color(1, 1, 1, .1f));
            var text = Label(rt, "", 42, TextC, TextAnchor.MiddleLeft, FontStyle.Normal);
            text.rectTransform.offsetMin = new Vector2(30, 0); text.rectTransform.offsetMax = new Vector2(-30, 0);
            text.raycastTarget = true; text.supportRichText = false;
            var ph = Label(rt, placeholder, 42, Muted, TextAnchor.MiddleLeft, FontStyle.Italic);
            ph.rectTransform.offsetMin = new Vector2(30, 0); ph.rectTransform.offsetMax = new Vector2(-30, 0);
            var f = rt.gameObject.AddComponent<InputField>();
            f.targetGraphic = img; f.textComponent = text; f.placeholder = ph;
            f.contentType = password ? InputField.ContentType.Password : InputField.ContentType.Alphanumeric;
            f.characterLimit = password ? 64 : 16;
            return f;
        }

        public static Slider Slider(Transform parent, string name, Vector2 anchor, Vector2 size, Vector2 pos, bool vertical)
        {
            var rt = Box(name, parent, anchor, size, pos);
            Panel(rt, new Color(0, 0, 0, .45f));
            var fillArea = Rect("FillArea", rt, Vector2.zero, Vector2.one, new Vector2(6, 6), new Vector2(-6, -6));
            var fill = Rect("Fill", fillArea, Vector2.zero, Vector2.one);
            var fillImg = Panel(fill, Gold);
            var handleArea = Rect("HandleArea", rt, Vector2.zero, Vector2.one, new Vector2(10, 10), new Vector2(-10, -10));
            var handle = Box("Handle", handleArea, new Vector2(.5f, .5f), new Vector2(56, 56), Vector2.zero);
            var hImg = handle.gameObject.AddComponent<Image>(); hImg.sprite = Circle; hImg.color = Color.white;
            var s = rt.gameObject.AddComponent<Slider>();
            s.fillRect = fill; s.handleRect = handle; s.targetGraphic = hImg;
            s.direction = vertical ? UnityEngine.UI.Slider.Direction.BottomToTop : UnityEngine.UI.Slider.Direction.LeftToRight;
            s.minValue = 0; s.maxValue = 1; s.value = 0.5f;
            return s;
        }

        public static Image Dot(Transform parent, string name, Vector2 anchor, float size, Vector2 pos, Color c)
        {
            var rt = Box(name, parent, anchor, new Vector2(size, size), pos);
            var img = rt.gameObject.AddComponent<Image>(); img.sprite = Circle; img.color = c; img.raycastTarget = false;
            return img;
        }
    }
}
