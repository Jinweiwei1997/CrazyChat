using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using CrazyChat.Overlay.Interact;
using CrazyChat.Overlay.Fishing;

namespace CrazyChat.Overlay
{
    public sealed class FriendOverlayView : MonoBehaviour
    {
        PlayingFriendsService _service;
        OverlayLayoutStore _store;
        OverlayTapStats _stats;
        OverlayUserSettings _settings;
        OverlayInputWatcher _input;
        GraphicRaycasterHost _raycasterHost;
        OverlayChatStore _chatStore;
        OverlayChatService _chat;
        OverlayChatUi _chatUi;
        OverlayBagUi _bag;
        OverlaySettingsUi _settingsUi;
        OverlayTodoUi _todoUi;
        OverlayInteractService _interact;
        OverlayInteractUi _interactUi;
        OverlayInteractFx _interactFx;
        OverlayFishingController _fishing;
        OverlayInputPopFx _inputPop;
        OverlayAvatarPresence _avatarPresence;
        OverlayStealthController _stealth;
        RectTransform _layer;
        RectTransform _chromeLayer;
        RectTransform _windowLayer;
        RectTransform _modalLayer;
        Text _hint;
        string _friendHint;
        float _nextStatsSave;
        float _nextTapSend;
        readonly Dictionary<ulong, FriendAvatarChip> _chips = new Dictionary<ulong, FriendAvatarChip>();
        readonly List<PlayingFriend> _bagged = new List<PlayingFriend>();
        readonly List<ulong> _targets = new List<ulong>();
        bool _targeting;
        bool _appliedTestMode;
        ulong _targetId;
        Vector2 _lastOverlaySize;

        public FriendAvatarChip LocalChip { get; private set; }
        internal IEnumerable<FriendAvatarChip> DesktopChips => _chips.Values;

        public OverlayUserSettings Settings => _settings;

        public OverlayStealthController Stealth => _stealth;

        public OverlayTapStats Stats => _stats;

        public OverlayConfig Config => _service != null && _service.Config != null
            ? _service.Config
            : OverlayConfig.LoadOrDefault();

        int MaxDesktopFriends => Config != null ? Config.maxDesktopFriends : 30;

        float ChipSize => Config != null ? Config.chipSize : 128f;

        public Transform OverlayLayer => _layer;

