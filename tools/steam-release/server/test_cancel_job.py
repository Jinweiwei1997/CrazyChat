"""RED/GREEN: cancel only pending jobs."""
from __future__ import annotations

import sqlite3
import tempfile
import unittest
from pathlib import Path

from cancel_job import cancel_pending_job


def _conn():
    c = sqlite3.connect(":memory:")
    c.row_factory = sqlite3.Row
    c.execute(
        """
        CREATE TABLE jobs (
          id TEXT PRIMARY KEY,
          version TEXT NOT NULL,
          branch TEXT NOT NULL,
          desc TEXT NOT NULL,
          status TEXT NOT NULL,
          build_id TEXT,
          log TEXT,
          error TEXT,
          created_at REAL NOT NULL,
          updated_at REAL NOT NULL,
          claimed_at REAL,
          finished_at REAL
        )
        """
    )
    return c


def _insert(conn, job_id, status):
    conn.execute(
        """
        INSERT INTO jobs (id, version, branch, desc, status, created_at, updated_at)
        VALUES (?, '0.1', '', '', ?, 1, 1)
        """,
        (job_id, status),
    )
    conn.commit()


class CancelPendingJobTests(unittest.TestCase):
    def test_cancel_pending(self):
        conn = _conn()
        _insert(conn, "a1", "pending")
        code, detail = cancel_pending_job(conn, "a1", now=9.0)
        self.assertEqual(code, "ok")
        self.assertIsNone(detail)
        row = conn.execute("SELECT status, error, finished_at, updated_at FROM jobs WHERE id='a1'").fetchone()
        self.assertEqual(row["status"], "cancelled")
        self.assertEqual(row["error"], "用户取消")
        self.assertEqual(row["finished_at"], 9.0)
        self.assertEqual(row["updated_at"], 9.0)

    def test_reject_non_pending(self):
        conn = _conn()
        _insert(conn, "b1", "claimed")
        code, detail = cancel_pending_job(conn, "b1", now=9.0)
        self.assertEqual(code, "not_pending")
        self.assertTrue(detail)
        row = conn.execute("SELECT status FROM jobs WHERE id='b1'").fetchone()
        self.assertEqual(row["status"], "claimed")

    def test_not_found(self):
        conn = _conn()
        code, detail = cancel_pending_job(conn, "missing", now=1.0)
        self.assertEqual(code, "not_found")
        self.assertTrue(detail)


if __name__ == "__main__":
    unittest.main()
