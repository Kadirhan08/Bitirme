using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using SDL;
using VrCommand.Desktop.Util;
using static SDL.SDL3;

namespace VrCommand.Desktop.Platform
{
    /// <summary>
    /// Dear ImGui on top of SDL3's 2D renderer (port of imgui_impl_sdl3 + imgui_impl_sdlrenderer3).
    /// SDL picks the GPU backend (OpenGL ES 2 on a Raspberry Pi), so this works in a desktop window
    /// (Wayland / X11) and without a desktop (KMSDRM) from the same binary.
    /// </summary>
    public sealed unsafe class ImGuiSdl : IDisposable
    {
        readonly SDL_Window* window;
        readonly SDL_Renderer* renderer;
        SDL_Texture* fontTexture;
        SDL_FColor[] colors = new SDL_FColor[4096];
        GCHandle glyphRanges;
        ulong lastTicks;

        public ImFontPtr Font { get; private set; }
        public string FontSource { get; private set; } = "ImGui (yalnız ASCII)";
        public float PixelScale { get; private set; } = 1f;   // render pixels per window unit (HiDPI)

        public ImGuiSdl(SDL_Window* window, SDL_Renderer* renderer, string fontPath, float fontSize, float uiScale)
        {
            this.window = window;
            this.renderer = renderer;
            ImGui.CreateContext();
            var io = ImGui.GetIO();
            io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset | ImGuiBackendFlags.HasMouseCursors;
            unsafe { io.NativePtr->IniFilename = null; }   // no imgui.ini next to the binary
            ImGui.StyleColorsDark();
            var style = ImGui.GetStyle();
            style.WindowRounding = 4f; style.FrameRounding = 3f; style.GrabRounding = 3f;
            style.WindowBorderSize = 1f;
            if (Math.Abs(uiScale - 1f) > 0.01f) style.ScaleAllSizes(uiScale);
            LoadFont(fontPath, fontSize * uiScale);
            CreateFontTexture();
            lastTicks = SDL_GetTicksNS();
        }

        // Latin-1 + Latin Extended-A (Turkish ğ ş ı İ), punctuation (… “ ”), arrows (→ ◂ ▸), check marks (✓ ✗).
        static readonly ushort[] Ranges =
        {
            0x0020, 0x00FF, 0x0100, 0x017F, 0x2010, 0x205E, 0x2190, 0x21FF,
            0x2500, 0x25FF, 0x2700, 0x27BF, 0,
        };

        static readonly string[] FontCandidates =
        {
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",          // Debian, Ubuntu, Raspberry Pi OS
            "/usr/share/fonts/TTF/DejaVuSans.ttf",                      // Arch
            "/usr/share/fonts/dejavu-sans-fonts/DejaVuSans.ttf",        // Fedora
            "/usr/share/fonts/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
            @"C:\Windows\Fonts\segoeui.ttf",
        };

        void LoadFont(string explicitPath, float size)
        {
            var io = ImGui.GetIO();
            string path = null;
            if (!string.IsNullOrEmpty(explicitPath))
            {
                if (File.Exists(explicitPath)) path = explicitPath;
                else Log.Warn("[UI] yazı tipi yok: " + explicitPath);
            }
            path ??= Array.Find(FontCandidates, File.Exists);
            if (path != null)
            {
                glyphRanges = GCHandle.Alloc(Ranges, GCHandleType.Pinned);   // must outlive the atlas
                var cfg = ImGuiNative.ImFontConfig_ImFontConfig();
                cfg->OversampleH = 2; cfg->OversampleV = 1; cfg->PixelSnapH = 1;
                Font = io.Fonts.AddFontFromFileTTF(path, size, new ImFontConfigPtr(cfg), glyphRanges.AddrOfPinnedObject());
                ImGuiNative.ImFontConfig_destroy(cfg);
                FontSource = path;
            }
            else
            {
                Log.Warn("[UI] Türkçe karakterli yazı tipi bulunamadı (fonts-dejavu-core kurun); ImGui'nin ASCII yazı tipi kullanılıyor");
                Font = io.Fonts.AddFontDefault();
            }
        }

        void CreateFontTexture()
        {
            var io = ImGui.GetIO();
            io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out int w, out int h);
            // ImGui writes bytes R,G,B,A; SDL's ABGR8888 is that byte order on little-endian machines.
            fontTexture = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, w, h);
            if (fontTexture == null) throw new InvalidOperationException("yazı tipi dokusu oluşturulamadı: " + SDL_GetError());
            SDL_UpdateTexture(fontTexture, null, (IntPtr)pixels, w * 4);
            SDL_SetTextureBlendMode(fontTexture, SDL_BlendMode.SDL_BLENDMODE_BLEND);
            SDL_SetTextureScaleMode(fontTexture, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            io.Fonts.SetTexID((IntPtr)fontTexture);
            io.Fonts.ClearTexData();
        }

