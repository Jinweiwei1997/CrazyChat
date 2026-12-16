using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CrazyChat.Overlay
{
    [Serializable]
    public sealed class OverlayChatMessage
    {
        public string id;
        public string from;
        public string text;
        public long time;
        public bool mine;
        public string replyTo;
        public string replyText;
        public string image;
        public bool imageGone;

        /// <summary>桌上气泡、麻袋、回复引用用的文字：文字 → [图片] → [图片已清理]。</summary>
        public string SummaryText()
        {
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }

            if (!string.IsNullOrEmpty(image))
            {
                return "[图片]";
            }

            return imageGone ? "[图片已清理]" : string.Empty;
        }
    }

    public sealed class OverlayChatStore
    {
        const string FileName = "overlay_chat.json";

        int _maxPerFriend = 200;
        int _maxStored = 12800;
        long _maxImageBytes = 200L * 1024 * 1024;

        readonly Dictionary<ulong, List<OverlayChatMessage>> _threads = new Dictionary<ulong, List<OverlayChatMessage>>();
        readonly Dictionary<ulong, int> _unread = new Dictionary<ulong, int>();

        public enum Change { Received, Sent, Read, History }

        // Friend 0 denotes a full reload after a locked file becomes readable.
        public event Action<ulong, Change> Changed;
        ulong _openFriend;
        readonly HashSet<ulong> _trimmedThreads = new HashSet<ulong>();

        internal void SetOpenFriend(ulong friendId)
        {
            _openFriend = friendId;
            if (friendId != 0) MarkRead(friendId);
        }

        public void SetMaxPerFriend(int max)
        {
            _maxPerFriend = Mathf.Max(1, max);
        }

        public void SetMaxStored(int max)
        {
            _maxStored = Mathf.Max(1, max);
        }

        /// <summary>false 时不读写聊天 JSON（仅供 Editor 检查使用）。</summary>
        public bool PersistToDisk { get; set; } = true;

        public void SetMaxImageBytes(long max)
        {
            _maxImageBytes = Math.Max(1L, max);
        }

        // Keep the previous history's images intact until the replacement JSON is on disk.
        readonly HashSet<string> _discardAfterSave = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<ulong> _readWhileLocked;
        bool _refreshBackup;

        internal bool SavePending => PersistToDisk && OverlayCloudFiles.HasLocalRetry(FileName);

        void Discard(OverlayChatMessage message)
        {
            if (message != null && !string.IsNullOrEmpty(message.image))
            {
                _discardAfterSave.Add(message.image);
            }
        }

        // 图片总量超限时，从最旧的图片开始删文件；消息保留，标记 imageGone。
        void EnforceImageBudget()
        {
            var entries = new List<(ulong friend, OverlayChatMessage message, long size)>();
            var total = 0L;
            foreach (var pair in _threads)
            {
                for (var i = 0; i < pair.Value.Count; i++)
                {
                    var message = pair.Value[i];
                    if (message == null || string.IsNullOrEmpty(message.image))
                    {
                        continue;
                    }

                    var size = OverlayChatImageFiles.FileSize(message.image);
                    // Cloud history may reference a different device's local image.
                    // Absence here does not mean the owner deleted it.
                    if (size <= 0) continue;

                    entries.Add((pair.Key, message, size));
                    total += size;
                }
            }

            if (total <= _maxImageBytes)
            {
                return;
            }

            // OrderBy 稳定：同一秒内保持枚举（插入）顺序。
            var ordered = entries.OrderBy(e => e.message.time).ToList();
            for (var i = 0; i < ordered.Count && total > _maxImageBytes; i++)
            {
                var message = ordered[i].message;
                _trimmedThreads.Add(ordered[i].friend);
                Discard(message);
                message.image = string.Empty;
                message.imageGone = true;
                total -= ordered[i].size;
            }
        }

        public void Load()
        {
            _threads.Clear();
            _unread.Clear();
            _discardAfterSave.Clear();
            _refreshBackup = false;
            if (!PersistToDisk)
            {
                return;
            }

            LoadHistory();
        }

        void LoadHistory()
        {
            var data = OverlayCloudFiles.ReadJson<ChatFile>(FileName, ValidChat);
            if (data == null && OverlayCloudFiles.RetryReadIfLocked(FileName, LoadHistory))
            {
                _readWhileLocked ??= new HashSet<ulong>();
                return;
            }

            // Until the first successful read, the in-memory threads contain only this session's messages.
            var recovering = _readWhileLocked != null;
            var hasNewMessages = _threads.Count != 0;
            var readChanged = false;
            if (data != null)
            {
                foreach (var thread in data.threads)
                {
                    var id = ulong.Parse(thread.id);
                    if (OverlayCloudFiles.ImportLegacy)
                        foreach (var message in thread.messages)
                            OverlayChatImageFiles.ImportLegacy(id, message);
                    if (_threads.TryGetValue(id, out var added)) thread.messages.AddRange(added);
                    _threads[id] = thread.messages;
                    if (_readWhileLocked?.Contains(id) == true)
                        readChanged |= thread.unread > 0;
                    else
                        _unread[id] = Mathf.Max(0, thread.unread) + GetUnread(id);
                }
            }

            _readWhileLocked = null;
            if (TrimStored() || hasNewMessages || readChanged)
            {
                if (hasNewMessages) EnforceImageBudget();
                Save();
            }
            if (recovering) Changed?.Invoke(0, Change.History);
        }

        static bool ValidChat(ChatFile data, string json)
        {
            if (data.threads == null) return false;
            var ids = new HashSet<ulong>();
            foreach (var thread in data.threads)
            {
                if (thread == null || !ulong.TryParse(thread.id, out var id) || id == 0 ||
                    !ids.Add(id) || thread.messages == null) return false;
                foreach (var message in thread.messages)
                {
                    if (message == null) return false;
                    // A shared legacy file can already contain another account's outgoing history.
                    if (message.mine && OverlayCloudFiles.AccountId != 0 &&
                        ulong.TryParse(message.from, out var sender) && sender != 0 &&
                        sender != OverlayCloudFiles.AccountId) return false;
                }
            }
            return true;
        }

        public void Save()
        {
            if (!PersistToDisk)
            {
                OnHistorySaved();
                return;
            }

            if (_readWhileLocked != null) return;
            var data = new ChatFile { threads = new List<ThreadFile>() };
            foreach (var pair in _threads)
            {
                data.threads.Add(new ThreadFile
                {
                    id = pair.Key.ToString(),
                    unread = GetUnread(pair.Key),
                    messages = pair.Value
                });
            }

            OverlayCloudFiles.WriteText(FileName, JsonUtility.ToJson(data), saved: OnHistorySaved,
                refreshBackup: _refreshBackup);
        }

        void OnHistorySaved()
        {
            // 有新消息覆盖待重试的存档时，仍要保留清空操作的备份要求，直到写入成功。
            _refreshBackup = false;
            if (_discardAfterSave.Count == 0) return;
            foreach (var messages in _threads.Values)
                foreach (var message in messages)
                    _discardAfterSave.Remove(message.image);
            foreach (var name in _discardAfterSave) OverlayChatImageFiles.Delete(name);
            _discardAfterSave.Clear();
        }

        public OverlayChatMessage GetLatest(ulong friendId)
        {
            if (!_threads.TryGetValue(friendId, out var list) || list.Count == 0)
            {
                return null;
            }

            return list[list.Count - 1];
        }

        public OverlayChatMessage GetLatestPeer(ulong friendId)
        {
            if (!_threads.TryGetValue(friendId, out var list))
            {
                return null;
            }

            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].mine)
                {
                    return list[i];
                }
            }

            return null;
        }

        public IReadOnlyList<OverlayChatMessage> GetMessages(ulong friendId)
        {
            return _threads.TryGetValue(friendId, out var list) ? list : (IReadOnlyList<OverlayChatMessage>)Array.Empty<OverlayChatMessage>();
        }

        public int GetUnread(ulong friendId)
        {
            return _unread.TryGetValue(friendId, out var n) ? n : 0;
        }

        public IReadOnlyList<OverlayChatMessage> GetUnreadPeerMessages(ulong friendId)
        {
            var unread = GetUnread(friendId);
            if (unread <= 0 || !_threads.TryGetValue(friendId, out var messages) || messages.Count == 0)
            {
                return Array.Empty<OverlayChatMessage>();
            }

            var first = messages.Count;
            var remaining = unread;
            for (var i = messages.Count - 1; i >= 0; i--)
            {
                var message = messages[i];
                if (message == null || message.mine)
                {
                    continue;
                }

                first = i;
                if (--remaining <= 0)
                {
                    break;
                }
            }

            var result = new List<OverlayChatMessage>();
            for (var i = first; i < messages.Count; i++)
            {
                var message = messages[i];
                if (message != null && !message.mine)
                {
                    result.Add(message);
                }
            }

            return result;
        }

        public void Add(ulong friendId, string text, bool mine, ulong fromId)
        {
            Add(friendId, text, mine, fromId, null, null, null);
        }

        public void Add(ulong friendId, string text, bool mine, ulong fromId, string id, string replyTo, string replyText)
        {
            Add(friendId, text, mine, fromId, id, replyTo, replyText, null);
        }

        public void Add(ulong friendId, string text, bool mine, ulong fromId, string id, string replyTo,
            string replyText, string image)
        {
            text = (text ?? string.Empty).Trim();
            image = image ?? string.Empty;
            if (text.Length == 0 && image.Length == 0)
            {
                return;
            }

            if (!_threads.TryGetValue(friendId, out var list))
            {
                list = new List<OverlayChatMessage>();
                _threads[friendId] = list;
            }

            if (string.IsNullOrEmpty(id))
            {
                id = "l" + DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString("x") + list.Count.ToString("x");
            }

            list.Add(new OverlayChatMessage
            {
                id = id,
                from = fromId.ToString(),
                text = text,
                time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                mine = mine,
                replyTo = replyTo ?? string.Empty,
                replyText = replyText ?? string.Empty,
                image = image
            });

            while (list.Count > _maxPerFriend)
            {
                Discard(list[0]);
                list.RemoveAt(0);
            }

            if (!mine && friendId != _openFriend)
            {
                _unread[friendId] = GetUnread(friendId) + 1;
            }

            _trimmedThreads.Clear();
            TrimStored();
            ClampUnread(friendId);
            if (image.Length > 0)
            {
                EnforceImageBudget();
            }

            Save();
            Changed?.Invoke(friendId, mine ? Change.Sent : Change.Received);
            foreach (var trimmed in _trimmedThreads)
                if (trimmed != friendId) Changed?.Invoke(trimmed, Change.History);
        }

        public void MarkRead(ulong friendId)
        {
            _readWhileLocked?.Add(friendId);
            if (GetUnread(friendId) == 0)
            {
                return;
            }

            _unread[friendId] = 0;
            Save();
            Changed?.Invoke(friendId, Change.Read);
        }

        internal bool CanClearHistory(ulong friendId)
        {
            // 存档锁定时内存里只有本次会话的新消息，等原记录合并后再允许清空。
            return friendId != 0 && _readWhileLocked == null && GetLatest(friendId) != null &&
                   (OverlayCloudFiles.AccountId == 0 || OverlayCloudFiles.IsCurrentAccount);
        }

        public bool ClearHistory(ulong friendId)
        {
            if (!CanClearHistory(friendId)) return false;

            foreach (var message in _threads[friendId]) Discard(message);
            _threads.Remove(friendId);
            _unread.Remove(friendId);
            _refreshBackup = true;
            Save();
            Changed?.Invoke(friendId, Change.History);
            return true;
        }

        bool TrimStored()
        {
            var changed = false;
            var perFriend = Mathf.Max(1, _maxPerFriend);
            var names = new List<ulong>(_threads.Keys);
            for (var i = 0; i < names.Count; i++)
            {
                if (!_threads.TryGetValue(names[i], out var list))
                {
                    continue;
                }

                while (list.Count > perFriend)
                {
                    _trimmedThreads.Add(names[i]);
                    Discard(list[0]);
                    list.RemoveAt(0);
                    changed = true;
                }
            }

            var cap = Mathf.Max(1, _maxStored);
            while (CountMessages() > cap)
            {
                if (!TryDropOldest())
                {
                    break;
                }

                changed = true;
            }

            if (!changed)
            {
                return false;
            }

            names = new List<ulong>(_threads.Keys);
            for (var i = 0; i < names.Count; i++)
            {
                ClampUnread(names[i]);
            }

            return true;
        }

        int CountMessages()
        {
            var count = 0;
            foreach (var pair in _threads)
            {
                count += pair.Value.Count;
            }

            return count;
        }

        bool TryDropOldest()
        {
            ulong oldestId = 0;
            var oldestTime = long.MaxValue;
            var found = false;
            foreach (var pair in _threads)
            {
                if (pair.Value.Count == 0)
                {
                    continue;
                }

                var time = pair.Value[0] != null ? pair.Value[0].time : 0;
                if (!found || time < oldestTime)
                {
                    found = true;
                    oldestTime = time;
                    oldestId = pair.Key;
                }
            }

            if (!found || !_threads.TryGetValue(oldestId, out var list) || list.Count == 0)
            {
                return false;
            }

            _trimmedThreads.Add(oldestId);
            Discard(list[0]);
            list.RemoveAt(0);
            if (list.Count == 0)
            {
                _threads.Remove(oldestId);
                _unread.Remove(oldestId);
            }

            return true;
        }

        void ClampUnread(ulong friendId)
        {
            if (!_unread.TryGetValue(friendId, out var unread) || unread <= 0)
            {
                return;
            }

            var peers = 0;
            if (_threads.TryGetValue(friendId, out var list))
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && !list[i].mine)
                    {
                        peers++;
                    }
                }
            }

            _unread[friendId] = Mathf.Min(unread, peers);
        }

        [Serializable]
        class ChatFile
        {
            public List<ThreadFile> threads;
        }

        [Serializable]
        class ThreadFile
        {
            public string id;
            public int unread;
            public List<OverlayChatMessage> messages;
        }
    }
}
