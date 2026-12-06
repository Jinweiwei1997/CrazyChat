# 聊天粘贴并发送图片 Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** 聊天输入框 Ctrl+V 粘贴剪贴板图片，与文字一起发送给好友，聊天里显示缩略图并可点开大图。

**Scope Source:** `docs/scope/2026-12-06-chat-paste-image.md`（已批准 2026-12-06）

**Architecture:** 纯逻辑（`CC2|` 编解码、JPEG 压缩、JPEG 尺寸校验、图片文件存取与清理）放进不依赖 Steam 的静态类，用 Editor 检查类经 `-executeMethod` 做自动化 RED/GREEN；`OverlayChatService` 负责收发接线；`OverlayChatStore` 持有 `image` 字段并联动清理文件；`OverlayChatUi` 负责粘贴检测、预览条、缩略图气泡与大图层；预览条/大图层节点写进 `Build()`，用现有 `OverlayUiPrefabBuilder.BuildChat` 重新生成 `ChatPanel.prefab`。

**Tech Stack:** Unity 2022.3 uGUI、Steamworks.NET（`SteamNetworkingMessages`）、Win32 剪贴板 P/Invoke、`Texture2D` JPEG 编解码。

**Verification:** `Unity.exe -batchmode -nographics -quit -projectPath Project -executeMethod CrazyChat.Overlay.EditorChecks.ChatImageChecks.Run -logFile <log>`（输出 `CHAT_IMAGE_CHECKS PASS/FAIL`）；批处理编译无 `error CS`；手动验收见 spec。

> 测试先行的落地方式：项目没有测试程序集（`Assembly-CSharp` 不能被 asmdef 引用），因此纯逻辑检查写在 `Project/Assets/Editor/ChatImageChecks.cs`（Editor 程序集可引用运行时代码），用 `-executeMethod` 跑。UI 与真机联机部分无法自动化，按 spec 验收做手动验证并在交付时注明范围。

---

### Task 1: 纯逻辑骨架 + 检查类（RED）

**Files:**
- Create: `Project/Assets/Scripts/Overlay/OverlayChatImageCodec.cs`
- Create: `Project/Assets/Scripts/Overlay/OverlayChatImageFiles.cs`
- Create: `Project/Assets/Editor/ChatImageChecks.cs`

**Acceptance:** 检查类编译通过、运行得到 FAIL（骨架抛 `NotImplementedException` 被捕获并计为失败，不是编译错误）。

- [x] **Step 1:** `OverlayChatImageCodec` 公开常量与方法签名：`MaxJpegBytes=400*1024`、`MaxPayloadBytes=450*1024`、`MaxSide=1280`、`MaxDecodeSide=2048`；`TryCompress(Texture2D, out byte[])`；`EncodeBody(id, replyTo, replyText, text, jpeg)` / `TryDecodeBody(byte[] body, out id, out replyTo, out replyText, out text, out jpeg)`；`TryReadJpegSize(byte[], out w, out h)`；`SanitizeId(string)`。方法体先 `throw new NotImplementedException()`。
- [x] **Step 2:** `OverlayChatImageFiles`：`Root`（可被检查类改写的静态目录）、`Save(ulong friendId, string id, byte[] jpeg)`、`Load(string fileName)`、`Delete(string fileName)`、`FileSize(string fileName)`；骨架同样抛异常。
- [x] **Step 3:** `ChatImageChecks.Run()`：逐项断言并统计，打印 `CHAT_IMAGE_CHECKS PASS|FAIL n/m`，失败时 `EditorApplication.Exit(1)`。检查项：
  1. 1×1 与 4000×3000 随机噪声纹理压缩 → 长边 ≤ 1280、字节 ≤ 400KB、`TryReadJpegSize` 与实际一致。
  2. 极难压缩（高熵 1280×1280）若降到最低质量仍 > 400KB → `TryCompress` 返回 false（用极限尺寸参数构造）。
  3. `EncodeBody`→`TryDecodeBody` 往返：id/replyTo/replyText/text/jpeg 一致；text 为空也可往返。
  4. `TryDecodeBody` 拒绝：头长度越界、缺少 JPEG 魔数、超过 `MaxPayloadBytes`、尺寸 > 2048。
  5. `SanitizeId("../x\\y:z")` 只含 `[A-Za-z0-9_-]` 且非空；超长被截断。
  6. `OverlayChatImageFiles`：`Save` 文件名固定为 `<friendId>_<safeId>.jpg` 且落在 `Root` 内（路径穿越 id 不逃出）；`Delete` 后 `Load` 为 null。
  7. `OverlayChatStore`：带图 `Add` 允许空文字；条数上限挤掉旧消息时对应图片文件被删；图片总量超限时从最旧图删文件、`imageGone=true`、消息保留。
