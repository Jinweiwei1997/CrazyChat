using System.Collections.Generic;
using CrazyChat.Overlay;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const float HeartFlightSeconds = 0.70f;
        const float HeartImpactSeconds = 0.85f;
        const float HeartStartDepth = 5.5f;
        const int HeartRippleCount = 3;
        static readonly Color HeartPink = new Color(1f, 0.42f, 0.62f, 1f);
        readonly List<HeartShot> _hearts = new List<HeartShot>();
        ThrowSprites _heartArt;

        sealed class HeartShot
        {
            public RectTransform root;
            public CanvasGroup group;
            public Image heart;
            public Vector2 origin;
            public Vector2 impact;
            public Vector2 control;
            public float diameter;
            public float rotation;
            public float started;
            public bool impactStarted;
            public Image[] ripples;
        }

        public void PlayHeart(Vector2 throwerCenter)
        {
            if (_layer == null) return;
            _heartArt ??= new ThrowSprites(HeartInteractAction.ActionId, impact: true);
            if (!_heartArt.Ready) return;

            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            var chipSize = ChipSize();
            var diameter = Mathf.Min(chipSize * 1.35f, Mathf.Min(viewport.x, viewport.y) * 0.22f);
            var startRadius = diameter * 0.5f / HeartStartDepth;
            var origin = AvatarHead(throwerCenter);
            origin.x = Mathf.Clamp(origin.x, startRadius, viewport.x - startRadius);
            origin.y = Mathf.Clamp(origin.y, startRadius, viewport.y - startRadius);

            var margin = new Vector2(diameter * 0.9f, diameter * 0.9f);
            var farCorner = viewport - margin;
            if (farCorner.x <= margin.x || farCorner.y <= margin.y) return;
            var impact = new Vector2(Random.Range(margin.x, farCorner.x), Random.Range(margin.y, farCorner.y));
            var rise = Mathf.Clamp(Vector2.Distance(origin, impact) * 0.22f, diameter * 0.4f, viewport.y * 0.18f);
            var controlMargin = (startRadius + diameter * 0.5f) * 0.5f;
            var control = ThrowArcControl(origin, impact, viewport, rise, diameter * 0.55f, controlMargin);

            var root = (RectTransform)new GameObject("Heart", typeof(RectTransform), typeof(CanvasGroup)).transform;
            root.SetParent(_layer, false);
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.sizeDelta = Vector2.zero;
            var group = root.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            var heart = CreateFxImage(root, "HeartBody", _heartArt.Flight);
            heart.color = Color.white;

            var shot = new HeartShot
            {
                root = root,
                group = group,
                heart = heart,
                origin = origin,
                impact = impact,
                control = control,
                diameter = diameter,
                rotation = Random.Range(-18f, 18f),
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
                    if (!shot.impactStarted) BeginHeartImpact(shot);
                    PlaceHeartImpact(shot, (age - HeartFlightSeconds) / HeartImpactSeconds);
                }
            }
        }

        static void PlaceFlyingHeart(HeartShot shot, float t)
        {
            shot.root.anchoredPosition = ThrowPosition(shot.origin, shot.control, shot.impact, t);
            var perspective = 1f / Mathf.Lerp(HeartStartDepth, 1f, t);
            shot.heart.rectTransform.sizeDelta = Vector2.one * (shot.diameter * perspective);
            shot.heart.rectTransform.localEulerAngles = new Vector3(0f, 0f, shot.rotation + 36f * t);
        }

        void BeginHeartImpact(HeartShot shot)
        {
            shot.impactStarted = true;
            shot.root.anchoredPosition = shot.impact;
            shot.heart.sprite = _heartArt.Impact;
            shot.heart.rectTransform.localEulerAngles = new Vector3(0f, 0f, shot.rotation);
            shot.heart.rectTransform.sizeDelta = Vector2.one * shot.diameter;
            shot.heart.rectTransform.SetAsLastSibling();

            var ringSprite = OverlaySprites.Circle;
            shot.ripples = new Image[HeartRippleCount];
            for (var i = 0; i < HeartRippleCount; i++)
            {
                var ring = CreateFxImage(shot.root, "HeartRipple", ringSprite);
                ring.color = HeartPink;
                ring.rectTransform.SetAsFirstSibling();
                ring.rectTransform.sizeDelta = Vector2.one * (shot.diameter * 0.35f);
                shot.ripples[i] = ring;
            }
        }

        static void PlaceHeartImpact(HeartShot shot, float t)
        {
            var pop = Mathf.SmoothStep(0f, 1f, t / 0.14f);
            var settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.14f, 0.5f, t));
            shot.heart.rectTransform.sizeDelta = Vector2.one * (shot.diameter * (1f + 0.18f * pop - 0.08f * settle));
            shot.group.alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, t));

            if (shot.ripples == null) return;
            for (var i = 0; i < shot.ripples.Length; i++)
            {
                var ring = shot.ripples[i];
                if (ring == null) continue;
                var delay = i * 0.12f;
                var local = Mathf.Clamp01((t - delay) / 0.72f);
                var expand = Mathf.SmoothStep(0f, 1f, local);
                var size = shot.diameter * Mathf.Lerp(0.35f, 2.35f + i * 0.22f, expand);
                ring.rectTransform.sizeDelta = Vector2.one * size;
                var alpha = (1f - Mathf.SmoothStep(0f, 1f, local)) * 0.72f;
                var c = HeartPink;
                c.a = alpha;
                ring.color = c;
            }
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
