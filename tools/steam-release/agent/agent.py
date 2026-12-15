"""Windows agent: poll Aliyun jobs → Unity build → steamcmd upload."""

from __future__ import annotations

import os
import re
import subprocess
import sys
import time
from pathlib import Path
from typing import Optional, Tuple

import requests
from dotenv import load_dotenv

ROOT = Path(__file__).resolve().parent
PKG = ROOT.parent
load_dotenv(ROOT / "config.env")
load_dotenv(PKG / "config.env")

SERVER_URL = os.getenv("SERVER_URL", "http://106.15.235.20:8787").rstrip("/")
AGENT_TOKEN = os.getenv("AGENT_TOKEN", "").strip()
UNITY_EXE = os.getenv("UNITY_EXE", r"E:\unity\2022.3.62f3c1\Editor\Unity.exe")
PROJECT_PATH = os.getenv("PROJECT_PATH", r"E:\CrazyChat\Project")
REPO_ROOT = Path(os.getenv("REPO_ROOT", str(Path(PROJECT_PATH).resolve().parent)))
GIT_REMOTE = os.getenv("GIT_REMOTE", "origin")
GIT_BRANCH = os.getenv("GIT_BRANCH", "main")
EXPORT_ROOT = Path(os.getenv("EXPORT_ROOT", r"E:\CrazyChat\Export"))
CONTENT_BUILDER = Path(os.getenv("CONTENT_BUILDER", r"E:\Steamworks\sdk\tools\ContentBuilder"))
STEAMCMD = os.getenv("STEAMCMD", str(CONTENT_BUILDER / "builder" / "steamcmd.exe"))
STEAM_USER = os.getenv("STEAM_USER", "").strip()
APP_ID = os.getenv("APP_ID", "5380420").strip()
DEPOT_ID = os.getenv("DEPOT_ID", "").strip()
POLL_SECONDS = float(os.getenv("POLL_SECONDS", "3600"))
SKIP_BUILD_IF_EXE_EXISTS = os.getenv("SKIP_BUILD_IF_EXE_EXISTS", "0").strip() in ("1", "true", "True")
# When GitHub is unreachable, keep packaging local HEAD instead of failing the whole job.
GIT_SYNC_REQUIRED = os.getenv("GIT_SYNC_REQUIRED", "0").strip() in ("1", "true", "True")
GIT_HTTP_TIMEOUT_SECONDS = int(os.getenv("GIT_HTTP_TIMEOUT_SECONDS", "25"))
VDF_TEMPLATE = PKG / "scripts" / "app_build_5380420.vdf.template"


def headers() -> dict[str, str]:
    return {"Authorization": f"Bearer {AGENT_TOKEN}", "Content-Type": "application/json"}


def api(method: str, path: str, **kwargs):
    url = SERVER_URL + path
    r = requests.request(method, url, headers=headers(), timeout=60, **kwargs)
    r.raise_for_status()
    return r.json()


def progress(job_id: str, status: str, text: str) -> None:
    api(
        "POST",
        f"/api/agent/jobs/{job_id}/progress",
        json={"status": status, "log_append": text if text.endswith("\n") else text + "\n"},
    )


def complete(job_id: str, ok: bool, build_id: Optional[str] = None, error: Optional[str] = None, log: str = "") -> None:
    api(
        "POST",
        f"/api/agent/jobs/{job_id}/complete",
        json={"ok": ok, "build_id": build_id, "error": error, "log_append": log},
    )


def run_cmd(
    args: list,
    cwd: Optional[Path] = None,
    log_path: Optional[Path] = None,
    timeout: Optional[float] = None,
) -> Tuple[int, str]:
    print(">", " ".join(args), flush=True)
    try:
        proc = subprocess.run(
            args,
            cwd=str(cwd) if cwd else None,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
        )
    except subprocess.TimeoutExpired as e:
        out = ((e.stdout or "") + (e.stderr or "")).strip()
        msg = f"command timed out after {timeout}s"
        if out:
            msg += ":\n" + out
        return 124, msg
    out = (proc.stdout or "") + (proc.stderr or "")
    if log_path:
        log_path.write_text(out, encoding="utf-8", errors="replace")
    return proc.returncode, out


def render_vdf(content_root: Path, build_output: Path, desc: str, set_live: str) -> Path:
    if not VDF_TEMPLATE.is_file():
        raise FileNotFoundError(f"missing VDF template: {VDF_TEMPLATE}")
    if not DEPOT_ID:
        raise RuntimeError("DEPOT_ID not set in agent config.env")

    tpl = VDF_TEMPLATE.read_text(encoding="utf-8")
    # ContentRoot wants trailing slash; VDF backslashes escaped as \\
    root = str(content_root.resolve()).replace("/", "\\")
    if not root.endswith("\\"):
        root += "\\"
    out = str(build_output.resolve()).replace("/", "\\")
    if not out.endswith("\\"):
        out += "\\"

    text = (
        tpl.replace("{{APP_ID}}", APP_ID)
        .replace("{{DESC}}", desc.replace('"', "'"))
        .replace("{{CONTENT_ROOT}}", root)
        .replace("{{BUILD_OUTPUT}}", out)
        .replace("{{SET_LIVE}}", set_live)
        .replace("{{DEPOT_ID}}", DEPOT_ID)
    )
    # Empty SetLive → remove the line so Steam doesn't set a blank branch
    if not set_live.strip():
        text = re.sub(r'\s*"SetLive"\s+"[^"]*"\s*\n', "\n", text)

    scripts = CONTENT_BUILDER / "scripts"
    scripts.mkdir(parents=True, exist_ok=True)
    path = scripts / "app_build_5380420_auto.vdf"
    path.write_text(text, encoding="utf-8")
    return path


