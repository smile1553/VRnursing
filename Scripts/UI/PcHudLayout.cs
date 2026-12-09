using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Computer version only (Windows / Mac, no headset). Quest and headset play are NOT touched.
//
// In the headset the floating display (prompt, dialogue, medical-record button, emotion bar,
// timer) sits close together in front of the eyes, which looks right there. On a flat screen
// it all ends up in the middle and covers Yaya, so here each piece is moved to an edge:
//   prompt box       top centre
//   dialogue box     bottom centre (like subtitles)
//   record button    top left
//   emotion bar      right side
//   breathing timer  left side
// Positions are in screen fractions (0 = left / bottom, 1 = right / top) and can be changed
// on the "PcHudLayout" object while playing.
[DefaultExecutionOrder(32000)]
public class PcHudLayout : MonoBehaviour
{
    [System.Serializable]
    public class Item
    {
        public string label;
        [Tooltip("Object name contains this (the floating canvas / object).")]
        public string nameContains;
        [Tooltip("Where on the screen (0..1, 0..1).")]
        public Vector2 screenPoint;
        [Tooltip("Which point of the item goes there (0,0 = its bottom-left, 1,1 = its top-right).")]
        public Vector2 itemPivot;
        [Tooltip("Size on the computer compared with the headset (1 = same, 1.5 = half again bigger).")]
        public float scale = 1f;
        [Tooltip("Make the box wider (text gets longer lines, letters keep their size). 1 = as in the headset.")]
        public float widen = 1f;
        [Tooltip("On: moved to Screen Point. Off: stays where the story puts it, only made bigger (quiz, cards, end screen).")]
        public bool moveToScreenPoint = true;
        [Tooltip("Centre left-right by the biggest panel only (not by text or tags sticking out), so the box itself sits in the middle.")]
        public bool alignByMainPanel = true;
        [Tooltip("Extra shift after placing (screen fraction, + = right / up).")]
        public Vector2 nudge;
        public bool enabled = true;
    }

    [Tooltip("Field of view on the computer (degrees, up-down). Wider = more of the room visible. 0 = leave as it is.")]
    public float fieldOfView = 0f;
    [Tooltip("Makes every piece bigger on the computer screen (multiplies each item's Scale). The headset sizes look small on a flat screen.")]
    public float hudScale = 1.5f;
    [Tooltip("Computer: show the breathing timer as a round stopwatch on the right, above the emotion bar (green ring fills over the minute, 00:06 / 01:00 in the middle), instead of the headset's floating timer.")]
    public bool timerBarUnderTask = true;
    [Tooltip("Size of the round stopwatch (pixels on a 1920x1080 screen).")]
    public float timerDialSize = 140f;
    [Tooltip("Gap between the stopwatch and the emotion bar below it (pixels on a 1920x1080 screen).")]
    public float timerDialGap = 14f;
    [Tooltip("Space kept free at the screen edges (screen fraction).")]
    public float edgeMargin = 0.02f;
    [Tooltip("A moved box is never wider than this part of the screen; if it would be, it is made narrower (then smaller) so nothing is cut off.")]
    [Range(0.5f, 1f)] public float maxBoxWidth = 0.94f;
    [Tooltip("Text in moved boxes wraps onto more lines and shrinks a little if needed, so it stays inside its box.")]
    public bool keepTextInsideBox = true;