- [x] **Step 4:** 批处理运行检查类，确认输出 FAIL 且原因是 `NotImplementedException`/缺失行为（不是编译错误）。记录命令与关键输出。

---

### Task 2: 纯逻辑实现（GREEN）

**Files:**
- Modify: `OverlayChatImageCodec.cs`、`OverlayChatImageFiles.cs`
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatStore.cs`

**Acceptance:** Task 1 检查项 1–7 全部通过。

- [x] **Step 1:** `TryCompress`：长边缩放到 ≤1280（`RenderTexture.GetTemporary` + `Graphics.Blit` + `ReadPixels`），带透明的像素叠白底；`EncodeToJPG` 质量从 85 起每次 −10 到 25，首个 ≤400KB 即返回；全部超限返回 false。销毁临时对象。
- [x] **Step 2:** `EncodeBody`/`TryDecodeBody`：布局为 `[int32 LE 头长][UTF8 头 "m\nid\nreplyTo\nreplyText\ntext"][JPEG]`；头里文字经 `SingleLine`。解码校验：总长 ≤ `MaxPayloadBytes`、头长在范围内、JPEG 以 `FF D8` 开头、`TryReadJpegSize` 成功且两边 ≤ 2048。
- [x] **Step 3:** `TryReadJpegSize`：扫描 JPEG 标记，遇 SOF0–SOF15（排除 C4/C8/CC）读高宽；越界返回 false。
- [x] **Step 4:** `SanitizeId`：保留 `[A-Za-z0-9_-]`，其余丢弃，截断 64，空则用固定后备串。
- [x] **Step 5:** `OverlayChatImageFiles`：`Root` 默认 `persistentDataPath/chat_images`；`Save` 创建目录，写 `<friendId>_<safeId>.jpg`；`Load`/`Delete`/`FileSize` 校验文件名不含路径分隔符。
- [x] **Step 6:** `OverlayChatMessage` 增加 `image`、`imageGone`；新增 `SummaryText()`（文字 → `[图片]` → `[图片已清理]` → 空）。`OverlayChatStore.Add` 新增带 `image` 的重载，允许“无文字但有图”；所有 `RemoveAt(0)`/`TryDropOldest` 路径统一经 `Discard(msg)` 删文件；新增 `SetMaxImageBytes(long)` 与 `EnforceImageBudget()`（新增带图消息后调用）。`Save` 行为不变（仍只写文字 JSON，新字段随 JsonUtility 序列化）。
- [x] **Step 7:** 重跑检查类，确认 `CHAT_IMAGE_CHECKS PASS`；再跑文字相关回归检查（文字 `Add`、裁剪、未读）。
- [x] **Step 8: Git checkpoint**（Task 1+2 为同一工作单元）。

---

### Task 3: 剪贴板读取

**Files:**
- Create: `Project/Assets/Scripts/Overlay/OverlayClipboardImage.cs`

**Acceptance:** Windows 玩家端能判断「有文字 / 只有图片」并取出 `Texture2D`；其他平台与编辑器返回无图。

- [x] **Step 1:** `#if UNITY_STANDALONE_WIN && !UNITY_EDITOR` 内实现 P/Invoke：`OpenClipboard`、`CloseClipboard`、`IsClipboardFormatAvailable`、`GetClipboardData`、`RegisterClipboardFormat("PNG")`、`GlobalLock`、`GlobalUnlock`、`GlobalSize`。其余平台直接返回 false。
- [x] **Step 2:** `static bool HasText()`（`CF_UNICODETEXT`）与 `static bool TryGetImage(out Texture2D tex)`：优先 `PNG` 注册格式（`LoadImage`），其次 `CF_DIBV5`/`CF_DIB`（解析 24/32 位 `BITMAPINFOHEADER`，自底向上行序与 Unity 一致，BGR→RGBA，alpha 置 255；宽高 > 8192 或像素 > 32M 拒绝）。`OpenClipboard` 失败直接返回 false；任何情况下 `CloseClipboard` 在 `finally` 中。
- [x] **Step 3:** 在检查类里用合成的 DIB 字节（`ParseDib` 内部入口，`internal`）校验 24/32 位解析、行序与颜色通道；此检查在 Editor 下可跑（解析函数不依赖 Win32）。
- [x] **Step 4:** 批处理编译 + 检查类 PASS；不引入 `AttachThreadInput`、不调用任何前台抢占函数。