        public void NewFrame()
        {
            var io = ImGui.GetIO();
            int ww, wh, pw, ph;
            SDL_GetWindowSize(window, &ww, &wh);
            SDL_GetRenderOutputSize(renderer, &pw, &ph);
            PixelScale = ww > 0 ? (float)pw / ww : 1f;
            // Work in render pixels end to end: no per-vertex scaling, mouse coordinates are converted instead.
            io.DisplaySize = new Vector2(pw, ph);
            io.DisplayFramebufferScale = Vector2.One;
            ulong now = SDL_GetTicksNS();
            io.DeltaTime = Math.Max(1e-4f, (now - lastTicks) / 1e9f);
            lastTicks = now;
            ImGui.NewFrame();
        }

        /// <summary>Feeds one SDL event to ImGui. Returns true when the event can change the UI.</summary>
        public bool ProcessEvent(in SDL_Event e)
        {
            var io = ImGui.GetIO();
            switch ((SDL_EventType)e.type)
            {
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                    io.AddMousePosEvent(e.motion.x * PixelScale, e.motion.y * PixelScale);
                    return true;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                {
                    int b = e.button.button switch { 1 => 0, 3 => 1, 2 => 2, _ => -1 };
                    if (b < 0) return false;
                    io.AddMousePosEvent(e.button.x * PixelScale, e.button.y * PixelScale);
                    io.AddMouseButtonEvent(b, e.button.down);
                    return true;
                }
                case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                    io.AddMouseWheelEvent(e.wheel.x, e.wheel.y);
                    return true;
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                case SDL_EventType.SDL_EVENT_KEY_UP:
                {
                    bool down = e.key.down;
                    var mod = e.key.mod;
                    io.AddKeyEvent(ImGuiKey.ModCtrl, (mod & SDL_Keymod.SDL_KMOD_CTRL) != 0);
                    io.AddKeyEvent(ImGuiKey.ModShift, (mod & SDL_Keymod.SDL_KMOD_SHIFT) != 0);
                    io.AddKeyEvent(ImGuiKey.ModAlt, (mod & SDL_Keymod.SDL_KMOD_ALT) != 0);
                    io.AddKeyEvent(ImGuiKey.ModSuper, (mod & SDL_Keymod.SDL_KMOD_GUI) != 0);
                    var key = MapKey(e.key.scancode);
                    if (key != ImGuiKey.None) io.AddKeyEvent(key, down);
                    return true;
                }
                case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                    if (e.text.text != null) io.AddInputCharactersUTF8(Marshal.PtrToStringUTF8((IntPtr)e.text.text));
                    return true;
                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                    io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
                    return true;
                case SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                case SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                case SDL_EventType.SDL_EVENT_WINDOW_EXPOSED:
                    return true;
            }
            return false;
        }

        static ImGuiKey MapKey(SDL_Scancode sc)
        {
            int s = (int)sc;
            if (sc >= SDL_Scancode.SDL_SCANCODE_A && sc <= SDL_Scancode.SDL_SCANCODE_Z) return ImGuiKey.A + (s - (int)SDL_Scancode.SDL_SCANCODE_A);
            if (sc >= SDL_Scancode.SDL_SCANCODE_1 && sc <= SDL_Scancode.SDL_SCANCODE_9) return ImGuiKey._1 + (s - (int)SDL_Scancode.SDL_SCANCODE_1);
            if (sc >= SDL_Scancode.SDL_SCANCODE_F1 && sc <= SDL_Scancode.SDL_SCANCODE_F12) return ImGuiKey.F1 + (s - (int)SDL_Scancode.SDL_SCANCODE_F1);
            return sc switch
            {
                SDL_Scancode.SDL_SCANCODE_0 => ImGuiKey._0,
                SDL_Scancode.SDL_SCANCODE_TAB => ImGuiKey.Tab,
                SDL_Scancode.SDL_SCANCODE_LEFT => ImGuiKey.LeftArrow,
                SDL_Scancode.SDL_SCANCODE_RIGHT => ImGuiKey.RightArrow,
                SDL_Scancode.SDL_SCANCODE_UP => ImGuiKey.UpArrow,
                SDL_Scancode.SDL_SCANCODE_DOWN => ImGuiKey.DownArrow,
                SDL_Scancode.SDL_SCANCODE_PAGEUP => ImGuiKey.PageUp,
                SDL_Scancode.SDL_SCANCODE_PAGEDOWN => ImGuiKey.PageDown,
                SDL_Scancode.SDL_SCANCODE_HOME => ImGuiKey.Home,
                SDL_Scancode.SDL_SCANCODE_END => ImGuiKey.End,
                SDL_Scancode.SDL_SCANCODE_INSERT => ImGuiKey.Insert,
                SDL_Scancode.SDL_SCANCODE_DELETE => ImGuiKey.Delete,
                SDL_Scancode.SDL_SCANCODE_BACKSPACE => ImGuiKey.Backspace,
                SDL_Scancode.SDL_SCANCODE_SPACE => ImGuiKey.Space,
                SDL_Scancode.SDL_SCANCODE_RETURN => ImGuiKey.Enter,
                SDL_Scancode.SDL_SCANCODE_KP_ENTER => ImGuiKey.KeypadEnter,
                SDL_Scancode.SDL_SCANCODE_ESCAPE => ImGuiKey.Escape,
                SDL_Scancode.SDL_SCANCODE_MINUS => ImGuiKey.Minus,
                SDL_Scancode.SDL_SCANCODE_PERIOD => ImGuiKey.Period,
                SDL_Scancode.SDL_SCANCODE_COMMA => ImGuiKey.Comma,
                SDL_Scancode.SDL_SCANCODE_SLASH => ImGuiKey.Slash,
                SDL_Scancode.SDL_SCANCODE_SEMICOLON => ImGuiKey.Semicolon,
                _ => ImGuiKey.None,
            };
        }

