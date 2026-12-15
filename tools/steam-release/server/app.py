"""CrazyChat Steam one-click release control plane (Aliyun IP)."""

from __future__ import annotations

import os
import sqlite3
import time
import uuid
from contextlib import contextmanager
from pathlib import Path
from typing import Any, Optional

from dotenv import load_dotenv
from fastapi import Depends, FastAPI, Header, HTTPException, Query
from fastapi.responses import FileResponse, HTMLResponse
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel, Field

from cancel_job import cancel_pending_job

ROOT = Path(__file__).resolve().parent
load_dotenv(ROOT / ".env")

AGENT_TOKEN = os.getenv("AGENT_TOKEN", "").strip()
RELEASE_UI_TOKEN = os.getenv("RELEASE_UI_TOKEN", "").strip()
DB_PATH = Path(os.getenv("DB_PATH", str(ROOT / "data" / "jobs.sqlite3")))
BUILDS_URL = "https://partner.steamgames.com/apps/builds/5380420"

app = FastAPI(title="CrazyChat Steam Release", version="0.1.0")
STATIC = ROOT / "static"
if STATIC.is_dir():
    app.mount("/static", StaticFiles(directory=str(STATIC)), name="static")


def _require_agent(authorization: Optional[str] = Header(None)) -> None:
    if not AGENT_TOKEN:
        raise HTTPException(500, "server AGENT_TOKEN not configured")
    if not authorization or not authorization.startswith("Bearer "):
        raise HTTPException(401, "missing agent bearer token")
    if authorization[7:].strip() != AGENT_TOKEN:
        raise HTTPException(403, "bad agent token")


def _require_ui(token: Optional[str] = Query(None), x_release_token: Optional[str] = Header(None)) -> None:
    if not RELEASE_UI_TOKEN:
        return
    got = (x_release_token or token or "").strip()
    if got != RELEASE_UI_TOKEN:
        raise HTTPException(403, "bad or missing RELEASE_UI_TOKEN")


@contextmanager
def db() -> Any:
    DB_PATH.parent.mkdir(parents=True, exist_ok=True)
    conn = sqlite3.connect(str(DB_PATH), timeout=30)
    conn.row_factory = sqlite3.Row
    try:
        yield conn
        conn.commit()
    finally:
        conn.close()


def init_db() -> None:
    with db() as conn:
        conn.execute(
            """
            CREATE TABLE IF NOT EXISTS jobs (
              id TEXT PRIMARY KEY,
              version TEXT NOT NULL,
              branch TEXT NOT NULL,
              desc TEXT NOT NULL DEFAULT '',
              status TEXT NOT NULL,
              build_id TEXT,
              log TEXT NOT NULL DEFAULT '',
              error TEXT,
              created_at REAL NOT NULL,
              updated_at REAL NOT NULL,
              claimed_at REAL,
              finished_at REAL
            )
            """
        )


@app.on_event("startup")
def on_startup() -> None:
    init_db()


class CreateJobBody(BaseModel):
    version: str = Field(..., min_length=1, max_length=64)
    branch: str = Field(default="default", min_length=1, max_length=64)
    desc: str = Field(default="", max_length=256)


class ProgressBody(BaseModel):
    status: Optional[str] = None
    log_append: str = ""


class CompleteBody(BaseModel):
    ok: bool
    build_id: Optional[str] = None
    error: Optional[str] = None
    log_append: str = ""


def row_to_job(r: sqlite3.Row) -> dict[str, Any]:
    return {
        "id": r["id"],
        "version": r["version"],
        "branch": r["branch"],
        "desc": r["desc"],
        "status": r["status"],
        "build_id": r["build_id"],
        "log": r["log"],
        "error": r["error"],
        "created_at": r["created_at"],
        "updated_at": r["updated_at"],
        "claimed_at": r["claimed_at"],
        "finished_at": r["finished_at"],
        "builds_url": BUILDS_URL,
    }


@app.get("/", response_class=HTMLResponse)
def index(_: None = Depends(_require_ui)) -> FileResponse:
    page = STATIC / "index.html"
    if not page.is_file():
        raise HTTPException(500, "missing static/index.html")
    return FileResponse(page)


