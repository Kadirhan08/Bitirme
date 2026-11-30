using System;
using System.Numerics;
using SDL;
using static SDL.SDL3;

namespace VrCommand.Desktop.Video
{
    /// <summary>
    /// Shows the newest video frame as the head-locked camera panel. Frames are uploaded as an SDL IYUV texture,
    /// so the YUV→RGB conversion happens on the GPU. Also maps window pixels ↔ image pixels (for gaze/QR).
    /// </summary>
    public sealed unsafe class VideoView : IDisposable, IPictureView
    {
        readonly SDL_Renderer* renderer;
        SDL_Texture* texture;
        int texW, texH;
        VideoFrame front;

        public VideoFrame Frame => front;
        public bool HasFrame => front != null;
        public long UploadedSequence { get; private set; }
        /// <summary>Destination rectangle of the image in render pixels (valid after Layout).</summary>
        public Vector2 DestMin { get; private set; }
        public Vector2 DestSize { get; private set; }

        public VideoView(SDL_Renderer* renderer) { this.renderer = renderer; }

        /// <summary>Takes the newest frame from the source and uploads it. Returns true if the picture changed.</summary>
        public bool Update(FfmpegVideoSource source)
        {
            if (source == null || !source.TryTakeFrame(ref front)) return false;
            if (texture == null || texW != front.Width || texH != front.Height)
            {
                if (texture != null) SDL_DestroyTexture(texture);
                texture = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_IYUV, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, front.Width, front.Height);
                SDL_SetTextureScaleMode(texture, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
                texW = front.Width; texH = front.Height;
            }
            fixed (byte* p = front.Data)
            {
                byte* y = p, u = p + front.YSize, v = u + front.ChromaSize;
                SDL_UpdateYUVTexture(texture, null, y, front.Width, u, front.ChromaWidth, v, front.ChromaWidth);
            }
            UploadedSequence = front.Sequence;
            return true;
        }

        public void Clear()
        {
            front = null;
            if (texture != null) { SDL_DestroyTexture(texture); texture = null; }
            texW = texH = 0;
        }

        /// <summary>Places the image centred on <paramref name="center"/>, <paramref name="width"/> pixels wide.</summary>
        public void LayoutCentered(Vector2 center, float width)
        {
            float aspect = front == null ? 16f / 9f : (float)front.Width / front.Height;
            DestSize = new Vector2(width, width / aspect);
            DestMin = center - DestSize * 0.5f;
        }

        public void Draw()
        {
            if (texture == null) return;
            var dst = new SDL_FRect { x = DestMin.X, y = DestMin.Y, w = DestSize.X, h = DestSize.Y };
            SDL_RenderTexture(renderer, texture, null, &dst);
        }

        public bool WindowToImage(Vector2 win, out Vector2 img)
        {
            img = default;
            if (front == null || DestSize.X <= 0) return false;
            var rel = (win - DestMin) / DestSize;
            if (rel.X < 0 || rel.Y < 0 || rel.X > 1 || rel.Y > 1) return false;
            img = new Vector2(rel.X * front.Width, rel.Y * front.Height);
            return true;
        }

        public bool ImageToWindow(Vector2 img, out Vector2 win)
        {
            win = front == null ? img : DestMin + img / new Vector2(front.Width, front.Height) * DestSize;
            return front != null;
        }

        public float ImageScale => front == null ? 1f : DestSize.X / front.Width;

        public void Dispose() => Clear();
    }
}
