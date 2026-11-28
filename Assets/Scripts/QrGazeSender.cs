using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using ZXing;

[DefaultExecutionOrder(110)]
public class QrGazeSender : MonoBehaviour
{
    public enum QrEngine { WeChat, ZXing }

    [Header("Okuyucu")]
    [Tooltip("WeChat: OpenCV'nin CNN + süper çözünürlük okuyucusu (çok daha iyi, OpenCvSharp kurulumu gerekir). ZXing: yedek.")]
    public QrEngine engine = QrEngine.WeChat;
    [Tooltip("WeChat model klasörü, StreamingAssets altında.")]
    public string weChatModelFolder = "wechat_qrcode";

    [Header("Tarama")]
    [Tooltip("Kaç saniyede bir QR taraması yapılır. Küçültmek daha akıcı ama daha çok CPU.")]
    public float scanInterval = 0.2f;
    [Tooltip("Bakış noktası çevresini büyüterek ayrıca tara. Düşük çözünürlüklü kamerada küçük/yoğun QR'ları okumayı kolaylaştırır.")]
    public bool zoomAroundGaze = true;
    [Tooltip("Bakış çevresinde kırpılan karenin kenarı (piksel, kamera karesinde).")]
    public int zoomCropSize = 220;
    [Range(2, 4)]
    [Tooltip("Kırpılan bölgenin büyütme katı.")]
    public int zoomFactor = 3;
    [Tooltip("Bir QR, son görüldükten bu kadar saniye sonra unutulur. Okuyucu bazı karelerde QR'ı kaçırır; bu süre boyunca son konumunda tutulur.")]
    public float forgetAfter = 1.5f;

    [Header("Bakış eşleştirme")]
    [Tooltip("QR kutusunu bu oranda büyüterek bakış toleransı ekler (0.35 = %35). Göz izleyicinin ~1° hatasını karşılar.")]
    public float boxMargin = 0.35f;
    [Tooltip("Çift kırpma sırasında gözler kapalıyken bakış kaybolur; son bakılan QR bu kadar saniye geçerli kalır.")]
    public float gazeHoldTime = 1.5f;
    [Tooltip("Çift kırpmada bakılan QR bulunamazsa, bakış noktasına en yakın QR'ı kabul et: en fazla QR boyunun bu katı kadar uzakta.")]
    public float doubleBlinkSnap = 1.0f;

    [Header("Gönderim")]
    [Tooltip("Bakılan QR'ın üstündeki işaretçi rengi.")]
    public Color gazedQrColor = Color.yellow;

    [Header("Görselleştirme")]
    [Tooltip("Görüntüdeki tüm QR'ların etrafına çerçeve çiz.")]
    public bool drawOutlines = true;
    public Color outlineColor = Color.cyan;
    [Tooltip("Çerçeve çizgi kalınlığı (metre, 3 m uzaklıktaki panelde).")]
    public float outlineWidth = 0.012f;

    [Header("Bildirim")]
    [Tooltip("Panelin üstünde durum ve bildirim yazısı göster.")]
    public bool showNotifications = true;
    [Tooltip("Bildirimlerin ekranda kalma süresi (saniye).")]
    public float notificationTime = 2.5f;
    [Tooltip("Yazı boyutu (metre/karakter yüksekliği, 3 m uzaklıkta).")]
    public float textSize = 0.4f;

    [Header("Durum (salt okunur)")]
    [SerializeField] int visibleQrCount;
    [SerializeField] string gazedQr;
    [SerializeField] string lastSent;

    struct QrHit
    {
        public string text;
        public Vector2 min, max;
        public float edgePad;
    }

    BarcodeReader reader;
    Color32[] topDown;
    volatile bool scanning;
    float nextScan;
    QrHit[] lastQrs = new QrHit[0];
    float lastQrsTime = -10f;
    class Track { public QrHit hit; public float lastSeen; }
    readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
    float mergedStamp = -10f;
    readonly List<string> expired = new List<string>();
    string heldQr;
    float heldUntil;

    readonly List<LineRenderer> outlines = new List<LineRenderer>();
    Material lineMat;
    TextMesh text;
    string toast;
    Color toastColor = Color.white;
    float toastUntil;
    readonly HashSet<string> seenRecently = new HashSet<string>();
    int lastLoggedCount = -1;

