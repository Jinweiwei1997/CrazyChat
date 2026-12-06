using System;
using System.IO;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>聊天图片的本机文件存取。只存本机，不进聊天 JSON，不同步 Steam Cloud。</summary>
    public static class OverlayChatImageFiles
    {
        static string _root;

        public static string Root
        {
            get => string.IsNullOrEmpty(_root) ? Path.Combine(Application.persistentDataPath, "chat_images") : _root;
            set => _root = value;
        }

        /// <summary>返回文件名（不含目录）；失败返回 null。</summary>
        public static string Save(ulong friendId, string id, byte[] jpeg)
        {
            if (jpeg == null || jpeg.Length == 0)
            {
                return null;
            }

            var name = friendId + "_" + OverlayChatImageCodec.SanitizeId(id) + ".jpg";
            try
            {
                Directory.CreateDirectory(Root);
                File.WriteAllBytes(Path.Combine(Root, name), jpeg);
                return name;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 写入聊天图片失败: " + e.Message);
                return null;
            }
        }

        public static byte[] Load(string fileName)
        {
            var path = PathOf(fileName);
            if (path == null || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllBytes(path);
            }
            catch
            {
                return null;
            }
        }

        public static void Delete(string fileName)
        {
            var path = PathOf(fileName);
            if (path == null || !File.Exists(path))
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 删除聊天图片失败: " + e.Message);
            }
        }

        public static long FileSize(string fileName)
        {
            var path = PathOf(fileName);
            try
            {
                return path != null && File.Exists(path) ? new FileInfo(path).Length : 0L;
            }
            catch
            {
                return 0L;
            }
        }

        // 文件名可能来自存档或网络，含路径分隔符、冒号或 .. 的一律拒绝。
        static string PathOf(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) ||
                fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0 || fileName.IndexOf(':') >= 0 ||
                fileName.Contains("..") || !fileName.EndsWith(".jpg", StringComparison.Ordinal))
            {
                return null;
            }

            return Path.Combine(Root, fileName);
        }
    }
}
