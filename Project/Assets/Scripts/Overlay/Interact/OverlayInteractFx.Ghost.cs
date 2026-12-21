using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const string GhostTexturePath = "Overlay/Interact/" + GhostInteractAction.ActionId + "/frames";
        const float GhostSeconds = 3f;
        const float GhostSize = 168f;
        const float GhostTravelX = 64f;
        const float GhostTravelY = 58f;

        Texture2D _ghostFrames;
        readonly List<Ghost> _ghosts = new List<Ghost>();

        struct Ghost
        {
            public RawImage image;
            public Vector2 placement;
            public bool left;
            public bool down;
            public float started;
        }

        public void PlayGhost()
        {
            if (_layer == null) return;
            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            if (_ghostFrames == null)
            {
                _ghostFrames = Resources.Load<Texture2D>(GhostTexturePath);
                if (_ghostFrames == null)
                {
                    Debug.LogError("[Overlay] Missing ghost frames: " + GhostTexturePath);
                    return;
                }
            }

            var ghost = new Ghost
            {
                image = CreateFxGraphic<RawImage>(_layer, "Ghost"),
                placement = new Vector2(Random.value, Random.value),
                left = Random.value < 0.5f,
                down = Random.value < 0.5f,
                started = Time.unscaledTime
            };
            ghost.image.texture = _ghostFrames;
            if (ghost.left) ghost.image.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            PlaceGhost(ghost, viewport, 0f);
            _ghosts.Add(ghost);
        }

        void UpdateGhosts()
        {
            if (_ghosts.Count == 0) return;
            var now = Time.unscaledTime;
            var viewport = ViewportSize();
            for (var i = _ghosts.Count - 1; i >= 0; i--)
            {
                var ghost = _ghosts[i];
                var age = now - ghost.started;
                if (ghost.image == null || age >= GhostSeconds)
                {
                    if (ghost.image != null) Destroy(ghost.image.gameObject);
                    _ghosts.RemoveAt(i);
                    continue;
                }
                PlaceGhost(ghost, viewport, age);
            }
        }

        static void PlaceGhost(Ghost ghost, Vector2 viewport, float age)
        {
            // 9 列 × 6 行，每两行一段。先正面现身、横移，再选向上或向下的一段。
            const int columns = 9;
            const int rows = 6;
            const int segment = columns * 2;
            var frame = Mathf.FloorToInt(age * (2 * segment / GhostSeconds));
            if (ghost.down && frame >= segment) frame += segment;
            ghost.image.uvRect = new Rect((frame % columns) / (float)columns,
                (rows - 1 - frame / columns) / (float)rows, 1f / columns, 1f / rows);

            // 在屏幕内随机放置整条路线，切换分辨率时保持相对位置，留足衣摆和阴影的空间。
            var scale = Mathf.Min(1f, Mathf.Min(viewport.x / (GhostSize + GhostTravelX),
                viewport.y / (GhostSize + GhostTravelY)));
            var size = GhostSize * scale;
            var travel = new Vector2(GhostTravelX, GhostTravelY) * scale;
            var x = GhostProgress(age, 0.5f, 1.5f);
            var y = GhostProgress(age, 1.67f, 2.74f);
            var rect = ghost.image.rectTransform;
            rect.sizeDelta = Vector2.one * size;
            rect.anchoredPosition = new Vector2(
                size * 0.5f + ghost.placement.x * (viewport.x - size - travel.x) + travel.x * (ghost.left ? 1f - x : x),
                size * 0.5f + ghost.placement.y * (viewport.y - size - travel.y) + travel.y * (ghost.down ? 1f - y : y));

            var fadeIn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.2f, age));
            var fadeOut = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.98f, 2.72f, age));
            ghost.image.canvasRenderer.SetAlpha(0.65f * fadeIn * fadeOut);
        }

        // 起步和停下时短暂缓动，中间保持匀速。
        static float GhostProgress(float age, float start, float end)
        {
            const float ramp = 0.071f;
            var t = Mathf.InverseLerp(start, end, age);
            if (t < ramp) return t * t / (2f * ramp * (1f - ramp));
            if (t > 1f - ramp) return 1f - (1f - t) * (1f - t) / (2f * ramp * (1f - ramp));
            return (t - 0.5f * ramp) / (1f - ramp);
        }

        void ReleaseGhosts()
        {
            foreach (var ghost in _ghosts)
                if (ghost.image != null) Destroy(ghost.image.gameObject);
            _ghosts.Clear();
        }
    }
}
