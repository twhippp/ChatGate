"""
YouTube JSON IPC Chat Client for ChatGate
Reads commands from stdin, outputs JSON to stdout.
No PyQt5 dependency - pure Python stdlib + pytchat.
"""

import sys
import re
import json
import time
import threading
from collections import deque

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------

def _log(msg: str) -> None:
    print(msg, file=sys.stderr, flush=True)


def _out(obj: dict) -> None:
    try:
        print(json.dumps(obj, ensure_ascii=False), flush=True)
    except BrokenPipeError:
        sys.exit(0)


def _out_safe(obj: dict) -> None:
    try:
        _out(obj)
    except BrokenPipeError:
        sys.exit(0)


# ---------------------------------------------------------------------------
# Video ID resolution (ported from youtube.py)
# ---------------------------------------------------------------------------

VIDEO_ID_RE = re.compile(r"^[a-zA-Z0-9_-]{11}$")
WATCH_RE = re.compile(r"(?:v=|youtu\.be/)([a-zA-Z0-9_-]{11})")
YT_HEADERS = {
    "User-Agent": (
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
        "AppleWebKit/537.36 (KHTML, like Gecko) "
        "Chrome/124.0.0.0 Safari/537.36"
    ),
    "Accept-Language": "en-US,en;q=0.9",
}

import urllib.request


def _fetch(url: str) -> str:
    req = urllib.request.Request(url, headers=YT_HEADERS)
    with urllib.request.urlopen(req, timeout=10) as r:
        return r.read().decode("utf-8", errors="ignore")


def _extract_video_id_from_html(html: str):
    for pat in [
        r'"videoId"\s*:\s*"([a-zA-Z0-9_-]{11})"',
        r"watch\?v=([a-zA-Z0-9_-]{11})",
        r"canonical.*?watch\?v=([a-zA-Z0-9_-]{11})",
    ]:
        m = re.search(pat, html)
        if m:
            return m.group(1)
    return None


def resolve_video_id(user_input: str):
    s = user_input.strip().lstrip("@")
    if VIDEO_ID_RE.match(s):
        return s
    m = WATCH_RE.search(s)
    if m:
        return m.group(1)

    for url in [
        f"https://www.youtube.com/@{s}/live",
        f"https://www.youtube.com/c/{s}/live",
        f"https://www.youtube.com/user/{s}/live",
    ]:
        try:
            _log(f"YT resolving: {url}")
            html = _fetch(url)
            vid = _extract_video_id_from_html(html)
            if vid:
                _log(f"YT resolved {url} -> {vid}")
                return vid
        except Exception as e:
            _log(f"YT failed to resolve {url}: {e}")
            continue

    for url in [
        f"https://www.youtube.com/@{s}",
        f"https://www.youtube.com/c/{s}",
        f"https://www.youtube.com/user/{s}",
    ]:
        try:
            _log(f"YT resolving (fallback): {url}")
            html = _fetch(url)
            vid = _extract_video_id_from_html(html)
            if vid:
                _log(f"YT resolved {url} -> {vid}")
                return vid
        except Exception as e:
            _log(f"YT failed to resolve {url}: {e}")
            continue

    return None


# ---------------------------------------------------------------------------
# Filter logic (ported from youtube.py)
# ---------------------------------------------------------------------------

QUESTION_WORDS = frozenset({
    "who", "what", "when", "where", "why", "how",
    "is", "are", "do", "does", "did",
    "can", "could", "would", "will", "should",
})


def _should_show(user: str, msg: str, is_member: bool, mps: float,
                 threshold: float, bypass_member: str, filters: dict) -> bool:
    user_lower = user.lower()
    if user_lower in [u.lower() for u in filters.get("user_blacklist", [])]:
        return False
    if user_lower in [u.lower() for u in filters.get("user_whitelist", [])]:
        return True

    msg_lower = msg.lower()
    for word in filters.get("always_block_words", []):
        if word.lower() in msg_lower:
            return False

    is_filtering = mps >= threshold
    if is_filtering:
        for word in filters.get("volume_block_words", []):
            if word.lower() in msg_lower:
                return False

    if is_member:
        if bypass_member == "Always":
            return True
        if bypass_member == "Never":
            return False

    if is_filtering:
        min_words = int(filters.get("min_words", 0) or 0)
        allow_questions = bool(filters.get("allow_questions", True))
        tokens = re.findall(r"\b\w+\b", msg_lower)
        if allow_questions and (
            (tokens and tokens[0] in QUESTION_WORDS) or "?" in msg
        ):
            return True
        if min_words > 0 and len(tokens) >= min_words:
            return True
        return False

    return True


# ---------------------------------------------------------------------------
# Chat session
# ---------------------------------------------------------------------------

CHAT_RATE_WINDOW = 5.0


class ChatSession:
    def __init__(self):
        self.is_running = True
        self._chat = None
        self._lock = threading.Lock()

    def stop(self):
        self.is_running = False
        with self._lock:
            if self._chat:
                try:
                    self._chat.close()
                except Exception:
                    pass
                self._chat = None


