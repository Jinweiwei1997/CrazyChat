using System;
using UnityEngine;

namespace CrazyChat.Overlay
{
    public sealed class OverlayTapStats
    {
        const string FileName = "overlay_stats.json";

        public long Count { get; private set; }
        internal event Action<long> CountChanged;

        bool _dirty;

        public void Load()
        {
            var data = OverlayCloudFiles.ReadJson<StatsFile>(FileName,
                (file, json) => long.TryParse(file.taps, out var count) && count >= 0);
            if (data != null) Count = long.Parse(data.taps);
        }

        public void Add(int amount)
        {
            if (amount == 0)
            {
                return;
            }

            var next = Count + amount;
            if (next < 0)
            {
                next = 0;
            }

            if (next == Count)
            {
                return;
            }

            Count = next;
            _dirty = true;
            CountChanged?.Invoke(Count);
        }

        internal bool TrySpend(int cost)
        {
            if (cost <= 0) return true;
            if (Count < cost) return false;
            Add(-cost);
            return true;
        }

        public void SaveIfDirty()
        {
            if (!_dirty)
            {
                return;
            }

            var json = JsonUtility.ToJson(new StatsFile { taps = Count.ToString() });
            _dirty = !OverlayCloudFiles.WriteText(FileName, json);
        }

        [Serializable]
        class StatsFile
        {
            public string taps;
        }
    }
}
