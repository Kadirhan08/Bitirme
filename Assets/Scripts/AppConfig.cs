using System;
using System.IO;
using UnityEngine;

[Serializable]
public class CameraEntry
{
    public string id = "";
    public string name = "";
    [Tooltip("ffmpeg giriş adresi: tcp://etukendk:5000, udp://0.0.0.0:5000, rtsp://..., http://.../stream.mjpg")]
    public string url = "";
    [Tooltip("ffmpeg giriş biçimi: h264 (ham H.264), mjpeg; boş = ffmpeg kendisi bulsun (RTSP, HTTP)")]
    public string format = "h264";
    [Tooltip("Kameranın yatay görüş açısı (derece). RPi Camera Module v2: 62, Module 3: 66, Module 3 Wide: 102")]
    public float hfov = 62f;
    [Tooltip("ffmpeg'e -i'den önce eklenecek ek giriş seçenekleri (ör. RTSP için -rtsp_transport tcp)")]
    public string extraInputArgs = "";
}

[Serializable]
public class VehicleConfig
{
    public bool enabled = true;
    [Tooltip("tcp:127.0.0.1:5760 (SITL), udp:0.0.0.0:14550 (dinle), udpout:100.x.x.x:14550")]
    public string connection = "tcp:127.0.0.1:5760";
    public float takeoffAlt = 3f;
    public float speed = 1f;
    public float yawRate = 0.5f;
    public float moveTime = 1f;
    [Tooltip("Dış niyet kaynağı (ileride EEG) için UDP portu; 0 = kapalı")]
    public int intentUdpPort = 14600;
}

[Serializable]
public class ObjectEntry
{
    [Tooltip("QR kodunun içeriği")]
    public string qr = "";
    public string name = "";
    [Tooltip("udp: host:port'a 'command' metnini gönderir. camera: 'command' kimlikli kamerayı açar. iot: 'command' kimlikli IoT cihazının panelini açar.")]
    public string type = "udp";
    [Tooltip("Boş = yerel ağa yayın (255.255.255.255); ya da IP / mDNS adı (esp32-lamba.local)")]
    public string host = "";
    public int port = 4210;
    public string command = "toggle";
}

[Serializable]
public class IotConfig
{
    [Tooltip("IoT hub'ı (cihazların kendini tanıttığı UDP sunucusu) aç")]
    public bool enabled = true;
    [Tooltip("mDNS adı: cihazlar <hubName>.local'i çözer. 'etuken' Linux makinenin adı, kullanma.")]
    public string hubName = "bitirme-hub";
    public bool mdns = true;
    [Tooltip("Hub'ın UDP portu (cihazların secrets.h → HUB_PORT ile aynı)")]
    public int port = 4200;
    [Tooltip("Paylaşılan anahtar (HMAC-SHA256). ESP32 secrets.h → IOT_KEY ile aynı olmalı.")]
    public string sharedKey = "";
    [Tooltip("İmzasız mesajları reddet (false yalnız deneme için)")]
    public bool requireKey = true;
    [Tooltip("Yeni cihazı sormadan kabul et (yalnız deneme için)")]
    public bool autoAccept = false;
    [Tooltip("Kalp atışı aralığının bu katı kadar sessizlikte çevrimdışı")]
    public float offlineFactor = 3f;
    [Tooltip("Bu kadar saniye sessiz kalan cihaz listeden düşer (onayı unutulmaz)")]
    public float removeAfterSec = 300f;
    [Tooltip("Onay kararları; göreli yol StreamingAssets'e göre")]
    public string devicesFile = "iot_devices.json";
}

[Serializable]
public class BlinkOverrides
{
    public float shortMin = -1, shortMax = -1, doubleWindow = -1, closedThreshold = -1, openThreshold = -1;
}

[Serializable]
public class GazeOverrides
{
    public float dwellBeforeBlink = -1, rememberAfterLeave = -1;
}

[Serializable]
public class AppConfigData
{
    public string ffmpegPath = "ffmpeg";
    public CameraEntry[] cameras = new CameraEntry[0];
    public VehicleConfig vehicle = new VehicleConfig();
    public ObjectEntry[] objects = new ObjectEntry[0];
    public IotConfig iot = new IotConfig();
    public BlinkOverrides blink = new BlinkOverrides();
    public GazeOverrides gaze = new GazeOverrides();
}

public static class AppConfig
{
    public const string FileName = "vr_command.json";
    static AppConfigData data;
    public static string LoadError { get; private set; }

    public static string FilePath => Path.Combine(Application.streamingAssetsPath, FileName);

    public static AppConfigData Data
    {
        get { if (data == null) Reload(); return data; }
    }

    public static void Reload()
    {
        LoadError = null;
        try
        {
            if (!File.Exists(FilePath)) { LoadError = FilePath + " yok, varsayılanlar kullanılıyor"; data = new AppConfigData(); }
            else data = JsonUtility.FromJson<AppConfigData>(File.ReadAllText(FilePath)) ?? new AppConfigData();
        }
        catch (Exception e)
        {
            LoadError = FileName + " okunamadı (" + e.Message + "), varsayılanlar kullanılıyor";
            data = new AppConfigData();
        }
        if (data.cameras == null) data.cameras = new CameraEntry[0];
        if (data.objects == null) data.objects = new ObjectEntry[0];
        if (data.vehicle == null) data.vehicle = new VehicleConfig();
        if (data.iot == null) data.iot = new IotConfig();
        if (data.blink == null) data.blink = new BlinkOverrides();
        if (data.gaze == null) data.gaze = new GazeOverrides();
        if (LoadError != null) Debug.LogWarning("[AppConfig] " + LoadError);
        else Debug.Log($"[AppConfig] {FileName}: {data.cameras.Length} kamera, {data.objects.Length} nesne, araç: {(data.vehicle.enabled ? data.vehicle.connection : "kapalı")}");
    }

    public static CameraEntry FindCamera(string id)
    {
        foreach (var c in Data.cameras) if (string.Equals(c.id, id, StringComparison.OrdinalIgnoreCase)) return c;
        return null;
    }
}
