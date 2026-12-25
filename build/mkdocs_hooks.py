"""MkDocs hook: puts the commit and the build time into the page footer.

Sets `config.extra.build_commit` (short hash), `build_commit_url`, `build_commit_date` (UTC date and time of the
commit) and `build_time` (UTC time of this build). The values come from git (`GITHUB_SHA` when set, else HEAD);
outside a git checkout the footer line is left out. Used by overrides/main.html; registered in mkdocs.yml `hooks:`.
"""
import datetime
import os
import subprocess


def _git(*args):
    try:
        return subprocess.run(["git", *args], capture_output=True, text=True, timeout=20, check=True).stdout.strip()
    except Exception:
        return ""


def on_config(config):
    ref = os.environ.get("GITHUB_SHA") or "HEAD"
    full = _git("rev-parse", ref)
    if not full:
        return config
    extra = config["extra"]
    extra["build_commit"] = full[:7]
    extra["build_commit_url"] = (config.get("repo_url") or "").rstrip("/") + "/commit/" + full
    try:
        commit_time = datetime.datetime.fromisoformat(_git("log", "-1", "--format=%cI", ref))
        extra["build_commit_date"] = commit_time.astimezone(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC")
    except ValueError:
        extra["build_commit_date"] = ""
    extra["build_time"] = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC")
    return config
