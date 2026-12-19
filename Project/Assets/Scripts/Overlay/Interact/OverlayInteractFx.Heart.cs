using System.Collections.Generic;
using CrazyChat.Overlay;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const float HeartFlightSeconds = 0.55f;
        const float HeartStartScale = 0.26f;
        const float HeartImpactSeconds = 0.8f;
        const float HeartFadeStart = 0.49f;
        const float HeartWaveMaxScale = 1.43f;
        const float HeartWaveCanvasScale = 1.85f; // Includes transparent padding in both wave sprites.

        readonly List<HeartShot> _hearts = new List<HeartShot>();
        ThrowSprites _heartArt;

        sealed class HeartShot
        {
            public RectTransform root;
            public Image heart;
            public Image wave;
            public Vector2 origin;
            public Vector2 impact;
            public Vector2 control;
            public float diameter;
            public float started;
        }

        public void PlayHeart(Vector2 throwerCenter)
        {
            if (_layer == null) return;
            _heartArt ??= new ThrowSprites(HeartInteractAction.ActionId, impact: true, trail: true);
            if (!_heartArt.Ready) return;

            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            var diameter = Mathf.Min(ChipSize() * 0.78f, Mathf.Min(viewport.x, viewport.y) * 0.20f);
            var startRadius = diameter * 0.5f * HeartStartScale;
            var origin = AvatarHead(throwerCenter);
            origin.x = Mathf.Clamp(origin.x, startRadius, viewport.x - startRadius);
            origin.y = Mathf.Clamp(origin.y, startRadius, viewport.y - startRadius);

            var margin = diameter * HeartWaveMaxScale * 0.5f;
            // Keep both sprites centered on the same pixel when switching to the fade frame.
            var impact = new Vector2(Mathf.Round(Random.Range(margin, viewport.x - margin)),
                Mathf.Round(Random.Range(margin, viewport.y - margin)));
            var rise = Mathf.Clamp(Vector2.Distance(origin, impact) * 0.22f, diameter * 0.4f, viewport.y * 0.18f);
            var root = (RectTransform)new GameObject("Heart", typeof(RectTransform)).transform;
            root.SetParent(_layer, false);
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.sizeDelta = Vector2.zero;
            var heart = CreateFxImage(root, "HeartBody", _heartArt.Flight);
            heart.rectTransform.sizeDelta = Vector2.one * diameter;

            var shot = new HeartShot
            {
                root = root,
                heart = heart,
                origin = origin,
                impact = impact,
                control = ThrowArcControl(origin, impact, viewport, rise, diameter * 0.7f, diameter * 0.55f),
                diameter = diameter,
                started = Time.unscaledTime
            };
            PlaceFlyingHeart(shot, 0f);
            _hearts.Add(shot);
        }

        void UpdateHearts()
        {
            var now = Time.unscaledTime;
            for (var i = _hearts.Count - 1; i >= 0; i--)
            {
                var shot = _hearts[i];
                if (shot.root == null)
                {
                    _hearts.RemoveAt(i);
                    continue;
                }

                var age = now - shot.started;
                if (age >= HeartFlightSeconds + HeartImpactSeconds)
                {
                    Destroy(shot.root.gameObject);
                    _hearts.RemoveAt(i);
                }
                else if (age < HeartFlightSeconds)
                {
                    PlaceFlyingHeart(shot, age / HeartFlightSeconds);
                }
                else
                {
                    if (shot.wave == null) BeginHeartImpact(shot);
                    PlaceHeartImpact(shot, age - HeartFlightSeconds);
                }
            }
        }

        static void PlaceFlyingHeart(HeartShot shot, float t)
        {
            shot.root.anchoredPosition = ThrowPosition(shot.origin, shot.control, shot.impact, t);
            var rect = shot.heart.rectTransform;
            rect.localScale = Vector3.one * Mathf.Lerp(HeartStartScale, 1f, t * t);
            var tilt = shot.impact.x >= shot.origin.x ? -6f : 6f;
            rect.localEulerAngles = new Vector3(0f, 0f, tilt * Mathf.Sin(Mathf.PI * t));
        }

        void BeginHeartImpact(HeartShot shot)
        {
            shot.root.anchoredPosition = shot.impact;
            shot.heart.rectTransform.localScale = Vector3.one;
            shot.heart.rectTransform.localEulerAngles = Vector3.zero;
            shot.wave = CreateFxImage(shot.root, "HeartWave", _heartArt.Trail);
            shot.wave.rectTransform.sizeDelta = Vector2.one * (shot.diameter * HeartWaveCanvasScale);
            shot.heart.rectTransform.SetAsLastSibling();
        }

        void PlaceHeartImpact(HeartShot shot, float seconds)
        {
            if (seconds < HeartFadeStart)
            {
                // The dark edge travels out first, revealing the lighter pink behind it.
                var t = seconds / HeartFadeStart;
                var spread = 1f - Mathf.Pow((1f - t) * (1f - 0.21f * t), 1.75f);
                shot.wave.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f / HeartWaveMaxScale, 1f, spread);
                var soften = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.38f, HeartFadeStart, seconds));
                shot.wave.color = Color.Lerp(new Color(0.99f, 0.8f, 0.9f), Color.white, soften);
                return;
            }

            // Switch to the precomposed frame before fading so the wave can't show through the body.
            if (shot.heart.enabled)
            {
                shot.heart.enabled = false;
                shot.wave.sprite = _heartArt.Impact;
                shot.wave.rectTransform.localScale = Vector3.one;
                shot.wave.color = Color.white;
            }
            var fade = Mathf.InverseLerp(HeartFadeStart, HeartImpactSeconds, seconds);
            shot.wave.canvasRenderer.SetAlpha(Mathf.SmoothStep(1f, 0f, fade));
        }

        void ReleaseHearts()
        {
            foreach (var shot in _hearts)
            {
                if (shot.root != null) Destroy(shot.root.gameObject);
            }
            _hearts.Clear();
        }
    }
}
