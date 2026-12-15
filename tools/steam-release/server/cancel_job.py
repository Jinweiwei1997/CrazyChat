"""Cancel a queued (pending) release job. Shared by stdlib_server and FastAPI app."""


def cancel_pending_job(conn, job_id, now):
    """
    Mark a pending job as cancelled.

    Returns (code, detail):
      - ("ok", None) on success
      - ("not_found", message)
      - ("not_pending", message)
    """
    row = conn.execute("SELECT status FROM jobs WHERE id = ?", (job_id,)).fetchone()
    if row is None:
        return "not_found", "job not found"
    if row["status"] != "pending":
        return "not_pending", "only pending jobs can be cancelled"
    conn.execute(
        """
        UPDATE jobs
        SET status = 'cancelled', error = ?, updated_at = ?, finished_at = ?
        WHERE id = ? AND status = 'pending'
        """,
        ("用户取消", now, now, job_id),
    )
    conn.commit()
    return "ok", None
