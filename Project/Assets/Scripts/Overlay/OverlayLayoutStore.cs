using System;
using System.Collections.Generic;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>
    /// 记录每个好友头像的位置，仅在当前账号的本机目录保存。
    /// 坐标用 0~1，换分辨率或换电脑也能对上。
    /// </summary>
    public sealed class OverlayLayoutStore
    {
        const string FileName = "overlay_layout.json";

        readonly Dictionary<ulong, Vector2> _normalized = new Dictionary<ulong, Vector2>();

        public static string LocalPath => OverlayCloudFiles.LocalPath(FileName);

        public void Load()
        {
            _normalized.Clear();
            var data = OverlayCloudFiles.ReadJson<LayoutFile>(FileName, ValidLayout, cloud: false);
            if (data == null) return;
            foreach (var entry in data.friends)
                _normalized[ulong.Parse(entry.id)] = new Vector2(entry.x, entry.y);
        }

        static bool ValidLayout(LayoutFile data, string json)
        {
            if (data.friends == null || data.version > 1) return false;
            foreach (var entry in data.friends)
            {
                if (entry == null || !ulong.TryParse(entry.id, out var id) || id == 0 ||
                    float.IsNaN(entry.x) || float.IsInfinity(entry.x) ||
                    float.IsNaN(entry.y) || float.IsInfinity(entry.y)) return false;
            }
            return true;
        }

        public bool Has(ulong steamId)
        {
            return _normalized.ContainsKey(steamId);
        }

        public bool TryGetPixel(ulong steamId, out Vector2 pixel)
        {
            var size = FriendOverlayView.OverlayPixelSize;
            if (_normalized.TryGetValue(steamId, out var n) && size.x > 0f && size.y > 0f)
            {
                pixel = new Vector2(n.x * size.x, n.y * size.y);
                return true;
            }

            pixel = default;
            return false;
        }

        public void SetPixel(ulong steamId, Vector2 pixel)
        {
            var size = FriendOverlayView.OverlayPixelSize;
            if (size.x <= 0f || size.y <= 0f)
            {
                return;
            }

            _normalized[steamId] = new Vector2(pixel.x / size.x, pixel.y / size.y);
        }

        public void Remove(ulong steamId)
        {
            _normalized.Remove(steamId);
        }

        public void Save()
        {
            var data = new LayoutFile { version = 1, friends = new List<LayoutEntry>(_normalized.Count) };
            foreach (var pair in _normalized)
            {
                data.friends.Add(new LayoutEntry
                {
                    id = pair.Key.ToString(),
                    x = pair.Value.x,
                    y = pair.Value.y
                });
            }

            var json = JsonUtility.ToJson(data, true);
            OverlayCloudFiles.WriteText(FileName, json, cloud: false);
        }

        public static Vector2 LocalDefaultPixel(float size = 128f)
        {
            return new Vector2(48f + size * 0.5f, 48f + size * 0.5f);
        }

        public static Vector2 DefaultPixel(int index, float size = 128f)
        {
            var gap = size + 8f;
            var x = 48f + size * 0.5f;
            var y = 48f + size * 0.5f + index * gap;
            return new Vector2(x, y);
        }

        [Serializable]
        class LayoutFile
        {
            public int version = 1;
            public List<LayoutEntry> friends;
        }

        [Serializable]
        class LayoutEntry
        {
            public string id;
            public float x;
            public float y;
        }
    }
}
