using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Settings for recording a demo video.
//
// While the game runs, an object named "DEMO_SETTINGS" appears at the top of the Hierarchy
// (under DontDestroyOnLoad). Tick "Hide Skip Buttons" on it and every Skip button becomes
// invisible. The choice is remembered on this computer, so it is still ticked the next time
// you press Play; nothing has to be saved in the scene.
//
// The hidden buttons can still be used from the keyboard: the Skip Key (F8) presses the Skip
// button that would be on screen, so a recording never gets stuck.
public class DemoRecordingMode : MonoBehaviour
{
    const string PrefKey = "DemoRecording.HideSkipButtons.v2";
    const string ShortDemoKey = "DemoRecording.ShortEarDemo.v1";

    [Header("Short demo")]
    [Tooltip("Short demo: login -> greeting (part 0-1) -> ear temperature (part 5-6) -> result screen. " +
             "Parts 2-4 and 7-9 are skipped. For a build, put this component on an object in the scene and tick it there.")]
    public bool shortEarTemperatureDemo = false;

    // True when the short ear-temperature demo is on (used by the story parts).
    public static bool ShortEarDemo => instance != null ? instance.shortEarTemperatureDemo : PlayerPrefs.GetInt(ShortDemoKey, 0) == 1;
    bool lastShortSaved;

    [Header("Demo buttons, same idea on both hands (only while the short demo is on)")]
    [Tooltip("Trigger = click, upper button (B / Y) = skip, lower button = emotion: right A = up one zone, left X = down one zone. " +
             "In the demo A no longer clicks and A / X no longer reset the height.")]
    public bool emotionControlsOnController = true;
    [Tooltip("Keyboard keys for the same thing on the computer.")]
    public KeyCode emotionUpKey = KeyCode.PageUp;
    public KeyCode emotionDownKey = KeyCode.PageDown;
    [Tooltip("How much one press changes the tension (2.5 = one zone: calm / uneasy / crying / meltdown).")]
    public float emotionStep = 2.5f;
    bool rightAWasDown, leftXWasDown;
    float nextEmotionPress;

    [Tooltip("Ticked = every Skip button is invisible (for recording a demo video). Remembered between plays.")]
    public bool hideSkipButtons = true;
    [Tooltip("A button counts as a Skip button when its object name contains this (capital letters do not matter).")]
    public string skipNameContains = "skip";
    [Tooltip("While the buttons are hidden, this key presses the Skip button that would be showing.")]
    public KeyCode skipKey = KeyCode.F8;

    public enum ControllerButton { None, RightB, RightA, LeftY, LeftX, BOrY }
    [Tooltip("This Quest controller button presses the Skip button that is showing (hidden or not). None = off.")]
    public ControllerButton skipControllerButton = ControllerButton.BOrY;
    [Tooltip("Seconds after a controller skip before the next one counts (so one press never skips two steps).")]
    public float skipControllerCooldown = 0.6f;

