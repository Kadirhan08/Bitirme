using UnityEngine;

[DefaultExecutionOrder(100)]
public class GazeOnCameraFeed : MonoBehaviour
{
    public enum FeedSource { SteamVR, WebCam }

    [Header("Kamera")]
    [Tooltip("SteamVR: kamera SteamVR'dan (açık kalır). WebCam: Windows webcam'i olarak (SteamVR kamerası kapalı olmalı).")]
    public FeedSource source = FeedSource.SteamVR;
    [Tooltip("SteamVR kaynağında lens bozulması düzeltilmiş kare kullan.")]
    public bool undistorted = true;
    [Tooltip("Cihaz adında geçen metin. Boşsa Console'daki listeye bakıp yaz.")]
    public string deviceNameContains = "Vive";
    public enum FrameLayout { Auto, Mono, SideBySide, TopBottom }
    [Tooltip("Kamera karesinin düzeni. Auto: en/boy oranına göre tahmin eder (Console'a yazar). Stereo ise tek gözün görüntüsü kırpılır.")]
    public FrameLayout layout = FrameLayout.Auto;

    [Header("Passthrough'a dönüş")]
    [Tooltip("Bu tuş ağ kamerasından passthrough'a döner.")]
    public KeyCode toggleKey = KeyCode.V;
    [Tooltip("Kumandanın tetik tuşu da passthrough'a dönsün.")]
    public bool toggleWithController = true;
    [Tooltip("Bu tuş da passthrough'a döner (eski Home).")]
    public KeyCode homeKey = KeyCode.H;
    [Tooltip("Kumandanın trackpad tıklaması da passthrough'a dönsün (grip basılıyken sayılmaz).")]
    public bool homeWithController = true;
    [Tooltip("Gözleri ~2 sn kapalı tutup açınca passthrough'a dön (BlinkDetector sahnede olmalı; süre BlinkDetector → Long Min/Max).")]
    public bool toggleWithLongBlink = true;
    [Tooltip("Durum (salt okunur): ağ kamerası")]
    [SerializeField] string remoteStatus = "-";

    [Header("Kenar kırpma (görüntü oranı, 0-0.4)")]
    [Tooltip("SteamVR'ın lens düzeltmesi kenarlarda görüntüyü uzatır/yansıtır. Bu kadarını kenarlardan kes. Play sırasında ayarlanabilir.")]
    [Range(0f, 0.4f)] public float cropTop = 0.15f;
    [Range(0f, 0.4f)] public float cropBottom = 0.15f;
    [Range(0f, 0.4f)] public float cropLeft = 0.08f;
    [Range(0f, 0.4f)] public float cropRight = 0.08f;
    [Tooltip("Kırpma yalnız SteamVR kaynağında uygulansın (WebCam karesinde bu bozulma yok).")]
    public bool cropOnlySteamVR = true;

    [Header("Panel")]
    [Tooltip("Panel her karede render eden kameranın önüne yerleşir (kafayla birlikte döner).")]
    public bool followHead = true;
    [Tooltip("Panelin açısal genişliğini ön kameranın görüş açısına eşitle (gerçek boyut). Play sırasında slider ile ayarlanabilir.")]
    public bool matchCameraFov = true;
    [Range(40f, 140f)]
    [Tooltip("Ön kameranın (kırpılmış tek göz) yatay görüş açısı, derece. Objeler büyük/yakın görünüyorsa ARTIR, küçük/uzak görünüyorsa AZALT.")]
    public float cameraHorizontalFov = 100f;
    [Tooltip("Paneli gözlüğün tüm görüş alanını kaplayacak büyüklükte yap (gerçek boyutu bozar).")]
    public bool fillView = false;
    [Tooltip("fillView açıkken kenarlarda boşluk kalmasın diye büyütme payı.")]
    public float fillMargin = 1.15f;
    public float distance = 3.0f;
    public float width = 2.4f;
    [Tooltip("Sürükleyici görünüm: panelin çevresi siyah, panel kameranın gerçek görüş açısı kadar. Gazebo/drone kamerası " +
             "geniş açılı (launch cam_fov_deg, varsayılan 110°) olduğunda görüntü gözlüğün tamamını kaplar, SteamVR oda görünümü gibi. " +
             "Kapalı: eski düz ekran. Play sırasında immersiveKey (I) ile açılıp kapanır.")]
    public bool immersive = true;
    public KeyCode immersiveKey = KeyCode.I;

