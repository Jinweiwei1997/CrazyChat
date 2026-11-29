using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const float SnowFlightSeconds = 0.72f;
        const float SnowImpactSeconds = 0.95f;
        const float SnowStartDepth = 6f;
        readonly List<SnowballShot> _snowballs = new List<SnowballShot>();
        ThrowSprites _snowArt;

        sealed class SnowballShot
        {
            public RectTransform root;
            public CanvasGroup group;
            public Image snow;
            public Vector2 origin;
            public Vector2 impact;
            public Vector2 control;
            public float diameter;
            public float rotation;
            public float started;
            public SnowFleck[] flecks;
        }

        struct SnowFleck
        {
            public RectTransform rect;
            public Vector2 displacement;
            public float fall;
            public float rotation;
            public float spin;
            public float lifetime;
            public CanvasRenderer renderer;
        }

        public void PlaySnowball(Vector2 throwerCenter)
        {
            if (_layer == null) return;
            _snowArt ??= new ThrowSprites(SnowballInteractAction.ActionId, impact: true, fleck: true);
            if (!_snowArt.Ready) return;

            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            var chipSize = ChipSize();
            var diameter = Mathf.Min(chipSize * 1.65f, Mathf.Min(viewport.x, viewport.y) * 0.26f);
            var startRadius = diameter * 0.5f / SnowStartDepth;
            var origin = AvatarHead(throwerCenter);
            origin.x = Mathf.Clamp(origin.x, startRadius, viewport.x - startRadius);
            origin.y = Mathf.Clamp(origin.y, startRadius, viewport.y - startRadius);

            // Reserve the rotated snow mark's footprint; only the outer powder may leave the screen.
            var margin = new Vector2(diameter * 0.84f, diameter * 0.78f);
            var farCorner = viewport - margin;
            var impact = new Vector2(Random.Range(margin.x, farCorner.x), Random.Range(margin.y, farCorner.y));
            var rise = Mathf.Clamp(Vector2.Distance(origin, impact) * 0.2f, diameter * 0.45f, viewport.y * 0.18f);
            var controlMargin = (startRadius + diameter * 0.5f) * 0.5f;
            var control = ThrowArcControl(origin, impact, viewport, rise, diameter * 0.65f, controlMargin);

            var root = (RectTransform)new GameObject("Snowball", typeof(RectTransform), typeof(CanvasGroup)).transform;
            root.SetParent(_layer, false);
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.sizeDelta = Vector2.zero;
            var group = root.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            var shot = new SnowballShot
            {
                root = root,
                group = group,
                snow = CreateFxImage(root, "Snow", _snowArt.Flight),
                origin = origin,
                impact = impact,
                control = control,
                diameter = diameter,
                rotation = Random.Range(-12f, 12f),
                started = Time.unscaledTime
            };
            PlaceFlyingSnowball(shot, 0f);
            _snowballs.Add(shot);
        }

        void UpdateSnowballs()
        {
            var now = Time.unscaledTime;
            for (var i = _snowballs.Count - 1; i >= 0; i--)
            {
                var shot = _snowballs[i];
                if (shot.root == null)
                {
                    _snowballs.RemoveAt(i);
                    continue;
                }
                var age = now - shot.started;
                if (age >= SnowFlightSeconds + SnowImpactSeconds)
                {
                    Destroy(shot.root.gameObject);
                    _snowballs.RemoveAt(i);
                }
                else if (age < SnowFlightSeconds)
                {
                    PlaceFlyingSnowball(shot, age / SnowFlightSeconds);
                }
                else
                {
                    if (shot.flecks == null) BeginSnowImpact(shot);
                    PlaceSnowImpact(shot, (age - SnowFlightSeconds) / SnowImpactSeconds);
                }
            }
        }

        static void PlaceFlyingSnowball(SnowballShot shot, float t)
        {
            shot.root.anchoredPosition = ThrowPosition(shot.origin, shot.control, shot.impact, t);
            var perspective = 1f / Mathf.Lerp(SnowStartDepth, 1f, t);
            shot.snow.rectTransform.sizeDelta = Vector2.one * (shot.diameter * perspective);
            shot.snow.rectTransform.localEulerAngles = new Vector3(0f, 0f, shot.rotation + 48f * t);
        }

        void BeginSnowImpact(SnowballShot shot)
        {
            shot.root.anchoredPosition = shot.impact;
            shot.snow.sprite = _snowArt.Impact;
            shot.snow.rectTransform.localEulerAngles = new Vector3(0f, 0f, shot.rotation);

            const int count = 26;
            const float goldenAngle = 2.3999632f;
            var burstAngle = Random.Range(0f, Mathf.PI * 2f);
            shot.flecks = new SnowFleck[count];
            for (var i = 0; i < count; i++)
            {
                // Fine powder shoots past the mark. The heavier, nearer clumps stay low and linger.
                var near = (i + Random.value) / count;
                near *= near;
                var angle = burstAngle + i * goldenAngle + Random.Range(-0.14f, 0.14f);
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.86f);
                var distance = shot.diameter * Mathf.Lerp(1.40f, 0.78f, near) * Random.Range(0.83f, 1.17f);
                var length = shot.diameter * Mathf.Lerp(0.024f, 0.18f, near) * Random.Range(0.80f, 1.12f);
                var image = CreateFxImage(shot.root, "SnowFleck", _snowArt.Fleck);
                var rect = image.rectTransform;
                rect.sizeDelta = new Vector2(length, length * Random.Range(0.50f, 0.95f));
                if (i < count / 2) rect.SetAsFirstSibling();
                shot.flecks[i] = new SnowFleck
                {
                    rect = rect,
                    renderer = image.canvasRenderer,
                    displacement = direction * distance,
                    fall = shot.diameter * Mathf.Lerp(0.12f, 0.39f, near),
                    rotation = angle * Mathf.Rad2Deg,
                    spin = Random.Range(-110f, 110f),
                    lifetime = Mathf.Lerp(0.40f, 0.96f, near) * Random.Range(0.90f, 1.04f)
                };
            }
        }

        static void PlaceSnowImpact(SnowballShot shot, float t)
        {
            var flatten = Mathf.SmoothStep(0f, 1f, t / 0.12f);
            var settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.44f, t));
            shot.snow.rectTransform.sizeDelta = shot.diameter * new Vector2(
                1f + 0.43f * flatten - 0.10f * settle, 0.90f + 0.22f * flatten - 0.035f * settle);
            shot.snow.rectTransform.anchoredPosition = Vector2.down * (shot.diameter * 0.03f * t * t);
            shot.group.alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, t));
            foreach (var fleck in shot.flecks)
            {
                var age = Mathf.Clamp01(t / fleck.lifetime);
                var remaining = 1f - age;
                var spread = 1f - 0.78f * remaining * remaining * remaining;
                fleck.rect.anchoredPosition = fleck.displacement * spread + Vector2.down * (fleck.fall * age * age);
                fleck.rect.localEulerAngles = new Vector3(0f, 0f, fleck.rotation + fleck.spin * age);
                fleck.rect.localScale = Vector3.one * Mathf.Lerp(1f, 0.56f, age);
                fleck.renderer.SetAlpha(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.48f, 1f, age)));
            }
        }

        void ReleaseSnowballs()
        {
            foreach (var shot in _snowballs)
            {
                if (shot.root != null) Destroy(shot.root.gameObject);
            }
            _snowballs.Clear();
        }
    }
}