def _stable_hue(user: str) -> int:
    """FNV-1a, the hash the C# app uses; python's hash() is randomized per process."""
    h = 2166136261
    for ch in user:
        h = ((h ^ ord(ch)) * 16777619) & 0xFFFFFFFF
    return h % 360


def _format_message(user: str, msg: str) -> str:
    badge = "<span style='color:#FF0000;font-size:0.8em'>[YT]</span> "
    color = f"hsl({_stable_hue(user)}, 80%, 75%)"
    return f"{badge}<span style='color:{color}'><b>{user}</b></span>: {msg}"


def _stats_loop(session: ChatSession, msg_times: deque,
                threshold: float, stop_event: threading.Event):
    while not stop_event.is_set():
        time.sleep(1.0)
        now = time.time()
        while msg_times and now - msg_times[0] > CHAT_RATE_WINDOW:
            msg_times.popleft()
        mps = len(msg_times) / CHAT_RATE_WINDOW
        _out_safe({"type": "stats", "platform": "youtube",
                   "mps": round(mps, 2), "filtering": mps >= threshold})


def _run_chat(handle: str, threshold: float, bypass_member: str, filters: dict):
    _out({"type": "status", "platform": "youtube", "text": "Resolving channel..."})
    video_id = resolve_video_id(handle)
    if not video_id:
        _out({"type": "status", "platform": "youtube", "text": "Error: Could not find live stream"})
        return

    _out({"type": "status", "platform": "youtube", "text": f"Connecting... (ID: {video_id})"})

    try:
        import pytchat
    except ImportError:
        _out({"type": "status", "platform": "youtube", "text": "Error: pytchat not installed"})
        return

    session = ChatSession()
    msg_times: deque = deque()
    stop_event = threading.Event()

    stats_thread = threading.Thread(target=_stats_loop, args=(session, msg_times, threshold, stop_event), daemon=True)
    stats_thread.start()

    try:
        chat = pytchat.create(video_id=video_id, interruptable=False)
        if not chat.is_alive():
            _out({"type": "status", "platform": "youtube", "text": "Error: Chat not active"})
            return

        with session._lock:
            session._chat = chat

        _out({"type": "status", "platform": "youtube", "text": "Connected"})

        while session.is_running and chat.is_alive():
            for item in chat.get().sync_items():
                if not session.is_running:
                    break

                now = time.time()
                msg_times.append(now)
                while msg_times and now - msg_times[0] > CHAT_RATE_WINDOW:
                    msg_times.popleft()
                mps = len(msg_times) / CHAT_RATE_WINDOW

                is_member = bool(item.author.badgeUrl)
                user = item.author.name
                msg = item.message

                if _should_show(user, msg, is_member, mps, threshold, bypass_member, filters):
                    html = _format_message(user, msg)
                    _out_safe({"type": "chat", "platform": "youtube", "html": html})

    except Exception as e:
        _log(f"YT Error: {e}")
    finally:
        stop_event.set()
        session.stop()
        _out({"type": "status", "platform": "youtube", "text": "Disconnected"})


# ---------------------------------------------------------------------------
# Stdin reader thread
# ---------------------------------------------------------------------------

def _stdin_reader():
    """Read JSON commands from stdin (one per line) and dispatch."""
    current_session: ChatSession | None = None
    chat_thread: threading.Thread | None = None

    for raw_line in sys.stdin:
        raw_line = raw_line.strip()
        if not raw_line:
            continue

        try:
            cmd = json.loads(raw_line)
        except json.JSONDecodeError as e:
            _log(f"Invalid JSON from stdin: {e}")
            continue

        cmd_name = cmd.get("cmd", "")

        if cmd_name == "connect":
            if current_session and current_session.is_running:
                _log("Stopping existing session before new connect")
                current_session.stop()
                if chat_thread and chat_thread.is_alive():
                    chat_thread.join(timeout=3.0)

            handle = cmd.get("channel", "").strip()
            if not handle:
                _out({"type": "status", "platform": "youtube", "text": "Error: No channel specified"})
                continue

            threshold = float(cmd.get("threshold", 3.0))
            bypass_member = cmd.get("bypass", "Normal")
            filters = cmd.get("filters", {})

            current_session = ChatSession()
            chat_thread = threading.Thread(
                target=_run_chat,
                args=(handle, threshold, bypass_member, filters),
                daemon=True,
            )
            chat_thread.start()

        elif cmd_name == "disconnect":
            if current_session and current_session.is_running:
                current_session.stop()
                if chat_thread and chat_thread.is_alive():
                    chat_thread.join(timeout=3.0)
            current_session = None
            chat_thread = None

        else:
            _log(f"Unknown command: {cmd_name}")


# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------

if __name__ == "__main__":
    # Ensure stdout is line-buffered for JSON IPC
    try:
        _stdin_reader()
    except BrokenPipeError:
        sys.exit(0)
    except KeyboardInterrupt:
        sys.exit(0)