        /// <summary>Draws ImGui's output with SDL_RenderGeometryRaw (one call per ImGui draw command).</summary>
        public void Render()
        {
            ImGui.Render();
            var dd = ImGui.GetDrawData();
            if (dd.CmdListsCount == 0) return;
            Vector2 clipOff = dd.DisplayPos;
            int stride = sizeof(ImDrawVert);
            for (int n = 0; n < dd.CmdListsCount; n++)
            {
                var cl = dd.CmdLists[n];
                int nv = cl.VtxBuffer.Size;
                var vtx = (ImDrawVert*)cl.VtxBuffer.Data;
                var idx = (ushort*)cl.IdxBuffer.Data;
                // SDL3 wants float colours; ImGui stores packed RGBA8. Convert once per list.
                if (colors.Length < nv) colors = new SDL_FColor[Math.Max(nv, colors.Length * 2)];
                for (int i = 0; i < nv; i++)
                {
                    uint c = vtx[i].col;
                    colors[i] = new SDL_FColor { r = (c & 0xFF) * (1f / 255f), g = ((c >> 8) & 0xFF) * (1f / 255f), b = ((c >> 16) & 0xFF) * (1f / 255f), a = (c >> 24) * (1f / 255f) };
                }
                fixed (SDL_FColor* col0 = colors)
                {
                    for (int ci = 0; ci < cl.CmdBuffer.Size; ci++)
                    {
                        var cmd = cl.CmdBuffer[ci];
                        if (cmd.UserCallback != IntPtr.Zero || cmd.ElemCount == 0) continue;
                        var cr = cmd.ClipRect;
                        var clip = new SDL_Rect
                        {
                            x = (int)(cr.X - clipOff.X), y = (int)(cr.Y - clipOff.Y),
                            w = (int)(cr.Z - cr.X), h = (int)(cr.W - cr.Y),
                        };
                        if (clip.w <= 0 || clip.h <= 0) continue;
                        SDL_SetRenderClipRect(renderer, &clip);
                        var v0 = vtx + cmd.VtxOffset;
                        SDL_RenderGeometryRaw(renderer, (SDL_Texture*)cmd.TextureId,
                            (float*)&v0->pos, stride,
                            col0 + cmd.VtxOffset, sizeof(SDL_FColor),
                            (float*)&v0->uv, stride,
                            nv - (int)cmd.VtxOffset,
                            (IntPtr)(idx + cmd.IdxOffset), (int)cmd.ElemCount, sizeof(ushort));
                    }
                }
            }
            SDL_SetRenderClipRect(renderer, null);
        }

        /// <summary>Saves the current back buffer (call before SDL_RenderPresent). BMP always; PNG via ffmpeg if requested.</summary>
        public static bool SaveScreenshot(SDL_Renderer* renderer, string path, string ffmpeg)
        {
            var surf = SDL_RenderReadPixels(renderer, null);
            if (surf == null) { Log.Error("[UI] ekran görüntüsü alınamadı: " + SDL_GetError()); return false; }
            bool png = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            string bmp = png ? Path.ChangeExtension(path, ".bmp") : path;
            bool ok = SDL_SaveBMP(surf, bmp);
            SDL_DestroySurface(surf);
            if (!ok) { Log.Error("[UI] BMP yazılamadı: " + SDL_GetError()); return false; }
            if (!png) return true;
            try
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ffmpeg ?? "ffmpeg", $"-y -loglevel error -i \"{bmp}\" \"{path}\"")
                { UseShellExecute = false, RedirectStandardError = true });
                p.WaitForExit(10000);
                if (p.ExitCode == 0) { File.Delete(bmp); return true; }
            }
            catch (Exception e) { Log.Warn("[UI] PNG'ye çevrilemedi: " + e.Message); }
            Log.Warn("[UI] PNG yazılamadı, BMP bırakıldı: " + bmp);
            return false;
        }

        public void Dispose()
        {
            if (fontTexture != null) { SDL_DestroyTexture(fontTexture); fontTexture = null; }
            if (ImGui.GetCurrentContext() != IntPtr.Zero) ImGui.DestroyContext();
            if (glyphRanges.IsAllocated) glyphRanges.Free();
        }
    }
}