    [Header("Balık gözü (gözlük kamerası)")]
    [Tooltip("Gözlük kamerasının ham (balık gözü) karesini kırpmadan, lensin gerçek açısıyla kubbe şeklinde göster: " +
             "görüntü gözlüğün her yerini kaplar (SteamVR oda görünümü gibi). Kapalı: düzeltilmiş + kırpılmış düz panel (eski). " +
             "Play sırasında fisheyeKey (F) ile geçilir. Yalnız SteamVR kaynağında.")]
    public bool fisheye = true;
    public KeyCode fisheyeKey = KeyCode.F;
    [Range(60f, 110f)]
    [Tooltip("Optik eksenden bu açıdan uzak pikseller gösterilmez (köşelerdeki boş/karanlık bölge).")]
    public float fisheyeMaxAngle = 95f;
    [Range(-30f, 30f)]
    [Tooltip("Kubbenin aşağı/yukarı eğimi (derece). Kameralar gözlükte biraz eğikse ufuk çizgisini buna göre düzelt.")]
    public float fisheyePitch = 0f;
    [Range(1f, 15f)]
    [Tooltip("Kubbenin yarıçapı (metre). Tek kameralı görüntü bu uzaklıkta algılanır: yakın duruyorsa ARTIR.")]
    public float fisheyeRadius = 8f;
    [Range(0.5f, 1.5f)]
    [Tooltip("Lens odağı çarpanı. Objeler büyük/yakın görünüyorsa AZALT (daha geniş açı), küçük/uzak görünüyorsa ARTIR. " +
             "Play sırasında ayarlanabilir.")]
    public float fisheyeScale = 1f;
    [Range(100f, 220f)]
    [Tooltip("SteamVR lens parametrelerini veremezse kullanılan yedek: tek göz karesinin yatay açısı (eşit uzaklıklı model).")]
    public float fisheyeFallbackFov = 150f;
    [Tooltip("Durum (salt okunur): kullanılan lens modeli")]
    [SerializeField] string fisheyeLensInfo = "-";
    public float StatusTextY => immersive ? 0.25f : 0.48f;
    public Vector3 StatusTextLocal => FisheyeActive
        ? Quaternion.Euler(-24f, 0f, 0f) * Vector3.forward * (fisheyeRadius * 0.98f)
        : new Vector3(0f, StatusTextY, -0.004f);

    [Header("Kırpma sırasında bakış")]
    [Tooltip("Göz kapanırken izleyici ekranın ortasına kaymasın: kapanmadan hemen önceki bakış noktasında dursun.")]
    public bool holdGazeDuringBlink = true;
    [Tooltip("Göz kapağı inmeye başlayınca ölçüm bozulur; donacak bakış bu kadar önceki temiz örnekten alınır (saniye).")]
    [Range(0f, 0.3f)] public float preCloseLookback = 0.1f;
    [Tooltip("Bilinçli/çift/uzun kırpmadan sonra izleyici gözler açıldıktan sonra da bu kadar yerinde kalır (saniye).")]
    [Range(0f, 0.5f)] public float deliberateExtraHold = 0.1f;
    [Tooltip("Göz kapalıyken baş dönerse izleyici, baktığın nesneyle birlikte görüntüde kaysın (dünyaya sabit bakış).")]
    public bool compensateHeadRotation = true;
    [Tooltip("Açıldıktan sonra bu süre içinde yeniden kapanırsa (çift kırpma) aynı noktada kalınır (saniye).")]
    [Range(0f, 1f)] public float reholdWindow = 0.5f;
    [Tooltip("Gözler açıldıktan sonra göz izleyicinin oturması için beklenen süre (saniye). Bu sürede bakış donuk kalır " +
             "ve örnekler kullanılmaz: açılışın ilk karelerinde SRanipal bakışı ekranın ortasına veriyordu.")]
    [Range(0f, 0.3f)] public float reopenSettle = 0.12f;
    [Tooltip("Durum (salt okunur)")]
    [SerializeField] bool gazeHeld;

    [Header("İşaretçi")]
    public float markerSize = 0.05f;
    public Color markerColor = Color.red;
    [Tooltip("Bilinçli kırpma algılanınca işaretçinin kısa süre alacağı renk (BlinkDetector sahnedeyse).")]
    public Color blinkColor = Color.green;

    public static GazeOnCameraFeed Instance { get; private set; }
    public WebCamTexture CameraTexture => camTex;
    public int FrameWidth => ShowingRemote ? remote.Width : steamCam != null ? steamCam.Width : (camTex != null && camTex.width > 16 ? camTex.width : 0);
    public int FrameHeight => ShowingRemote ? remote.Height : steamCam != null ? steamCam.Height : (camTex != null && camTex.width > 16 ? camTex.height : 0);
    public bool ShowingRemote => view == View.Remote && remote != null;
    public float RemoteFrameAge => remote != null && remote.FrameCount > 0 ? Time.unscaledTime - remote.LastFrameTime : float.PositiveInfinity;
    public IVideoSource Remote => remote;
    public enum View { Headset, Remote }
    public View CurrentView => view;
    public static event System.Action<View> ViewChanged;
    public string CurrentViewName => ShowingRemote ? remoteName : "Passthrough";
    public string StackText => CurrentViewName;
    public bool GazeRayValid { get; private set; }
    public Vector3 GazeOrigin { get; private set; }
    public Vector3 GazeDirection { get; private set; }
    public bool HasPassthrough => viveTex != null;
    public Vector2 GazePixel { get; private set; }
    public bool HasGaze { get; private set; }
    public Vector2 GazeTexUV { get; private set; }