    public List<Item> items = new List<Item>
    {
        new Item { label = "提示框", nameContains = "Instruction_Canvas", screenPoint = new Vector2(0.5f, 0.92f), itemPivot = new Vector2(0.5f, 1f), scale = 1.35f, widen = 1.2f },
        new Item { label = "對話框", nameContains = "Dialogue_Canva", screenPoint = new Vector2(0.5f, 0.03f), itemPivot = new Vector2(0.5f, 0f), scale = 1f, widen = 1.5f },
        new Item { label = "病歷表按鈕", nameContains = "MedicalRecord_HUD_Canvas", screenPoint = new Vector2(0.02f, 0.70f), itemPivot = new Vector2(0f, 1f), scale = 1.1f },
        new Item { label = "情緒條", nameContains = "EmotionMeter_Canvas", screenPoint = new Vector2(0.98f, 0.70f), itemPivot = new Vector2(1f, 1f), scale = 0.85f },
        // Only made bigger on the computer (they stay where the story puts them).
        new Item { label = "考題", nameContains = "QuizCanvas", scale = 1.35f, moveToScreenPoint = false },
        new Item { label = "拉耳朵提示卡", nameContains = "Part6_EarPullCard", scale = 1.35f, moveToScreenPoint = false },
        new Item { label = "耳溫結果卡", nameContains = "EarThermometer_ReadingCard", scale = 1.35f, moveToScreenPoint = false },
        new Item { label = "血壓卡", nameContains = "Part9_BloodPressureCard", scale = 1.35f, moveToScreenPoint = false },
        new Item { label = "結算畫面", nameContains = "EndScreen_Canvas", scale = 1.35f, moveToScreenPoint = false },
        // The round breathing timer is hidden on the computer; a timer bar under the task box shows it instead.
        new Item { label = "計時器", nameContains = "Timer", screenPoint = new Vector2(0.02f, 0.55f), itemPivot = new Vector2(0f, 0.5f), scale = 0.8f, enabled = false },
    };

    static PcHudLayout instance;
    readonly Dictionary<Item, List<Transform>> found = new Dictionary<Item, List<Transform>>();
    float nextScan;
    bool fovApplied;
    readonly Vector3[] corners = new Vector3[4];
    // Size each piece had before we scaled it; if the piece still has the size we gave it last
    // frame, nothing else changed it, so start again from its own size (no growing every frame).
    readonly Dictionary<Transform, Vector3> baseScale = new Dictionary<Transform, Vector3>();
    readonly Dictionary<Transform, Vector3> writtenScale = new Dictionary<Transform, Vector3>();

