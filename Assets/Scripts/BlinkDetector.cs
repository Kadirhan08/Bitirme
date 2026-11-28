using System;
using UnityEngine;
using UnityEngine.Events;

[DefaultExecutionOrder(-50)]
public class BlinkDetector : MonoBehaviour
{
    [Header("Eşikler")]
    [Range(0f, 1f)]
    [Tooltip("Openness bu değerin altına düşünce göz 'kapalı' sayılır. Hızlı doğal kırpmada göz izleyici tam 0'a\n" +
             "inmeyebilir; algılanmıyorsa büyüt (0,35-0,45), istemeden tetikleniyorsa küçült.")]
    public float closedThreshold = 0.35f;
    [Range(0f, 1f)]
    [Tooltip("Openness bu değerin üstüne çıkınca göz 'açık' sayılır (titreşimi önlemek için kapanma eşiğinden yüksek).")]
    public float openThreshold = 0.5f;
    [Tooltip("Bilinçli kırpma için en kısa kapalı kalma süresi (saniye).")]
    public float minClosed = 0.4f;
    [Tooltip("En uzun süre (saniye). Daha uzunsa göz dinlendirme / gözlük çıkarma sayılır.")]
    public float maxClosed = 1.0f;
    [Tooltip("Ard arda iki tetik arasında en az bu kadar süre geçmeli (saniye).")]
    public float cooldown = 0.5f;

    [Header("Çift kırpma")]
    [Tooltip("Çift kırpmadaki her bir kırpmanın en kısa / en uzun kapalı kalma süresi (saniye).")]
    public float shortMin = 0.02f;
    public float shortMax = 0.4f;
    [Tooltip("İki kısa kırpma arasındaki en uzun süre (ilk kırpmanın açılışından ikincinin kapanışına, saniye).")]
    public float doubleWindow = 0.6f;
    [Tooltip("Her kırpmanın süresini ve en düşük openness'ı Console'a yaz (eşikleri ayarlamak için).")]
    public bool logBlinks = false;
    public UnityEvent onDoubleBlink;
    public static event Action DoubleBlink;

    [Header("Uzun kapalı tutma")]
    [Tooltip("Gözler en az bu kadar kapalı tutulup açılınca 'uzun kırpma' olayı (ör. görünüm geçişi), saniye.")]
    public float longMin = 2.0f;
    [Tooltip("Bundan uzun kapalı kalma yok sayılır (gözlüğü çıkarma, dinlenme), saniye.")]
    public float longMax = 4.0f;
    public UnityEvent onLongBlink;
    public static event Action LongBlink;

    [Header("Olay")]
    [Tooltip("Inspector'dan bağlanabilir (ör. seçim, komut onayı).")]
    public UnityEvent onDeliberateBlink;

    public static event Action DeliberateBlink;

    [Header("Durum (salt okunur)")]
    [SerializeField] bool eyesClosed;
    [SerializeField] float closedFor;
    [SerializeField] int deliberateCount;
    [SerializeField] int doubleCount;
    [SerializeField] int longCount;

    float closedSince;
    float lastFire = -10f;
    float lastShortOpen = -10f;
    float minOpenness = 1f;

    void Update()
    {
        float l = FaceTracking.openness_L;
        float r = FaceTracking.openness_R;
        float now = Time.unscaledTime;

        if (!eyesClosed)
        {
            if (l < closedThreshold && r < closedThreshold)
            {
                eyesClosed = true;
                closedSince = now;
                minOpenness = Mathf.Min(l, r);
                if (now - lastShortOpen > doubleWindow) lastShortOpen = -10f;
            }
        }
        else
        {
            closedFor = now - closedSince;
            minOpenness = Mathf.Min(minOpenness, Mathf.Min(l, r));

            if (l > openThreshold && r > openThreshold)
            {
                eyesClosed = false;
                if (logBlinks) Debug.Log($"[BlinkDetector] kırpma {closedFor * 1000f:F0} ms, en düşük openness {minOpenness:F2}");
                bool inWindow = closedFor >= minClosed && closedFor <= maxClosed;
                if (inWindow && now - lastFire >= cooldown)
                {
                    lastFire = now;
                    deliberateCount++;
                    Debug.Log($"[BlinkDetector] Bilinçli kırpma ({closedFor * 1000f:F0} ms)");
                    onDeliberateBlink?.Invoke();
                    DeliberateBlink?.Invoke();
                }

                if (closedFor >= longMin && closedFor <= longMax)
                {
                    longCount++;
                    Debug.Log($"[BlinkDetector] Uzun kırpma ({closedFor:F1} s)");
                    onLongBlink?.Invoke();
                    LongBlink?.Invoke();
                }

                bool isShort = closedFor >= shortMin && closedFor <= shortMax;
                if (isShort)
                {
                    if (closedSince - lastShortOpen <= doubleWindow)
                    {
                        lastShortOpen = -10f;
                        doubleCount++;
                        Debug.Log("[BlinkDetector] Çift kırpma");
                        onDoubleBlink?.Invoke();
                        DoubleBlink?.Invoke();
                    }
                    else
                    {
                        lastShortOpen = now;
                    }
                }
                else
                {
                    lastShortOpen = -10f;
                }
                closedFor = 0f;
            }
        }
    }
}