        public GraphicRaycasterHost Build(PlayingFriendsService service)
        {
            _service = service;
            _store = new OverlayLayoutStore();
            _store.Load();

            var canvasGo = new GameObject("OverlayCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(GraphicRaycasterHost));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.layer = 5;

            var overlayCanvas = canvasGo.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.pixelPerfect = true;
            overlayCanvas.sortingOrder = 1000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            var eventGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            eventGo.transform.SetParent(transform, false);

            var canvas = canvasGo.transform;
            var stealthRoot = new GameObject("StealthContent", typeof(RectTransform), typeof(CanvasGroup));
            stealthRoot.transform.SetParent(canvas, false);
            var stealthContent = stealthRoot.GetComponent<CanvasGroup>();
            Stretch((RectTransform)stealthRoot.transform);

            _bag = OverlayBagUi.Create(MakeLayer(stealthRoot.transform, "BagLayer"), this);

            // Anything that must read as being behind the avatars (fishing rod, water).
            var underFriendLayer = MakeLayer(stealthRoot.transform, "UnderFriendLayer");
            _layer = MakeLayer(stealthRoot.transform, "FriendLayer");

            var hintGo = new GameObject("Hint", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            hintGo.transform.SetParent(stealthRoot.transform, false);
            _hint = hintGo.GetComponent<Text>();
            _hint.font = OverlaySprites.UiFont;
            _hint.fontSize = 13;
            _hint.alignment = TextAnchor.MiddleLeft;
            _hint.color = new Color(1f, 1f, 1f, 0.45f);
            _hint.raycastTarget = false;
            var hintRt = (RectTransform)hintGo.transform;
            hintRt.anchorMin = new Vector2(0f, 0f);
            hintRt.anchorMax = new Vector2(0f, 0f);
            hintRt.pivot = new Vector2(0f, 0f);
            hintRt.anchoredPosition = new Vector2(16f, 8f);
            hintRt.sizeDelta = new Vector2(280f, 22f);

            var fxLayer = MakeLayer(stealthRoot.transform, "FxLayer");
            _chromeLayer = MakeLayer(stealthRoot.transform, "ChromeLayer");
            _windowLayer = MakeLayer(stealthRoot.transform, "WindowLayer");
            _modalLayer = MakeLayer(stealthRoot.transform, "ModalLayer");
            var stealthHudLayer = MakeLayer(canvas, "StealthHudLayer");

            _settings = new OverlayUserSettings();
            _settings.Load();
            ApplyTestMode();
            OverlaySkin.ConfigureAppearance(
                _settings.ThemeHue,
                _settings.ThemeIntensity);
            _settingsUi = OverlaySettingsUi.Create(_chromeLayer, _modalLayer, this);
            _todoUi = OverlayTodoUi.Create(_windowLayer, _chromeLayer, this);

            _chatStore = new OverlayChatStore();
            _chatStore.SetMaxPerFriend(Config.maxMessagesPerFriend);
            _chatStore.SetMaxStored(Config.maxStoredChatMessages);
            _chatStore.SetMaxImageBytes(Config.maxChatImageMB * 1024L * 1024L);
            _chatStore.Load();
            _chatStore.Changed += RefreshChatPreviews;
            _chat = gameObject.AddComponent<OverlayChatService>();
            _chat.Bind(_chatStore);
            _chatUi = OverlayChatUi.Create(_windowLayer, this, _chat);
            _interact = gameObject.AddComponent<OverlayInteractService>();
            _interact.Received += OnInteractReceived;
            _interactFx = OverlayInteractFx.Create(fxLayer, Config, Settings);
            _interactUi = OverlayInteractUi.Create(_chromeLayer, _windowLayer, this, _interact, _interactFx);
            _fishing = OverlayFishingController.Create(this, _interact, _chromeLayer, _windowLayer, underFriendLayer);
            _interactUi.BindFishing(_fishing);
            _inputPop = OverlayInputPopFx.Create(_chromeLayer, Config);

            _stats = new OverlayTapStats();
            _stats.Load();
            _input = gameObject.AddComponent<OverlayInputWatcher>();
            _input.Tapped += OnTapped;
            _input.InputDown += OnInputDown;
            _input.DoubleControl += OnDoubleControl;
            _input.NavigateLeft += () => StepTarget(-1);
            _input.NavigateRight += () => StepTarget(1);
            _input.Confirm += OnConfirmTarget;
            _input.Cancel += OnCancel;

            _avatarPresence = gameObject.AddComponent<OverlayAvatarPresence>();
            _avatarPresence.Bind(this, _interact, _input, _settings);

            _stealth = gameObject.AddComponent<OverlayStealthController>();
            _stealth.Bind(this, _input, stealthContent, stealthHudLayer);

            _service.Changed += Rebuild;
            Rebuild();
            ApplySettings();
            _raycasterHost = canvasGo.GetComponent<GraphicRaycasterHost>();
            return _raycasterHost;
        }

        public void CloseTransientPanels()
        {
            _todoUi?.Hide();
            _chatUi?.Hide();
            _settingsUi?.Hide();
            HideInteractMenu();
        }

        public void ReloadTemporaryConfig()
        {
            Config.LoadTemporarySettings();
            foreach (var chip in _chips.Values)
            {
                chip?.ApplySkin();
            }
        }

        public void CommitUserSettings()
        {
            ApplySettings();
            _settings?.Save();
        }

        public void ApplySettings()
        {
            if (_settings == null)
            {
                return;
            }

            ApplyTestMode();
            var window = GetComponent<TransparentOverlayWindow>();
            if (window != null)
            {
                window.SetAlwaysOnTop(_settings.AlwaysOnTop);
                window.SetTargetDisplay(_settings.TargetDisplayIndex);
            }

            ApplyAppearance();
            ReclampVisibleChips();
        }

        internal void ApplyAppearance()
        {
            OverlaySkin.ConfigureAppearance(_settings.ThemeHue, _settings.ThemeIntensity);
            foreach (var pair in _chips)
            {
                pair.Value?.ApplySkin();
            }
            _interactUi?.ApplySkin();
            _chatUi?.ApplyTheme();
            _settingsUi?.ApplyTheme();
            _todoUi?.ApplyTheme();
        }

        void ApplyTestMode()
        {
            if (_settings == null || _service == null || _settings.TestMode == _appliedTestMode)
            {
                return;
            }

            _appliedTestMode = _settings.TestMode;
            if (_appliedTestMode && _store != null)
            {
                var ids = new[]
                {
                    PlayingFriendsService.TestFriendId1,
                    PlayingFriendsService.TestFriendId2,
                    PlayingFriendsService.TestFriendId3
                };
                for (var i = 0; i < ids.Length; i++)
                {
                    if (_store.Has(ids[i]))
                    {
                        continue;
                    }

                    _store.SetPixel(ids[i], OverlayLayoutStore.DefaultPixel(i, ChipSize));
                }
            }

            _service.SetTestMode(_appliedTestMode);
        }

        public void NotifyAvatarPresenceChanged()
        {
            _avatarPresence?.OnLocalAvatarChanged();
        }

        public void NotifyMoved(FriendAvatarChip chip)
        {
            if (chip == null || chip.IsLocal)
            {
                if (chip != null)
                {
                    _store.SetPixel(chip.SteamId, chip.LayoutPosition);
                    _store.Save();
                }

                return;
            }

            _store.SetPixel(chip.SteamId, chip.LayoutPosition);
            _store.Save();
        }

        public bool IsOverBag(Vector2 screen)
        {
            return _bag != null && _bag.ContainsScreenPoint(screen);
        }

        public void SetBagHover(Vector2 screen)
        {
            if (_bag == null)
            {
                return;
            }

            _bag.SetDropHighlight(screen != Vector2.zero && _bag.ContainsScreenPoint(screen));
        }

        public bool TryPutInBag(FriendAvatarChip chip)
        {
            SetBagHover(Vector2.zero);
            if (chip == null || chip.IsLocal || _store == null)
            {
                return false;
            }

            if (!IsOverBag(chip.LayoutPosition) && !IsOverBag(Input.mousePosition))
            {
                return false;
            }

            PutInBag(chip.SteamId);
            return true;
        }

        public void PutInBag(ulong friendId)
        {
            if (friendId == 0 || _store == null)
            {
                return;
            }

            if (_chatUi != null && _chatUi.IsOpen && _chatUi.OpenFriendId == friendId)
            {
                _chatUi.Hide();
            }

            _store.Remove(friendId);
            _store.Save();
            _fishing?.NotifyChipOnDesk(friendId, false);
            Rebuild();
        }

        public void TakeOut(ulong friendId, Vector2 pixel)
        {
            if (friendId == 0 || _store == null)
            {
                return;
            }

            EnsureDesktopSlot();
            _store.SetPixel(friendId, Clamp(pixel));
            _store.Save();
            _service?.Refresh();
            Rebuild();
        }

        void EnsureDesktopSlot()
        {
            var desktop = 0;
            ulong victim = 0;
            foreach (var pair in _chips)
            {
                if (pair.Value == null || pair.Value.IsLocal)
                {
                    continue;
                }

                desktop++;
                if (victim == 0)
                {
                    victim = pair.Key;
                }
            }

            if (desktop < MaxDesktopFriends || victim == 0)
            {
                return;
            }

            _store.Remove(victim);
        }

        public bool TryGetFollowPosition(ulong friendId, out Vector2 pos)
        {
            if (TryGetChip(friendId, out var chip) && chip != null)
            {
                pos = chip.FollowPosition;
                return true;
            }

            if (_bag != null && _bag.TryGetItemPosition(friendId, out pos))
            {
                return true;
            }

            pos = default;
            return false;
        }

        void OnDestroy()
        {
            if (_service != null)
            {
                _service.Changed -= Rebuild;
            }

            if (_input != null)
            {
                _input.Tapped -= OnTapped;
                _input.InputDown -= OnInputDown;
                _input.DoubleControl -= OnDoubleControl;
                _input.Cancel -= OnCancel;
            }

            if (_chatStore != null)
            {
                _chatStore.Changed -= RefreshChatPreviews;
            }

            if (_interact != null)
            {
                _interact.Received -= OnInteractReceived;
            }

            _avatarPresence?.Unbind();
        }

        void OnDisable()
        {
            _stats?.SaveIfDirty();
        }

        public void VisitDesktopFriends(Action<FriendAvatarChip> visit)
        {
            if (visit == null)
            {
                return;
            }

            foreach (var pair in _chips)
            {
                if (pair.Value != null && !pair.Value.IsLocal)
                {
                    visit(pair.Value);
                }
            }
        }

        /// <summary>
        /// 所有正在玩本游戏的好友（桌上 + 麻袋），不含自己与测试好友。
        /// 通道 2 广播用这个；接收方再按「发送者是否在自己桌上」决定是否播放。
        /// </summary>
        public void VisitPlayingFriends(Action<ulong> visit)
        {
            if (visit == null || _service == null)
            {
                return;
            }

            var friends = _service.Friends;
            for (var i = 0; i < friends.Count; i++)
            {
                var friend = friends[i];
                if (friend == null || friend.IsLocal || friend.SteamId == 0)
                {
                    continue;
                }

                if (PlayingFriendsService.IsTestFriend(friend.SteamId))
                {
                    continue;
                }

                visit(friend.SteamId);
            }
        }

        void OnInteractReceived(ulong fromId, string actionId)
        {
            if (string.IsNullOrEmpty(actionId))
            {
                return;
            }

            if (actionId.StartsWith("fish|", StringComparison.Ordinal))
            {
                _fishing?.HandleRemote(fromId, actionId);
                return;
            }

            if (!TryGetChip(fromId, out var fromChip) || fromChip == null)
            {
                return;
            }

            if (OverlayTapSync.IsTap(actionId))
            {
                PlayInputIcon(fromChip);
                return;
            }

            if (LocalChip == null || !OverlayInteractCatalog.TryGet(actionId, out var action))
            {
                return;
            }

            action.Play(_interactFx, fromChip.FollowPosition, LocalChip.FollowPosition);
        }

        public void RefreshLocalTapCount()
        {
            if (_stats == null)
            {
                return;
            }

            LocalChip?.SetTapCount(_stats.Count);
        }

        public int GetInteractCost(string actionId)
        {
            return Config != null ? Config.GetInteractCost(actionId) : 0;
        }

        public bool CanAffordInteract(string actionId)
        {
            var cost = GetInteractCost(actionId);
            return cost <= 0 || (_stats != null && _stats.Count >= cost);
        }

        public void ApplyInteractCost(string actionId)
        {
            var cost = GetInteractCost(actionId);
            if (_stats == null || cost <= 0)
            {
                return;
            }

            _stats.Add(-cost);
            LocalChip?.SetTapCount(_stats.Count);
        }

        public void SimulateIncomingChat(ulong friendId)
        {
            if (_chatStore == null || !IsPresent(friendId))
            {
                return;
            }

            var text = UnityEngine.Random.Range(0, int.MaxValue).ToString();
            _chatStore.Add(friendId, text, false, friendId);
        }

        public bool IsAvatarFishing(ulong steamId)
        {
            return _fishing != null && _fishing.IsAvatarFishing(steamId);
        }

        /// <summary>测试：直接弹出钓鱼高级鱼 QTE（未钓鱼时先进入）。</summary>
        public void SimulateFishingQte()
        {
            _fishing?.SimulateAdvancedQte();
        }

        public void OpenChat(ulong friendId)
        {
            if (!IsPresent(friendId))
            {
                return;
            }

            StopTargeting();
            _todoUi?.Hide();
            HideSettings();
            _bag?.ExpandFor(friendId);
            _chatUi?.Toggle(friendId);
        }

        public void ClaimInteractionFocus()
        {
            // Soft only — mouse / explicit UI already engaged; never AttachThreadInput.
            GetComponent<TransparentOverlayWindow>()?.FocusForTextInput();
        }

        public void OnChipClicked(FriendAvatarChip chip)
        {
            if (chip == null)
            {
                return;
            }

            ClaimInteractionFocus();
            // Own avatar has no click action; check-in lives on its chrome strip.
            if (chip.IsLocal || chip.SteamId == 0) return;

            OpenChat(chip.SteamId);
        }

        public void HideSettings()
        {
            _settingsUi?.Hide();
        }

        public void HideTodos() => _todoUi?.Hide();

        public void HideInteractMenu()
        {
            _interactUi?.HideMenu();
        }

        public void OnChipHoverEnter(FriendAvatarChip chip)
        {
            if (chip == null)
            {
                return;
            }

            _interactUi?.NotifyChipHoverEnter(chip.SteamId);
        }

        public void OnChipHoverExit(FriendAvatarChip chip)
        {
            if (chip == null)
            {
                return;
            }

            _interactUi?.NotifyChipHoverExit(chip.SteamId);
        }

        public string GetFriendName(ulong friendId)
        {
            return _service != null ? _service.GetName(friendId) : "好友";
        }

        public bool TryGetChip(ulong friendId, out FriendAvatarChip chip)
        {
            return _chips.TryGetValue(friendId, out chip);
        }

        public bool IsPresent(ulong friendId)
        {
            if (friendId == 0)
            {
                return false;
            }

            if (TryGetChip(friendId, out var chip) && chip != null && !chip.IsLocal)
            {
                return true;
            }

            for (var i = 0; i < _bagged.Count; i++)
            {
                if (_bagged[i] != null && _bagged[i].SteamId == friendId)
                {
                    return true;
                }
            }

            return false;
        }

        public void RefreshChatSelection()
        {
            var selected = _targeting
                ? _targetId
                : (_chatUi != null && _chatUi.IsOpen ? _chatUi.OpenFriendId : 0UL);
            foreach (var pair in _chips)
            {
                if (pair.Value != null)
                {
                    pair.Value.SetSelected(pair.Key == selected, _targeting);
                    pair.Value.SetChatExpanded(_chatUi != null && _chatUi.IsOpen && pair.Key == _chatUi.OpenFriendId);
                }
            }

            _bag?.SetSelected(selected);
        }

        void RefreshChatPreviews(ulong friendId, OverlayChatStore.Change change)
        {
            if (_chatStore == null)
            {
                return;
            }

            if (friendId != 0)
            {
                if (_chips.TryGetValue(friendId, out var chip) && chip != null)
                    RefreshChatPreview(friendId, chip);
                else if (IsPresent(friendId))
                    RefreshBag();
                return;
            }

            foreach (var pair in _chips)
            {
                if (pair.Value == null || pair.Value.IsLocal)
                {
                    continue;
                }

                RefreshChatPreview(pair.Key, pair.Value);
            }

            RefreshBag();
        }

        void RefreshChatPreview(ulong id, FriendAvatarChip chip)
        {
            chip.SetChatPreview(_chatStore.GetUnreadPeerMessages(id), _chatStore.GetUnread(id));
        }

        void RefreshBag()
        {
            var hasDesktopFriends = false;
            foreach (var pair in _chips)
            {
                if (pair.Value != null && !pair.Value.IsLocal)
                {
                    hasDesktopFriends = true;
                    break;
                }
            }

            _bag?.Refresh(_bagged, _chatStore, hasDesktopFriends || _bagged.Count > 0);
        }

        void OnTapped()
        {
            _stats.Add(1);
            if (LocalChip != null)
            {
                LocalChip.SetTapCount(_stats.Count);
            }

            BroadcastTap();
        }

        void OnInputDown(int vk)
        {
            if (vk == 0x01 && _raycasterHost != null &&
                _raycasterHost.TryGetPointerPosition(out var position) &&
                !_raycasterHost.IsPointerOverInteractive(position))
            {
                CloseTransientPanels();
            }

            PlayInputIcon(LocalChip, vk);
        }

        void PlayInputIcon(FriendAvatarChip chip, int localVk = 0)
        {
            if (_settings == null || !_settings.ShowInputIcons || chip == null || _inputPop == null)
            {
                return;
            }

            var icon = chip.IsLocal ? OverlayInputIcons.Get(localVk) : OverlayInputIcons.GetRandom();
            if (icon == null)
            {
                return;
            }

            var scale = _settings.Scale;
            var origin = chip.FollowPosition + new Vector2(
                ChipSize * 0.44f * scale,
                (ChipSize * 0.5f + 4f) * scale);
            _inputPop.Play(origin, icon, OverlaySkin.InputIconColor(_settings.SettingsTheme), scale);
        }

        void BroadcastTap()
        {
            if (_settings == null || !_settings.ShowInputIcons || _interact == null || _service == null)
            {
                return;
            }

            var cooldown = Config != null ? Mathf.Max(0.05f, Config.interactCooldown) : 0.1f;
            if (Time.unscaledTime < _nextTapSend)
            {
                return;
            }

            var sent = false;
            VisitPlayingFriends(id =>
            {
                _interact.Send(id, OverlayTapSync.Payload);
                sent = true;
            });
            if (sent)
            {
                _nextTapSend = Time.unscaledTime + cooldown;
            }
        }

        void OnCancel()
        {
            if (_todoUi != null && _todoUi.IsEditingCheckin)
            {
                _todoUi.CancelCheckinEdit();
                return;
            }
            if (_todoUi != null && _todoUi.IsOpen)
            {
                _todoUi.Hide();
                return;
            }
            // Dialog Esc has highest priority even when another app is foreground
            // (GetAsyncKeyState still sees the key; OS may also deliver it to that app unless we stole focus).
            if (_chatUi != null && _chatUi.IsOpen)
            {
                _chatUi.Hide();
                return;
            }

            if (_settingsUi != null && _settingsUi.IsOpen)
            {
                _settingsUi.Hide();
                return;
            }

            StopTargeting();
        }

        bool IsTyping()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<InputField>() != null;
        }

        void OnDoubleControl()
        {
            if (IsTyping())
            {
                return;
            }

            RebuildTargetList();
            if (_targets.Count == 0)
            {
                return;
            }

            _targeting = true;
            _targetId = _targets[0];
            RefreshChatSelection();
        }

        void StepTarget(int delta)
        {
            if (!_targeting || IsTyping())
            {
                return;
            }

            RebuildTargetList();
            if (_targets.Count == 0)
            {
                StopTargeting();
                return;
            }

            _targets.Sort((a, b) =>
            {
                var pa = _chips[a].LayoutPosition;
                var pb = _chips[b].LayoutPosition;
                var horizontal = pa.x.CompareTo(pb.x);
                if (horizontal != 0) return horizontal;
                var vertical = pb.y.CompareTo(pa.y);
                return vertical != 0 ? vertical : a.CompareTo(b);
            });

            var index = _targets.IndexOf(_targetId);
            if (index < 0)
            {
                index = 0;
            }

            index = (index + delta + _targets.Count) % _targets.Count;
            _targetId = _targets[index];
            RefreshChatSelection();
        }

        void OnConfirmTarget()
        {
            if (!_targeting || _targetId == 0 || IsTyping())
            {
                return;
            }

            var id = _targetId;
            // Enter also submits chat; if this friend is already open, do not re-Open (resets compact floor).
            if (_chatUi != null && _chatUi.IsOpen && _chatUi.OpenFriendId == id)
            {
                StopTargeting();
                return;
            }

            StopTargeting();
            HideSettings();
            _bag?.ExpandFor(id);
            _chatUi?.OpenFromKeyboard(id);
        }

        void StopTargeting()
        {
            if (!_targeting)
            {
                return;
            }

            _targeting = false;
            _targetId = 0;
            RefreshChatSelection();
        }

        void RebuildTargetList()
        {
            _targets.Clear();
            foreach (var pair in _chips)
            {
                if (pair.Value != null && !pair.Value.IsLocal)
                {
                    _targets.Add(pair.Key);
                }
            }

            _targets.Sort(CompareTargetPriority);
        }

        int CompareTargetPriority(ulong a, ulong b)
        {
            var ta = _chatStore != null ? LatestTime(a) : 0;
            var tb = _chatStore != null ? LatestTime(b) : 0;
            if (ta != tb)
            {
                return tb.CompareTo(ta);
            }

            return a.CompareTo(b);
        }

        long LatestTime(ulong friendId)
        {
            var latest = _chatStore.GetLatest(friendId);
            return latest != null ? latest.time : 0;
        }

        void Update()
        {
            SyncOverlayBounds();

            if (Time.unscaledTime >= _nextStatsSave)
            {
                _nextStatsSave = Time.unscaledTime + 2f;
                _stats?.SaveIfDirty();
                OverlayCloudFiles.RetryPending();
                RefreshHint();
            }

        }

        void Rebuild()
        {
            var friends = _service.Friends;
            LocalChip = null;
            _bagged.Clear();
            var seenDesktop = new HashSet<ulong>();
            var playingFriends = 0;
            var desktopFriends = 0;
            var layoutDirty = false;

            for (var i = 0; i < friends.Count; i++)
            {
                var friend = friends[i];
                if (friend.IsLocal)
                {
                    seenDesktop.Add(friend.SteamId);
                    var chip = EnsureChip(friend, i);
                    LocalChip = chip;
                    chip.SetTapCount(_stats.Count);
                    if (!_store.TryGetPixel(friend.SteamId, out var localPos))
                    {
                        localPos = OverlayLayoutStore.LocalDefaultPixel(ChipSize);
                    }

                    chip.SetLayoutPosition(Clamp(localPos));
                    _avatarPresence?.RefreshChip(chip);
                    continue;
                }

                playingFriends++;
                var onDesk = _store.Has(friend.SteamId) && desktopFriends < MaxDesktopFriends;
                if (onDesk)
                {
                    desktopFriends++;
                    seenDesktop.Add(friend.SteamId);
                    var wasOnDesk = _chips.ContainsKey(friend.SteamId);
                    var chip = EnsureChip(friend, i);
                    if (_store.TryGetPixel(friend.SteamId, out var pos))
                    {
                        chip.SetLayoutPosition(Clamp(pos));
                    }

                    _avatarPresence?.OnDesktopFriendAdded(friend.SteamId);
                    _avatarPresence?.RefreshChip(chip);
                    if (!wasOnDesk)
                    {
                        _fishing?.OnDesktopFriendAdded(friend.SteamId);
                    }
                }
                else
                {
                    if (_store.Has(friend.SteamId))
                    {
                        _store.Remove(friend.SteamId);
                        layoutDirty = true;
                    }

                    _bagged.Add(friend);
                    _fishing?.NotifyChipOnDesk(friend.SteamId, false);
                }
            }

            var stale = new List<ulong>();
            foreach (var pair in _chips)
            {
                if (!seenDesktop.Contains(pair.Key))
                {
                    stale.Add(pair.Key);
                }
            }

            for (var i = 0; i < stale.Count; i++)
            {
                if (_chips.TryGetValue(stale[i], out var chip) && chip != null)
                {
                    Destroy(chip.gameObject);
                }

                _chips.Remove(stale[i]);
                _fishing?.NotifyChipOnDesk(stale[i], false);
            }

            if (layoutDirty)
            {
                _store.Save();
            }

            if (_targeting)
            {
                RebuildTargetList();
                if (_targets.Count == 0)
                {
                    _targeting = false;
                    _targetId = 0;
                }
                else if (!_targets.Contains(_targetId))
                {
                    _targetId = _targets[0];
                }
            }

            RefreshChatPreviews(0, OverlayChatStore.Change.History);
            RefreshChatSelection();
            _interactUi?.Sync();
            _fishing?.OnPlayingFriendsChanged();
            if (_chatUi != null && _chatUi.IsOpen && !IsPresent(_chatUi.OpenFriendId))
            {
                _chatUi.Hide();
            }

            if (friends.Count == 0)
            {
                _friendHint = SteamManager.Initialized ? "暂无在线好友" : "Steam 未连接";
            }
            else
            {
                _friendHint = playingFriends + " 位好友在玩 · 麻袋 " + _bagged.Count;
            }
            RefreshHint();
        }

        void RefreshHint()
        {
            if (_hint != null)
                _hint.text = _chatStore?.SavePending == true ? "聊天记录暂时无法保存，正在重试" : _friendHint;
        }

        FriendAvatarChip EnsureChip(PlayingFriend friend, int index)
        {
            if (!_chips.TryGetValue(friend.SteamId, out var chip) || chip == null)
            {
                chip = FriendAvatarChip.Create(_layer);
                _chips[friend.SteamId] = chip;
            }

            chip.Bind(_service, this, friend, index);
            return chip;
        }

        public void ResetVisibleToDefault()
        {
            var index = 0;
            foreach (var pair in _chips)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                var pos = pair.Value.IsLocal
                    ? OverlayLayoutStore.LocalDefaultPixel(ChipSize)
                    : OverlayLayoutStore.DefaultPixel(index++, ChipSize);
                pair.Value.SetLayoutPosition(pos);
                _store.SetPixel(pair.Key, pos);
            }

            _store.Save();
        }