def parse_build_id(log: str) -> Optional[str]:
    patterns = [
        r"BuildID\s*[:=]\s*(\d+)",
        r"\bBuildID\s+(\d+)",
        r"build\s+id\s*[:=]\s*(\d+)",
        r"\bbuild\s+id\s+(\d+)",
        r'"BuildID"\s+"(\d+)"',
        r"Build\s+(\d+)\s+successfully",
    ]
    for p in patterns:
        m = re.search(p, log, re.IGNORECASE)
        if m:
            return m.group(1)
    return None


def git_sync(job_id: str) -> None:
    """Fetch + fast-forward to origin/main before Unity build.

    If GitHub is unreachable and GIT_SYNC_REQUIRED=0 (default), continue with local HEAD.
    """
    progress(job_id, "updating", f"git fetch {GIT_REMOTE} && ff-only {GIT_BRANCH} in {REPO_ROOT}\n")
    if not (REPO_ROOT / ".git").exists():
        raise RuntimeError(f"not a git repo: {REPO_ROOT}")

    code, out = run_cmd(["git", "status", "--porcelain"], cwd=REPO_ROOT)
    dirty = bool((out or "").strip())
    stash_name = f"steam-agent-{job_id[:8]}"
    if dirty:
        progress(job_id, "updating", "working tree dirty; stashing before pull\n")
        c2, o2 = run_cmd(["git", "stash", "push", "-u", "-m", stash_name], cwd=REPO_ROOT)
        if c2 != 0:
            raise RuntimeError(f"git stash failed:\n{o2[-2000:]}")

    try:
        git_http = [
            "git",
            "-c",
            f"http.lowSpeedLimit=1000",
            "-c",
            f"http.lowSpeedTime={max(5, GIT_HTTP_TIMEOUT_SECONDS)}",
        ]
        timeout = float(GIT_HTTP_TIMEOUT_SECONDS + 10)
        c3, o3 = run_cmd(git_http + ["fetch", GIT_REMOTE], cwd=REPO_ROOT, timeout=timeout)
        if c3 != 0:
            raise RuntimeError(f"git fetch failed:\n{o3[-2000:]}")
        c4, o4 = run_cmd(
            git_http + ["pull", "--ff-only", GIT_REMOTE, GIT_BRANCH],
            cwd=REPO_ROOT,
            timeout=timeout,
        )
        if c4 != 0:
            raise RuntimeError(f"git pull --ff-only failed:\n{o4[-2000:]}")
        c5, rev = run_cmd(["git", "rev-parse", "--short", "HEAD"], cwd=REPO_ROOT)
        head = (rev or "").strip() or "?"
        progress(job_id, "updating", f"git OK HEAD={head}\n")
    except Exception as e:
        c5, rev = run_cmd(["git", "rev-parse", "--short", "HEAD"], cwd=REPO_ROOT)
        head = (rev or "").strip() or "?"
        warn = f"git sync skipped, using local HEAD={head}: {e}\n"
        progress(job_id, "updating", warn)
        if GIT_SYNC_REQUIRED:
            raise RuntimeError(warn.strip())
    finally:
        if dirty:
            run_cmd(["git", "stash", "pop"], cwd=REPO_ROOT)


def unity_build(version: str, job_id: str) -> Path:
    out_dir = EXPORT_ROOT / version
    exe = out_dir / "CrazyChat.exe"
    out_dir.mkdir(parents=True, exist_ok=True)
    log_file = out_dir / "build.log"

    if SKIP_BUILD_IF_EXE_EXISTS and exe.is_file():
        progress(job_id, "building", f"skip Unity build, existing {exe}\n")
        return out_dir

    progress(job_id, "building", f"Unity build → {exe}\n")
    code, out = run_cmd(
        [
            UNITY_EXE,
            "-batchmode",
            "-nographics",
            "-quit",
            "-projectPath",
            PROJECT_PATH,
            "-buildWindows64Player",
            str(exe),
            "-logFile",
            str(log_file),
        ]
    )
    # Unity sometimes returns before writing fully; also parent may detach — check exe
    if not exe.is_file():
        # Wait briefly for late write
        for _ in range(30):
            if exe.is_file():
                break
            time.sleep(2)
    if not exe.is_file():
        tail = ""
        if log_file.is_file():
            tail = log_file.read_text(encoding="utf-8", errors="replace")[-4000:]
        raise RuntimeError(f"Unity build failed (exit={code}). Log tail:\n{tail or out[-2000:]}")

    progress(job_id, "building", f"Unity OK: {exe}\n")
    return out_dir


