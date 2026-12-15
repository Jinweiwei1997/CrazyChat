# CrazyChat Steam 一键发布

阿里云网页（IP）创建任务 → 本机 Windows agent：Unity 打 Win64 → steamcmd 上传 Steamworks。

- 控制台：`http://106.15.235.20:8787/?token=你的RELEASE_UI_TOKEN`
- 人工指南：[docs/Steamworks上传与版本设置操作指南.md](../../docs/Steamworks上传与版本设置操作指南.md)
- Builds 页：https://partner.steamgames.com/apps/builds/5380420

## 架构

本机打包（不做远端 Unity）。服务器只存任务队列，不存 Steam 密码。

## 1. 服务端（阿里云）

```bash
# 同步到 /opt/crazychat-steam-release 后（Python 3.6 用 stdlib_server，无需 pip）：
cd /opt/crazychat-steam-release/server
# .env 含 AGENT_TOKEN / RELEASE_UI_TOKEN / PORT=8787
pkill -f stdlib_server.py || true
nohup python3 stdlib_server.py > /opt/crazychat-steam-release/server.log 2>&1 &
```

阿里云安全组放行 **TCP 8787**。

## 2. 本机 Agent

1. 安装 Steamworks SDK，记住 `ContentBuilder` 路径。
2. 首次登录（交互，过 Guard）：

```powershell
cd <ContentBuilder>\builder
.\steamcmd.exe +login YOUR_LOGIN +quit
```

3. 复制配置：

```powershell
copy E:\CrazyChat\tools\steam-release\config.example.env E:\CrazyChat\tools\steam-release\agent\config.env
# 填写 SERVER_URL / AGENT_TOKEN / DEPOT_ID / STEAM_USER / CONTENT_BUILDER / STEAMCMD 等
```

`DEPOT_ID` 在 Steamworks → SteamPipe → Depots 查看，不要用错占位值。

4. 启动：

```powershell
E:\CrazyChat\tools\steam-release\agent\Start-Agent.ps1
```

## 3. 发布

浏览器打开 `http://106.15.235.20:8787/?token=...`，填版本号（如 `0.12.9`）点「上传到 Steam」。排队中（`pending`）的任务可在列表点「取消」，agent 不会再领取。agent 默认约每 **1 小时** 轮询一次领取任务（`POLL_SECONDS=3600`）。领取后先 `git fetch` + `git pull --ff-only origin/main`，再 Unity 打包。工作区有未提交改动会先 stash、拉完再 stash pop。若 GitHub 不可达且 `GIT_SYNC_REQUIRED=0`（默认），会跳过同步并用本机当前 HEAD 继续打包。

上传成功后**不会**自动上线（Valve 不支持 SteamCMD 命令行直接把 `default` 分支上线）。在任务列表点「去 Steamworks 上线」打开 Builds 页，把对应 BuildID 选为 `default` 并确认上线即可。

## 故障

- Unity 许可证 / 编辑器占用工程 → agent 日志会失败，先关 Editor 再发。
- steamcmd 要密码 → 本机再跑一次交互 `+login`。
- 页面 403 → URL 带对 `token=`。
