> 由 scope skill 于 2026-12-02 生成
> 状态：已批准 2026-12-02

# 发送爱心投掷互动

## 目标

长按互动菜单新增「发送爱心」：粉色爱心从投掷者头顶沿抛物线飞向屏幕随机落点；命中后留下粉色爱心印记，并播放向外发散的粉色涟漪。

## 决策基线

### 需求边界

- **菜单**：中文名「发送爱心」；稳定 id `heart`（Action / JSON / 资源目录 / 通道 2 消息一致）。
- **轨迹**：参照雪球——从投掷者头像**头顶**出发，抛物线飞到**屏幕内随机落点**（非对方头像中心）；落点在起飞时确定，留边距以免印记出屏。
- **飞行体**：粉色爱心主体（`flight`）。
- **命中**：粉色爱心印记（`impact`）+ **向外发散的粉色涟漪**；不要碎屑飞溅。
- **扣费**：本次**不接**点击数消耗；后续特效统一扣费另开需求。
- **范围**：仅桌上头像互动；对方须开着本游戏且发送者头像在对方桌上才播放。单击重放 / 长按选择 / 记忆上次选择沿用现有逻辑。
- **明确不做**：扣费；麻袋播放；改通道；改番茄/雪球/烟花既有行为。

### 技术决策

- **流程**：遵循 `Project/Assets/Scripts/Overlay/Interact/投掷互动扩展指南.md`。
- **美术**：新增 `Editor/InteractArt/heart.json`（`kind: throw`，粉色 palette）；`render.cjs` **新增 `heart` 形状**（现无 heart）；`bake.cjs heart` 生成 `Resources/Overlay/Interact/heart/`（至少 `flight`、`impact`；涟漪可用 `glow`/`flash` 烘焙环，或 Fx 内用现有圆形/柔光图做同心圈放大淡出，二选一由实现选定，须呈现「发散涟漪」）。
- **代码**：`HeartInteractAction` → `OverlayInteractCatalog` 登记 → `OverlayInteractFx.Heart.cs`（或等价分部类）实现 `PlayHeart`；动画挂入现有 `Update` / `OnDestroy` 清理。
- **播放签名**：与雪球类似，以投掷者中心推导头顶起点；`Play` 可忽略或不用 `to` 作为落点（落点随机）。
- **联网**：通道 2 只传 `heart`；两端各自算随机落点与涟漪。

## 设计视图

### 功能设计

用户长按互动选「发送爱心」或单击重放上次选择为爱心时，本地播放粉心抛物线 + 命中印记与涟漪，并同步给对方；对方桌上有发送者时同款播放。无扣费提示。

### 技术设计

#### 整体方案

配方生成粉心贴图 → Action/Catalog 接入 → Fx 参照雪球飞行与命中换图，命中时叠加 1–若干圈向外扩大并淡出的粉色涟漪；生命周期与多发重叠清理对齐雪球/番茄模式。

#### 实现流程

写 JSON → bake/check → Action + Catalog → Fx 飞行/命中/涟漪/Update/清理 → 编辑器与双端冒烟（按指南表）。

### 预估改动面

- `Editor/InteractArt/heart.json`、`render.cjs`（heart 形状）、bake 产物与 `.meta`
- `HeartInteractAction.cs`、`OverlayInteractCatalog.cs`、`OverlayInteractFx*.cs`
- 可选：指南表增一行参考「爱心」
- wiki：不更新

## 验收

- 菜单出现「发送爱心」，id=`heart` → 操作观察 / Catalog diff
- 飞行：粉心从投掷者头顶抛物线到屏幕随机点 → 操作观察
- 命中：粉心印记 + 向外发散粉色涟漪，无碎屑 → 操作观察
- 单击重放、长按选择、通道 2 对端桌上可见；麻袋不播 → 操作观察
- 不扣点击数 → 对照发送路径
- bake `--check` / 相关编译通过 → 命令输出
