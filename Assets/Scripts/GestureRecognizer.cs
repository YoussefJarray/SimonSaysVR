using System;
using System.Collections.Generic;
using TMPro;
using Unity.InferenceEngine;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

/// Runs gesture_model_mine.onnx on the XR Hands joints and prints the gesture in front of the headset.
/// The model was trained on MediaPipe webcam landmarks, so the 26 XR joints are mapped to MediaPipe's 21
/// (Palm and the four finger Metacarpals are dropped) and expressed in the headset camera's frame.
public class GestureRecognizer : MonoBehaviour
{
    [Header("Model")]
    public ModelAsset modelAsset;
    public TextAsset classesFile;

    [Header("Hand")]
    public Handedness hand = Handedness.Right;
    [Tooltip("If the chosen hand isn't tracked but the other one is, use the other one.")]
    public bool autoSwitchHand = true;
    [Range(0f, 1f)] public float minConfidence = 0.5f;
    [Min(1)] public int smoothFrames = 5;

    [Header("Input (emulates the webcam view the model was trained on)")]
    [Tooltip("ON: project the joints through a virtual camera at your head that looks at the wrist (perspective, like the webcam). OFF: old behaviour (joints in the headset frame, orthographic).")]
    public bool webcamStyle = true;
    [Tooltip("Scales the depth (z) part. 1 = real depth, 0 = flat. MediaPipe's z is rough, so try 0 - 1 if gestures flicker.")]
    [Range(0f, 2f)] public float zScale = 1f;

    [Header("Tracked-hand highlight")]
    public bool highlightHand = true;
    public float markerSize = 0.05f;
    public float markerTextSize = 0.3f;

    [Header("On-screen text (created automatically if left empty)")]
    public TMP_Text label;
    public float textDistance = 1f;
    public float textHeight = -0.25f;
    public float fontSize = 0.6f;

    static readonly XRHandJointID[] Map =
    {
        XRHandJointID.Wrist,
        XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip,
        XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip,
        XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip,
        XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip,
        XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip,
    };

    static readonly string[] DefaultClasses =
        { "palm", "l", "fist", "fist_moved", "thumb", "index", "ok", "palm_moved", "c", "down" };

    Worker worker;
    string[] classes;
    XRHandSubsystem subsystem;
    XROrigin xrOrigin;
    Camera cam;
    readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
    readonly Queue<float[]> history = new Queue<float[]>();
    readonly float[] input = new float[63];
    readonly Vector3[] pts = new Vector3[21];
    string lastLogged = "";
    GameObject marker;
    TextMeshPro markerText;

    public string CurrentGesture { get; private set; }
    public float Confidence { get; private set; }
    public bool HandTracked { get; private set; }

    void Awake()
    {
        if (modelAsset == null)
        {
            Debug.LogError("GestureRecognizer: assign Model Asset (gesture_model_mine).");
            enabled = false;
            return;
        }
        worker = new Worker(ModelLoader.Load(modelAsset), BackendType.CPU);
        classes = classesFile != null
            ? classesFile.text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            : DefaultClasses;
    }

    void OnDestroy()
    {
        worker?.Dispose();
        if (marker != null) Destroy(marker);
        if (markerText != null) Destroy(markerText.gameObject);
    }

    bool EnsureRefs()
    {
        if (cam == null) cam = Camera.main;
        if (xrOrigin == null) xrOrigin = FindFirstObjectByType<XROrigin>();
        if (subsystem == null || !subsystem.running)
        {
            SubsystemManager.GetSubsystems(subsystems);
            subsystem = subsystems.Count > 0 ? subsystems[0] : null;
        }
        if (cam == null || xrOrigin == null || subsystem == null) return false;
        if (label == null) CreateLabel();
        return true;
    }

    void CreateLabel()
    {
        var go = new GameObject("GestureLabel");
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = new Vector3(0f, textHeight, textDistance);
        var t = go.AddComponent<TextMeshPro>();
        t.rectTransform.sizeDelta = new Vector2(10f, 2f);
        t.fontSize = fontSize;
        t.alignment = TextAlignmentOptions.Center;
        label = t;
    }

    void Update()
    {
        if (!EnsureRefs())
        {
            CurrentGesture = "";
            Confidence = 0f;
            HandTracked = false;
            if (label != null) Show("waiting for XR hands...", Color.gray);
            HideMarker();
            return;
        }

        XRHand h = PickHand(out Handedness used);
        if (!h.isTracked || !BuildInput(h))
        {
            history.Clear();
            CurrentGesture = "";
            Confidence = 0f;
            HandTracked = false;
            Show("no hand", Color.gray);
            HideMarker();
            return;
        }

        float[] p = Predict();
        history.Enqueue(p);
        while (history.Count > smoothFrames) history.Dequeue();

        var avg = new float[p.Length];
        foreach (var q in history)
            for (int i = 0; i < avg.Length; i++) avg[i] += q[i] / history.Count;

        int best = 0;
        for (int i = 1; i < avg.Length; i++) if (avg[i] > avg[best]) best = i;
        string name = best < classes.Length ? classes[best].Trim() : best.ToString();
        bool sure = avg[best] >= minConfidence;

        CurrentGesture = sure ? name : "";
        Confidence = avg[best];
        HandTracked = h.isTracked;

        Color col = sure ? Color.green : new Color(1f, 0.65f, 0f);
        Show($"{(used == Handedness.Right ? "R" : "L")}  {name}{(sure ? "" : "?")}  {avg[best] * 100f:0}%", col);
        ShowMarker(h, used, col);
        if (sure && name != lastLogged) { lastLogged = name; Debug.Log($"Gesture: {name} ({avg[best] * 100f:0}%)"); }
    }

