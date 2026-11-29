using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed class OverlayInteractPicker : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IInitializePotentialDragHandler, IDragHandler
    {
        internal const float RowHeight = 36f;
        const float ListWidth = 56f;
        const float HoldSeconds = 0.28f;
        const float DragSlopPixels = 6f;

        RectTransform _ring;
        RectTransform _list;
        Image _background;
        Image[] _rows;
        Text[] _labels;
        IReadOnlyList<IOverlayInteractAction> _actions;
        OverlayUserSettings _settings;
        Action<IOverlayInteractAction> _released;
        int _theme = 1;
        int _pointerId;
        int _pressRow;
        int _selectedRow = -1;
        Vector2 _pressPosition;
        float _pressTime;
        bool _movedFromPress;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        TransparentOverlayWindow _window;
#endif

        public bool IsPressed { get; private set; }
        bool ListVisible => _list != null && _list.gameObject.activeSelf;
        public IOverlayInteractAction RememberedAction => _actions != null && _actions.Count > 0
            ? _actions[RememberedRow() - 1] : null;

        public void Bind(RectTransform ring, IReadOnlyList<IOverlayInteractAction> actions,
            OverlayUserSettings settings, Action<IOverlayInteractAction> released)
        {
            _ring = ring;
            _actions = actions;
            _settings = settings;
            _released = released;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _window = GetComponentInParent<TransparentOverlayWindow>();
#endif
        }

        int RememberedRow()
        {
            var id = _settings?.LastInteractActionId;
            for (var i = 0; i < _actions.Count; i++)
                if (_actions[i].Id == id) return i + 1;
            return 1;
        }

        public void ApplyTheme(int theme)
        {
            _theme = theme;
            if (_rows == null) return;
            _background.color = OverlaySkin.ThemeDivider(theme);
            for (var i = 0; i < _rows.Length; i++)
            {
                var selected = i == _selectedRow;
                _rows[i].color = selected ? OverlaySkin.ThemeAccent(theme) : OverlaySkin.ThemeControl(theme);
                _labels[i].color = selected ? OverlaySkin.ThemeAccentText(theme) : OverlaySkin.SettingsThemeText(theme);
            }
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (IsPressed || data.button != PointerEventData.InputButton.Left ||
                _ring == null || _actions == null || _actions.Count == 0) return;

            IsPressed = true;
            _pointerId = data.pointerId;
            _pressRow = RememberedRow();
            _pressPosition = data.position;
            _pressTime = Time.unscaledTime;
            _movedFromPress = false;
        }

        public void OnInitializePotentialDrag(PointerEventData data)
        {
            if (IsPressed && data.pointerId == _pointerId) data.useDragThreshold = false;
        }

        public void OnDrag(PointerEventData data)
        {
            if (!IsPressed || data.pointerId != _pointerId) return;
            var position = data.position;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_window != null && !_window.TryGetPointerPosition(out position)) position = new Vector2(-1f, -1f);
#endif
            UpdateGesture(position);
        }

        void UpdateGesture(Vector2 position)
        {
            if ((position - _pressPosition).sqrMagnitude > DragSlopPixels * DragSlopPixels)
                _movedFromPress = true;
            var opening = !ListVisible;
            if (opening)
            {
                if (!_movedFromPress && Time.unscaledTime - _pressTime < HoldSeconds) return;
                EnsureList();
                PlaceList();
                _list.SetAsLastSibling();
                _list.gameObject.SetActive(true);
            }
            var row = RowAt(position);
            if (!opening && row == _selectedRow) return;
            _selectedRow = row;
            ApplyTheme(_theme);
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (!IsPressed || data.pointerId != _pointerId || data.button != PointerEventData.InputButton.Left) return;
            var position = data.position;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Ignore synthetic releases and use the actual pointer when it leaves the overlay.
            if (TransparentOverlayWindow.IsPrimaryPointerDown || (_window != null && !_window.TryGetPointerPosition(out position)))
            {
                Finish(null);
                return;
            }
#endif
            UpdateGesture(position);
            var row = ListVisible ? _selectedRow : _pressRow;
            if (!ListVisible && !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, position)) row = -1;
            Finish(row > 0 ? _actions[row - 1] : null);
        }

        void EnsureList()
        {
            var count = _actions.Count + 1;
            if (_list != null && _rows.Length == count && _list.parent == _ring) return;
            if (_list != null) Destroy(_list.gameObject);
            var list = new GameObject("InteractionChoices", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _background = list.GetComponent<Image>();
            // Keep hover events within the visible choices while the original button owns the press.
            _background.raycastTarget = true;
            _list = _background.rectTransform;
            _list.SetParent(_ring, false);
            _list.pivot = new Vector2(0.5f, 1f);
            _list.sizeDelta = new Vector2(ListWidth, RowHeight * count);
            _rows = new Image[count];
            _labels = new Text[count];
            for (var i = 0; i < count; i++)
            {
                var row = new GameObject("Choice" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                row.transform.SetParent(_list, false);
                var image = row.GetComponent<Image>();
                image.raycastTarget = false;
                var rect = image.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
                rect.sizeDelta = new Vector2(ListWidth, i == count - 1 ? RowHeight : RowHeight - 1f);
                rect.anchoredPosition = Vector2.down * (i * RowHeight);
                _rows[i] = image;

                var label = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text))
                    .GetComponent<Text>();
                label.transform.SetParent(rect, false);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
                label.font = OverlaySprites.UiFont;
                label.fontSize = 12;
                label.alignment = TextAnchor.MiddleCenter;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 9;
                label.resizeTextMaxSize = 12;
                label.raycastTarget = false;
                _labels[i] = label;
            }
        }

        void PlaceList()
        {
            _labels[0].text = "取消";
            for (var i = 0; i < _actions.Count; i++) _labels[i + 1].text = _actions[i].Label;

            var button = (RectTransform)transform;
            Vector2 center = _ring.InverseTransformPoint(button.TransformPoint(button.rect.center));
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_ring, Vector2.zero, null, out var min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_ring, FriendOverlayView.OverlayPixelSize, null, out var max);
            var scale = Mathf.Min(1f, (max.x - min.x) / ListWidth, (max.y - min.y) / _list.rect.height);
            // When a row must shrink below the source button size, keep the press inside the list.
            if (scale < 1f &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_ring, _pressPosition, null, out var pressed))
                center = pressed;
            _list.localScale = Vector3.one * scale;
            var halfWidth = ListWidth * scale * 0.5f;
            var x = Mathf.Clamp(center.x, min.x + halfWidth, max.x - halfWidth);
            // Keep the remembered action over the button when the screen has enough space.
            var top = Mathf.Clamp(center.y + RowHeight * scale * (_pressRow + 0.5f), min.y + _list.rect.height * scale, max.y);
            _list.localPosition = new Vector3(x, top, 0f);
        }

        int RowAt(Vector2 position)
        {
            var bounds = FriendOverlayView.OverlayPixelSize;
            if (position.x < 0f || position.y < 0f || position.x >= bounds.x || position.y >= bounds.y) return -1;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_list, position, null, out var local) ||
                !_list.rect.Contains(local)) return -1;
            if (!_movedFromPress) return _pressRow;
            return Mathf.Clamp(Mathf.FloorToInt(-local.y / RowHeight), 0, _rows.Length - 1);
        }

        void Finish(IOverlayInteractAction choice)
        {
            if (!IsPressed) return;
            IsPressed = false;
            if (_list != null) _list.gameObject.SetActive(false);
            _released?.Invoke(choice);
        }

        void LateUpdate()
        {
            if (!IsPressed) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Release events normally ran in EventSystem.Update. A missing event cancels the gesture.
            if (!TransparentOverlayWindow.IsPrimaryPointerDown)
            {
                Finish(null);
                return;
            }
#endif
            if (!ListVisible && Time.unscaledTime - _pressTime >= HoldSeconds)
                UpdateGesture(_pressPosition);
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) Finish(null);
        }

        void OnDisable()
        {
            IsPressed = false;
            if (_list != null) _list.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (_list != null) Destroy(_list.gameObject);
        }
    }
}