    public static bool IsComputerWithoutHeadset =>
        !Application.isMobilePlatform && !UnityEngine.XR.XRSettings.isDeviceActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (Application.isMobilePlatform || FindObjectOfType<PcHudLayout>() != null)
            return;
        GameObject go = new GameObject("PcHudLayout");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PcHudLayout>();
    }

    void LateUpdate()
    {
        if (!IsComputerWithoutHeadset)
            return;
        Camera cam = Camera.main;
        if (cam == null)
            return;

        if (!fovApplied && fieldOfView > 1f)
        {
            cam.fieldOfView = fieldOfView;
            fovApplied = true;
            Debug.Log($"[PcHudLayout] Computer view: field of view {fieldOfView:0}.");
        }

        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + 1f;
            Scan(cam.transform);
        }

        float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float tanH = tanV * cam.aspect;
        if (Screen.width != lastScreenW || Screen.height != lastScreenH)
        {
            lastScreenW = Screen.width;
            lastScreenH = Screen.height;
            fitWiden.Clear();   // window size changed: fit again from the set values
            fitScale.Clear();
        }
        Transform taskBox = null;
        foreach (Item item in items)
        {
            if (item == null || !item.enabled || !found.TryGetValue(item, out List<Transform> list))
                continue;
            foreach (Transform t in list)
                if (t != null && t.gameObject.activeInHierarchy)
                {
                    if (!item.moveToScreenPoint)
                    {
                        Resize(t, item.scale);   // no hudScale: these are already big
                        continue;
                    }
                    float widenNow = fitWiden.TryGetValue(t, out float fw) ? fw : item.widen;
                    float scaleFit = fitScale.TryGetValue(t, out float fs) ? fs : 1f;
                    Resize(t, item.scale * hudScale * scaleFit);
                    Widen(t, widenNow);
                    FitToScreenWidth(cam.transform, t, widenNow, scaleFit, tanH);
                    if (keepTextInsideBox)
                        KeepTextInside(t);
                    Place(cam.transform, t, item, tanH, tanV);
                    if (taskBox == null && item.nameContains == "Instruction_Canvas")
                        taskBox = t;
                }
        }

        UpdateTimerBar(cam.transform, taskBox, tanH, tanV);
    }

    // ---------------- Timer bar under the task box (computer only) ----------------
    GameObject barRoot;
    RectTransform barRect;
    Image barFillRing;
    Text barText;
    Text barTotal;
    Canvas barCanvas;

    // Breathing timer on the computer: a round stopwatch on the right, just above the emotion
    // bar. The headset's floating ring timer is hidden while this one shows.
    void UpdateTimerBar(Transform cam, Transform taskBox, float tanH, float tanV)
    {
        MinimalRingTimer timer = null;
        bool timerShown = false;
        foreach (MinimalRingTimer t in FindTimers())
        {
            Transform ring = t.transform.Find("RingTimerCanvas");
            if (ring == null || !ring.gameObject.activeInHierarchy)
                continue;
            if (timerBarUnderTask)
            {
                Canvas c = ring.GetComponent<Canvas>();
                if (c != null)
                    c.enabled = false;   // hide the floating one; the stopwatch shows the time
            }
            timer = t;
            timerShown = true;
            break;
        }

        if (!timerBarUnderTask || !timerShown || timer == null)
        {
            if (barRoot != null)
                barRoot.SetActive(false);
            return;
        }

        if (barRoot == null)
            BuildTimerBar();
        barRoot.SetActive(true);

        float scale = barCanvas != null && barCanvas.scaleFactor > 0f ? barCanvas.scaleFactor : 1f;
        float screenW = Screen.width / scale, screenH = Screen.height / scale;
        float size = Mathf.Max(60f, timerDialSize);

        // Default: top right, under the task box. With the emotion bar on screen: centred over it.
        float centreX = screenW * (1f - Mathf.Clamp01(edgeMargin)) - size * 0.5f;
        float bottomY = screenH * 0.70f + timerDialGap;   // from the screen bottom
        Transform meter = FirstFound("EmotionMeter_Canvas");
        if (meter != null && TryGetVisibleViewRect(cam, meter, out Rect m))
        {
            centreX = (m.center.x / tanH + 1f) * 0.5f * screenW;
            bottomY = (m.yMax / tanV + 1f) * 0.5f * screenH + timerDialGap;
        }
        // Never under the task box: shrink to fit the space between it and the emotion bar.
        if (taskBox != null && TryGetVisibleViewRect(cam, taskBox, out Rect task))
        {
            float taskBottom = (task.yMin / tanV + 1f) * 0.5f * screenH;
            float room = taskBottom - 8f - bottomY;
            if (room < size)
                size = Mathf.Max(60f, room);
        }
        centreX = Mathf.Clamp(centreX, size * 0.5f + 4f, screenW - size * 0.5f - 4f);
        barRect.anchoredPosition = new Vector2(centreX, bottomY + size * 0.5f);
        barRect.sizeDelta = new Vector2(size, size);
        barRect.localScale = Vector3.one;

        float duration = Mathf.Max(0.01f, timer.duration);
        float elapsed = Mathf.Clamp(duration - timer.Remaining, 0f, duration);
        barFillRing.fillAmount = elapsed / duration;
        int e = Mathf.FloorToInt(elapsed);
        int d = Mathf.RoundToInt(duration);
        barText.text = $"{e / 60:00}:{e % 60:00}";
        barTotal.text = $"/ {d / 60:00}:{d % 60:00}";
        barText.fontSize = Mathf.RoundToInt(size * 0.25f);
        barTotal.fontSize = Mathf.RoundToInt(size * 0.12f);
    }

    Transform FirstFound(string nameContains)
    {
        foreach (var pair in found)
        {
            if (pair.Key == null || pair.Key.nameContains != nameContains || !pair.Key.enabled)
                continue;
            foreach (Transform t in pair.Value)
                if (t != null && t.gameObject.activeInHierarchy)
                    return t;
        }
        return null;
    }

    MinimalRingTimer[] timerCache = new MinimalRingTimer[0];
    float nextTimerScan;
    MinimalRingTimer[] FindTimers()
    {
        if (Time.unscaledTime >= nextTimerScan)
        {
            nextTimerScan = Time.unscaledTime + 1f;
            timerCache = FindObjectsOfType<MinimalRingTimer>();
        }
        return timerCache;
    }

    void BuildTimerBar()
    {
        barRoot = new GameObject("PcStopwatch", typeof(RectTransform));
        barRoot.transform.SetParent(transform, false);
        barCanvas = barRoot.AddComponent<Canvas>();
        barCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        barCanvas.sortingOrder = 50;
        CanvasScaler scaler = barRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Sprite disc = MakeCircle(256);
        Sprite ring = MakeRing(256, 0.80f, 0.94f);
        Font font = null;
        try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }

        // White face (a little see-through), grey track, green ring that fills clockwise from 12.
        Image face = NewImg("Face", barRoot.transform, disc, new Color(1f, 1f, 1f, 0.93f));
        barRect = face.rectTransform;
        barRect.anchorMin = barRect.anchorMax = Vector2.zero;   // positioned from the bottom-left
        barRect.pivot = new Vector2(0.5f, 0.5f);

        Image track = NewImg("Track", barRect, ring, new Color32(0xD3, 0xD1, 0xC7, 0xFF));
        Stretch(track.rectTransform);
        barFillRing = NewImg("Progress", barRect, ring, new Color32(0x1D, 0x9E, 0x75, 0xFF));
        Stretch(barFillRing.rectTransform);
        barFillRing.type = Image.Type.Filled;
        barFillRing.fillMethod = Image.FillMethod.Radial360;
        barFillRing.fillOrigin = (int)Image.Origin360.Top;
        barFillRing.fillClockwise = true;
        barFillRing.fillAmount = 0f;

        barText = NewText("Time", barRect, font, FontStyle.Bold, new Color32(0x2C, 0x2C, 0x2A, 0xFF));
        RectTransform tr = barText.rectTransform;
        tr.anchorMin = new Vector2(0f, 0.42f);
        tr.anchorMax = new Vector2(1f, 0.72f);
        tr.offsetMin = tr.offsetMax = Vector2.zero;

        barTotal = NewText("Total", barRect, font, FontStyle.Normal, new Color32(0x5F, 0x5E, 0x5A, 0xFF));
        RectTransform tt = barTotal.rectTransform;
        tt.anchorMin = new Vector2(0f, 0.26f);
        tt.anchorMax = new Vector2(1f, 0.42f);
        tt.offsetMin = tt.offsetMax = Vector2.zero;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    static Text NewText(string name, Transform parent, Font font, FontStyle style, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Text text = go.AddComponent<Text>();
        text.font = font;
        text.fontStyle = style;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;   // never cut "00:06" in half
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    // A ring (inner and outer radius as part of the half size), soft edges.
    static Sprite MakeRing(int res, float inner, float outer)
    {
        Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
        float rad = res * 0.5f;
        float rIn = rad * inner, rOut = rad * outer;
        Color32[] px = new Color32[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - rad) * (x + 0.5f - rad) + (y + 0.5f - rad) * (y + 0.5f - rad));
                float a = Mathf.Clamp01(rOut - d) * Mathf.Clamp01(d - rIn);
                px[y * res + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0f, 0f, res, res), new Vector2(0.5f, 0.5f), res);
    }

    static Image NewImg(string name, Transform parent, Sprite sprite, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Sprite MakeCircle(int res)
    {
        Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
        float rad = res * 0.5f;
        Color32[] px = new Color32[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - rad) * (x + 0.5f - rad) + (y + 0.5f - rad) * (y + 0.5f - rad));
                px[y * res + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(rad - d) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0f, 0f, res, res), new Vector2(0.5f, 0.5f), res);
    }

    // Floating pieces in front of the camera whose name matches (root objects of that piece only).
    void Scan(Transform cam)
    {
        foreach (Item item in items)
        {
            if (item == null || string.IsNullOrEmpty(item.nameContains))
                continue;
            List<Transform> list = new List<Transform>();
            foreach (Canvas canvas in FindObjectsOfType<Canvas>(true))
            {
                if (canvas == null || canvas.renderMode != RenderMode.WorldSpace)
                    continue;
                Transform t = NamedAncestor(canvas.transform, item.nameContains);
                if (t != null && !list.Contains(t) && (!item.moveToScreenPoint || IsHeadLocked(cam, t)))
                    list.Add(t);
            }
            found[item] = list;
        }
    }

    static Transform NamedAncestor(Transform t, string nameContains)
    {
        for (Transform p = t; p != null; p = p.parent)
            if (p.name.Contains(nameContains))
                return p;
        return null;
    }

    // Attached to the camera, or kept in front of it (emotion bar, timer) - not something in the room.
    static bool IsHeadLocked(Transform cam, Transform t)
    {
        if (t.IsChildOf(cam))
            return true;
        Vector3 local = cam.InverseTransformPoint(t.position);
        return local.z > 0.3f && local.z < 2f && Mathf.Abs(local.x) < local.z && Mathf.Abs(local.y) < local.z;
    }

    // Too wide for the screen (long task text, small window): first take back some of the
    // extra width, and only if that is not enough make the whole box smaller. Next frame uses
    // the new values, so it settles at once and does not keep shrinking.
    readonly Dictionary<Transform, float> fitWiden = new Dictionary<Transform, float>();
    readonly Dictionary<Transform, float> fitScale = new Dictionary<Transform, float>();
    int lastScreenW, lastScreenH;

    void FitToScreenWidth(Transform cam, Transform t, float widenNow, float scaleFit, float tanH)
    {
        if (!TryGetMainPanelViewRect(cam, t, out Rect panel) || tanH <= 0f)
            return;
        float part = panel.width / (2f * tanH);
        float limit = Mathf.Clamp(maxBoxWidth, 0.5f, 1f);
        if (part <= limit + 0.002f)
            return;
        float need = limit / part;
        if (widenNow * need >= 1f)
        {
            fitWiden[t] = widenNow * need;
        }
        else
        {
            float rest = need * Mathf.Max(1f, widenNow);
            fitWiden[t] = 1f;
            fitScale[t] = Mathf.Max(0.3f, scaleFit * rest);
        }
    }

    // Text wraps instead of running past the edge, and shrinks (to 60% at most) if the lines
    // do not fit in the box height.
    readonly Dictionary<TMP_Text, float> baseFontSize = new Dictionary<TMP_Text, float>();

    void KeepTextInside(Transform t)
    {
        foreach (TMP_Text text in t.GetComponentsInChildren<TMP_Text>(false))
        {
            if (text == null)
                continue;
            if (!baseFontSize.TryGetValue(text, out float size))
            {
                size = text.enableAutoSizing ? text.fontSizeMax : text.fontSize;
                baseFontSize[text] = size;
            }
            if (!text.enableWordWrapping)
                text.enableWordWrapping = true;
            if (text.overflowMode != TextOverflowModes.Overflow && text.overflowMode != TextOverflowModes.Truncate
                && text.overflowMode != TextOverflowModes.Ellipsis)
                continue;
            if (!text.enableAutoSizing || Mathf.Abs(text.fontSizeMax - size) > 0.01f)
            {
                text.enableAutoSizing = true;
                text.fontSizeMax = size;
                text.fontSizeMin = size * 0.6f;
            }
        }
    }

    // Wider box: the canvas and every wide piece inside it (panel, text) get wider, the scale
    // stays the same, so the letters keep their size and the text uses longer lines.
    readonly Dictionary<RectTransform, float> baseWidth = new Dictionary<RectTransform, float>();
    readonly Dictionary<RectTransform, float> writtenWidth = new Dictionary<RectTransform, float>();

    void Widen(Transform t, float factor)
    {
        if (Mathf.Abs(factor - 1f) < 0.001f || !(t is RectTransform root))
            return;
        float rootWidth = BaseWidthOf(root);
        if (rootWidth <= 1f)
            return;
        foreach (RectTransform rt in t.GetComponentsInChildren<RectTransform>(true))
        {
            bool stretched = Mathf.Abs(rt.anchorMax.x - rt.anchorMin.x) > 0.001f;
            if (stretched && rt != root)
                continue;   // follows its parent by itself
            float w = BaseWidthOf(rt);
            if (rt != root && w < rootWidth * 0.5f)
                continue;   // small things (icons, name tags) keep their width
            float target = w * factor;
            rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, target);
            writtenWidth[rt] = rt.rect.width;
        }
    }

    float BaseWidthOf(RectTransform rt)
    {
        float now = rt.rect.width;
        if (!baseWidth.TryGetValue(rt, out float b) || !writtenWidth.TryGetValue(rt, out float wrote) || Mathf.Abs(now - wrote) > 0.01f)
        {
            b = now;   // first time, or another script changed it
            baseWidth[rt] = b;
        }
        return b;
    }

    void Resize(Transform t, float factor)
    {
        Vector3 now = t.localScale;
        if (!baseScale.TryGetValue(t, out Vector3 baseline)
            || !writtenScale.TryGetValue(t, out Vector3 written)
            || (now - written).sqrMagnitude > 1e-12f)
        {
            baseline = now;   // first time, or another script set a new size this frame
            baseScale[t] = baseline;
        }
        Vector3 target = baseline * Mathf.Max(0.1f, factor);
        t.localScale = target;
        writtenScale[t] = target;
    }

    // Move the piece sideways / up-down (at the same distance) so its visible box lands on the
    // chosen screen point. Absolute target, so doing it every frame does not add up.
    void Place(Transform cam, Transform t, Item item, float tanH, float tanV)
    {
        if (!TryGetVisibleViewRect(cam, t, out Rect r))
            return;

        float margin = Mathf.Clamp01(edgeMargin);
        float u = Mathf.Clamp(item.screenPoint.x, margin, 1f - margin);
        float v = Mathf.Clamp(item.screenPoint.y, margin, 1f - margin);
        float targetX = (u * 2f - 1f) * tanH;
        float targetY = (v * 2f - 1f) * tanV;
        float nowX = Mathf.Lerp(r.xMin, r.xMax, item.itemPivot.x);
        if (item.alignByMainPanel && TryGetMainPanelViewRect(cam, t, out Rect panel))
            nowX = Mathf.Lerp(panel.xMin, panel.xMax, item.itemPivot.x);
        targetX += item.nudge.x * 2f * tanH;
        targetY += item.nudge.y * 2f * tanV;
        float nowY = Mathf.Lerp(r.yMin, r.yMax, item.itemPivot.y);

        float depth = cam.InverseTransformPoint(t.position).z;
        if (depth < 0.05f)
            return;
        Vector3 shift = cam.right * ((targetX - nowX) * depth) + cam.up * ((targetY - nowY) * depth);
        if (shift.sqrMagnitude > 1e-8f)
            t.position += shift;
    }

    // The biggest visible image (the box background), in view units.
    bool TryGetMainPanelViewRect(Transform cam, Transform root, out Rect rect)
    {
        rect = default;
        float best = 0f;
        foreach (Image img in root.GetComponentsInChildren<Image>(false))
        {
            if (img == null || !img.enabled || img.color.a < 0.02f)
                continue;
            img.rectTransform.GetWorldCorners(corners);
            float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
            bool ok = true;
            foreach (Vector3 c in corners)
            {
                Vector3 p = cam.InverseTransformPoint(c);
                if (p.z < 0.05f) { ok = false; break; }
                xMin = Mathf.Min(xMin, p.x / p.z);
                xMax = Mathf.Max(xMax, p.x / p.z);
                yMin = Mathf.Min(yMin, p.y / p.z);
                yMax = Mathf.Max(yMax, p.y / p.z);
            }
            float area = (xMax - xMin) * (yMax - yMin);
            if (ok && area > best)
            {
                best = area;
                rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            }
        }
        return best > 1e-6f;
    }

    // The box around everything that is drawn (images and text), in view units (x / z, y / z).
    bool TryGetVisibleViewRect(Transform cam, Transform root, out Rect rect)
    {
        rect = default;
        bool any = false;
        float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
        foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
        {
            if (g == null || !g.enabled || g.color.a < 0.02f)
                continue;
            g.rectTransform.GetWorldCorners(corners);
            foreach (Vector3 c in corners)
            {
                Vector3 p = cam.InverseTransformPoint(c);
                if (p.z < 0.05f)
                    return false;
                xMin = Mathf.Min(xMin, p.x / p.z);
                xMax = Mathf.Max(xMax, p.x / p.z);
                yMin = Mathf.Min(yMin, p.y / p.z);
                yMax = Mathf.Max(yMax, p.y / p.z);
                any = true;
            }
        }
        if (!any)
            return false;
        rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        return rect.width > 0.0005f && rect.height > 0.0005f;
    }
}
