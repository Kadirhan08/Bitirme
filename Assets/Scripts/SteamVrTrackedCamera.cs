using System;
using System.Runtime.InteropServices;
using UnityEngine;
using Valve.VR;

public class SteamVrTrackedCamera
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public Texture2D Texture { get; private set; }
    public uint FrameSequence { get; private set; }
    public bool Distorted => frameType == EVRTrackedCameraFrameType.Distorted;
    public FisheyeLens[] Lenses { get; private set; }

    byte[] frame;
    GCHandle frameHandle;
    ulong streamHandle;
    CVRTrackedCamera trackedCamera;
    EVRTrackedCameraFrameType frameType;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ShutdownLeftoverOpenVR()
    {
        try
        {
            OpenVR.Shutdown();
        }
        catch (DllNotFoundException) { }
        catch (Exception e)
        {
            Debug.LogWarning("[SteamVrTrackedCamera] Eski OpenVR bağlantısı kapatılamadı: " + e.Message);
        }
    }

    public SteamVrTrackedCamera(bool undistorted = true)
    {
        frameType = undistorted ? EVRTrackedCameraFrameType.Undistorted : EVRTrackedCameraFrameType.Distorted;
    }

    public string Start()
    {
        var initErr = EVRInitError.None;
        OpenVR.Init(ref initErr, EVRApplicationType.VRApplication_Background);
        if (initErr != EVRInitError.None)
            return "OpenVR bağlanamadı: " + initErr + " (SteamVR açık mı?)";

        trackedCamera = OpenVR.TrackedCamera;
        if (trackedCamera == null) return "OpenVR TrackedCamera arayüzü alınamadı.";

        const uint hmd = OpenVR.k_unTrackedDeviceIndex_Hmd;
        bool hasCamera = false;
        var err = trackedCamera.HasCamera(hmd, ref hasCamera);
        if (err != EVRTrackedCameraError.None || !hasCamera)
            return "Gözlükte kamera bulunamadı (" + err + "). SteamVR → Ayarlar → Kamera → 'Kamerayı etkinleştir' açık mı?";

        uint w = 0, h = 0, size = 0;
        err = trackedCamera.GetCameraFrameSize(hmd, frameType, ref w, ref h, ref size);
        if (err != EVRTrackedCameraError.None || size == 0)
            return "Kamera kare boyutu alınamadı: " + err;

        err = trackedCamera.AcquireVideoStreamingService(hmd, ref streamHandle);
        if (err != EVRTrackedCameraError.None || streamHandle == 0)
            return "Kamera akışı başlatılamadı: " + err;

        Width = (int)w;
        Height = (int)h;
        frame = new byte[size];
        frameHandle = GCHandle.Alloc(frame, GCHandleType.Pinned);
        Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        Debug.Log($"[SteamVrTrackedCamera] Akış başladı: {Width}x{Height}, {frameType}");
        if (Distorted) ReadLenses(hmd);
        return null;
    }

    public string SetFrameType(bool distorted)
    {
        var type = distorted ? EVRTrackedCameraFrameType.Distorted : EVRTrackedCameraFrameType.Undistorted;
        if (type == frameType) return null;
        if (streamHandle == 0 || trackedCamera == null) return "akış açık değil";
        const uint hmd = OpenVR.k_unTrackedDeviceIndex_Hmd;
        uint w = 0, h = 0, size = 0;
        var err = trackedCamera.GetCameraFrameSize(hmd, type, ref w, ref h, ref size);
        if (err != EVRTrackedCameraError.None || size == 0) return "kare boyutu alınamadı: " + err;
        frameType = type;
        if (size != frame.Length)
        {
            if (frameHandle.IsAllocated) frameHandle.Free();
            frame = new byte[size];
            frameHandle = GCHandle.Alloc(frame, GCHandleType.Pinned);
        }
        if (w != Width || h != Height)
        {
            Width = (int)w; Height = (int)h;
            Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        }
        FrameSequence = 0;
        if (Distorted && Lenses == null) ReadLenses(hmd);
        Debug.Log($"[SteamVrTrackedCamera] Kare türü: {frameType}, {Width}x{Height}");
        return null;
    }

    void ReadLenses(uint hmd)
    {
        try
        {
            var sys = OpenVR.System;
            var perr = ETrackedPropertyError.TrackedProp_Success;
            int nCam = sys != null ? sys.GetInt32TrackedDeviceProperty(hmd, ETrackedDeviceProperty.Prop_NumCameras_Int32, ref perr) : 0;
            if (perr != ETrackedPropertyError.TrackedProp_Success || nCam <= 0) nCam = 2;
            nCam = Math.Min(nCam, 4);

            int per = (int)OpenVR.k_unMaxDistortionFunctionParameters;
            var coeffs = new float[per * nCam];
            var funcs = new int[nCam];
            bool haveCoeffs = false;
            if (sys != null)
            {
                var hc = GCHandle.Alloc(coeffs, GCHandleType.Pinned);
                var hf = GCHandle.Alloc(funcs, GCHandleType.Pinned);
                try
                {
                    var e1 = ETrackedPropertyError.TrackedProp_Success;
                    var e2 = ETrackedPropertyError.TrackedProp_Success;
                    sys.GetArrayTrackedDeviceProperty(hmd, ETrackedDeviceProperty.Prop_CameraDistortionFunction_Int32_Array,
                        OpenVR.k_unInt32PropertyTag, hf.AddrOfPinnedObject(), (uint)(funcs.Length * 4), ref e1);
                    sys.GetArrayTrackedDeviceProperty(hmd, ETrackedDeviceProperty.Prop_CameraDistortionCoefficients_Float_Array,
                        OpenVR.k_unFloatPropertyTag, hc.AddrOfPinnedObject(), (uint)(coeffs.Length * 4), ref e2);
                    haveCoeffs = e1 == ETrackedPropertyError.TrackedProp_Success && e2 == ETrackedPropertyError.TrackedProp_Success;
                }
                finally { hc.Free(); hf.Free(); }
            }

            var lenses = new FisheyeLens[nCam];
            for (uint i = 0; i < nCam; i++)
            {
                var f = new HmdVector2_t();
                var c = new HmdVector2_t();
                var err = trackedCamera.GetCameraIntrinsics(hmd, i, frameType, ref f, ref c);
                if (err != EVRTrackedCameraError.None || f.v0 <= 0f) { Debug.LogWarning($"[SteamVrTrackedCamera] Kamera {i} iç parametreleri alınamadı: {err}"); continue; }
                var lens = new FisheyeLens { fx = f.v0, fy = f.v1, cx = c.v0, cy = c.v1, Source = "SteamVR" };
                var fn = (EVRDistortionFunctionType)funcs[i];
                if (haveCoeffs && (fn == EVRDistortionFunctionType.FTheta || fn == EVRDistortionFunctionType.Extended_FTheta))
                {
                    for (int j = 0; j < 4; j++) lens.k[j] = coeffs[i * per + j];
                    lens.Source += " " + fn;
                }
                else lens.Source += $" (bozulma katsayısı yok: {fn}, eşit uzaklıklı varsayıldı)";
                lenses[i] = lens;
                Debug.Log($"[SteamVrTrackedCamera] Kamera {i} lensi: {lens}");
            }
            Lenses = lenses;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SteamVrTrackedCamera] Lens parametreleri okunamadı: " + e.Message);
        }
    }

    public bool Update()
    {
        if (streamHandle == 0) return false;
        var header = new CameraVideoStreamFrameHeader_t();
        var err = trackedCamera.GetVideoStreamFrameBuffer(streamHandle, frameType,
            frameHandle.AddrOfPinnedObject(), (uint)frame.Length,
            ref header, (uint)Marshal.SizeOf(typeof(CameraVideoStreamFrameHeader_t)));
        if (err != EVRTrackedCameraError.None || header.nFrameSequence == FrameSequence) return false;

        FrameSequence = header.nFrameSequence;
        Texture.LoadRawTextureData(frame);
        Texture.Apply(false);
        return true;
    }

    public void CopyTopDown(Color32[] dst)
    {
        if (frame == null) return;
        int n = Math.Min(dst.Length, frame.Length / 4);
        for (int i = 0, b = 0; i < n; i++, b += 4)
            dst[i] = new Color32(frame[b], frame[b + 1], frame[b + 2], 255);
    }

    public void CopyTopDown(RectInt r, Color32[] dst)
    {
        if (frame == null || dst.Length < r.width * r.height) return;
        for (int y = 0; y < r.height; y++)
        {
            int b = ((r.y + y) * Width + r.x) * 4, o = y * r.width;
            if (b + r.width * 4 > frame.Length) return;
            for (int x = 0; x < r.width; x++, b += 4)
                dst[o + x] = new Color32(frame[b], frame[b + 1], frame[b + 2], 255);
        }
    }

    public void Stop()
    {
        if (streamHandle != 0 && trackedCamera != null)
            trackedCamera.ReleaseVideoStreamingService(streamHandle);
        streamHandle = 0;
        if (frameHandle.IsAllocated) frameHandle.Free();
    }
}