def steam_upload(content_root: Path, version: str, branch: str, desc: str, job_id: str) -> str:
    if not Path(STEAMCMD).is_file():
        raise FileNotFoundError(f"steamcmd not found: {STEAMCMD}")
    if not STEAM_USER:
        raise RuntimeError("STEAM_USER not set")

    build_output = CONTENT_BUILDER / "output"
    build_output.mkdir(parents=True, exist_ok=True)
    desc_text = desc or f"CrazyChat {version}"
    # Upload only — live branch is a separate set_live job (SteamPipe Builds dropdown).
    vdf = render_vdf(content_root, build_output, desc_text, "")
    progress(job_id, "uploading", f"steamcmd run_app_build {vdf.name} (no SetLive)\n")

    # Cached login: +login USER with no password (after first interactive login)
    code, out = run_cmd(
        [
            STEAMCMD,
            "+login",
            STEAM_USER,
            "+run_app_build",
            str(vdf),
            "+quit",
        ],
        cwd=Path(STEAMCMD).parent,
    )
    progress(job_id, "uploading", out[-6000:] + "\n")
    if code != 0:
        raise RuntimeError(f"steamcmd exit {code}")

    build_id = parse_build_id(out)
    if not build_id:
        # Sometimes build id only in output folder logs
        for p in sorted(build_output.glob("**/*"), key=lambda x: x.stat().st_mtime, reverse=True)[:20]:
            if p.is_file() and p.suffix.lower() in (".log", ".txt"):
                try:
                    build_id = parse_build_id(p.read_text(encoding="utf-8", errors="replace"))
                except OSError:
                    continue
                if build_id:
                    break
    if not build_id:
        raise RuntimeError("upload finished but BuildID not found in steamcmd output")
    return build_id


def steam_set_live(build_id: str, branch: str, job_id: str) -> None:
    if not Path(STEAMCMD).is_file():
        raise FileNotFoundError(f"steamcmd not found: {STEAMCMD}")
    if not STEAM_USER:
        raise RuntimeError("STEAM_USER not set")
    if not build_id:
        raise RuntimeError("target_build_id missing")
    if branch != "default":
        raise RuntimeError("branch must be default")

    progress(
        job_id,
        "setting_live",
        f"steamcmd set_live_branch {APP_ID} {build_id} {branch}\n",
    )
    code, out = run_cmd(
        [
            STEAMCMD,
            "+login",
            STEAM_USER,
            "+set_live_branch",
            APP_ID,
            build_id,
            branch,
            "+quit",
        ],
        cwd=Path(STEAMCMD).parent,
    )
    progress(job_id, "setting_live", out[-6000:] + "\n")
    if code != 0:
        raise RuntimeError(f"set_live_branch exit {code}")
    lowered = out.lower()
    if "error" in lowered and "ok" not in lowered:
        raise RuntimeError("set_live_branch reported error:\n" + out[-2000:])


def handle_job(job: dict) -> None:
    job_id = job["id"]
    kind = job.get("kind") or "upload"
    version = job["version"]
    branch = job.get("branch") or ""
    desc = job.get("desc") or ""
    try:
        if kind == "set_live":
            build_id = str(job.get("target_build_id") or "")
            progress(job_id, "setting_live", f"claimed set_live BuildID={build_id} branch={branch}\n")
            steam_set_live(build_id, branch, job_id)
            complete(
                job_id,
                True,
                build_id=build_id,
                log=f"live {branch} -> BuildID={build_id}\n",
            )
            print(f"LIVE {branch} BuildID={build_id}", flush=True)
            return

        progress(job_id, "updating", f"claimed job {job_id} version={version}\n")
        git_sync(job_id)
        content = unity_build(version, job_id)
        build_id = steam_upload(content, version, branch, desc, job_id)
        complete(job_id, True, build_id=build_id, log=f"uploaded BuildID={build_id} (not live)\n")
        print(f"OK {version} BuildID={build_id}", flush=True)
    except Exception as e:
        msg = str(e)
        print("FAIL", msg, flush=True)
        try:
            complete(job_id, False, error=msg[:1000], log=msg[-4000:] + "\n")
        except Exception as ce:
            print("complete failed", ce, flush=True)


def main() -> int:
    if not AGENT_TOKEN:
        print("AGENT_TOKEN missing in config.env", file=sys.stderr)
        return 2
    print(f"agent polling {SERVER_URL} every {POLL_SECONDS}s", flush=True)
    while True:
        try:
            data = api("POST", "/api/agent/poll")
            job = data.get("job")
            if job:
                handle_job(job)
            else:
                time.sleep(POLL_SECONDS)
        except requests.RequestException as e:
            print("poll error", e, flush=True)
            time.sleep(max(POLL_SECONDS, 10))
        except KeyboardInterrupt:
            print("bye", flush=True)
            return 0


if __name__ == "__main__":
    raise SystemExit(main())