    void Start()
    {
        reader = new BarcodeReader { AutoRotate = false };
        reader.Options.TryHarder = true;
        reader.Options.PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE };
        BlinkDetector.DoubleBlink += OnDoubleBlink;

        if (engine == QrEngine.WeChat)
        {
            string err = WeChatQr.Init(System.IO.Path.Combine(Application.streamingAssetsPath, weChatModelFolder));
            if (!WeChatQr.Available)
            {
                Debug.LogWarning("[QrGazeSender] WeChat okuyucu kullanılamıyor, ZXing'e geçildi: " + err);
                engine = QrEngine.ZXing;
            }
            else if (err != null) Debug.LogWarning("[QrGazeSender] " + err);
            else Debug.Log("[QrGazeSender] WeChat QR okuyucu (CNN + süper çözünürlük) hazır.");
        }
        activeEngine = engine;
        lineMat = new Material(Shader.Find("Sprites/Default"));
    }

    void Update()
    {
        while (ObjectCommandSender.Replies.TryDequeue(out var reply)) Notify(reply, Color.cyan);
        var feed = GazeOnCameraFeed.Instance;
        if (feed == null) return;
        int w = feed.FrameWidth, h = feed.FrameHeight;
        if (w == 0 || h == 0) return;

        if (!scanning && Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + scanInterval;
            RectInt r = feed.DisplayedRegion;
            if (topDown == null || topDown.Length != r.width * r.height) topDown = new Color32[r.width * r.height];
            feed.CopyRegionTopDown(r, topDown);
            scanning = true;
            float stamp = Time.unscaledTime;
            var origin = new Vector2(r.x, r.y);
            Vector2? gazePx = null;
            if (zoomAroundGaze && feed.HasGaze)
                gazePx = feed.GazePixel - origin;
            Task.Run(() => Scan(r.width, r.height, stamp, gazePx, origin));
        }

        float stampNow = lastQrsTime;
        if (stampNow != mergedStamp)
        {
            mergedStamp = stampNow;
            foreach (var q in lastQrs) tracks[q.text] = new Track { hit = q, lastSeen = stampNow };
        }
        expired.Clear();
        foreach (var kv in tracks) if (Time.unscaledTime - kv.Value.lastSeen > forgetAfter) expired.Add(kv.Key);
        foreach (var k in expired) tracks.Remove(k);

        string current = feed.HasGaze ? FindGazedQr(feed.GazePixel) : null;
        if (current != null)
        {
            heldQr = current;
            heldUntil = Time.unscaledTime + gazeHoldTime;
        }
        gazedQr = current;
        var qrs = new QrHit[tracks.Count];
        int qi = 0;
        foreach (var t in tracks.Values) qrs[qi++] = t.hit;
        visibleQrCount = qrs.Length;
        feed.SetHighlight(current != null ? gazedQrColor : (Color?)null);

        if (visibleQrCount != lastLoggedCount)
        {
            Debug.Log($"[QrGazeSender] Görüntüde {visibleQrCount} QR var");
            lastLoggedCount = visibleQrCount;
        }
        var nowSeen = new HashSet<string>();
        foreach (var q in qrs)
        {
            nowSeen.Add(q.text);
            if (!seenRecently.Contains(q.text)) Notify("QR algılandı: " + Short(q.text), Color.cyan);
        }
        seenRecently.Clear();
        seenRecently.UnionWith(nowSeen);

        if (drawOutlines) DrawOutlines(feed, qrs, current, w, h);
        else HideOutlinesFrom(0);
        if (showNotifications) UpdateText(feed, qrs.Length, current);
        else if (text != null) text.gameObject.SetActive(false);
    }

    void DrawOutlines(GazeOnCameraFeed feed, QrHit[] qrs, string gazed, int w, int h)
    {
        var panel = feed.Panel;
        int used = 0;
        if (panel != null)
        {
            foreach (var q in qrs)
            {
                Vector2 size = q.max - q.min;
                float pad = Mathf.Max(size.x, size.y) * q.edgePad;
                Vector2 a = q.min - Vector2.one * pad, b = q.max + Vector2.one * pad;
                Vector2[] corners = { new Vector2(a.x, a.y), new Vector2(b.x, a.y), new Vector2(b.x, b.y), new Vector2(a.x, b.y) };
                var pts = new Vector3[4];
                bool ok = true;
                for (int i = 0; i < 4 && ok; i++) ok = feed.TryImagePixelToPanelLocal(corners[i], out pts[i]);
                if (!ok) continue;

                var lr = GetOutline(used++, panel);
                bool isGazed = q.text == gazed;
                lr.startColor = lr.endColor = isGazed ? gazedQrColor : outlineColor;
                lr.widthMultiplier = isGazed ? outlineWidth * 2f : outlineWidth;
                lr.SetPositions(pts);
            }
        }
        HideOutlinesFrom(used);
    }

    LineRenderer GetOutline(int i, Transform panel)
    {
        while (outlines.Count <= i)
        {
            var go = new GameObject("QrOutline" + outlines.Count);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = 4;
            lr.material = lineMat;
            lr.numCornerVertices = 2;
            outlines.Add(lr);
        }
        var o = outlines[i];
        if (o.transform.parent != panel) o.transform.SetParent(panel, false);
        o.gameObject.SetActive(true);
        return o;
    }

    void HideOutlinesFrom(int i)
    {
        for (; i < outlines.Count; i++) outlines[i].gameObject.SetActive(false);
    }

    void UpdateText(GazeOnCameraFeed feed, int count, string gazed)
    {
        var panel = feed.Panel;
        if (panel == null) return;
        if (text == null)
        {
            var go = new GameObject("QrNotification");
            text = go.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.font = font;
            go.GetComponent<MeshRenderer>().material = font.material;
            text.fontSize = 64;
            text.anchor = TextAnchor.UpperCenter;
            text.alignment = TextAlignment.Center;
        }
        var t = text.transform;
        if (t.parent != panel) t.SetParent(panel, false);
        text.gameObject.SetActive(true);
        t.localPosition = feed.StatusTextLocal;
        Vector3 ps = panel.lossyScale;
        float k = textSize * 0.1f;
        t.localScale = new Vector3(k / Mathf.Max(ps.x, 1e-4f), k / Mathf.Max(ps.y, 1e-4f), 1f);

        string viewName = feed.StackText;
        string status = gazed != null
            ? $"Bakılıyor: {Short(gazed)}  (göndermek için çift kırp)"
            : $"Görülen QR: {count}";
        status = viewName + "  ·  " + status;
        if (feed.ShowingRemote && feed.RemoteFrameAge > 1.5f)
            status += "\nGörüntü gelmiyor (" + (feed.Remote != null ? feed.Remote.Status : "-") + ")";

        if (Time.unscaledTime < toastUntil)
        {
            text.text = toast + "\n" + status;
            text.color = toastColor;
        }
        else
        {
            text.text = status;
            text.color = gazed != null ? gazedQrColor : Color.white;
        }
    }

    void Notify(string message, Color color)
    {
        toast = message;
        toastColor = color;
        toastUntil = Time.unscaledTime + notificationTime;
    }

    static string Short(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\n", " ").Replace("\r", " ");
        return s.Length > 40 ? s.Substring(0, 37) + "..." : s;
    }

    Color32[] zoomBuf;
    byte[] gray, zoomGray;
    QrEngine activeEngine;

    void Scan(int w, int h, float stamp, Vector2? gazePx, Vector2 origin)
    {
        try
        {
            var list = new List<QrHit>();

            if (activeEngine == QrEngine.WeChat)
            {
                if (gray == null || gray.Length != w * h) gray = new byte[w * h];
                for (int i = 0; i < gray.Length; i++)
                {
                    var c = topDown[i];
                    gray[i] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);
                }
                foreach (var hit in WeChatQr.Decode(gray, w, h))
                {
                    if (list.Exists(q => q.text == hit.text)) continue;
                    Vector2 mn = hit.corners[0], mx = hit.corners[0];
                    foreach (var c in hit.corners) { mn = Vector2.Min(mn, c); mx = Vector2.Max(mx, c); }
                    list.Add(new QrHit { text = hit.text, min = mn, max = mx, edgePad = 0f });
                }
                if (gazePx.HasValue && !list.Exists(q => Contains(q, gazePx.Value, boxMargin)))
                {
                    int cs = Math.Min(zoomCropSize, Math.Min(w, h));
                    int f = Math.Max(2, zoomFactor);
                    int x0 = Mathf.Clamp((int)gazePx.Value.x - cs / 2, 0, w - cs);
                    int y0 = Mathf.Clamp((int)gazePx.Value.y - cs / 2, 0, h - cs);
                    int zs = cs * f;
                    if (zoomGray == null || zoomGray.Length != zs * zs) zoomGray = new byte[zs * zs];
                    for (int y = 0; y < zs; y++)
                    {
                        int row = (y0 + y / f) * w + x0;
                        for (int x = 0; x < zs; x++) zoomGray[y * zs + x] = gray[row + x / f];
                    }
                    foreach (var hit in WeChatQr.Decode(zoomGray, zs, zs))
                    {
                        if (list.Exists(q => q.text == hit.text)) continue;
                        Vector2 mn = hit.corners[0], mx = hit.corners[0];
                        foreach (var c in hit.corners) { mn = Vector2.Min(mn, c); mx = Vector2.Max(mx, c); }
                        var off = new Vector2(x0, y0);
                        list.Add(new QrHit { text = hit.text, min = off + mn / f, max = off + mx / f, edgePad = 0f });
                    }
                }
                lastQrs = Offset(list, origin);
                lastQrsTime = stamp;
                return;
            }

            AddResults(list, reader.DecodeMultiple(topDown, w, h), Vector2.zero, 1f);

            if (gazePx.HasValue)
            {
                int cs = Math.Min(zoomCropSize, Math.Min(w, h));
                int f = Math.Max(2, zoomFactor);
                int x0 = Mathf.Clamp((int)gazePx.Value.x - cs / 2, 0, w - cs);
                int y0 = Mathf.Clamp((int)gazePx.Value.y - cs / 2, 0, h - cs);
                int zs = cs * f;
                if (zoomBuf == null || zoomBuf.Length != zs * zs) zoomBuf = new Color32[zs * zs];
                Upscale(topDown, w, x0, y0, cs, f, zoomBuf);
                AddResults(list, reader.DecodeMultiple(zoomBuf, zs, zs), new Vector2(x0, y0), 1f / f);
            }
            lastQrs = Offset(list, origin);
            lastQrsTime = stamp;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[QrGazeSender] Tarama hatası: " + e.Message);
        }
        finally
        {
            scanning = false;
        }
    }

    static QrHit[] Offset(List<QrHit> list, Vector2 origin)
    {
        var a = list.ToArray();
        for (int i = 0; i < a.Length; i++) { a[i].min += origin; a[i].max += origin; }
        return a;
    }

    static bool Contains(QrHit q, Vector2 px, float margin)
    {
        Vector2 size = q.max - q.min;
        float pad = Mathf.Max(size.x, size.y) * margin;
        return px.x >= q.min.x - pad && px.x <= q.max.x + pad && px.y >= q.min.y - pad && px.y <= q.max.y + pad;
    }

    static void AddResults(List<QrHit> list, Result[] results, Vector2 offset, float scale)
    {
        if (results == null) return;
        foreach (var r in results)
        {
            if (r?.ResultPoints == null || r.ResultPoints.Length == 0) continue;
            if (list.Exists(q => q.text == r.Text)) continue;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var p in r.ResultPoints)
            {
                if (p == null) continue;
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            list.Add(new QrHit {
                text = r.Text,
                min = offset + new Vector2(minX, minY) * scale,
                max = offset + new Vector2(maxX, maxY) * scale,
                edgePad = 0.18f });
        }
    }

    static void Upscale(Color32[] src, int srcW, int x0, int y0, int cs, int f, Color32[] dst)
    {
        int zs = cs * f;
        for (int y = 0; y < zs; y++)
        {
            float sy = (y + 0.5f) / f - 0.5f;
            int iy = Math.Max(0, Math.Min(cs - 2, (int)Math.Floor(sy)));
            float fy = Math.Max(0f, Math.Min(1f, sy - iy));
            int r0 = (y0 + iy) * srcW + x0, r1 = r0 + srcW;
            for (int x = 0; x < zs; x++)
            {
                float sx = (x + 0.5f) / f - 0.5f;
                int ix = Math.Max(0, Math.Min(cs - 2, (int)Math.Floor(sx)));
                float fx = Math.Max(0f, Math.Min(1f, sx - ix));
                Color32 a = src[r0 + ix], b = src[r0 + ix + 1], c = src[r1 + ix], d = src[r1 + ix + 1];
                float la = a.r * 0.3f + a.g * 0.59f + a.b * 0.11f, lb = b.r * 0.3f + b.g * 0.59f + b.b * 0.11f;
                float lc = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f, ld = d.r * 0.3f + d.g * 0.59f + d.b * 0.11f;
                byte l = (byte)((la * (1 - fx) + lb * fx) * (1 - fy) + (lc * (1 - fx) + ld * fx) * fy);
                dst[y * zs + x] = new Color32(l, l, l, 255);
            }
        }
    }

    string FindGazedQr(Vector2 px)
    {
        string best = null;
        float bestDist = float.MaxValue;
        bool stickyValid = heldQr != null && Time.unscaledTime <= heldUntil;
        foreach (var t in tracks.Values)
        {
            var q = t.hit;
            Vector2 size = q.max - q.min;
            float margin = stickyValid && q.text == heldQr ? boxMargin * 2f : boxMargin;
            float pad = Mathf.Max(size.x, size.y) * margin;
            if (px.x < q.min.x - pad || px.x > q.max.x + pad || px.y < q.min.y - pad || px.y > q.max.y + pad)
                continue;
            float d = Vector2.Distance(px, (q.min + q.max) * 0.5f);
            if (d < bestDist) { bestDist = d; best = q.text; }
        }
        return best;
    }

    string NearestQr(Vector2 px, float maxFactor)
    {
        string best = null;
        float bestRel = float.MaxValue;
        foreach (var t in tracks.Values)
        {
            var q = t.hit;
            float size = Mathf.Max(1f, Mathf.Max(q.max.x - q.min.x, q.max.y - q.min.y));
            float dx = Mathf.Max(0f, Mathf.Max(q.min.x - px.x, px.x - q.max.x));
            float dy = Mathf.Max(0f, Mathf.Max(q.min.y - px.y, px.y - q.max.y));
            float rel = Mathf.Sqrt(dx * dx + dy * dy) / size;
            if (rel <= maxFactor && rel < bestRel) { bestRel = rel; best = q.text; }
        }
        return best;
    }

    void OnDoubleBlink()
    {
        if (GazeSelector.OwnsGaze) return;
        string qr = Time.unscaledTime <= heldUntil ? heldQr : null;
        var feedNow = GazeOnCameraFeed.Instance;
        if (string.IsNullOrEmpty(qr) && feedNow != null && feedNow.HasGaze)
        {
            qr = NearestQr(feedNow.GazePixel, doubleBlinkSnap);
            if (qr != null) Debug.Log("[QrGazeSender] Bakılan QR bulunamadı, en yakın QR seçildi: " + Short(qr));
        }
        if (string.IsNullOrEmpty(qr))
        {
            Debug.Log("[QrGazeSender] Çift kırpma algılandı ama bakılan bir QR yok.");
            Notify("Bakılan QR yok", new Color(1f, 0.5f, 0.2f));
            return;
        }
        heldUntil = 0f;
        lastSent = qr;
        var obj = ObjectCommandSender.Find(qr);
        if (obj == null)
        {
            Notify("Kayıtlı komut yok: " + Short(qr) + "  (vr_command.json → objects)", new Color(1f, 0.5f, 0.2f));
            Debug.Log("[QrGazeSender] QR için kayıtlı nesne yok: " + qr);
            return;
        }
        GazeOnCameraFeed.Instance?.Flash();
        bool ok = ObjectCommandSender.Send(obj, out string info);
        Notify(info, ok ? Color.green : Color.red);
        Debug.Log("[QrGazeSender] " + info);
    }

    void OnDestroy()
    {
        BlinkDetector.DoubleBlink -= OnDoubleBlink;
        foreach (var o in outlines) if (o != null) Destroy(o.gameObject);
        if (text != null) Destroy(text.gameObject);
    }
}
