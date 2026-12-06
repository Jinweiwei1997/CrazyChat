using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace CrazyChat.Overlay.Interact
{
    /// <summary>
    /// 「交互」按钮：点击展开常驻列表（第一行「随机」，其后是 Catalog 里的特效）。
    /// 点特效/随机只放一次，列表保持打开；点列表外的任意位置才关闭。
    /// </summary>
    public sealed class OverlayInteractPicker : MonoBehaviour, IPointerClickHandler
    {
        internal const float RowHeight = 36f;
        const float ListWidth = 56f;
        const string RandomLabel = "随机";

        RectTransform _ring;
        RectTransform _list;
        Image _background;
        Image[] _rows;
        Text[] _labels;
        IReadOnlyList<IOverlayInteractAction> _actions;
        Action<IOverlayInteractAction> _chosen;
        Action _closed;
        Func<IOverlayInteractAction, bool> _canUse;
        TransparentOverlayWindow _window;
        readonly List<IOverlayInteractAction> _pool = new List<IOverlayInteractAction>();
        int _theme = 1;
        int _hoverRow = -1;
        bool _wasPointerDown;

        public bool IsOpen => _list != null && _list.gameObject.activeSelf;

        public void Bind(RectTransform ring, IReadOnlyList<IOverlayInteractAction> actions,
            Action<IOverlayInteractAction> chosen, Func<IOverlayInteractAction, bool> canUse, Action closed)
        {
            _ring = ring;
            _actions = actions;
            _chosen = chosen;
            _canUse = canUse;
            _closed = closed;
        }

        public void ApplyTheme(int theme)
        {
            _theme = theme;
            if (_rows == null) return;
            _background.color = OverlaySkin.ThemeDivider(theme);
            for (var i = 0; i < _rows.Length; i++)
            {
                var usable = RowUsable(i);
                var hover = i == _hoverRow && usable;
                _rows[i].color = hover ? OverlaySkin.ThemeAccent(theme) : OverlaySkin.ThemeControl(theme);
                var text = hover ? OverlaySkin.ThemeAccentText(theme) : OverlaySkin.SettingsThemeText(theme);
                if (!usable) text.a *= 0.4f;
                _labels[i].color = text;
                _rows[i].GetComponent<Button>().interactable = usable;
            }
        }

        // 行 0 是「随机」：至少有一个放得起的特效才可用；其余按点数是否够放。
        bool RowUsable(int row)
        {
            if (_actions == null) return false;
            if (row > 0) return _canUse == null || _canUse(_actions[row - 1]);
            for (var i = 0; i < _actions.Count; i++)
                if (_canUse == null || _canUse(_actions[i])) return true;
            return false;
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || _ring == null ||
                _actions == null || _actions.Count == 0) return;
            if (IsOpen) Close();
            else Open();
        }

        void Open()
        {
            EnsureList();
            PlaceList();
            _hoverRow = -1;
            _list.SetAsLastSibling();
            _list.gameObject.SetActive(true);
            ApplyTheme(_theme);
            _wasPointerDown = TransparentOverlayWindow.IsPrimaryPointerDown;
        }

        public void Close()
        {
            if (!IsOpen) return;
            _list.gameObject.SetActive(false);
            _hoverRow = -1;
            _closed?.Invoke();
        }

        void EnsureList()
        {
            var count = _actions.Count + 1;
            if (_list != null && _rows.Length == count && _list.parent == _ring) return;
            if (_list != null) Destroy(_list.gameObject);
            var list = new GameObject("InteractionChoices", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _background = list.GetComponent<Image>();
            // 缝隙也挡住点击，避免点到列表缝隙被当成点空白。
            _background.raycastTarget = true;
            _list = _background.rectTransform;
            _list.SetParent(_ring, false);
            _list.pivot = new Vector2(0.5f, 1f);
            _list.sizeDelta = new Vector2(ListWidth, RowHeight * count);
            _rows = new Image[count];
            _labels = new Text[count];
            for (var i = 0; i < count; i++)
            {
                var row = new GameObject("Choice" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
                    typeof(Button));
                row.transform.SetParent(_list, false);
                var image = row.GetComponent<Image>();
                image.raycastTarget = true;
                var rect = image.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
                rect.sizeDelta = new Vector2(ListWidth, i == count - 1 ? RowHeight : RowHeight - 1f);
                rect.anchoredPosition = Vector2.down * (i * RowHeight);
                _rows[i] = image;

                var button = row.GetComponent<Button>();
                button.transition = Selectable.Transition.None;
                var captured = i;
                button.onClick.AddListener(() => ChooseRow(captured));
                OverlayHoverRelay.Bind(row, () => SetHover(captured), () => SetHover(-1, captured));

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

        void SetHover(int row, int leaving = -1)
        {
            // 离开某行时，只有当前悬停的正是它才清空，避免挤掉相邻行刚进入的状态。
            if (row < 0 && leaving >= 0 && _hoverRow != leaving) return;
            if (_hoverRow == row) return;
            _hoverRow = row;
            ApplyTheme(_theme);
        }

        void PlaceList()
        {
            _labels[0].text = RandomLabel;
            for (var i = 0; i < _actions.Count; i++) _labels[i + 1].text = _actions[i].Label;

            var button = (RectTransform)transform;
            Vector2 center = _ring.InverseTransformPoint(button.TransformPoint(button.rect.center));
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_ring, Vector2.zero, null, out var min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_ring, FriendOverlayView.OverlayPixelSize, null, out var max);
            var scale = Mathf.Min(1f, (max.x - min.x) / ListWidth, (max.y - min.y) / _list.rect.height);
            _list.localScale = Vector3.one * scale;
            var halfWidth = ListWidth * scale * 0.5f;
            var x = Mathf.Clamp(center.x, min.x + halfWidth, max.x - halfWidth);
            // 「随机」行盖在按钮上，其余向下展开；屏幕不够时整体上移。
            var top = Mathf.Clamp(center.y + RowHeight * scale * 0.5f, min.y + _list.rect.height * scale, max.y);
            _list.localPosition = new Vector3(x, top, 0f);
        }

        void ChooseRow(int row)
        {
            if (!IsOpen || !RowUsable(row)) return;
            IOverlayInteractAction action;
            if (row == 0)
            {
                _pool.Clear();
                for (var i = 0; i < _actions.Count; i++)
                    if (_canUse == null || _canUse(_actions[i])) _pool.Add(_actions[i]);
                if (_pool.Count == 0) return;
                action = _pool[Random.Range(0, _pool.Count)];
            }
            else
            {
                action = _actions[row - 1];
            }

            _chosen?.Invoke(action);
            // 扣点后重新判断各行是否还放得起。
            ApplyTheme(_theme);
        }

        void LateUpdate()
        {
            if (!IsOpen) return;
            var down = TransparentOverlayWindow.IsPrimaryPointerDown;
            var pressed = down && !_wasPointerDown;
            _wasPointerDown = down;

            if (pressed && IsPointerOutside()) Close();
            else ApplyTheme(_theme);
        }

        bool IsPointerOutside()
        {
            if (_window == null) _window = GetComponentInParent<TransparentOverlayWindow>();
            var position = (Vector2)Input.mousePosition;
            if (_window != null && !_window.TryGetPointerPosition(out position)) return true;
            // 点在列表或「交互」按钮上都不算空白。
            return !RectTransformUtility.RectangleContainsScreenPoint(_list, position)
                && !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, position);
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) Close();
        }

        void OnDisable()
        {
            if (_list != null) _list.gameObject.SetActive(false);
            _hoverRow = -1;
        }

        void OnDestroy()
        {
            if (_list != null) Destroy(_list.gameObject);
        }
    }
}