---

### Task 4: 收发接线（`OverlayChatService`）

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatService.cs`

**Acceptance:** 能发送带图消息并落盘入库；接收 `CC2|` 校验、落盘、入库；`CC1|` 路径与限制不变。

- [x] **Step 1:** 新增 `public bool SendImage(ulong friendId, string text, string replyTo, string replyText, Texture2D image, out string error)`：压缩失败 `error="图片太大，发送失败"`；组体后字节 > `MaxPayloadBytes` 同样失败；成功则 `OverlayChatImageFiles.Save` → `Store.Add(..., fileName)` → 非测试好友且 Steam 就绪时 `SendP2PBytes("CC2|" + body)`。文字为空、有图时允许发送。
- [x] **Step 2:** `ReceiveP2P`：先按 `message.m_cbSize` 取字节（上限 `CC2` 载荷+前缀，防止越界），按前缀分流；`CC1|` 走原 `MaxPayloadBytes=804` 的逻辑，`CC2|` 走 `TryDecodeBody`，失败 `Debug.LogWarning` 丢弃，成功 `Save` 文件并 `Store.Add(...)`（计入未读）。好友关系校验沿用原逻辑。
- [x] **Step 3:** `SendP2P` 增加字节重载，复用现有 reliable + auto-restart 标志。
- [x] **Step 4:** `FriendOverlayView` 初始化 `Store` 处，把 `Config.maxChatImageMB` 换算成字节传给 `Store.SetMaxImageBytes`；`OverlayConfig` 新增 `maxChatImageMB`（默认 200，`[Min(1)]`）并更新 `OverlayConfig.asset`。
- [x] **Step 5:** 批处理编译通过；检查类 PASS。
- [x] **Step 6: Git checkpoint**（Task 3+4）。

---

### Task 5: 摘要文字化（桌上气泡 / 麻袋 / 回复）

**Files:**
- Modify: `FriendAvatarChip.cs`（未读轮播取文字）、`OverlayBagUi.cs`（麻袋摘要）、`FriendOverlayView.cs`（`GetLatest` 取摘要处）、`OverlayChatUi.cs`（回复发送与回复条取文字）

**Acceptance:** 图片消息在上述位置显示文字内容或 `[图片]`；5 字截断不变；纯文字行为不变。

- [x] **Step 1:** 把上述读取 `msg.text` 的位置改为 `msg.SummaryText()`（仅对图片消息可能为空的位置；`Send` 里 `target.text` → `target.SummaryText()`）。
- [x] **Step 2:** `SetReplyTarget` 的 `string.IsNullOrEmpty(msg.text)` 判断改为 `SummaryText()` 非空，使纯图片消息也能被回复。
- [x] **Step 3:** 批处理编译通过；向检查类追加 `SummaryText` 的 4 种分支断言并 PASS。

---

### Task 6: 聊天 UI（预览条、缩略图气泡、大图层）

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatUi.cs`
- Modify: `Project/Assets/Editor/OverlayUiPrefabBuilder.cs`（为新节点名补样式分支）
- Regenerate: `Project/Assets/Resources/Prefab/UI/ChatPanel.prefab`

**Acceptance:** spec 的粘贴、预览、发送、展示、大图、失败提示、回复条共存行为成立。