@app.get("/api/health")
def health() -> dict[str, Any]:
    return {"ok": True, "ts": time.time()}


@app.post("/api/jobs")
def create_job(body: CreateJobBody, _: None = Depends(_require_ui)) -> dict[str, Any]:
    version = body.version.strip().lstrip("v")
    branch = body.branch.strip() or "default"
    if not version:
        raise HTTPException(400, "version required")
    job_id = uuid.uuid4().hex
    now = time.time()
    with db() as conn:
        conn.execute(
            """
            INSERT INTO jobs (id, version, branch, desc, status, created_at, updated_at)
            VALUES (?, ?, ?, ?, 'pending', ?, ?)
            """,
            (job_id, version, branch, body.desc.strip(), now, now),
        )
        row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
    return row_to_job(row)


@app.get("/api/jobs")
def list_jobs(limit: int = 50, _: None = Depends(_require_ui)) -> dict[str, Any]:
    limit = max(1, min(limit, 200))
    with db() as conn:
        rows = conn.execute(
            "SELECT * FROM jobs ORDER BY created_at DESC LIMIT ?", (limit,)
        ).fetchall()
    return {"jobs": [row_to_job(r) for r in rows]}


@app.get("/api/jobs/{job_id}")
def get_job(job_id: str, _: None = Depends(_require_ui)) -> dict[str, Any]:
    with db() as conn:
        row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
    if not row:
        raise HTTPException(404, "job not found")
    return row_to_job(row)


@app.post("/api/jobs/{job_id}/cancel")
def cancel_job(job_id: str, _: None = Depends(_require_ui)) -> dict[str, Any]:
    now = time.time()
    with db() as conn:
        code, detail = cancel_pending_job(conn, job_id, now)
        if code == "not_found":
            raise HTTPException(404, detail)
        if code == "not_pending":
            raise HTTPException(409, detail)
        row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
    return row_to_job(row)


@app.post("/api/agent/poll")
def agent_poll(_: None = Depends(_require_agent)) -> dict[str, Any]:
    now = time.time()
    with db() as conn:
        row = conn.execute(
            "SELECT * FROM jobs WHERE status = 'pending' ORDER BY created_at ASC LIMIT 1"
        ).fetchone()
        if not row:
            return {"job": None}
        conn.execute(
            """
            UPDATE jobs
            SET status = 'claimed', claimed_at = ?, updated_at = ?
            WHERE id = ? AND status = 'pending'
            """,
            (now, now, row["id"]),
        )
        claimed = conn.execute("SELECT * FROM jobs WHERE id = ?", (row["id"],)).fetchone()
    return {"job": row_to_job(claimed)}


@app.post("/api/agent/jobs/{job_id}/progress")
def agent_progress(job_id: str, body: ProgressBody, _: None = Depends(_require_agent)) -> dict[str, str]:
    now = time.time()
    with db() as conn:
        row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
        if not row:
            raise HTTPException(404, "job not found")
        status = body.status or row["status"]
        log = (row["log"] or "") + (body.log_append or "")
        if len(log) > 200_000:
            log = log[-200_000:]
        conn.execute(
            "UPDATE jobs SET status = ?, log = ?, updated_at = ? WHERE id = ?",
            (status, log, now, job_id),
        )
    return {"ok": "1"}


@app.post("/api/agent/jobs/{job_id}/complete")
def agent_complete(job_id: str, body: CompleteBody, _: None = Depends(_require_agent)) -> dict[str, str]:
    now = time.time()
    with db() as conn:
        row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
        if not row:
            raise HTTPException(404, "job not found")
        log = (row["log"] or "") + (body.log_append or "")
        if len(log) > 200_000:
            log = log[-200_000:]
        status = "succeeded" if body.ok else "failed"
        conn.execute(
            """
            UPDATE jobs
            SET status = ?, build_id = ?, error = ?, log = ?, updated_at = ?, finished_at = ?
            WHERE id = ?
            """,
            (status, body.build_id, body.error, log, now, now, job_id),
        )
    return {"ok": "1"}
