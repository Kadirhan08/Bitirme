using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(-40)]
public class HeadHud : MonoBehaviour
{
    [Tooltip("HUD'un başa uzaklığı (metre). Yakın olunca göz yorulur, uzak olunca kubbe/panelle karışır.")]
    [Range(0.6f, 2.5f)] public float distance = 1.3f;
    [Tooltip("Kamera yoksa (ör. sahne testinde) kullanılacak baş")]
    public Transform headOverride;

    public static HeadHud Instance { get; private set; }
    public Transform Root { get; private set; }
    public Pose HeadPose { get; private set; } = Pose.identity;

    static Font font;
    public static Font Font => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

    public static HeadHud Ensure()
    {
        if (Instance != null) return Instance;
        var found = FindObjectOfType<HeadHud>();
        if (found != null) { found.Init(); return found; }
        var go = new GameObject("HeadHud");
        return go.AddComponent<HeadHud>();
    }

    void Awake() { Init(); }

    void Init()
    {
        if (Instance == this) return;
        Instance = this;
        if (Root == null) Root = new GameObject("HudRoot").transform;
    }

    void OnEnable() { Application.onBeforeRender += Follow; }
    void OnDisable() { Application.onBeforeRender -= Follow; }
    void LateUpdate() { Follow(); }

    void Follow()
    {
        if (Root == null) return;
        HeadPose = ComputeHeadPose();
        Root.SetPositionAndRotation(HeadPose.position, HeadPose.rotation);
    }

    readonly List<Camera> cams = new List<Camera>();
    Pose ComputeHeadPose()
    {
        if (headOverride != null) return new Pose(headOverride.position, headOverride.rotation);
        cams.Clear();
        foreach (var c in Camera.allCameras)
            if (c.cameraType == CameraType.Game && c.enabled && c.targetTexture == null) cams.Add(c);
        if (cams.Count == 0) return HeadPose;
        Vector3 p = Vector3.zero;
        foreach (var c in cams) p += c.transform.position;
        return new Pose(p / cams.Count, cams[0].transform.rotation);
    }

    public Vector3 LocalPosition(float yawDeg, float pitchDeg, float dist = -1f)
    {
        if (dist <= 0f) dist = distance;
        return Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward * dist;
    }

    public void Place(Transform t, float yawDeg, float pitchDeg, float dist = -1f)
    {
        t.SetParent(Root, false);
        Vector3 lp = LocalPosition(yawDeg, pitchDeg, dist);
        t.localPosition = lp;
        t.localRotation = Quaternion.LookRotation(lp.normalized, Vector3.up);
    }

    public float AngleToMeters(float deg, float dist = -1f) =>
        2f * (dist > 0f ? dist : distance) * Mathf.Tan(deg * 0.5f * Mathf.Deg2Rad);

    public GazeButton CreateButton(string name, string label, float yawDeg, float pitchDeg, float widthDeg = 14f, float heightDeg = 4.5f)
    {
        var go = new GameObject(name);
        Place(go.transform, yawDeg, pitchDeg);
        var b = go.AddComponent<GazeButton>();
        b.Build(label, AngleToMeters(widthDeg), AngleToMeters(heightDeg));
        return b;
    }

    public TextMesh CreateText(string name, float yawDeg, float pitchDeg, TextAnchor anchor, float charDeg = 1.1f)
    {
        var go = new GameObject(name);
        Place(go.transform, yawDeg, pitchDeg);
        return MakeText(go, anchor, AngleToMeters(charDeg));
    }

    public static TextMesh MakeText(GameObject go, TextAnchor anchor, float charHeightMeters)
    {
        var t = go.AddComponent<TextMesh>();
        t.font = Font;
        go.GetComponent<MeshRenderer>().sharedMaterial = Font.material;
        t.fontSize = 64;
        t.characterSize = charHeightMeters / 6.4f;
        t.anchor = anchor;
        t.alignment = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.LowerLeft
            ? TextAlignment.Left : anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight
            ? TextAlignment.Right : TextAlignment.Center;
        t.color = Color.white;
        return t;
    }
}

public class HudMenu
{
    public readonly List<GazeButton> Buttons = new List<GazeButton>();
    public bool Visible { get; private set; }
    readonly HeadHud hud;
    readonly Transform group;

    public HudMenu(HeadHud hud, string name)
    {
        this.hud = hud;
        group = new GameObject(name).transform;
        group.SetParent(hud.Root, false);
        group.gameObject.SetActive(false);
    }

    public GazeButton Add(string label, System.Action onSelect, int index, int columns, float yaw0, float pitch0,
                          float widthDeg = 16f, float heightDeg = 4.5f, float gapDeg = 1.2f)
    {
        int row = index / columns, col = index % columns;
        float yaw = yaw0 + col * (widthDeg + gapDeg);
        float pitch = pitch0 - row * (heightDeg + gapDeg);
        var b = hud.CreateButton("Btn_" + label, label, yaw, pitch, widthDeg, heightDeg);
        b.transform.SetParent(group, true);
        b.Selected += onSelect;
        Buttons.Add(b);
        return b;
    }

    public GazeButton AddAt(string label, System.Action onSelect, float yaw, float pitch, float widthDeg, float heightDeg)
    {
        var b = hud.CreateButton("Btn_" + label, label, yaw, pitch, widthDeg, heightDeg);
        b.transform.SetParent(group, true);
        if (onSelect != null) b.Selected += onSelect;
        Buttons.Add(b);
        return b;
    }

    public TextMesh AddText(string name, float yaw, float pitch, TextAnchor anchor, float charDeg = 1f)
    {
        var t = hud.CreateText(name, yaw, pitch, anchor, charDeg);
        t.transform.SetParent(group, true);
        texts.Add(t);
        return t;
    }

    readonly List<TextMesh> texts = new List<TextMesh>();

    public void Clear()
    {
        foreach (var b in Buttons) if (b != null) Object.Destroy(b.gameObject);
        Buttons.Clear();
        foreach (var t in texts) if (t != null) Object.Destroy(t.gameObject);
        texts.Clear();
    }

    public void Show(bool on)
    {
        Visible = on;
        group.gameObject.SetActive(on);
    }
}
