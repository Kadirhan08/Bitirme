using System.Numerics;

namespace VrCommand.Desktop.Video
{
    /// <summary>
    /// Where the scanned picture is on screen, as a mapping between window pixels and image pixels.
    /// The camera panel (VideoView) and the passthrough room (World3D) both implement it, so gaze, QR outlines
    /// and the self-test work in either.
    /// </summary>
    public interface IPictureView
    {
        /// <summary>Window pixel → image pixel; false when the point is not on the picture.</summary>
        bool WindowToImage(Vector2 window, out Vector2 image);

        /// <summary>Image pixel → window pixel; false when it cannot be placed (e.g. no video frame yet). Points may lie
        /// outside the visible area (the room maps any point; drawing clips).</summary>
        bool ImageToWindow(Vector2 image, out Vector2 window);
    }
}