    XRHand PickHand(out Handedness used)
    {
        XRHand want = hand == Handedness.Right ? subsystem.rightHand : subsystem.leftHand;
        used = hand;
        if (want.isTracked || !autoSwitchHand) return want;
        XRHand other = hand == Handedness.Right ? subsystem.leftHand : subsystem.rightHand;
        if (!other.isTracked) return want;
        used = hand == Handedness.Right ? Handedness.Left : Handedness.Right;
        return other;
    }

    Transform OriginSpace() => xrOrigin.TrackablesParent != null ? xrOrigin.TrackablesParent : xrOrigin.transform;

    void ShowMarker(XRHand h, Handedness used, Color c)
    {
        if (!highlightHand || !h.GetJoint(XRHandJointID.Palm).TryGetPose(out Pose palm)) { HideMarker(); return; }
        if (marker == null) CreateMarker();
        Transform space = OriginSpace();
        Vector3 p = space.TransformPoint(palm.position);

        marker.SetActive(true);
        marker.transform.position = p;
        marker.transform.localScale = Vector3.one * markerSize;
        marker.GetComponent<Renderer>().material.color = c;

        markerText.gameObject.SetActive(true);
        markerText.text = used == Handedness.Right ? "RIGHT" : "LEFT";
        markerText.color = c;
        markerText.fontSize = markerTextSize;
        Transform t = markerText.transform;
        t.position = p + space.up * (markerSize + 0.04f);
        t.rotation = Quaternion.LookRotation(t.position - cam.transform.position);
    }

    void HideMarker()
    {
        if (marker != null) marker.SetActive(false);
        if (markerText != null) markerText.gameObject.SetActive(false);
    }

    void CreateMarker()
    {
        marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "TrackedHandMarker";
        Destroy(marker.GetComponent<Collider>());

        var go = new GameObject("TrackedHandText");
        markerText = go.AddComponent<TextMeshPro>();
        markerText.rectTransform.sizeDelta = new Vector2(2f, 1f);
        markerText.alignment = TextAlignmentOptions.Center;
    }

    bool BuildInput(XRHand h)
    {
        Transform space = OriginSpace();
        for (int i = 0; i < 21; i++)
        {
            if (!h.GetJoint(Map[i]).TryGetPose(out Pose pose)) return false;
            pts[i] = space.TransformPoint(pose.position);
        }
        return webcamStyle ? BuildWebcam(space) : BuildHeadFrame();
    }

    bool BuildWebcam(Transform space)
    {
        Vector3 eye = cam.transform.position;
        Vector3 fwd = pts[0] - eye;
        float zw = fwd.magnitude;
        if (zw < 0.05f) return false;
        fwd /= zw;

        Vector3 right = Vector3.Cross(space.up, fwd);
        if (right.sqrMagnitude < 1e-4f) right = cam.transform.right;
        right.Normalize();
        Vector3 up = Vector3.Cross(fwd, right);

        float maxXY = 0f;
        for (int i = 0; i < 21; i++)
        {
            Vector3 d = pts[i] - eye;
            float z = Vector3.Dot(d, fwd);
            if (z < 0.02f) return false;
            float x = Vector3.Dot(d, right) / z;
            float y = -Vector3.Dot(d, up) / z;
            input[i * 3] = x;
            input[i * 3 + 1] = y;
            input[i * 3 + 2] = (z - zw) / zw * zScale;
            maxXY = Mathf.Max(maxXY, Mathf.Abs(x), Mathf.Abs(y));
        }
        maxXY += 1e-6f;
        for (int i = 0; i < 63; i++) input[i] /= maxXY;
        return true;
    }

    bool BuildHeadFrame()
    {
        Quaternion toHead = Quaternion.Inverse(cam.transform.rotation);
        float maxXY = 0f;
        for (int i = 0; i < 21; i++)
        {
            Vector3 v = toHead * (pts[i] - pts[0]);
            input[i * 3] = v.x;
            input[i * 3 + 1] = -v.y;
            input[i * 3 + 2] = v.z * zScale;
            maxXY = Mathf.Max(maxXY, Mathf.Abs(v.x), Mathf.Abs(v.y));
        }
        maxXY += 1e-6f;
        for (int i = 0; i < 63; i++) input[i] /= maxXY;
        return true;
    }

    float[] Predict()
    {
        using var inp = new Tensor<float>(new TensorShape(1, 63), input);
        worker.Schedule(inp);
        var output = worker.PeekOutput() as Tensor<float>;
        using var cpu = output.ReadbackAndClone();
        return cpu.DownloadToArray();
    }

    void Show(string s, Color c)
    {
        if (label == null) return;
        label.text = s;
        label.color = c;
    }
}