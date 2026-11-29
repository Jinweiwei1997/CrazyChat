using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const float TomatoFlightSeconds = 0.70f;
        const float TomatoImpactSeconds = 0.52f;
        readonly List<TomatoShot> _tomatoes = new List<TomatoShot>();
        ThrowSprites _tomatoArt;

        sealed class TomatoShot
        {
            public Image image;
            public Vector2 from;
            public Vector2 to;
            public Vector2 control;
            public float diameter;
            public float started;
            public TomatoDrop[] drops;
        }

        struct TomatoDrop
        {
            public RectTransform rect;
            public Vector2 travel;
        }

        public void PlayTomato(Vector2 from, Vector2 to)
        {
            if (_layer == null) return;
            _tomatoArt ??= new ThrowSprites(TomatoInteractAction.ActionId, impact: true, fleck: true);
            if (!_tomatoArt.Ready) return;

            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            var diameter = Mathf.Min(AvatarDiameter() * 0.30f, Mathf.Min(viewport.x, viewport.y) * 0.24f);
            var rise = Mathf.Clamp(Vector2.Distance(from, to) * 0.27f, diameter * 0.9f, viewport.y * 0.20f);
            var image = CreateFxImage(_layer, "Tomato", _tomatoArt.Flight);
            image.rectTransform.sizeDelta = Vector2.one * diameter;
            image.rectTransform.anchoredPosition = from;
            _tomatoes.Add(new TomatoShot
            {
                image = image,
                from = from,
                to = to,
                control = ThrowArcControl(from, to, viewport, rise, diameter, diameter * 0.5f),
                diameter = diameter,
                started = Time.unscaledTime
            });
        }

        void UpdateTomatoes()
        {
            var now = Time.unscaledTime;
            for (var i = _tomatoes.Count - 1; i >= 0; i--)
            {
                var shot = _tomatoes[i];
                var age = now - shot.started;
                if (shot.image == null || age >= TomatoFlightSeconds + TomatoImpactSeconds)
                {
                    if (shot.image != null) Destroy(shot.image.gameObject);
                    _tomatoes.RemoveAt(i);
                    continue;
                }

                var rect = shot.image.rectTransform;
                if (age < TomatoFlightSeconds)
                {
                    var t = age / TomatoFlightSeconds;
                    rect.anchoredPosition = ThrowPosition(shot.from, shot.control, shot.to, t);
                    var spin = shot.to.x >= shot.from.x ? -180f : 180f;
                    rect.localEulerAngles = new Vector3(0f, 0f, spin * t);
                    continue;
                }

                if (shot.drops == null) StartTomatoImpact(shot);
                var hit = (age - TomatoFlightSeconds) / TomatoImpactSeconds;
                var spread = 1f - (1f - hit) * (1f - hit);
                rect.sizeDelta = Vector2.one * (shot.diameter * Mathf.Lerp(1.1f, 2.05f, Mathf.SmoothStep(0f, 1f, hit / 0.20f)));
                shot.image.canvasRenderer.SetAlpha(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, hit)));
                foreach (var drop in shot.drops)
                {
                    drop.rect.anchoredPosition = drop.travel * spread + Vector2.down * (shot.diameter * 0.70f * hit * hit);
                    drop.rect.localScale = Vector3.one * (1f - Mathf.SmoothStep(0f, 1f, hit));
                }
            }
        }

        void StartTomatoImpact(TomatoShot shot)
        {
            var root = shot.image.rectTransform;
            root.anchoredPosition = shot.to;
            root.localEulerAngles = Vector3.zero;
            shot.image.sprite = _tomatoArt.Impact;

            const int count = 10;
            var phase = Random.Range(0f, 2f * Mathf.PI);
            shot.drops = new TomatoDrop[count];
            for (var i = 0; i < count; i++)
            {
                var angle = phase + i * (2f * Mathf.PI / count) + Random.Range(-0.13f, 0.13f);
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.76f);
                var rect = CreateFxImage(root, "TomatoDrop", _tomatoArt.Fleck).rectTransform;
                // Keep drops anchored to the center while the impact sprite spreads across the avatar.
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = Vector2.one * (shot.diameter * Random.Range(0.20f, 0.34f));
                rect.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
                shot.drops[i] = new TomatoDrop { rect = rect, travel = direction * (shot.diameter * Random.Range(0.91f, 1.75f)) };
            }
        }

        void ReleaseTomatoes()
        {
            foreach (var shot in _tomatoes)
                if (shot.image != null) Destroy(shot.image.gameObject);
            _tomatoes.Clear();
        }
    }
}