        public void ResetScale()
        {
            if (_settings == null)
            {
                return;
            }

            _settings.ResetScale();
            CommitUserSettings();
        }

        public Vector2 Clamp(Vector2 pixel)
        {
            var scale = _settings != null ? _settings.Scale : 1f;
            return Clamp(pixel, Mathf.Max(36f, ChipSize * 0.5f * scale));
        }

        public static Vector2 OverlayPixelSize
        {
            get
            {
                var w = Screen.width;
                var h = Screen.height;
                if (w > 0 && h > 0)
                {
                    return new Vector2(w, h);
                }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                return new Vector2(Display.main.systemWidth, Display.main.systemHeight);
#else
                return Vector2.one;
#endif
            }
        }

        public static Vector2 Clamp(Vector2 pixel, float pad)
        {
            var size = OverlayPixelSize;
            if (size.x <= pad * 2f || size.y <= pad * 2f)
            {
                return pixel;
            }

            pixel.x = Mathf.Clamp(pixel.x, pad, size.x - pad);
            pixel.y = Mathf.Clamp(pixel.y, pad, size.y - pad);
            return pixel;
        }

        void SyncOverlayBounds()
        {
            var size = OverlayPixelSize;
            if (size.x <= 0f || size.y <= 0f || size == _lastOverlaySize)
            {
                return;
            }

            _lastOverlaySize = size;
            ReclampVisibleChips();
        }

        void ReclampVisibleChips()
        {
            foreach (var pair in _chips)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                // Screen changes (including lock/unlock) must not overwrite the user's layout.
                // Always project the saved normalized position into the current screen so a
                // temporary small display cannot permanently collapse avatars onto its edge.
                var desired = pair.Value.LayoutPosition;
                if (_store != null && _store.TryGetPixel(pair.Key, out var saved))
                {
                    desired = saved;
                }

                var pos = Clamp(desired);
                if (pos != pair.Value.LayoutPosition)
                {
                    pair.Value.SetLayoutPosition(pos);
                }
            }
        }

        static RectTransform MakeLayer(Transform canvas, string name)
        {
            var layer = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            layer.SetParent(canvas, false);
            Stretch(layer);
            return layer;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