- [x] **Step 1（先确认可安全重新生成）:** 不改 `Build()`，直接运行 `-executeMethod OverlayUiPrefabBuilder.BuildChat`，若 `git diff` 显示 `ChatPanel.prefab` 有无关差异，先记录并把差异合入 `Build()` 再继续，避免覆盖手工调整。
- [x] **Step 2:** `Build()` 新增节点：`ImageStrip`（预览条，高约 56px，位于输入框之上；内含 `ImageThumb` 的 `RawImage`、`ImageRemove` 的 × 按钮）与 `ImageViewer`（全屏半透明遮罩 + 居中 `RawImage`，默认隐藏，整块可点击关闭）。`OverlayUiPrefabBuilder.ApplyChatAssets` 对 `ImageViewer` 保持自己的颜色（`continue`），× 图标沿用关闭图标。
- [x] **Step 3:** 字段与接线：`[SerializeField]` 持有 `_imageStrip`、`_imageThumb`、`_imageViewer`、`_viewerImage`；`Bind()` 里挂 × 与遮罩点击；`Create()` 之外不做运行时补节点。
- [x] **Step 4:** 粘贴：`Update()` 中 `HasKeyboardFocus` 且 `Ctrl+V`（含 `Cmd` 不处理）时，`!OverlayClipboardImage.HasText()` 且 `TryGetImage` 成功 → 替换 `_stagedImage`（销毁旧纹理）、更新预览条、`ApplyComposerLayout()`；`Hide()`、切好友、发送成功时销毁暂存并隐藏预览条。
- [x] **Step 5:** 布局：`ComposerChrome` 额外加预览条高度，预览条在输入框之上、回复条之下方向保持 spec 约定（预览条在回复条之上）；`PlaceReplyBar` 的 `y` 随预览条高度上移；简易窗口高度计算沿用 `FixedChromeHeight(..., ComposerChrome)`。
- [x] **Step 6:** `Send()`：存在 `_stagedImage` 时走 `_chat.SendImage`，失败用现有 `_status` 文本显示 `error` 并保持预览条；成功后同文字流程（清输入框、清草稿、取消回复、清预览、保持聚焦）。仅有图无文字也允许发送；无文字无图仍直接返回。
- [x] **Step 7:** 气泡：`ChatRow` 增加 `RawImage Thumb` 与 `Text Gone`；`CreateRow` 创建；`BindRow` 在 `msg.image` 非空时按文件名从 `OverlayChatImageFiles.Load` 取字节、缓存缩略纹理（`Dictionary<string, Texture2D>`，窗口 `Hide()` 时统一销毁），按长边约 180 缩放进气泡；气泡高度计入图高，文字在图下方；文件缺失或 `imageGone` 显示「图片已清理」。点缩略图打开大图层，点气泡其它区域仍是回复。
- [x] **Step 8:** 大图层：打开时 `SetAsLastSibling`，按图片比例限制在可见区域 80% 内；点任意位置或 Esc 关闭，Esc 先关大图层再关聊天。
- [x] **Step 9:** 运行 `BuildChat` 重新生成 prefab，批处理编译通过，`git diff` 只含新增节点相关改动。
- [x] **Step 10: Git checkpoint**（Task 5+6）。

---

### Task 7: 文档与最终验证

**Files:**
- Modify: `docs/game-ui-rules.md`、`.cursor/rules/game-ui-rules.mdc`

**Acceptance:** 现行规则记录图片聊天；spec 全部验收项已逐项验证或明确注明未能自动验证的部分。

- [x] **Step 1:** 在聊天规则段补充：Ctrl+V 粘贴图片预览条、压缩与大小限制、缩略图与大图、`[图片]` 文字化、本机存储与总量上限、仅 Windows 正式版、老版本忽略。
- [x] **Step 2:** 运行完整检查类、批处理编译；对照 spec 验收清单逐项记录：自动验证（检查类）与需要手动/联机验证的项分别列出。
- [x] **Step 3:** 删除临时批处理日志；检查 `git status -sb`，只提交本任务文件，保持任务开始前已有的未提交改动原样。
- [x] **Step 4: Git finalize**（commit、`pull --rebase`、push 并核对远端 SHA）。

---

## 执行记录

- **与计划的细化差异（均不改变需求边界）**
  - 压缩缩放改用 CPU 面积平均（不用 `Graphics.Blit`）：`-nographics` 批处理没有 GPU，CPU 实现让检查与玩家端结果一致。
  - `TryCompress` 增加可选 `maxBytes` 参数，仅用于检查类构造「超预算必然失败」的确定性用例。
  - `OverlayChatStore` 增加 `PersistToDisk` 开关，检查类用它避免改写真实 `overlay_chat.json`。
  - 大图层打开时先 `DeactivateInputField`，这样 Esc 只关大图层，不会触发输入框取消并还原文字。
  - 检查类共 21 项：纯逻辑、Store、DIB 解析、预制体接线、服务层本地发送与 `CC2|` 接收校验。
- **RED/GREEN 证据**
  - RED：骨架阶段先写检查类并确认失败，再逐项实现。
  - GREEN：`CHAT_IMAGE_CHECKS PASS 21/21`。
  - 额外：临时放开编辑器条件，用真实 Windows 剪贴板验证 Win32 读取（只有图片：`hasText=False`、300×200、颜色与上下方向正确；只有文字：`hasText=True`、不取图），验证后已还原。
- **未能自动验证（需手动 / 联机）**：聊天窗内预览条与缩略图的实际观感和布局、点大图、双端真实 P2P 收发、老版本客户端忽略图片消息。