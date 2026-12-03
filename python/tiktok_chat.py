"""
TikTok Chat Client for ChatGate (JSON IPC version)
Reads commands from stdin, writes JSON messages to stdout.
No PyQt5 dependency.

Author: ChatGate Contributors
Date: April 2026
"""

import sys
import json
import time
import re
import threading
import logging
from collections import deque

try:
    from TikTokLive import TikTokLiveClient
    from TikTokLive.events import (
        ConnectEvent,
        DisconnectEvent,
        LiveEndEvent,
        CommentEvent,
        LikeEvent,
        GiftEvent,
        ShareEvent,
        FollowEvent,
    )
    TT_AVAILABLE = True
except ImportError as e:
    TT_AVAILABLE = False
    TT_ERROR = str(e)


CHAT_RATE_WINDOW = 5.0
BADGE = "<span style='color:#000000;font-size:0.8em'>[TT]</span> "
QUESTION_WORDS = frozenset({
    "who", "what", "when", "where", "why", "how",
    "is", "are", "do", "does", "did",
    "can", "could", "would", "will", "should",
})


def out_write(obj):
    """Write a JSON object to stdout, one line. Flush immediately."""
    try:
        line = json.dumps(obj, ensure_ascii=False)
        sys.stdout.write(line + "\n")
        sys.stdout.flush()
    except (BrokenPipeError, OSError):
        pass


def debug(msg):
    """Print debug info to stderr."""
    print(f"[TikTok] {msg}", file=sys.stderr, flush=True)


def _should_show(user, msg, filters, bypass_member, threshold, mps, is_follower):
    """Return True if the message should be displayed given the current filters."""
    f = filters
    user_lower = user.lower()
    msg_lower = msg.lower()

    # Blacklist / whitelist
    for u in f.get("user_blacklist", []):
        if user_lower == u.lower():
            return False
    for u in f.get("user_whitelist", []):
        if user_lower == u.lower():
            return True

    # Always-block words
    for word in f.get("always_block_words", []):
        if word.lower() in msg_lower:
            return False

    # Volume-based filtering
    is_filtering = mps >= threshold
    if is_filtering:
        for word in f.get("volume_block_words", []):
            if word.lower() in msg_lower:
                return False
        min_words = int(f.get("min_words", 0) or 0)
        allow_questions = bool(f.get("allow_questions", True))
        tokens = re.findall(r"\b\w+\b", msg_lower)
        if allow_questions and (
            (tokens and tokens[0] in QUESTION_WORDS)
            or "?" in msg_lower
        ):
            return True
        if min_words > 0 and len(tokens) >= min_words:
            return True

    # Follower bypass
    if is_follower:
        if bypass_member == "Always":
            return True
        if bypass_member == "Never":
            return False

    if is_filtering:
        return False
    return True


def stable_hue(user):
    """FNV-1a, the hash the C# app uses; python's hash() is randomized per process."""
    h = 2166136261
    for ch in user:
        h = ((h ^ ord(ch)) * 16777619) & 0xFFFFFFFF
    return h % 360


def format_html(user, text):
    """Format a user message with the standard colour badge."""
    color = f"hsl({stable_hue(user)}, 80%, 75%)"
    return f"{BADGE}<span style='color:{color}'><b>{user}</b></span>: {text}"


def format_html_action(user, action_text):
    """Format an action (like, follow, share) with the standard colour badge."""
    color = f"hsl({stable_hue(user)}, 80%, 75%)"
    return f"{BADGE}<span style='color:{color}'><b>{user}</b></span> {action_text}"