    static DemoRecordingMode instance;
    readonly List<Button> buttons = new List<Button>();
    float nextScan;
    bool lastSaved;
    bool controllerWasDown;
    float nextControllerSkip;
    readonly List<UnityEngine.XR.InputDevice> xrDevices = new List<UnityEngine.XR.InputDevice>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null)
            return;
        instance = FindObjectOfType<DemoRecordingMode>();
        if (instance != null)
            return;   // placed in the scene by hand: its own tick box is used
        GameObject go = new GameObject("DEMO_SETTINGS");
        instance = go.AddComponent<DemoRecordingMode>();
        instance.hideSkipButtons = PlayerPrefs.GetInt(PrefKey, 1) == 1;   // hidden unless it was unticked on this device
        instance.lastSaved = instance.hideSkipButtons;
        instance.shortEarTemperatureDemo = PlayerPrefs.GetInt(ShortDemoKey, 0) == 1;
        instance.lastShortSaved = instance.shortEarTemperatureDemo;
        DontDestroyOnLoad(go);
        Debug.Log($"[DemoRecording] Hide Skip Buttons = {instance.hideSkipButtons} (change it on the 'DEMO_SETTINGS' object in the Hierarchy while playing).");
    }

    void LateUpdate()
    {
        if (shortEarTemperatureDemo != lastShortSaved)
        {
            lastShortSaved = shortEarTemperatureDemo;
            PlayerPrefs.SetInt(ShortDemoKey, shortEarTemperatureDemo ? 1 : 0);
            PlayerPrefs.Save();
            Debug.Log($"[DemoRecording] Short ear-temperature demo = {shortEarTemperatureDemo}");
        }

        if (hideSkipButtons != lastSaved)
        {
            lastSaved = hideSkipButtons;
            PlayerPrefs.SetInt(PrefKey, hideSkipButtons ? 1 : 0);
            PlayerPrefs.Save();
            nextScan = 0f;
            Debug.Log($"[DemoRecording] Hide Skip Buttons = {hideSkipButtons}");
        }

        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + 0.25f;
            buttons.Clear();
            if (!string.IsNullOrEmpty(skipNameContains))
            {
                foreach (Button button in FindObjectsOfType<Button>(true))
                {
                    if (button != null && button.name.IndexOf(skipNameContains, System.StringComparison.OrdinalIgnoreCase) >= 0)
                        buttons.Add(button);
                }
            }
        }

        foreach (Button button in buttons)
        {
            if (button == null)
                continue;
            CanvasGroup group = button.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (!hideSkipButtons)
                    continue;
                group = button.gameObject.AddComponent<CanvasGroup>();
            }
            group.alpha = hideSkipButtons ? 0f : 1f;
            group.blocksRaycasts = !hideSkipButtons;
            group.interactable = !hideSkipButtons;
        }

        if (ShortEarDemo)
            UpdateEmotionControls();

        bool controllerSkip = ControllerSkipPressed();
        if ((hideSkipButtons && SkipKeyPressed()) || controllerSkip)
        {
            foreach (Button button in buttons)
            {
                if (button != null && button.isActiveAndEnabled)
                {
                    // Written down, and not allowed before the student has tried (unless the
                    // network is stuck): see SkipAudit.
                    if (SkipAudit.TryKeySkip(button, controllerSkip ? "控制器" : "F8"))
                        button.onClick.Invoke();
                    break;
                }
            }
        }
    }

    // ---- Demo emotion control -----------------------------------------------------------
    void UpdateEmotionControls()
    {
        int dir = 0;
        if (KeyPressed(emotionUpKey)) dir = 1;
        else if (KeyPressed(emotionDownKey)) dir = -1;

        if (emotionControlsOnController)
        {
            bool up = ButtonClicked(UnityEngine.XR.InputDeviceCharacteristics.Right, UnityEngine.XR.CommonUsages.primaryButton, ref rightAWasDown);   // right A
            bool down = ButtonClicked(UnityEngine.XR.InputDeviceCharacteristics.Left, UnityEngine.XR.CommonUsages.primaryButton, ref leftXWasDown);  // left X
            if (up) dir = 1;
            else if (down) dir = -1;
        }

        if (dir == 0 || Time.unscaledTime < nextEmotionPress)
            return;
        nextEmotionPress = Time.unscaledTime + 0.4f;
        StartCoroutine(SendEmotionChange(dir * Mathf.Abs(emotionStep)));
    }

    bool ButtonClicked(UnityEngine.XR.InputDeviceCharacteristics side, UnityEngine.XR.InputFeatureUsage<bool> usage, ref bool wasDown)
    {
        UnityEngine.XR.InputDevices.GetDevicesWithCharacteristics(
            UnityEngine.XR.InputDeviceCharacteristics.Controller | side, xrDevices);
        bool down = false;
        foreach (UnityEngine.XR.InputDevice device in xrDevices)
            if (device.TryGetFeatureValue(usage, out bool pressed) && pressed)
                down = true;
        bool clicked = down && !wasDown;
        wasDown = down;
        return clicked;
    }

    System.Collections.IEnumerator SendEmotionChange(float delta)
    {
        RunAI_Network network = FindObjectOfType<RunAI_Network>();
        string baseUrl = network != null ? (network.serverBaseUrl ?? "").TrimEnd('/') : "";
        if (string.IsNullOrEmpty(baseUrl))
        {
            Debug.LogWarning("[DemoRecording] Emotion change: the backend is not connected.");
            yield break;
        }
        string body = "{\"delta\":" + delta.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                      ",\"scenarioStepId\":\"" + ScenarioProgress.Current + "\"}";
        using (UnityEngine.Networking.UnityWebRequest req = new UnityEngine.Networking.UnityWebRequest(baseUrl + "/api/demo/tension", "POST"))
        {
            req.uploadHandler = new UnityEngine.Networking.UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 5;
            yield return req.SendWebRequest();
            if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("[DemoRecording] Emotion change failed: " + req.error + " (is the backend the new version?)");
                yield break;
            }
            string json = req.downloadHandler.text;
            AudioAnalysisResponse response = null;
            try { response = JsonUtility.FromJson<AudioAnalysisResponse>(json); } catch { }
            AudioUploader uploader = FindObjectOfType<AudioUploader>();
            if (response != null && uploader != null)
                uploader.InjectDemoResponse(response, json);
            Debug.Log($"[DemoRecording] Emotion {(delta > 0 ? "up" : "down")}: tension {response?.tension:0.0}, {response?.ResolvedKidEmotionState}");
        }
    }

    // The chosen controller button, only the moment it goes down.
    bool ControllerSkipPressed()
    {
        if (skipControllerButton == ControllerButton.None)
            return false;
        // BOrY: the upper button on whichever controller is in use (B on the right, Y on the left),
        // so it also works with only one controller.
        bool both = skipControllerButton == ControllerButton.BOrY;
        bool right = skipControllerButton == ControllerButton.RightA || skipControllerButton == ControllerButton.RightB;
        bool upper = both || skipControllerButton == ControllerButton.RightB || skipControllerButton == ControllerButton.LeftY;
        UnityEngine.XR.InputDeviceCharacteristics hand = UnityEngine.XR.InputDeviceCharacteristics.Controller |
            (both ? UnityEngine.XR.InputDeviceCharacteristics.HeldInHand
                : right ? UnityEngine.XR.InputDeviceCharacteristics.Right : UnityEngine.XR.InputDeviceCharacteristics.Left);
        UnityEngine.XR.InputDevices.GetDevicesWithCharacteristics(hand, xrDevices);
        bool down = false;
        foreach (UnityEngine.XR.InputDevice device in xrDevices)
        {
            if (device.TryGetFeatureValue(upper ? UnityEngine.XR.CommonUsages.secondaryButton : UnityEngine.XR.CommonUsages.primaryButton, out bool pressed) && pressed)
                down = true;
        }
        bool clicked = down && !controllerWasDown && Time.unscaledTime >= nextControllerSkip;
        controllerWasDown = down;
        if (clicked)
        {
            nextControllerSkip = Time.unscaledTime + Mathf.Max(0f, skipControllerCooldown);
            Debug.Log($"[DemoRecording] Skip pressed on the controller ({skipControllerButton})");
        }
        return clicked;
    }

    bool SkipKeyPressed() => KeyPressed(skipKey);

    static bool KeyPressed(KeyCode keyCode)
    {
        if (keyCode == KeyCode.None)
            return false;
#if ENABLE_INPUT_SYSTEM
        UnityEngine.InputSystem.Keyboard keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard == null)
            return false;
        foreach (UnityEngine.InputSystem.Controls.KeyControl key in keyboard.allKeys)
        {
            if (key != null && key.wasPressedThisFrame && string.Equals(key.keyCode.ToString(), keyCode.ToString(), System.StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(keyCode);
#else
        return false;
#endif
    }
}
