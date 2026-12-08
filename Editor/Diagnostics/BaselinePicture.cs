using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// A picture of drawn content taller than the host window, read back one window at a time. Each piece is read with
    /// ReadPixels during the Repaint that drew it, from the window's own back buffer, so other windows on the screen never get
    /// into it; InternalEditorUtility.ReadScreenPixel would copy whatever covers the window (Spikes.md).
    /// </summary>
    internal sealed class BaselinePicture : IDisposable
    {
        public const int MaxHeight = 16000;

        private readonly float contentHeight;
        private Texture2D picture;
        private int width;
        private int viewHeight;
        private float viewPoints;
        private int totalHeight;
        private int pieces;

        public BaselinePicture(float contentHeight)
        {
            this.contentHeight = Mathf.Max(1f, contentHeight);
        }

        /// <summary>How far to scroll, in points, for the next piece.</summary>
        public float NextScroll => pieces * viewPoints;

        public bool NeedsMore => picture == null || pieces * viewHeight < totalHeight;

        public bool Truncated { get; private set; }

        public int Width => width;

        public int Height => totalHeight;

        /// <summary>Reads the window's pixels into the picture; call it in the Repaint pass, after drawing.</summary>
        public void ReadPiece()
        {
            int windowWidth = Screen.width;
            int windowHeight = Screen.height;
            if (picture == null)
            {
                width = windowWidth;
                viewHeight = windowHeight;
                viewPoints = windowHeight / EditorGUIUtility.pixelsPerPoint;
                int wanted = Mathf.CeilToInt(contentHeight * EditorGUIUtility.pixelsPerPoint);
                totalHeight = Mathf.Min(wanted, MaxHeight);
                Truncated = wanted > MaxHeight;
                picture = new Texture2D(width, totalHeight, TextureFormat.RGBA32, false);
            }

            Texture2D piece = new Texture2D(windowWidth, windowHeight, TextureFormat.RGBA32, false);
            try
            {
                piece.ReadPixels(new Rect(0f, 0f, windowWidth, windowHeight), 0, 0, false);
                int top = pieces * viewHeight;
                int rows = Mathf.Min(windowHeight, totalHeight - top);
                int columns = Mathf.Min(windowWidth, width);
                // Texture rows count from the bottom: the window's top rows are the piece's last rows, and the content's
                // first rows are the picture's last rows.
                Color[] pixels = piece.GetPixels(0, windowHeight - rows, columns, rows);
                picture.SetPixels(0, totalHeight - top - rows, columns, rows, pixels);
                pieces++;
            }
            finally
            {
                Object.DestroyImmediate(piece);
            }
        }

        public void Save(string path)
        {
            File.WriteAllBytes(path, picture.EncodeToPNG());
        }

        public void Dispose()
        {
            if (picture != null)
            {
                Object.DestroyImmediate(picture);
                picture = null;
            }
        }
    }
}