class TikTokChatRunner:
    """Runs a TikTokLiveClient in its own thread and asyncio loop."""

    def __init__(self):
        self.client = None
        self.loop = None
        self.is_running = False
        self.handle = ""
        self.threshold = 3.0
        self.bypass_member = "Normal"
        self.filters = {}
        self.msg_times = deque()
        self._thread = None
        self._stop_event = threading.Event()

    def start(self, cmd):
        """Start the TikTok client in a background thread."""
        if self.is_running:
            debug("Already running, disconnect first")
            return

        self.handle = cmd.get("channel", "").strip().lstrip("@")
        self.threshold = float(cmd.get("threshold", 3.0))
        self.bypass_member = cmd.get("bypass", "Normal")
        self.filters = cmd.get("filters", {})
        self.msg_times.clear()
        self._stop_event.clear()
        self.is_running = True

        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    def stop(self):
        """Stop the client gracefully."""
        if not self.is_running:
            return
        self.is_running = False
        self._stop_event.set()
        debug("Stop requested")
        if self.loop and self.loop.is_running():
            self.loop.call_soon_threadsafe(self.loop.stop)

    # ------------------------------------------------------------------
    # Internal
    # ------------------------------------------------------------------

    def _run(self):
        """Background thread: set up asyncio loop and run the client."""
        try:
            import asyncio
            self.loop = asyncio.new_event_loop()
            asyncio.set_event_loop(self.loop)
            self.loop.run_until_complete(self._async_main())
        except Exception as e:
            debug(f"Thread exception: {type(e).__name__}: {e}")
            import traceback
            traceback.print_exc(file=sys.stderr)
        finally:
            self.is_running = False
            out_write({"type": "status", "platform": "tiktok", "text": "Disconnected"})

    async def _async_main(self):
        if not TT_AVAILABLE:
            debug(f"TikTokLive not installed: {TT_ERROR}")
            out_write({"type": "status", "platform": "tiktok", "text": "TikTokLive library not installed"})
            self.is_running = False
            return

        client = TikTokLiveClient(unique_id=f"@{self.handle}")
        self.client = client
        client.logger.setLevel(logging.WARNING)

        out_write({"type": "status", "platform": "tiktok", "text": f"Checking @{self.handle}..."})
        debug(f"Created client with unique_id: @{self.handle}")

        # Check if live
        try:
            is_live = await client.is_live(unique_id=self.handle)
            debug(f"is_live: {is_live}")
            if not is_live:
                is_live = await client.is_live()
                debug(f"is_live (no arg): {is_live}")
        except Exception as e:
            debug(f"Error checking live: {type(e).__name__}: {e}")
            import traceback
            traceback.print_exc(file=sys.stderr)

        # Start the chat-rate ticker in a background thread
        ticker = threading.Thread(target=self._ticker, daemon=True)
        ticker.start()

        # Register event listeners
        client.add_listener(ConnectEvent, self._on_connect)
        client.add_listener(DisconnectEvent, self._on_disconnect)
        client.add_listener(LiveEndEvent, self._on_live_end)
        client.add_listener(CommentEvent, self._on_comment)
        client.add_listener(LikeEvent, self._on_like)
        client.add_listener(GiftEvent, self._on_gift)
        client.add_listener(FollowEvent, self._on_follow)
        client.add_listener(ShareEvent, self._on_share)

        out_write({"type": "status", "platform": "tiktok", "text": f"Connecting to @{self.handle}..."})
        debug("Starting client.run(fetch_live_check=False)")

        try:
            await client.start(fetch_live_check=False)
        except Exception as e:
            debug(f"Client run exception: {type(e).__name__}: {e}")
            import traceback
            traceback.print_exc(file=sys.stderr)
            out_write({"type": "status", "platform": "tiktok", "text": f"Error: {e}"})
        finally:
            self.is_running = False

    def _ticker(self):
        """Emit stats every second until stopped."""
        while not self._stop_event.is_set():
            time.sleep(1.0)
            now = time.time()
            while self.msg_times and now - self.msg_times[0] > CHAT_RATE_WINDOW:
                self.msg_times.popleft()
            mps = len(self.msg_times) / CHAT_RATE_WINDOW
            out_write({
                "type": "stats",
                "platform": "tiktok",
                "mps": round(mps, 2),
                "filtering": mps >= self.threshold,
            })

    # ------------------------------------------------------------------
    # Event handlers
    # ------------------------------------------------------------------

    async def _on_connect(self, event):
        debug(f"Connected to @{self.handle}")
        out_write({"type": "status", "platform": "tiktok", "text": f"Connected to @{self.handle}"})

    async def _on_disconnect(self, event):
        debug(f"Disconnected: {event}")
        out_write({"type": "status", "platform": "tiktok", "text": "Disconnected"})

    async def _on_live_end(self, event):
        debug(f"Live ended for @{self.handle}")
        out_write({"type": "status", "platform": "tiktok", "text": "Live ended"})

    async def _on_comment(self, event):
        if not self.is_running:
            return
        self.msg_times.append(time.time())

        user = event.user.unique_id
        msg = event.comment
        is_follower = event.user.is_follower

        if not msg:
            return
        if _should_show(user, msg, self.filters, self.bypass_member, self.threshold, 0, is_follower):
            html = format_html(user, msg)
            out_write({"type": "chat", "platform": "tiktok", "html": html})

    async def _on_like(self, event):
        if not self.is_running:
            return

        user = event.user.unique_id
        count = event.like_count
        action = f"liked {count} times" if count > 1 else "liked"
        if _should_show(user, action, self.filters, self.bypass_member, self.threshold, 0, False):
            html = format_html_action(user, action)
            out_write({"type": "chat", "platform": "tiktok", "html": html})

    async def _on_gift(self, event):
        if not self.is_running:
            return
        self.msg_times.append(time.time())

        user = event.user.unique_id
        gift_name = event.gift.name if event.gift else "gift"
        if _should_show(user, gift_name, self.filters, self.bypass_member, self.threshold, 0, False):
            html = format_html_action(user, f"sent {gift_name}")
            out_write({"type": "chat", "platform": "tiktok", "html": html})

    async def _on_follow(self, event):
        if not self.is_running:
            return
        user = event.user.unique_id
        if _should_show(user, "followed", self.filters, self.bypass_member, self.threshold, 0, False):
            html = format_html_action(user, "followed")
            out_write({"type": "chat", "platform": "tiktok", "html": html})

    async def _on_share(self, event):
        if not self.is_running:
            return
        user = event.user.unique_id
        if _should_show(user, "shared", self.filters, self.bypass_member, self.threshold, 0, False):
            html = format_html_action(user, "shared the live")
            out_write({"type": "chat", "platform": "tiktok", "html": html})


def stdin_reader(runner):
    """Read one JSON command per line from stdin and dispatch."""
    debug("stdin reader started")
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            cmd = json.loads(line)
        except json.JSONDecodeError as e:
            debug(f"Invalid JSON from stdin: {e}")
            continue

        action = cmd.get("cmd", "")
        debug(f"Received command: {action}")

        if action == "connect":
            if runner.is_running:
                runner.stop()
                time.sleep(0.5)
            runner.start(cmd)

        elif action == "disconnect":
            runner.stop()

        else:
            debug(f"Unknown command: {action}")

    debug("stdin closed, shutting down")
    runner.stop()


def main():
    if not TT_AVAILABLE:
        debug(f"TikTokLive library not available: {TT_ERROR}")
        out_write({"type": "status", "platform": "tiktok", "text": "TikTokLive library not installed"})
        sys.exit(1)

    debug("TikTok chat process starting")
    runner = TikTokChatRunner()

    stdin_thread = threading.Thread(target=stdin_reader, args=(runner,), daemon=True)
    stdin_thread.start()

    try:
        stdin_thread.join()
    except KeyboardInterrupt:
        debug("KeyboardInterrupt, stopping")
    finally:
        runner.stop()
        debug("Exiting")


if __name__ == "__main__":
    main()
