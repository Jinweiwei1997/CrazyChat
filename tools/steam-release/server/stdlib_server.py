#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Python 3.6+ stdlib Steam release control plane (no FastAPI)."""

from __future__ import print_function

import json
import os
import sqlite3
import time
import uuid
from http.server import BaseHTTPRequestHandler, HTTPServer
from socketserver import ThreadingMixIn


class ThreadingHTTPServer(ThreadingMixIn, HTTPServer):
    daemon_threads = True

from urllib.parse import parse_qs, urlparse

from cancel_job import cancel_pending_job

ROOT = os.path.dirname(os.path.abspath(__file__))
STATIC = os.path.join(ROOT, "static")
ENV_PATH = os.path.join(ROOT, ".env")
BUILDS_URL = "https://partner.steamgames.com/apps/builds/5380420"


def load_env(path):
    env = {}
    if not os.path.isfile(path):
        return env
    with open(path, "r", encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            k, v = line.split("=", 1)
            env[k.strip()] = v.strip().strip('"').strip("'")
    return env


ENV = load_env(ENV_PATH)
AGENT_TOKEN = ENV.get("AGENT_TOKEN", os.environ.get("AGENT_TOKEN", "")).strip()
RELEASE_UI_TOKEN = ENV.get("RELEASE_UI_TOKEN", os.environ.get("RELEASE_UI_TOKEN", "")).strip()
DB_PATH = ENV.get("DB_PATH", os.path.join(ROOT, "data", "jobs.sqlite3"))
HOST = ENV.get("HOST", "0.0.0.0")
PORT = int(ENV.get("PORT", "8787"))


def db_connect():
    parent = os.path.dirname(DB_PATH)
    if parent and not os.path.isdir(parent):
        os.makedirs(parent)
    conn = sqlite3.connect(DB_PATH, timeout=30)
    conn.row_factory = sqlite3.Row
    return conn


def init_db():
    conn = db_connect()
    try:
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
              finished_at REAL,
              kind TEXT NOT NULL DEFAULT 'upload',
              target_build_id TEXT
            )
            """
        )
        _ensure_column(conn, "jobs", "kind", "TEXT")
        _ensure_column(conn, "jobs", "target_build_id", "TEXT")
        conn.commit()
    finally:
        conn.close()


def _ensure_column(conn, table, name, decl):
    cols = [r[1] for r in conn.execute("PRAGMA table_info(%s)" % table).fetchall()]
    if name not in cols:
        conn.execute("ALTER TABLE %s ADD COLUMN %s %s" % (table, name, decl))


def row_to_job(r):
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
        "kind": (r["kind"] if "kind" in r.keys() and r["kind"] else "upload"),
        "target_build_id": r["target_build_id"] if "target_build_id" in r.keys() else None,
        "builds_url": BUILDS_URL,
    }


class Handler(BaseHTTPRequestHandler):
    server_version = "CrazyChatSteamRelease/0.1"

    def log_message(self, fmt, *args):
        print("[%s] %s" % (self.log_date_time_string(), fmt % args))

    def _read_json(self):
        length = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(length) if length else b"{}"
        if not raw:
            return {}
        return json.loads(raw.decode("utf-8"))

    def _send(self, code, body, content_type="application/json; charset=utf-8"):
        if isinstance(body, (dict, list)):
            data = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            data = body.encode("utf-8")
        else:
            data = body
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def _query(self):
        return parse_qs(urlparse(self.path).query)

    def _ui_ok(self):
        if not RELEASE_UI_TOKEN:
            return True
        q = self._query()
        token = (q.get("token") or [""])[0]
        header = self.headers.get("X-Release-Token") or ""
        return token == RELEASE_UI_TOKEN or header == RELEASE_UI_TOKEN

    def _agent_ok(self):
        if not AGENT_TOKEN:
            return False
        auth = self.headers.get("Authorization") or ""
        if not auth.startswith("Bearer "):
            return False
        return auth[7:].strip() == AGENT_TOKEN

    def do_GET(self):
        path = urlparse(self.path).path
        if path == "/api/health":
            return self._send(200, {"ok": True, "ts": time.time()})
        if path == "/" or path == "/index.html":
            if not self._ui_ok():
                return self._send(403, {"detail": "bad or missing RELEASE_UI_TOKEN"})
            page = os.path.join(STATIC, "index.html")
            with open(page, "rb") as f:
                data = f.read()
            return self._send(200, data, "text/html; charset=utf-8")
        if path.startswith("/static/"):
            rel = path[len("/static/") :]
            fp = os.path.normpath(os.path.join(STATIC, rel))
            if not fp.startswith(STATIC) or not os.path.isfile(fp):
                return self._send(404, {"detail": "not found"})
            with open(fp, "rb") as f:
                data = f.read()
            ctype = "text/css" if fp.endswith(".css") else "application/javascript" if fp.endswith(".js") else "application/octet-stream"
            return self._send(200, data, ctype)
        if path == "/api/jobs":
            if not self._ui_ok():
                return self._send(403, {"detail": "forbidden"})
            q = self._query()
            limit = int((q.get("limit") or ["50"])[0])
            limit = max(1, min(limit, 200))
            conn = db_connect()
            try:
                rows = conn.execute(
                    "SELECT * FROM jobs ORDER BY created_at DESC LIMIT ?", (limit,)
                ).fetchall()
                return self._send(200, {"jobs": [row_to_job(r) for r in rows]})
            finally:
                conn.close()
        if path.startswith("/api/jobs/"):
            if not self._ui_ok():
                return self._send(403, {"detail": "forbidden"})
            job_id = path[len("/api/jobs/") :]
            conn = db_connect()
            try:
                row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
                if not row:
                    return self._send(404, {"detail": "job not found"})
                return self._send(200, row_to_job(row))
            finally:
                conn.close()
        return self._send(404, {"detail": "not found"})

    def do_POST(self):
        path = urlparse(self.path).path
        if path.startswith("/api/jobs/") and path.endswith("/cancel"):
            if not self._ui_ok():
                return self._send(403, {"detail": "forbidden"})
            job_id = path[len("/api/jobs/") : -len("/cancel")]
            now = time.time()
            conn = db_connect()
            try:
                code, detail = cancel_pending_job(conn, job_id, now)
                if code == "not_found":
                    return self._send(404, {"detail": detail})
                if code == "not_pending":
                    return self._send(409, {"detail": detail})
                row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
                return self._send(200, row_to_job(row))
            finally:
                conn.close()

        if path == "/api/jobs":
            if not self._ui_ok():
                return self._send(403, {"detail": "forbidden"})
            body = self._read_json()
            version = str(body.get("version") or "").strip().lstrip("v")
            # Upload never auto-SetLive; live branch is chosen later via /api/jobs/set-live
            branch = ""
            desc = str(body.get("desc") or "").strip()
            kind = str(body.get("kind") or "upload").strip() or "upload"
            target_build_id = str(body.get("target_build_id") or "").strip() or None
            if kind == "set_live":
                return self._send(
                    400,
                    {"detail": "SteamCMD 不支持命令行上线 default，请打开 Steamworks Builds 页手动设上线"},
                )
            elif not version:
                return self._send(400, {"detail": "version required"})
            job_id = uuid.uuid4().hex
            now = time.time()
            conn = db_connect()
            try:
                conn.execute(
                    """
                    INSERT INTO jobs (id, version, branch, desc, status, created_at, updated_at, kind, target_build_id)
                    VALUES (?, ?, ?, ?, 'pending', ?, ?, ?, ?)
                    """,
                    (job_id, version, branch, desc, now, now, kind, target_build_id),
                )
                conn.commit()
                row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
                return self._send(200, row_to_job(row))
            finally:
                conn.close()

        if path == "/api/agent/poll":
            if not self._agent_ok():
                return self._send(403, {"detail": "bad agent token"})
            now = time.time()
            conn = db_connect()
            try:
                row = conn.execute(
                    "SELECT * FROM jobs WHERE status = 'pending' ORDER BY created_at ASC LIMIT 1"
                ).fetchone()
                if not row:
                    return self._send(200, {"job": None})
                conn.execute(
                    """
                    UPDATE jobs SET status='claimed', claimed_at=?, updated_at=?
                    WHERE id=? AND status='pending'
                    """,
                    (now, now, row["id"]),
                )
                conn.commit()
                claimed = conn.execute("SELECT * FROM jobs WHERE id = ?", (row["id"],)).fetchone()
                return self._send(200, {"job": row_to_job(claimed)})
            finally:
                conn.close()

        if path.startswith("/api/agent/jobs/") and path.endswith("/progress"):
            if not self._agent_ok():
                return self._send(403, {"detail": "bad agent token"})
            job_id = path[len("/api/agent/jobs/") : -len("/progress")]
            body = self._read_json()
            now = time.time()
            conn = db_connect()
            try:
                row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
                if not row:
                    return self._send(404, {"detail": "job not found"})
                status = body.get("status") or row["status"]
                log = (row["log"] or "") + (body.get("log_append") or "")
                if len(log) > 200000:
                    log = log[-200000:]
                conn.execute(
                    "UPDATE jobs SET status=?, log=?, updated_at=? WHERE id=?",
                    (status, log, now, job_id),
                )
                conn.commit()
                return self._send(200, {"ok": "1"})
            finally:
                conn.close()

        if path.startswith("/api/agent/jobs/") and path.endswith("/complete"):
            if not self._agent_ok():
                return self._send(403, {"detail": "bad agent token"})
            job_id = path[len("/api/agent/jobs/") : -len("/complete")]
            body = self._read_json()
            now = time.time()
            conn = db_connect()
            try:
                row = conn.execute("SELECT * FROM jobs WHERE id = ?", (job_id,)).fetchone()
                if not row:
                    return self._send(404, {"detail": "job not found"})
                log = (row["log"] or "") + (body.get("log_append") or "")
                if len(log) > 200000:
                    log = log[-200000:]
                status = "succeeded" if body.get("ok") else "failed"
                conn.execute(
                    """
                    UPDATE jobs
                    SET status=?, build_id=?, error=?, log=?, updated_at=?, finished_at=?
                    WHERE id=?
                    """,
                    (
                        status,
                        body.get("build_id"),
                        body.get("error"),
                        log,
                        now,
                        now,
                        job_id,
                    ),
                )
                conn.commit()
                return self._send(200, {"ok": "1"})
            finally:
                conn.close()

        return self._send(404, {"detail": "not found"})


def main():
    init_db()
    httpd = ThreadingHTTPServer((HOST, PORT), Handler)
    print("listening on http://%s:%s" % (HOST, PORT))
    httpd.serve_forever()


if __name__ == "__main__":
    main()
