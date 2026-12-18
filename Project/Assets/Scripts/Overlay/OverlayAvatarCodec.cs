using System;
using System.IO;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>
    /// Local A/B avatar file helpers (resize + enable rules).
    /// </summary>
    public static class OverlayAvatarCodec
    {
        public const int MaxEdge = 256;
        public const int MaxBytes = OverlayAvatarRules.MaxBytes;
        public const string FileA = "avatar_presence_a.png";
        public const string FileB = "avatar_presence_b.png";

        public static string LocalPathA => OverlayCloudFiles.LocalPath(FileA);
        public static string LocalPathB => OverlayCloudFiles.LocalPath(FileB);

        public static string CachePath(ulong steamId, bool isA)
        {
            var dir = OverlayCloudFiles.LocalPath("avatar_cache");
            return Path.Combine(dir, steamId + (isA ? "_a.png" : "_b.png"));
        }

        public static bool FilesReady(string pathA, string pathB)
        {
            return OverlayAvatarRules.FilesReady(pathA, pathB);
        }

        public static bool IsEnabled(int version, string pathA, string pathB)
        {
            return OverlayAvatarRules.IsEnabled(version, pathA, pathB);
        }

        /// <summary>
        /// Load image bytes, shrink to MaxEdge / MaxBytes, return PNG bytes or null.
        /// </summary>
        public static byte[] ProcessToPng(byte[] source)
        {
            if (source == null || source.Length == 0)
            {
                return null;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(source))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            var edge = Mathf.Max(tex.width, tex.height);
            var scale = edge > MaxEdge ? MaxEdge / (float)edge : 1f;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var w = Mathf.Max(1, Mathf.RoundToInt(tex.width * scale));
                var h = Mathf.Max(1, Mathf.RoundToInt(tex.height * scale));
                var resized = Resize(tex, w, h);
                var png = resized.EncodeToPNG();
                if (resized != tex)
                {
                    UnityEngine.Object.Destroy(resized);
                }

                if (png != null && png.Length > 0 && png.Length <= MaxBytes)
                {
                    UnityEngine.Object.Destroy(tex);
                    return png;
                }

                scale *= 0.75f;
            }

            UnityEngine.Object.Destroy(tex);
            return null;
        }

        static bool HasValidPngHeader(byte[] bytes)
        {
            // Check IHDR dimensions before allocating a decoder texture.
            if (bytes == null || bytes.Length < 33 || bytes.Length > MaxBytes ||
                bytes[0] != 137 || bytes[1] != 80 || bytes[2] != 78 || bytes[3] != 71 ||
                bytes[4] != 13 || bytes[5] != 10 || bytes[6] != 26 || bytes[7] != 10 ||
                bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R') return false;
            for (var i = 16; i <= 20; i += 4)
            {
                var edge = (bytes[i] << 24) | (bytes[i + 1] << 16) | (bytes[i + 2] << 8) | bytes[i + 3];
                if (edge < 1 || edge > MaxEdge) return false;
            }
            return true;
        }

        internal static bool IsValidPng(byte[] bytes)
        {
            if (!HasValidPngHeader(bytes)) return false;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try { return texture.LoadImage(bytes, true); }
            finally { UnityEngine.Object.Destroy(texture); }
        }

        public static Sprite LoadSprite(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            try { return LoadSprite(File.ReadAllBytes(path)); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static Sprite LoadSprite(byte[] bytes)
        {
            if (!HasValidPngHeader(bytes)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(bytes))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        internal static bool TryCachePair(ulong id, byte[] a, byte[] b)
        {
            // 单文件写入已是原子替换。B 失败时恢复 A，避免下次上桌读到混合版本。
            var pathA = CachePath(id, true);
            var pathB = CachePath(id, false);
            byte[] previous;
            try { previous = File.Exists(pathA) ? File.ReadAllBytes(pathA) : null; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            if (!TryWrite(pathA, a)) return false;
            if (TryWrite(pathB, b)) return true;
            if (previous == null || !TryWrite(pathA, previous)) DeleteQuiet(pathA);
            return false;
        }

        public static bool TryWrite(string path, byte[] png)
        {
            if (png == null || png.Length == 0)
            {
                return false;
            }

            try
            {
                OverlayCloudFiles.WriteAtomic(path, png, backup: IsPresenceFile(path));
                if (IsPresenceFile(path))
                {
                    OverlayCloudFiles.Push(Path.GetFileName(path), png);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 写入形象图失败: " + e.Message);
                return false;
            }
        }

        public static void DeleteQuiet(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                if (IsPresenceFile(path))
                {
                    OverlayCloudFiles.Push(Path.GetFileName(path), null);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 删除形象图失败 " + e.Message);
            }
        }

        static bool IsPresenceFile(string path)
        {
            return string.Equals(path, LocalPathA, StringComparison.Ordinal)
                || string.Equals(path, LocalPathB, StringComparison.Ordinal);
        }

        static Texture2D Resize(Texture2D source, int w, int h)
        {
            if (source.width == w && source.height == h)
            {
                return source;
            }

            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var prev = RenderTexture.active;
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;
            var result = new Texture2D(w, h, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            result.Apply(false, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return result;
        }
    }
}
