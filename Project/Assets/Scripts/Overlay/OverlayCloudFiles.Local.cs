using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CrazyChat.Overlay
{
    public static partial class OverlayCloudFiles
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly HashSet<string> Damaged = new HashSet<string>();
        static readonly HashSet<string> Unreadable = new HashSet<string>();

        public static string Root { get; private set; }
        internal static string LegacyRoot { get; private set; }
        internal static ulong AccountId { get; private set; }
        internal static bool ImportLegacy { get; private set; }

        internal static bool IsUsable(string path) => !Damaged.Contains(path) && !Unreadable.Contains(path);

        internal static string LocalPath(string name)
        {
            // Editor checks can use local files without starting the overlay or Steam.
            if (Root == null) SetRoot(Application.persistentDataPath, Application.isEditor, 0, false);
            return Path.Combine(Root, name);
        }

        static void SetRoot(string parent, bool editor, ulong account, bool importLegacy)
        {
            LegacyRoot = parent;
            AccountId = editor ? 0 : account;
            Root = editor ? Path.Combine(parent, "editor") : AccountId == 0
                ? Path.Combine(parent, "offline")
                : Path.Combine(parent, "users", AccountId.ToString());
            ImportLegacy = importLegacy && AccountId != 0;
            Damaged.Clear();
            Unreadable.Clear();
        }

        internal static T ReadJson<T>(string name, Func<T, string, bool> valid, bool cloud = true) where T : class
        {
            return Load(name, bytes =>
            {
                var json = Decode(bytes);
                if (json.Length < 2 || json[0] != '{' || json[json.Length - 1] != '}') return null;
                var data = JsonUtility.FromJson<T>(json);
                return data != null && valid(data, json) ? data : null;
            }, cloud);
        }

        internal static bool ReadLocalFlag(string name)
        {
            return Load(name, bytes =>
            {
                var value = Decode(bytes);
                return value == "0" || value == "1" ? value : null;
            }, false) == "1";
        }

        static string Decode(byte[] bytes)
        {
            var start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
            return Utf8.GetString(bytes, start, bytes.Length - start).Trim();
        }

        static T Parse<T>(string name, byte[] bytes, Func<byte[], T> parse) where T : class
        {
            try
            {
                var result = parse(bytes);
                if (result != null) return result;
            }
            catch (Exception)
            {
                // Do not log user-provided JSON or the contents of a chat.
            }
            Debug.LogWarning("[Overlay] 存档校验失败，保留原文件 " + name);
            return null;
        }

        static byte[] ReadBytes(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        static T ReadLocal<T>(string path, Func<byte[], T> parse, out byte[] bytes) where T : class
        {
            bytes = null;
            try
            {
                bytes = ReadBytes(path);
                Unreadable.Remove(path);
                if (bytes != null)
                {
                    var data = Parse(Path.GetFileName(path), bytes, parse);
                    if (data != null) return data;
                    Damaged.Add(path);
                }

                // A deliberately removed avatar must not be restored from an old backup.
                if (bytes == null && path.EndsWith(".png", StringComparison.Ordinal)) return null;
                bytes = ReadBytes(path + ".bak");
                if (bytes == null) return null;
                var recovered = Parse(Path.GetFileName(path) + ".bak", bytes, parse);
                if (recovered != null)
                {
                    Debug.LogWarning("[Overlay] 从上次有效备份恢复 " + Path.GetFileName(path));
                    WriteAtomic(path, bytes);
                }
                return recovered;
            }
            catch (Exception e)
            {
                // A locked file may still be perfectly valid. Never replace it with defaults.
                Unreadable.Add(path);
                Debug.LogWarning("[Overlay] 暂停覆盖无法读取的本地存档 " + e.Message);
                return null;
            }
        }

        // The temporary file, target and backup stay on one volume. File.Replace leaves the
        // original in place on failure. Never rotate a known bad file over a good backup.
        internal static void WriteAtomic(string path, byte[] bytes, bool backup = true, string preserveAs = null)
        {
            if (Unreadable.Contains(path)) throw new IOException("存档尚未成功读取 " + Path.GetFileName(path));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    var previous = Damaged.Contains(path) ? path + ".corrupt." + Guid.NewGuid().ToString("N")
                        : preserveAs ?? (backup ? path + ".bak" : null);
                    File.Replace(temp, path, previous);
                }
                else File.Move(temp, path);

                Damaged.Remove(path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
