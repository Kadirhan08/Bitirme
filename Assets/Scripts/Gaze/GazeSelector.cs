using UnityEngine;

[DefaultExecutionOrder(105)]
public class GazeSelector : MonoBehaviour
{
    [Header("Seçim")]
    [Tooltip("Çift kırpmanın sayılması için butona en az bu kadar bakılmış olmalı (saniye).")]
    [Range(0f, 1.5f)] public float dwellBeforeBlink = 0.3f;
    [Tooltip("Bakış butondan ayrıldıktan (ya da kırpmada kaybolduktan) sonra buton bu kadar süre seçilebilir kalır (saniye).")]
    [Range(0f, 1.5f)] public float rememberAfterLeave = 0.7f;
    [Tooltip("İki seçim arasında en az bu kadar süre (saniye).")]
    [Range(0f, 2f)] public float cooldown = 0.8f;
    [Tooltip("Bakış ışınının en uzun menzili (metre). HUD ~1.3 m'de; kamera paneli 3 m, kubbe 8 m.")]
    public float maxDistance = 2.5f;

    [Header("Gözlük yokken")]
    [Tooltip("Göz izleme yoksa fare ile bak, sol tık = çift kırpma (Editor'de gözlüksüz deneme).")]
    public bool useMouseFallback = true;
    [Tooltip("Göz izleme verisi bu kadar süre gelmezse fareye geç (saniye).")]
    public float mouseAfter = 2f;

    [Header("Durum (salt okunur)")]
    [SerializeField] string hovered = "-";
    [SerializeField] string lastSelected = "-";
    [SerializeField] bool usingMouse;

    public static bool OwnsGaze { get; private set; }
    public static GazeSelector Instance { get; private set; }

    GazeButton current;
    float hoverStart, lastSeen = -10f, lastSelect = -10f, lastEyeGaze = -10f;
    Camera mouseCam;

    void Awake() { Instance = this; }

    void Start()
    {
        var g = AppConfig.Data.gaze;
        if (g.dwellBeforeBlink >= 0) dwellBeforeBlink = g.dwellBeforeBlink;
        if (g.rememberAfterLeave >= 0) rememberAfterLeave = g.rememberAfterLeave;
        var b = AppConfig.Data.blink;
        var bd = FindObjectOfType<BlinkDetector>();
        if (bd != null)
        {
            if (b.shortMin >= 0) bd.shortMin = b.shortMin;
            if (b.shortMax >= 0) bd.shortMax = b.shortMax;
            if (b.doubleWindow >= 0) bd.doubleWindow = b.doubleWindow;
            if (b.closedThreshold >= 0) bd.closedThreshold = b.closedThreshold;
            if (b.openThreshold >= 0) bd.openThreshold = b.openThreshold;
        }
        else Debug.LogWarning("[GazeSelector] Sahnede BlinkDetector yok: çift kırpma çalışmaz (fare yedeği hariç).");
        BlinkDetector.DoubleBlink += OnDoubleBlink;
    }

    void OnDestroy()
    {
        BlinkDetector.DoubleBlink -= OnDoubleBlink;
        if (Instance == this) { Instance = null; OwnsGaze = false; }
    }

    bool GetRay(out Ray ray)
    {
        float now = Time.unscaledTime;
        var feed = GazeOnCameraFeed.Instance;
        if (feed != null && feed.GazeRayValid)
        {
            lastEyeGaze = now;
            usingMouse = false;
            ray = new Ray(feed.GazeOrigin, feed.GazeDirection);
            return true;
        }
        ray = default;
        if (!useMouseFallback || now - lastEyeGaze < mouseAfter) return false;
        if (mouseCam == null || !mouseCam.isActiveAndEnabled) mouseCam = Camera.main != null ? Camera.main : FindObjectOfType<Camera>();
        if (mouseCam == null) return false;
        usingMouse = true;
        ray = mouseCam.ScreenPointToRay(Input.mousePosition);
        return true;
    }

    void Update()
    {
        float now = Time.unscaledTime;
        GazeButton hit = null;
        if (GetRay(out Ray ray) && Physics.Raycast(ray, out RaycastHit h, maxDistance))
        {
            hit = h.collider.GetComponentInParent<GazeButton>();
            if (hit != null && (!hit.Interactable || !hit.gameObject.activeInHierarchy)) hit = null;
        }

        if (hit != null)
        {
            if (hit != current)
            {
                if (current != null) current.SetHover(-1f);
                current = hit;
                hoverStart = now;
            }
            lastSeen = now;
        }
        else if (current != null && (now - lastSeen > rememberAfterLeave || !current.gameObject.activeInHierarchy))
        {
            current.SetHover(-1f);
            current = null;
        }

        if (current != null)
        {
            float dwell = lastSeen - hoverStart;
            current.SetHover(dwellBeforeBlink <= 0f ? 1f : Mathf.Clamp01(dwell / dwellBeforeBlink));
        }
        OwnsGaze = current != null;
        hovered = current != null ? current.Label : "-";

        if (usingMouse && Input.GetMouseButtonDown(0)) OnDoubleBlink();
    }

    void OnDoubleBlink()
    {
        float now = Time.unscaledTime;
        if (current == null) return;
        if (now - lastSelect < cooldown) { Debug.Log("[GazeSelector] Çift kırpma yok sayıldı (cooldown)"); return; }
        float dwell = lastSeen - hoverStart;
        if (dwell < dwellBeforeBlink)
        {
            Debug.Log($"[GazeSelector] '{current.Label}' için bakış süresi kısa ({dwell:F2} < {dwellBeforeBlink:F2} s), seçilmedi");
            return;
        }
        lastSelect = now;
        lastSelected = current.Label;
        Debug.Log("[GazeSelector] Seçildi: " + current.Label);
        var b = current;
        b.SetHover(-1f);
        current = null;
        b.Invoke();
    }
}
