using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>
    /// 读取剪贴板里的图片。只读，不改窗口焦点；只在 Windows 玩家端工作，编辑器和其他平台一律返回无图。
    /// </summary>
    public static class OverlayClipboardImage
    {
        const int MaxDimension = 8192;
        const long MaxPixels = 32L * 1024 * 1024;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const uint CfUnicodeText = 13;
        const uint CfDib = 8;
        const uint CfDibV5 = 17;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr GetClipboardData(uint format);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClipboardFormatW")]
        static extern uint RegisterClipboardFormat(string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern UIntPtr GlobalSize(IntPtr hMem);
#endif

        /// <summary>剪贴板里是否有文字。有文字时聊天框照常粘贴文字，不抢图片。</summary>
        public static bool HasText()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            return IsClipboardFormatAvailable(CfUnicodeText);
#else
            return false;
#endif
        }

        /// <summary>取出剪贴板图片；调用方负责销毁返回的纹理。</summary>
        public static bool TryGetImage(out Texture2D texture)
        {
            texture = null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var pngFormat = RegisterClipboardFormat("PNG");
            var hasPng = pngFormat != 0 && IsClipboardFormatAvailable(pngFormat);
            var hasDibV5 = IsClipboardFormatAvailable(CfDibV5);
            var hasDib = IsClipboardFormatAvailable(CfDib);
            if (!hasPng && !hasDibV5 && !hasDib)
            {
                return false;
            }

            if (!OpenClipboard(IntPtr.Zero))
            {
                return false;
            }

            try
            {
                if (hasPng && TryLoadPng(ReadFormat(pngFormat), out texture))
                {
                    return true;
                }

                if (hasDibV5 && TryParseDib(ReadFormat(CfDibV5), out texture))
                {
                    return true;
                }

                return hasDib && TryParseDib(ReadFormat(CfDib), out texture);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 读取剪贴板图片失败: " + e.Message);
                return false;
            }
            finally
            {
                CloseClipboard();
            }
#else
            return false;
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        static byte[] ReadFormat(uint format)
        {
            var handle = GetClipboardData(format);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var size = (long)GlobalSize(handle).ToUInt64();
            if (size <= 0 || size > 256L * 1024 * 1024)
            {
                return null;
            }

            var ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var bytes = new byte[size];
                Marshal.Copy(ptr, bytes, 0, (int)size);
                return bytes;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
#endif

        static bool TryLoadPng(byte[] png, out Texture2D texture)
        {
            texture = null;
            if (png == null || png.Length == 0)
            {
                return false;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(png, false) || tex.width <= 0 || tex.height <= 0 ||
                tex.width > MaxDimension || tex.height > MaxDimension)
            {
                UnityEngine.Object.Destroy(tex);
                return false;
            }

            texture = tex;
            return true;
        }

        /// <summary>解析 24/32 位 DIB（BITMAPINFOHEADER 或 V5）。alpha 一律按不透明处理。</summary>
        public static bool TryParseDib(byte[] dib, out Texture2D texture)
        {
            texture = null;
            if (dib == null || dib.Length < 40)
            {
                return false;
            }

            var headerSize = BitConverter.ToInt32(dib, 0);
            var width = BitConverter.ToInt32(dib, 4);
            var rawHeight = BitConverter.ToInt32(dib, 8);
            var bitCount = BitConverter.ToInt16(dib, 14);
            var compression = BitConverter.ToInt32(dib, 16);
            var colorsUsed = BitConverter.ToInt32(dib, 32);
            if (headerSize < 40 || width <= 0 || rawHeight == 0 || (bitCount != 24 && bitCount != 32) ||
                (compression != 0 && compression != 3))
            {
                return false;
            }

            var topDown = rawHeight < 0;
            var height = Math.Abs((long)rawHeight);
            if (width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
            {
                return false;
            }

            var offset = (long)headerSize + (compression == 3 && headerSize == 40 ? 12 : 0) +
                         Math.Max(0, colorsUsed) * 4L;
            var stride = ((long)width * bitCount + 31) / 32 * 4;
            if (offset + stride * height > dib.Length)
            {
                return false;
            }

            var bytesPerPixel = bitCount / 8;
            var pixels = new Color32[width * (int)height];
            for (var row = 0; row < height; row++)
            {
                // Unity 纹理第 0 行在底部；底向上的 DIB 与它同序，顶向下的需要翻转。
                var y = topDown ? (int)height - 1 - row : row;
                var p = offset + stride * row;
                for (var x = 0; x < width; x++)
                {
                    pixels[y * width + x] = new Color32(dib[p + 2], dib[p + 1], dib[p], 255);
                    p += bytesPerPixel;
                }
            }

            var tex = new Texture2D(width, (int)height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply(false);
            texture = tex;
            return true;
        }
    }
}
