# Bakış ve Göz Kırpma ile Kontrol / Gaze and Blink Control

**[Türkçe](#türkçe)** · **[English](#english)**

---

## Türkçe

### Genel bakış

Bu proje, **HTC Vive Pro Eye** gözlüğünün göz izleyicisiyle bir şeye **bakıp çift kırparak** onu kontrol
etmeyi sağlar:

- **Kamera görüntüsü:** gözlüğün ön kamerası (passthrough) ya da ağdaki bir kamera (ör. Raspberry Pi
  kamerası, RTSP) gözlükte gösterilir.
- **QR ile nesne seçme:** görüntüdeki bir QR koduna bakıp çift kırpınca ona bağlı eylem çalışır: ESP32'ye
  UDP komutu, kamera değiştirme ya da IoT cihaz paneli.
- **Drone:** MAVLink üzerinden ArduPilot (gerçek araç ya da SITL simülatörü) kontrolü. Güvenlik kuralları
  var: yerdeyken hareket yok, havadayken disarm yok, bayat komutlar reddedilir. Ayrıca ileride EEG gibi dış
  kaynaklardan komut almak için bir UDP portu vardır.
- **IoT hub:** ESP32 cihazları kendini tanıtır (HMAC imzalı UDP). Yeni cihaz kullanıcı onayından sonra
  kullanılabilir; cihazın düğmeleri, anahtarları ve kaydırıcıları canlı kontrol edilir.
- **Göz testleri:** sakkad, düzgün takip ve verjans test sahneleri; göz verisi dosyaya kaydedilir.

Projenin **iki arayüzü** var. İkisi de aynı ayar dosyasını (`Assets/StreamingAssets/vr_command.json`) ve aynı
drone/IoT kodunu kullanır:

| | **Unity arayüzü (VR)** | **SDL masaüstü uygulaması** |
|---|---|---|
| Ne için | Gözlükle, göz izlemeli asıl deneyim | Gözlüksüz geliştirme/deneme; Unity çalıştıramayan makineler (Raspberry Pi 5) |
| Platform | Windows | Windows, Linux (x86_64 ve ARM64 / Raspberry Pi 5) |
| Bakış | Göz izleyici (SRanipal) | Fare imleci |
| Çift kırpma | Gözler | Görüntüye sol tık |
| Klasör | `Assets/` (Unity 2022.3.32f1) | `Desktop/` ([ayrıntılı belge](Desktop/README.md)) |

> **Unity'de gözlük yoksa:** fare, HUD düğmelerine (Kameralar, Drone, IoT) bakmanın yerine geçer ve sol tık
> çift kırpma sayılır. Göz verisi hiç gelmemişse bu hemen, gelip kesilirse iki saniye sonra olur. **QR seçimi
> ise gerçek göz izleyici ister.** Gözlüksüz tam deneme için SDL uygulamasını kullanın; orada fare QR kodlarını
> da seçer.

**Depo yapısı**

```
Assets/Scenes/MainScene.unity     Unity ana sahnesi
Assets/Ocular Detect Test/        göz testi sahneleri
Assets/Scripts/                   Unity betikleri (Vehicle/Core ve Iot/Core iki uygulamada ortak)
Assets/StreamingAssets/           vr_command.json (ayarlar), QR modeli
Assets/ViveSR/                    HTC SRanipal göz izleme SDK'sı
Desktop/                          SDL3 + Dear ImGui masaüstü uygulaması (Unity bu klasörü derlemez)
```

**Ayarlar (`vr_command.json`):** `cameras` (ffmpeg adresleri), `vehicle.connection` (ör. SITL için
`tcp:127.0.0.1:5760`), `objects` (QR metni → eylem), `iot` (hub portu, `sharedKey`). **`iot.sharedKey`
değerini değiştirin** ve ESP32'lerdeki `IOT_KEY` ile aynı yapın; depodaki değer yalnızca örnektir.

### Windows'ta çalıştırma

**Önce (iki arayüz için de):**

1. [Git](https://git-scm.com/download/win) ve **Git LFS** kurun. DLL'ler, modeller ve görseller Git LFS'te
   durur. GitHub'dan ZIP indirirseniz ya da LFS olmadan klonlarsanız bu dosyalar boş işaretçi olarak gelir ve
   Unity hata verir.
   ```powershell
   git lfs install
   git clone https://github.com/Kadirhan08/Bitirme.git
   ```
2. Uzak kameralar için FFmpeg: `winget install Gyan.FFmpeg` (ya da `vr_command.json → ffmpegPath`
   alanına `ffmpeg.exe`'nin tam yolunu yazın).

#### Unity arayüzü (VR)

1. **Unity Hub** ile **Unity 2022.3.32f1** kurun (sürüm `ProjectSettings/ProjectVersion.txt` ile aynı olmalı).
2. **SteamVR** ve göz izleme için **SR_Runtime** (VIVE Eye and Facial Tracking / SRanipal çalışma ortamı)
   kurun. Passthrough için SteamVR → Ayarlar → Kamera'yı açın.
3. Projeyi Unity Hub'dan açın, `Assets/Scenes/MainScene.unity` sahnesini açıp **Play**'e basın.
4. İlk kullanımda göz kalibrasyonu yapın (`C` tuşu).

| Tuş / girdi | İşlev |
|---|---|
| Bakış + çift kırpma | Bakılan düğmeyi ya da QR kodunu seç |
| Gözleri ~2 sn kapalı tut | Passthrough'a dön |
| `C` | Göz kalibrasyonu |
| `S` / `E` | Göz verisi kaydını başlat / durdur |
| `V`, `H`, kumanda tetiği | Passthrough'a dön |
| `F` / `I` | Balık gözü kubbe / sürükleyici görünüm aç-kapa |
| `Tab` | Drone telemetrisi |
| `T` `L` `Boşluk` oklar `PgUp`/`PgDn` `Z`/`X` | Drone: kalkış, iniş, havada dur, hareket, yukarı/aşağı, sapma (yalnız Editor'de) |

- **Derleme (Build):** Build Settings'teki sahne listesi şu an boş. Build almadan önce `MainScene`'i ekleyin.
- **QR okuyucu:** varsayılan WeChat/OpenCV okuyucusu (Standalone için `OPENCVSHARP` tanımlı). Kullanılamazsa
  ZXing'e kendiliğinden geçer.
- **Göz testleri:** `Assets/Ocular Detect Test/` altındaki `Saccades_Task`, `SmoothPursuits_Task` ve
  `Vergence_Task` sahneleri.

#### SDL masaüstü uygulaması

1. [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) kurun: `winget install Microsoft.DotNet.SDK.8`
2. Çalıştırın (PowerShell, depo klasöründe):
   ```powershell
   cd Desktop
   dotnet run --project src\VrCommand.Desktop
   ```
   Kamera vermezseniz uygulama yerleşik `demo_qr` ile açılır: gözlüğü takmışsınız gibi sanal bir oda. Masadaki
   her cihazın önünde bir QR kodu var. Kendi kameranız için `--camera rpi_kamera` gibi `vr_command.json`'daki
   kimliği verin.
3. .NET kurulu olmayan bir bilgisayar için tek klasörlük paket:
   ```powershell
   dotnet publish src\VrCommand.Desktop -c Release -r win-x64 --self-contained -o out\win-x64
   out\win-x64\vrcommand-desktop.exe
   ```

> Windows paketi derleniyor (`vrcommand-desktop.exe`, `SDL3.dll`, `cimgui.dll`) ama **henüz Windows'ta
> denenmedi**. Uygulama Linux'ta (x86_64 ve ARM64) test edildi.

| Girdi | İşlev |
|---|---|
| Fare | Bakış (QR üstünde sarıya döner) |
| Sol tık / `B` | Çift kırpma: bakılan QR'ın eylemini çalıştır (bırakınca; çift tık tek sayılır) |
| Sol tık / `B` 1,5–2,5 s basılı | Uzun kırpma: kameradan passthrough'a dön |
| `V` / `H` | Kamerayı kapat, passthrough'a (sanal oda) dön |
| `W` `A` `S` `D`, `Q`/`E`, `R`/`F`, sağ tık sürükle | Odada yürü, dön, yukarı/aşağı bak, etrafa bak (`Shift` koş, `C` başa dön) |
| `I` | Kamera panelinin çevresi: siyah ya da Unity'nin varsayılan gökyüzü (Unity `immersive`) |
| `Tab` | Telemetri |
| `T` `L` `Boşluk` oklar `PgUp`/`PgDn` `Z`/`X` | Drone komutları (Drone panelinden kapatılabilir) |
| `F11` / `F12` / `Ctrl+Q` | Tam ekran / ekran görüntüsü / çıkış |

Pencere, Unity uygulamasındaki gibi gözlüğün görüşüdür. Kamera açık değilken **passthrough** görünür. Masaüstünde
gözlük kamerası olmadığı için bu, 3B bir odadır (`demo_qr`): masada her `vr_command.json` nesnesi, QR kodu
bildiren her onaylı IoT cihazı ve bir kayıtsız örnek için QR kodlu bir cihaz durur. Uygulama, Unity'nin gözlük
kamerasını taradığı gibi bu görüntüyü tarar: yürüyün, QR'a bakın, tıklayın. Bir kamera açıldığında (menüden ya da
`camera` türündeki bir nesnenin QR'ına bakıp tıklayarak) görüntüsü Unity'deki gibi **kafaya sabit** bir
panelde, kameranın gerçek görüş açısı (`hfov`) kadar geniş ve çevresi siyah gösterilir.

Tüm seçenekler için `--help`.

### Linux'ta çalıştırma

#### SDL masaüstü uygulaması (önerilen)

**Geliştirme bilgisayarı (x86_64)** (Ubuntu; diğer dağıtımlar için
[.NET kurulum rehberi](https://learn.microsoft.com/dotnet/core/install/linux)):

```bash
sudo apt install dotnet-sdk-8.0 ffmpeg git-lfs
git lfs install && git clone https://github.com/Kadirhan08/Bitirme.git
cd Bitirme/Desktop
dotnet run --project src/VrCommand.Desktop
```

**Raspberry Pi 5** (64-bit Raspberry Pi OS):

1. Paketi hazırlayın (PC'de çapraz derleme ya da doğrudan Pi'de):
   ```bash
   cd Desktop
   ./scripts/publish.sh          # → out/linux-arm64/ (.NET gerekmez, ~90 MB)
   ```
   ImGui'nin ARM64 kütüphanesini de derler. PC'de `g++-aarch64-linux-gnu`, Pi'de `g++` gerekir.
2. `out/linux-arm64/` klasörünü Pi'ye kopyalayın. Pi'de `sudo apt install ffmpeg fonts-dejavu-core libegl1 libgles2`.
   Masaüstü olmayan Raspberry Pi OS'ta `libegl1` ve `libgles2` (GPU ile çizim) genelde eksiktir; yoksa uygulama
   yazılımla çizer, çalışır ama daha yavaştır.
3. Çalıştırın:
   ```bash
   ./vrcommand-desktop                    # masaüstünde pencere (Wayland/X11)
   ./vrcommand-desktop --driver kmsdrm    # masaüstü olmadan, doğrudan ekrana (en hafif)
   ```
   `kmsdrm` modu masaüstü oturumu açık değilken metin konsolundan çalıştırılmalı. Kullanıcı `video`,
   `render` ve `input` gruplarında olmalı (varsayılan `pi` kullanıcısı öyledir).

**Performans:** Pi 5'te donanımsal H.264 çözücü yok; video CPU'da çözülür. Kameradan 1080p yerine **720p**
göndermek en etkili iyileştirmedir. Ayrıntılar: [Desktop/README.md](Desktop/README.md).

> Uygulama gerçek bir **Raspberry Pi 5**'te sanal odada ve canlı kamerayla çalıştırıldı (yazılım çizici:
> kamera paneli ~47 kare/s, QR taraması ~20 ms). GPU ile çizim ve `kmsdrm` modu henüz Pi'de denenmedi.

#### Unity arayüzü

Linux'ta VR deneyimi **desteklenmiyor**: HTC'nin göz izleme SDK'sı (SRanipal) yalnız Windows'ta çalışıyor,
Unity'nin OpenXR eklentisi de Linux için derleme yapmıyor. Unity Editor'ün Linux sürümü projeyi düzenlemek
için açabilir, ama bu denenmedi ve projedeki yerel eklentiler Windows içindir. Linux'ta SDL uygulamasını
kullanın.

### Deneme araçları

- **Drone simülasyonu:** ArduPilot SITL. Linux'ta (ya da Windows'ta WSL içinde) `sim_vehicle.py -v ArduCopter`;
  varsayılan bağlantı `tcp:127.0.0.1:5760`. Mission Planner'ın simülatörünü kullanırsanız 5760'ı Mission Planner
  kendisi kullanır: `vehicle.connection`'ı simülatörün açtığı başka bir porta ayarlayın.
- **Sahte IoT cihazı:** `python3 Desktop/tools/fake_iot_device.py`. Hub'a imzalı bir "lamba" tanıtır; iki
  arayüzde de onaylayıp kontrol edebilirsiniz.
- **Raspberry Pi USB kamera:** `Desktop/tools/pi-camera-stream.sh` webcam'i TCP 5000'den yayınlar; ayarlarda
  `kpi5_kamera` olarak kayıtlı. Ayrıntılar: [Desktop/README.md](Desktop/README.md#raspberry-pi-usb-camera).
- **Testler:** `cd Desktop && dotnet test` (47 test). Ekransız uçtan uca kontrol:
  `dotnet run --project src/VrCommand.Desktop -- --smoke 30`

---

## English

### Overview

This project lets you **control things by looking at them and blinking twice**, using the eye tracker of an
**HTC Vive Pro Eye** headset:

- **Camera view:** the headset's front camera (passthrough) or a network camera (e.g. a Raspberry Pi camera,
  RTSP) is shown in the headset.
- **QR objects:** look at a QR code in the picture and double-blink to run its action: a UDP command to an
  ESP32, a camera switch, or an IoT device panel.
- **Drone:** ArduPilot control over MAVLink (a real vehicle or the SITL simulator). It has safety rules: no
  movement on the ground, no disarm in the air, stale commands are rejected. A UDP port also accepts commands
  from external sources such as a future EEG input.
- **IoT hub:** ESP32 devices announce themselves (HMAC-signed UDP). A new device can only be used after the
  user approves it; its buttons, toggles and sliders are then controlled live.
- **Eye tests:** saccade, smooth pursuit and vergence test scenes that record eye data to files.

The project has **two interfaces**. Both use the same config file
(`Assets/StreamingAssets/vr_command.json`) and the same drone/IoT code:

| | **Unity interface (VR)** | **SDL desktop app** |
|---|---|---|
| Purpose | The full headset experience with eye tracking | Development and testing without a headset; machines that cannot run Unity (Raspberry Pi 5) |
| Platform | Windows | Windows, Linux (x86_64 and ARM64 / Raspberry Pi 5) |
| Gaze | Eye tracker (SRanipal) | Mouse cursor |
| Double blink | Eyes | Left click on the picture |
| Folder | `Assets/` (Unity 2022.3.32f1) | `Desktop/` ([detailed docs](Desktop/README.md)) |

> **Unity without a headset:** the mouse stands in for gaze on the HUD buttons (Cameras, Drone, IoT) and a
> left click counts as a double blink. This happens at once if no eye data ever arrived, or two seconds after
> it stops. **Selecting a QR code still needs the real eye tracker.** For full testing without a headset, use
> the SDL app, where the mouse selects QR codes too.

**Repository layout**

```
Assets/Scenes/MainScene.unity     Unity main scene
Assets/Ocular Detect Test/        eye test scenes
Assets/Scripts/                   Unity scripts (Vehicle/Core and Iot/Core are shared with the desktop app)
Assets/StreamingAssets/           vr_command.json (settings), QR model
Assets/ViveSR/                    HTC SRanipal eye tracking SDK
Desktop/                          SDL3 + Dear ImGui desktop app (Unity does not compile this folder)
```

**Settings (`vr_command.json`):** `cameras` (ffmpeg URLs), `vehicle.connection` (e.g. `tcp:127.0.0.1:5760`
for SITL), `objects` (QR text → action), `iot` (hub port, `sharedKey`). **Change `iot.sharedKey`** and use the
same value as `IOT_KEY` on the ESP32s; the value in the repo is only a placeholder.

### Running on Windows

**First (for both interfaces):**

1. Install [Git](https://git-scm.com/download/win) and **Git LFS**. DLLs, models and images are stored in Git
   LFS. If you download a ZIP from GitHub or clone without LFS, those files arrive as empty pointers and Unity
   fails.
   ```powershell
   git lfs install
   git clone https://github.com/Kadirhan08/Bitirme.git
   ```
2. FFmpeg for network cameras: `winget install Gyan.FFmpeg` (or put the full path to `ffmpeg.exe` in
   `vr_command.json → ffmpegPath`).

#### Unity interface (VR)

1. Install **Unity 2022.3.32f1** through **Unity Hub** (it must match `ProjectSettings/ProjectVersion.txt`).
2. Install **SteamVR**, and **SR_Runtime** (the VIVE Eye and Facial Tracking / SRanipal runtime) for eye
   tracking. For passthrough, enable SteamVR → Settings → Camera.
3. Open the project from Unity Hub, open `Assets/Scenes/MainScene.unity` and press **Play**.
4. Run the eye calibration the first time (`C` key).

| Key / input | Action |
|---|---|
| Gaze + double blink | Select the gazed button or QR code |
| Keep eyes closed ~2 s | Back to passthrough |
| `C` | Eye calibration |
| `S` / `E` | Start / stop eye data recording |
| `V`, `H`, controller trigger | Back to passthrough |
| `F` / `I` | Toggle fisheye dome / immersive view |
| `Tab` | Drone telemetry |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | Drone: takeoff, land, hover, move, up/down, yaw (Editor only) |

- **Builds:** the scene list in Build Settings is currently empty. Add `MainScene` before building.
- **QR reader:** the default is the WeChat/OpenCV reader (`OPENCVSHARP` is defined for Standalone). If it is
  unavailable, it falls back to ZXing automatically.
- **Eye tests:** the `Saccades_Task`, `SmoothPursuits_Task` and `Vergence_Task` scenes under
  `Assets/Ocular Detect Test/`.

#### SDL desktop app

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0): `winget install Microsoft.DotNet.SDK.8`
2. Run it (PowerShell, in the repository folder):
   ```powershell
   cd Desktop
   dotnet run --project src\VrCommand.Desktop
   ```
   Without a camera the app opens the built-in `demo_qr`: a virtual room, as if you had the headset on, where
   every device on the table carries a QR code. For your own camera, pass its id from `vr_command.json`, e.g.
   `--camera rpi_kamera`.
3. A single-folder package for a PC without .NET:
   ```powershell
   dotnet publish src\VrCommand.Desktop -c Release -r win-x64 --self-contained -o out\win-x64
   out\win-x64\vrcommand-desktop.exe
   ```

> The Windows package builds (`vrcommand-desktop.exe`, `SDL3.dll`, `cimgui.dll`) but has **not been tried on
> Windows yet**. The app has been tested on Linux (x86_64 and ARM64).

| Input | Action |
|---|---|
| Mouse | Gaze (turns yellow on a QR) |
| Left click / `B` | Double blink: run the gazed QR's action (on release; a double-click counts once) |
| Hold left click / `B` 1.5–2.5 s | Long blink: from a camera back to the passthrough |
| `V` / `H` | Close the camera, back to the passthrough (virtual room) |
| `W` `A` `S` `D`, `Q`/`E`, `R`/`F`, right-drag | Walk, turn, look up/down, look around in the room (`Shift` runs, `C` resets) |
| `I` | Around the camera panel: black, or Unity's default skybox (Unity `immersive`) |
| `Tab` | Telemetry |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | Drone commands (can be turned off in the Drone panel) |
| `F11` / `F12` / `Ctrl+Q` | Fullscreen / screenshot / quit |

The window is the headset view, as in the Unity app. With no camera open you see the **passthrough**. The
desktop has no headset camera, so this is a 3D room (`demo_qr`): on its table stands one QR-coded device for
every `vr_command.json` object, every approved IoT device that announces a QR code, and one unregistered
sample. The app scans this picture the way the Unity app scans the headset camera: walk up, look at a QR,
click. When a camera is opened
(from the menu, or by looking at the QR of a `camera` object and clicking), its picture is shown as in Unity: a
**head-locked** panel as wide as the camera's real field of view (`hfov`), with black around it.

Run `--help` for all options.

### Running on Linux

#### SDL desktop app (recommended)

**Development machine (x86_64)** (Ubuntu; for other distributions see the
[.NET install guide](https://learn.microsoft.com/dotnet/core/install/linux)):

```bash
sudo apt install dotnet-sdk-8.0 ffmpeg git-lfs
git lfs install && git clone https://github.com/Kadirhan08/Bitirme.git
cd Bitirme/Desktop
dotnet run --project src/VrCommand.Desktop
```

**Raspberry Pi 5** (64-bit Raspberry Pi OS):

1. Build the package (cross-build on a PC, or directly on the Pi):
   ```bash
   cd Desktop
   ./scripts/publish.sh          # → out/linux-arm64/ (no .NET needed, ~90 MB)
   ```
   This also builds ImGui's ARM64 library. It needs `g++-aarch64-linux-gnu` on a PC, or `g++` on the Pi.
2. Copy `out/linux-arm64/` to the Pi. On the Pi, `sudo apt install ffmpeg fonts-dejavu-core libegl1 libgles2`.
   Raspberry Pi OS without a desktop usually lacks `libegl1` and `libgles2` (GPU drawing); without them the app
   draws in software, which works but is slower.
3. Run it:
   ```bash
   ./vrcommand-desktop                    # in a desktop window (Wayland/X11)
   ./vrcommand-desktop --driver kmsdrm    # no desktop, straight to the screen (lightest)
   ```
   Run `kmsdrm` mode from a text console while no desktop session is running. The user must be in the
   `video`, `render` and `input` groups (the default `pi` user is).

**Performance:** the Pi 5 has no hardware H.264 decoder, so video is decoded on the CPU. Sending **720p**
instead of 1080p from the camera is the most effective improvement. Details: [Desktop/README.md](Desktop/README.md).

> The app has run on a real **Raspberry Pi 5** in the virtual room and with the live camera (software renderer:
> camera panel about 47 frames/s, QR scans about 20 ms). GPU drawing and `kmsdrm` mode have not been tried on
> the Pi yet.

#### Unity interface

The VR experience is **not supported on Linux**: HTC's eye tracking SDK (SRanipal) runs only on Windows, and
Unity's OpenXR plugin does not build for Linux. The Linux Unity Editor may open the project for editing, but
this is untested and the project's native plugins are Windows builds. Use the SDL app on Linux.

### Testing tools

- **Drone simulation:** ArduPilot SITL. On Linux (or in WSL on Windows) `sim_vehicle.py -v ArduCopter`; the
  default connection is `tcp:127.0.0.1:5760`. If you use Mission Planner's simulator, Mission Planner itself
  takes port 5760: set `vehicle.connection` to another port that the simulator opens.
- **Fake IoT device:** `python3 Desktop/tools/fake_iot_device.py` announces a signed "lamp" to the hub, which
  you can approve and control from either interface.
- **Raspberry Pi USB camera:** `Desktop/tools/pi-camera-stream.sh` streams the webcam on TCP 5000; it is in the
  config as `kpi5_kamera`. Details: [Desktop/README.md](Desktop/README.md#raspberry-pi-usb-camera).
- **Tests:** `cd Desktop && dotnet test` (47 tests). Headless end-to-end check:
  `dotnet run --project src/VrCommand.Desktop -- --smoke 30`