    WebCamTexture camTex;
    SteamVrTrackedCamera steamCam;
    IVideoSource remote;
    float remoteHfov = 62f;
    string remoteName = "";
    Texture viveTex;
    bool viveTopDown;
    View view = View.Headset;
    bool togglePressedLast;
    readonly System.Collections.Generic.List<UnityEngine.XR.InputDevice> controllers = new System.Collections.Generic.List<UnityEngine.XR.InputDevice>();
    bool controllersLogged;
    Texture feedTex;
    bool textureTopDown;
    GameObject panel;
    GameObject marker;
    GameObject backdrop;
    Transform head;
    float imageAspect = 4f / 3f;
    Material feedMat;
    bool layoutApplied;
    Material markerMat;
    float flashUntil;
    Color? highlight;

    void Awake()
    {
        Instance = this;
        shuttingDown = false;
        Application.quitting += OnQuitting;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
#endif
    }

    static bool shuttingDown;
    static void OnQuitting() { shuttingDown = true; }
#if UNITY_EDITOR
    static void OnPlayModeChanged(UnityEditor.PlayModeStateChange s)
    {
        if (s == UnityEditor.PlayModeStateChange.ExitingPlayMode) shuttingDown = true;
    }
#endif

    static readonly System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem> displays =
        new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
    public static bool OpenVrSafe()
    {
        if (shuttingDown) return false;
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays) if (d.running) return true;
        return false;
    }

    public Transform Panel => panel != null ? panel.transform : null;

    public bool TryTexUVToPanelLocal(Vector2 texUV, out Vector3 local)
    {
        local = Vector3.zero;
        if (feedMat == null) return false;
        if (FisheyeActive)
        {
            if (domeLens == null) return false;
            Vector2 px = UVToPixel(texUV) - new Vector2(fisheyeEye.x, fisheyeEye.y);
            if (px.x < 0f || px.y < 0f || px.x > fisheyeEye.width || px.y > fisheyeEye.height) return false;
            local = domeLens.Unproject(px, out _) * (fisheyeRadius * 0.995f);
            return true;
        }
        Vector2 sc = feedMat.mainTextureScale, off = feedMat.mainTextureOffset;
        Vector2 uv = new Vector2((texUV.x - off.x) / sc.x, (texUV.y - off.y) / sc.y);
        if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) return false;
        local = new Vector3(uv.x - 0.5f, uv.y - 0.5f, -0.002f);
        return true;
    }

    public void CopyFrameTopDown(Color32[] dst)
    {
        if (ShowingRemote) { remote.CopyTopDown(dst); return; }
        if (steamCam != null) { steamCam.CopyTopDown(dst); return; }
        if (camTex == null) return;
        int w = camTex.width, h = camTex.height;
        if (webBuf == null || webBuf.Length != w * h) webBuf = new Color32[w * h];
        camTex.GetPixels32(webBuf);
        for (int y = 0; y < h; y++) System.Array.Copy(webBuf, (h - 1 - y) * w, dst, y * w, w);
    }
    Color32[] webBuf;

    public RectInt DisplayedRegion
    {
        get
        {
            int w = FrameWidth, h = FrameHeight;
            if (w == 0 || feedMat == null) return new RectInt(0, 0, w, h);
            if (FisheyeActive) return fisheyeEye;
            Vector2 off = feedMat.mainTextureOffset, sc = feedMat.mainTextureScale;
            Vector2 p0 = UVToPixel(off), p1 = UVToPixel(off + sc);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.x, p1.x)), 0, w), x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.x, p1.x)), 0, w);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.y, p1.y)), 0, h), y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.y, p1.y)), 0, h);
            if (x1 - x0 < 16 || y1 - y0 < 16) return new RectInt(0, 0, w, h);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }
    }

    public void CopyRegionTopDown(RectInt r, Color32[] dst)
    {
        if (!ShowingRemote && steamCam != null) { steamCam.CopyTopDown(r, dst); return; }
        int w = FrameWidth, h = FrameHeight;
        if (r.x == 0 && r.y == 0 && r.width == w && r.height == h) { CopyFrameTopDown(dst); return; }
        if (regionBuf == null || regionBuf.Length != w * h) regionBuf = new Color32[w * h];
        CopyFrameTopDown(regionBuf);
        for (int y = 0; y < r.height; y++) System.Array.Copy(regionBuf, (r.y + y) * w + r.x, dst, y * r.width, r.width);
    }
    Color32[] regionBuf;

    Vector2 UVToPixel(Vector2 uv) =>
        new Vector2(uv.x * FrameWidth, (textureTopDown ? uv.y : 1f - uv.y) * FrameHeight);
    Vector2 PixelToUV(Vector2 px) =>
        new Vector2(px.x / FrameWidth, textureTopDown ? px.y / FrameHeight : 1f - px.y / FrameHeight);

    public bool TryImagePixelToPanelLocal(Vector2 px, out Vector3 local)
    {
        local = Vector3.zero;
        if (FrameWidth == 0) return false;
        return TryTexUVToPanelLocal(PixelToUV(px), out local);
    }

    public void SetHighlight(Color? c) { highlight = c; }
    public void Flash() { OnBlink(); }

    void Start()
    {
        head = Camera.main != null ? Camera.main.transform : transform;
        if (followHead) Camera.onPreCull += PlaceInFrontOf;

        if (source == FeedSource.SteamVR)
        {
            steamCam = new SteamVrTrackedCamera(undistorted && !fisheye);
            string err = steamCam.Start();
            if (err != null)
            {
                Debug.LogWarning("[GazeOnCameraFeed] SteamVR kamerası açılamadı, WebCam'e geçiliyor: " + err);
                steamCam.Stop();
                steamCam = null;
            }
            else
            {
                viveTex = steamCam.Texture;
                viveTopDown = true;
                FinishStart();
                return;
            }
        }

        var devices = WebCamTexture.devices;
        string chosen = null;
        foreach (var d in devices)
        {
            Debug.Log("[GazeOnCameraFeed] Kamera bulundu: " + d.name);
            if (chosen == null && !string.IsNullOrEmpty(deviceNameContains) &&
                d.name.ToLowerInvariant().Contains(deviceNameContains.ToLowerInvariant()))
                chosen = d.name;
        }
        if (chosen == null)
        {
            Debug.LogError("[GazeOnCameraFeed] '" + deviceNameContains + "' içeren kamera yok. Yukarıdaki listeden doğru adı deviceNameContains alanına yaz.");
            FinishStart();
            return;
        }

        camTex = new WebCamTexture(chosen);
        camTex.filterMode = FilterMode.Bilinear;
        camTex.Play();
        viveTex = camTex;
        viveTopDown = false;
        FinishStart();
    }

    void FinishStart()
    {
        if (viveTex == null)
            Debug.LogWarning("[GazeOnCameraFeed] Passthrough (gözlük kamerası) yok; yalnız ağ kameraları gösterilebilir.");
        view = View.Headset;
        CreatePanelAndMarker();
        ApplyView();
    }

    public void ShowRemote(IVideoSource source, float horizontalFov, string name)
    {
        remote = source;
        remoteHfov = horizontalFov > 1f ? horizontalFov : 62f;
        remoteName = string.IsNullOrEmpty(name) ? source?.Name : name;
        SetViewInternal(source != null ? View.Remote : View.Headset);
    }

    public void ShowPassthrough()
    {
        SetViewInternal(View.Headset);
        remote = null;
    }

    public void Back() => ShowPassthrough();
    public void Home() => ShowPassthrough();

    void SetViewInternal(View v)
    {
        bool changed = v != view;
        view = v;
        ApplyView();
        if (changed)
        {
            Debug.Log("[GazeOnCameraFeed] Görünüm: " + CurrentViewName);
            ViewChanged?.Invoke(v);
        }
    }

    void ApplyView()
    {
        feedTex = ShowingRemote ? (Texture)remote.Texture : viveTex;
        textureTopDown = ShowingRemote ? remote.TopDown : viveTopDown;
        if (feedMat != null) feedMat.mainTexture = feedTex;
        layoutApplied = false;
    }

    bool ToggleRequested()
    {
        bool pressed = false;
        if (toggleWithController)
        {
            controllers.Clear();
            UnityEngine.XR.InputDevices.GetDevicesWithCharacteristics(UnityEngine.XR.InputDeviceCharacteristics.Controller, controllers);
            foreach (var dev in controllers)
            {
                if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool t) && t) pressed = true;
                if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float v) &&
                    v > (togglePressedLast ? 0.3f : 0.7f)) pressed = true;
            }
            if (controllers.Count == 0 && steamCam != null && OpenVrSafe() && OpenVrTriggerPressed()) pressed = true;
            if (!controllersLogged && Time.timeSinceLevelLoad > 5f)
            {
                controllersLogged = true;
                var all = new System.Collections.Generic.List<UnityEngine.XR.InputDevice>();
                UnityEngine.XR.InputDevices.GetDevices(all);
                Debug.Log($"[GazeOnCameraFeed] XR: {UnityEngine.XR.XRSettings.loadedDeviceName}, kumanda: {controllers.Count}, cihazlar: " +
                    (all.Count == 0 ? "yok" : string.Join(" | ", all.ConvertAll(d => $"{d.name} ({d.characteristics})"))) +
                    $". OpenVR kumandaları: {OpenVrControllerCount()}");
            }
        }
        bool edge = pressed && !togglePressedLast;
        togglePressedLast = pressed;
        if (edge) Debug.Log("[GazeOnCameraFeed] Tetik basıldı");
        return edge || Input.GetKeyDown(toggleKey);
    }

    bool HomeRequested()
    {
        bool pressed = false;
        if (homeWithController)
        {
            foreach (var dev in controllers)
            {
                bool click = dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool c) && c;
                bool grip = (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool g) && g) ||
                            (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out float gv) && gv > 0.5f);
                if (click && !grip) pressed = true;
            }
            if (controllers.Count == 0 && steamCam != null && OpenVrSafe() && OpenVrPadClicked()) pressed = true;
        }
        bool edge = pressed && !homePressedLast;
        homePressedLast = pressed;
        if (edge) Debug.Log("[GazeOnCameraFeed] Home (trackpad) basıldı");
        return edge || Input.GetKeyDown(homeKey);
    }
    bool homePressedLast;

    bool OpenVrPadClicked()
    {
        var sys = Valve.VR.OpenVR.System;
        if (sys == null) return false;
        var state = new Valve.VR.VRControllerState_t();
        uint size = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Valve.VR.VRControllerState_t));
        ulong pad = 1UL << (int)Valve.VR.EVRButtonId.k_EButton_SteamVR_Touchpad;
        ulong grip = 1UL << (int)Valve.VR.EVRButtonId.k_EButton_Grip;
        foreach (uint i in openVrControllers)
            if (sys.GetControllerState(i, ref state, size) && (state.ulButtonPressed & pad) != 0 && (state.ulButtonPressed & grip) == 0)
                return true;
        return false;
    }

    bool OpenVrTriggerPressed()
    {
        var sys = Valve.VR.OpenVR.System;
        if (sys == null) return false;
        var state = new Valve.VR.VRControllerState_t();
        uint size = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Valve.VR.VRControllerState_t));
        ulong mask = 1UL << (int)Valve.VR.EVRButtonId.k_EButton_SteamVR_Trigger;
        if (Time.unscaledTime >= nextControllerScan)
        {
            nextControllerScan = Time.unscaledTime + 1f;
            openVrControllers.Clear();
            for (uint i = 0; i < Valve.VR.OpenVR.k_unMaxTrackedDeviceCount; i++)
                if (sys.GetTrackedDeviceClass(i) == Valve.VR.ETrackedDeviceClass.Controller) openVrControllers.Add(i);
        }
        foreach (uint i in openVrControllers)
            if (sys.GetControllerState(i, ref state, size) && (state.ulButtonPressed & mask) != 0) return true;
        return false;
    }

    readonly System.Collections.Generic.List<uint> openVrControllers = new System.Collections.Generic.List<uint>();
    float nextControllerScan;

    int OpenVrControllerCount()
    {
        if (steamCam == null || !OpenVrSafe()) return -1;
        var sys = Valve.VR.OpenVR.System;
        if (sys == null) return -1;
        int n = 0;
        for (uint i = 0; i < Valve.VR.OpenVR.k_unMaxTrackedDeviceCount; i++)
            if (sys.GetTrackedDeviceClass(i) == Valve.VR.ETrackedDeviceClass.Controller) n++;
        return n;
    }

    void CreatePanelAndMarker()
    {
        panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quadMesh = panel.GetComponent<MeshFilter>().sharedMesh;
        panel.name = "CameraFeedPanel";
        if (!followHead)
        {
            panel.transform.SetParent(head, false);
            panel.transform.localPosition = new Vector3(0f, 0f, distance);
        }
        var mat = new Material(Shader.Find("Unlit/Texture"));
        mat.mainTexture = feedTex;
        panel.GetComponent<Renderer>().material = mat;
        feedMat = mat;

        marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "GazeMarker";
        Destroy(marker.GetComponent<Collider>());
        marker.transform.localScale = Vector3.one * markerSize;
        var mMat = new Material(Shader.Find("Unlit/Color"));
        mMat.color = markerColor;
        marker.GetComponent<Renderer>().material = mMat;
        markerMat = mMat;
        BlinkDetector.DeliberateBlink += OnBlink;
        BlinkDetector.LongBlink += OnLongBlink;
        BlinkDetector.DeliberateBlink += OnBlinkEvent;
        BlinkDetector.DoubleBlink += OnBlinkEvent;
        BlinkDetector.LongBlink += OnBlinkEvent;
        marker.SetActive(false);
        backdrop = CreateBackdrop();
    }

    FisheyeLens fisheyeLens;
    RectInt fisheyeEye;
    Mesh quadMesh, domeMesh;
    FisheyeLens domeLens;
    Vector3 domeBuiltFor;

    public bool FisheyeActive => fisheye && view == View.Headset && steamCam != null && steamCam.Distorted && fisheyeLens != null;

    bool ApplyFisheyeLayout(float raw)
    {
        bool want = fisheye && view == View.Headset && steamCam != null && steamCam.Distorted;
        if (want && fisheyeLens == null) PrepareFisheyeLens(raw);
        if (!FisheyeActive) { UsePanelMesh(quadMesh); return false; }

        feedMat.mainTextureScale = Vector2.one; feedMat.mainTextureOffset = Vector2.zero;
        var key = new Vector3(fisheyeMaxAngle, fisheyeRadius, fisheyeScale);
        if (domeMesh == null || domeBuiltFor != key)
        {
            if (domeMesh != null) Destroy(domeMesh);
            domeLens = fisheyeLens.Scaled(fisheyeScale);
            domeMesh = domeLens.BuildDome(fisheyeEye, FrameWidth, FrameHeight, textureTopDown, fisheyeRadius, fisheyeMaxAngle);
            domeBuiltFor = key;
            UsePanelMesh(quadMesh);
        }
        UsePanelMesh(domeMesh);
        if (!layoutApplied)
        {
            Debug.Log($"[GazeOnCameraFeed] Kaynak: SteamVR balık gözü, kare {FrameWidth}x{FrameHeight}, göz bölgesi {fisheyeEye}, lens: {fisheyeLens}");
            layoutApplied = true;
        }
        return true;
    }

    void PrepareFisheyeLens(float raw)
    {
        int w = FrameWidth, h = FrameHeight;
        FrameLayout l = layout;
        if (l == FrameLayout.Auto)
            l = raw < 1f ? FrameLayout.TopBottom : (raw > 2.2f ? FrameLayout.SideBySide : FrameLayout.Mono);
        int cam;
        switch (l)
        {
            case FrameLayout.TopBottom: fisheyeEye = new RectInt(0, h / 2, w, h / 2); cam = 1; break;
            case FrameLayout.SideBySide: fisheyeEye = new RectInt(0, 0, w / 2, h); cam = 0; break;
            default: fisheyeEye = new RectInt(0, 0, w, h); cam = 0; break;
        }
        var lenses = steamCam.Lenses;
        FisheyeLens lens = lenses != null && cam < lenses.Length ? lenses[cam] : null;
        if (lens == null && lenses != null) foreach (var x in lenses) if (x != null) { lens = x; break; }
        fisheyeLens = lens ?? FisheyeLens.Equidistant(fisheyeEye.width, fisheyeEye.height, fisheyeFallbackFov);
        fisheyeLensInfo = fisheyeLens.ToString();
        Debug.Log($"[GazeOnCameraFeed] Balık gözü: düzen {l}, kamera {cam}, {fisheyeLensInfo}");
    }

    void UsePanelMesh(Mesh m)
    {
        if (panel == null || m == null) return;
        var mf = panel.GetComponent<MeshFilter>();
        if (mf.sharedMesh == m) return;
        mf.sharedMesh = m;
        var mc = panel.GetComponent<MeshCollider>();
        if (mc != null) { mc.sharedMesh = null; mc.sharedMesh = m; }
    }

    public void SetFisheye(bool on)
    {
        fisheye = on;
        Debug.Log("[GazeOnCameraFeed] Balık gözü " + (on ? "AÇIK" : "KAPALI (düzeltilmiş, kırpılmış düz panel)"));
        if (steamCam == null || !OpenVrSafe()) return;
        string err = steamCam.SetFrameType(on || !undistorted);
        if (err != null) Debug.LogWarning("[GazeOnCameraFeed] Kare türü değiştirilemedi: " + err);
        if (viveTex != steamCam.Texture) Destroy(viveTex);
        viveTex = steamCam.Texture;
        fisheyeLens = null;
        if (domeMesh != null) { UsePanelMesh(quadMesh); Destroy(domeMesh); domeMesh = null; }
        ApplyView();
    }

    GameObject CreateBackdrop()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "ImmersiveBackdrop";
        Destroy(go.GetComponent<Collider>());
        var mf = go.GetComponent<MeshFilter>();
        var mesh = Instantiate(mf.sharedMesh);
        var tris = mesh.triangles;
        for (int i = 0; i < tris.Length; i += 3) { int tmp = tris[i]; tris[i] = tris[i + 1]; tris[i + 1] = tmp; }
        mesh.triangles = tris;
        mf.sharedMesh = mesh;
        go.GetComponent<Renderer>().material = new Material(Shader.Find("Unlit/Color")) { color = Color.black };
        go.transform.localScale = Vector3.one * Mathf.Max(distance * 12f, fisheyeRadius * 3f);
        go.SetActive(false);
        return go;
    }

    float FeedHorizontalFov() => ShowingRemote ? remoteHfov : cameraHorizontalFov;

    void Update()
    {
        if (panel == null) return;
        if (steamCam != null && OpenVrSafe()) steamCam.Update();
        if (ShowingRemote)
        {
            remote.Update();
            if (feedMat.mainTexture != remote.Texture) { feedTex = remote.Texture; feedMat.mainTexture = feedTex; }
            remoteStatus = remote.Name + ": " + remote.Status;
        }
        else remoteStatus = "-";
        bool hasFrame = feedTex != null && FrameWidth > 0;
        if (panel.activeSelf != hasFrame) panel.SetActive(hasFrame);
        if (ToggleRequested()) ShowPassthrough();
        if (HomeRequested()) ShowPassthrough();
        if (Input.GetKeyDown(fisheyeKey)) SetFisheye(!fisheye);
        if (Input.GetKeyDown(immersiveKey))
        {
            immersive = !immersive;
            Debug.Log("[GazeOnCameraFeed] Sürükleyici görünüm " + (immersive ? "AÇIK" : "KAPALI (düz ekran)"));
        }

        if (hasFrame)
        {
            ApplyLayout();
            if (!FisheyeActive && (!followHead || (!immersive && !fillView && !matchCameraFov)))
                panel.transform.localScale = new Vector3(width, width / imageAspect, 1f);
        }

        markerMat.color = Time.unscaledTime < flashUntil ? blinkColor : (highlight ?? markerColor);
        HasGaze = false;

        GazeRayValid = ResolveGaze(out Vector3 origin, out Vector3 dir);
        GazeOrigin = origin; GazeDirection = dir;
        if (!GazeRayValid || !hasFrame) { marker.SetActive(false); return; }

        if (Physics.Raycast(origin, dir, out RaycastHit hit, 20f) && hit.collider.gameObject == panel)
        {
            marker.SetActive(true);
            marker.transform.position = hit.point - dir * 0.01f;
            GazeTexUV = feedMat.mainTextureOffset + Vector2.Scale(hit.textureCoord, feedMat.mainTextureScale);
            GazePixel = UVToPixel(GazeTexUV);
            HasGaze = true;
        }
        else
        {
            marker.SetActive(false);
        }
    }

    void ApplyLayout()
    {
        float raw = (float)FrameWidth / FrameHeight;
        if (ApplyFisheyeLayout(raw)) return;
        if (ShowingRemote)
        {
            feedMat.mainTextureScale = textureTopDown ? new Vector2(1f, -1f) : Vector2.one;
            feedMat.mainTextureOffset = textureTopDown ? new Vector2(0f, 1f) : Vector2.zero;
            imageAspect = raw;
            if (!layoutApplied)
            {
                Debug.Log($"[GazeOnCameraFeed] Kaynak: {CurrentViewName}, kare {FrameWidth}x{FrameHeight}");
                layoutApplied = true;
            }
            return;
        }
        FrameLayout l = layout;
        if (l == FrameLayout.Auto)
            l = raw < 1f ? FrameLayout.TopBottom : (raw > 2.2f ? FrameLayout.SideBySide : FrameLayout.Mono);

        switch (l)
        {
            case FrameLayout.SideBySide:
                feedMat.mainTextureScale = new Vector2(0.5f, 1f); feedMat.mainTextureOffset = Vector2.zero;
                imageAspect = raw * 0.5f; break;
            case FrameLayout.TopBottom:
                feedMat.mainTextureScale = new Vector2(1f, 0.5f); feedMat.mainTextureOffset = new Vector2(0f, 0.5f);
                imageAspect = raw * 2f; break;
            default:
                feedMat.mainTextureScale = Vector2.one; feedMat.mainTextureOffset = Vector2.zero;
                imageAspect = raw; break;
        }
        if (textureTopDown)
        {
            Vector2 sc = feedMat.mainTextureScale, off = feedMat.mainTextureOffset;
            feedMat.mainTextureOffset = new Vector2(off.x, off.y + sc.y);
            feedMat.mainTextureScale = new Vector2(sc.x, -sc.y);
        }
        if (!cropOnlySteamVR || steamCam != null)
        {
            float cl = cropLeft, cr = cropRight, cb = cropBottom, ct = cropTop;
            Vector2 sc = feedMat.mainTextureScale, off = feedMat.mainTextureOffset;
            feedMat.mainTextureOffset = off + Vector2.Scale(sc, new Vector2(cl, cb));
            feedMat.mainTextureScale = Vector2.Scale(sc, new Vector2(1f - cl - cr, 1f - cb - ct));
            imageAspect *= (1f - cl - cr) / Mathf.Max(0.05f, 1f - cb - ct);
        }

        if (!layoutApplied)
        {
            Debug.Log($"[GazeOnCameraFeed] Kaynak: {(steamCam != null ? "SteamVR" : "WebCam")}, kamera karesi {FrameWidth}x{FrameHeight}, düzen: {l}, tek göz oranı: {imageAspect:F2}");
            layoutApplied = true;
        }
    }

    void PlaceInFrontOf(Camera cam)
    {
        if (panel == null || cam.cameraType != CameraType.Game) return;
        Transform t = cam.transform;
        panel.transform.SetPositionAndRotation(t.position + t.forward * distance, t.rotation);
        if (backdrop != null)
        {
            if (backdrop.activeSelf != immersive) backdrop.SetActive(immersive);
            if (immersive) backdrop.transform.SetPositionAndRotation(t.position, t.rotation);
        }

        if (FisheyeActive)
        {
            panel.transform.SetPositionAndRotation(t.position, t.rotation * Quaternion.Euler(fisheyePitch, 0f, 0f));
            panel.transform.localScale = Vector3.one;
            return;
        }

        if (immersive || matchCameraFov)
        {
            float fov = FeedHorizontalFov();
            float w = 2f * distance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            panel.transform.localScale = new Vector3(w, w / imageAspect, 1f);
        }
        else if (fillView)
        {
            float h = 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * fillMargin;
            float w = h * Mathf.Max(cam.aspect, imageAspect);
            panel.transform.localScale = new Vector3(w, w / imageAspect, 1f);
        }
    }

    struct GazeSample { public float t, openness; public Vector3 originLocal, dirWorld, dirLocal; }
    readonly System.Collections.Generic.List<GazeSample> gazeHistory = new System.Collections.Generic.List<GazeSample>();
    bool holding, hasHeld, reopened;
    float holdUntil, lastReleaseTime = -10f, lastBlinkEventTime = -10f;
    GazeSample held;
    bool heldHeadLocal;

    void BlinkThresholds(out float closedT, out float openT)
    {
        var bd = blinkDetector != null ? blinkDetector : (blinkDetector = FindObjectOfType<BlinkDetector>());
        closedT = bd != null ? bd.closedThreshold : 0.2f;
        openT = bd != null ? bd.openThreshold : 0.5f;
    }
    BlinkDetector blinkDetector;

    bool ResolveGaze(out Vector3 origin, out Vector3 dir)
    {
        float now = Time.unscaledTime;
        bool vL = FaceTracking.gaze_valid_L, vR = FaceTracking.gaze_valid_R;
        origin = Vector3.zero; dir = Vector3.zero;
        int n = 0;
        if (vL) { origin += FaceTracking.gaze_origin_L_world; dir += FaceTracking.gaze_direct_L_world; n++; }
        if (vR) { origin += FaceTracking.gaze_origin_R_world; dir += FaceTracking.gaze_direct_R_world; n++; }
        if (n > 0) origin /= n;
        bool valid = n > 0 && dir.sqrMagnitude > 1e-6f;
        if (valid) dir.Normalize();

        float l = FaceTracking.openness_L, r = FaceTracking.openness_R;
        BlinkThresholds(out float closedT, out float openT);
        bool open = l > openT && r > openT;
        bool closing = Mathf.Min(l, r) < (closedT + openT) * 0.5f;
        if (!open || !valid) lastUnsettled = now;
        bool settled = now - lastUnsettled >= reopenSettle;

        if (valid && settled && !holding)
        {
            gazeHistory.Add(new GazeSample { t = now, openness = Mathf.Min(l, r), originLocal = head.InverseTransformPoint(origin),
                                             dirWorld = dir, dirLocal = head.InverseTransformDirection(dir) });
            while (gazeHistory.Count > 0 && now - gazeHistory[0].t > 0.5f) gazeHistory.RemoveAt(0);
        }

        if (!holdGazeDuringBlink) { holding = false; gazeHeld = false; return valid; }

        if (!holding && (closing || !valid)) StartHold(now, valid, origin, dir);

        if (holding)
        {
            if (open && valid)
            {
                if (!reopened)
                {
                    reopened = true;
                    bool deliberate = now - lastBlinkEventTime <= 0.05f;
                    holdUntil = now + Mathf.Max(reopenSettle, deliberate ? deliberateExtraHold : 0f);
                }
                if (now >= holdUntil && settled) { holding = false; lastReleaseTime = now; gazeHistory.Clear(); }
            }
            else reopened = false;
        }

        gazeHeld = holding && hasHeld;
        if (!gazeHeld) return valid && settled;
        origin = head.TransformPoint(held.originLocal);
        dir = compensateHeadRotation && !heldHeadLocal ? held.dirWorld : head.TransformDirection(held.dirLocal);
        return true;
    }
    float lastUnsettled = -10f;

    void StartHold(float now, bool valid, Vector3 origin, Vector3 dir)
    {
        holding = true;
        reopened = false;
        float window = Mathf.Max(reholdWindow, blinkDetector != null ? blinkDetector.doubleWindow + 0.1f : 0f);
        if (hasHeld && now - lastReleaseTime <= window) return;
        heldHeadLocal = GazeSelector.OwnsGaze;
        if (gazeHistory.Count > 0)
        {
            int last = gazeHistory.Count - 1;
            int descentStart = last;
            while (descentStart > 0 && gazeHistory[descentStart - 1].openness > gazeHistory[descentStart].openness + 0.005f
                   && gazeHistory[last].t - gazeHistory[descentStart - 1].t <= 0.25f)
                descentStart--;
            float target = gazeHistory[last].t - preCloseLookback;
            int byTime = 0;
            for (int i = last; i >= 0; i--)
                if (gazeHistory[i].t <= target) { byTime = i; break; }
            held = gazeHistory[Mathf.Min(descentStart, byTime)];
            hasHeld = true;
        }
        else if (valid)
        {
            held = new GazeSample { t = now, openness = 1f, originLocal = head.InverseTransformPoint(origin),
                                    dirWorld = dir, dirLocal = head.InverseTransformDirection(dir) };
            hasHeld = true;
        }
        else hasHeld = false;
    }

    void OnBlinkEvent()
    {
        float now = Time.unscaledTime;
        lastBlinkEventTime = now;
        if (!holding && hasHeld && now - lastReleaseTime <= 0.05f)
        {
            holding = true;
            reopened = true;
            holdUntil = lastReleaseTime + deliberateExtraHold;
        }
    }

    void OnLongBlink()
    {
        if (!toggleWithLongBlink || !enabled || view == View.Headset) return;
        Debug.Log("[GazeOnCameraFeed] Uzun kırpma → passthrough");
        ShowPassthrough();
    }

    void OnBlink()
    {
        flashUntil = Time.unscaledTime + 0.5f;
    }

    void OnDestroy()
    {
        Application.quitting -= OnQuitting;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
#endif
        if (Instance == this) Instance = null;
        BlinkDetector.DeliberateBlink -= OnBlink;
        BlinkDetector.LongBlink -= OnLongBlink;
        BlinkDetector.DeliberateBlink -= OnBlinkEvent;
        BlinkDetector.DoubleBlink -= OnBlinkEvent;
        BlinkDetector.LongBlink -= OnBlinkEvent;
        Camera.onPreCull -= PlaceInFrontOf;
        if (camTex != null) camTex.Stop();
        steamCam?.Stop();
    }
}
