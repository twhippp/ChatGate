import socket
import random
import re
import sys
import json
import os
import time
import base64
import ctypes
import ctypes.wintypes as wintypes
import winreg
import traceback
from collections import deque
import urllib.request
import threading
import subprocess
from packaging import version
import pyttsx3
import queue

from PyQt5.QtWidgets import (
    QApplication, QWidget, QVBoxLayout, QHBoxLayout,
    QLineEdit, QPushButton, QLabel, QDoubleSpinBox,
    QSlider, QCheckBox, QSpinBox, QSystemTrayIcon, QMenu, QAction,
    QTabWidget, QComboBox, QScrollArea, QFrame, QSizePolicy, QGroupBox,
    QProgressBar, QProgressDialog, QMessageBox
)
from PyQt5.QtCore import QThread, pyqtSignal, Qt, QTimer, QMetaObject, Q_ARG, pyqtSlot
from PyQt5.QtGui import QIcon, QPixmap, QCursor
from overlay import ChatOverlay

try:
    import pytchat
    YT_AVAILABLE = True
    YT_ERROR = None
except ImportError as e:
    YT_AVAILABLE = False
    YT_ERROR = str(e)

try:
    from twitch import IRCThread, emote_progress
except ImportError:
    IRCThread = None

try:
    from youtube import YouTubeThread, resolve_video_id
except ImportError:
    YouTubeThread = None
    resolve_video_id = None

try:
    from kick import KickThread, KICK_AVAILABLE, KICK_ERROR
except ImportError:
    KickThread = None
    KICK_AVAILABLE = False
    KICK_ERROR = "Kick support module not available"

try:
    from tiktok import TikTokThread, TT_AVAILABLE, TT_ERROR
except ImportError:
    TikTokThread = None
    TT_AVAILABLE = False
    TT_ERROR = "TikTok support module not available"

# ===================== CONFIG =====================
SETTINGS_FILE    = os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), "ChatGate", "settings.json")
CURRENT_VERSION  = "1.0.0"
GITHUB_REPO      = "twhippp/ChatGate"
WM_HOTKEY        = 0x0312
HOTKEY_ID        = 1
RECONNECT_DELAYS = [5, 15, 30, 60, 120]

BYPASS_OPTIONS = ["Always", "Normal", "Never"]

TAB_TWITCH  = 0
TAB_YOUTUBE = 1
TAB_KICK    = 2
TAB_TIKTOK  = 3
TAB_FILTERS = 4

ACCENT = {
    TAB_TWITCH:  "#9146FF",
    TAB_YOUTUBE: "#FF0000",
    TAB_KICK:    "#00D084",
    TAB_TIKTOK:  "#000000",
    TAB_FILTERS: "#9146FF",
}

# ===================== TTS QUEUE WORKER =====================
class TTSWorker(QThread):
    """Worker thread for TTS that processes messages sequentially"""
    
    def __init__(self):
        super().__init__()
        self.tts_queue = queue.Queue()
        self.is_running = True
        self.tts_engine = None
        self._init_tts()
        self.daemon = True
    
    def _init_tts(self):
        """Initialize the TTS engine"""
        try:
            self.tts_engine = pyttsx3.init()
            self.tts_engine.setProperty('rate', 150)  # Speed
            self.tts_engine.setProperty('volume', 1.0)  # Volume
        except Exception as e:
            print(f"[TTS] Failed to initialize TTS engine: {e}")
            self.tts_engine = None
    
    def queue_message(self, username, message):
        """Queue a message to be read"""
        self.tts_queue.put((username, message))
    
    def run(self):
        """Process TTS queue sequentially"""
        print("[TTS] Worker thread started")
        import win32com.client
        while self.is_running:
            try:
                username, message = self.tts_queue.get(timeout=0.1)
                print(f"[TTS] Got message from queue: {username} said: {message}")
                
                if username and message:
                    tts_text = f"{username} said, {message}"
                    try:
                        print(f"[TTS] Speaking: {tts_text}")
                        speaker = win32com.client.Dispatch("SAPI.SpVoice")
                        speaker.Rate = 0
                        speaker.Volume = 100
                        speaker.Speak(tts_text)
                        print(f"[TTS] Finished speaking")
                    except Exception as e:
                        print(f"[TTS] Error speaking message: {e}")
                
                self.tts_queue.task_done()
            except queue.Empty:
                continue
            except Exception as e:
                print(f"[TTS] Queue processing error: {e}")
    
    def stop(self):
        """Stop the TTS worker gracefully"""
        self.is_running = False
        try:
            self.tts_queue.join()
        except:
            pass
        self.wait(2000)  # Use positional argument, not keyword

# ===================== THEMES =====================
def _build_theme(bg, widget_bg, border, fg, hover, accent):
    return f"""
    QWidget {{ background-color: {bg}; color: {fg}; font-family: 'Segoe UI'; }}
    QLineEdit {{ background-color: {widget_bg}; border: 1px solid {border}; color: {fg}; padding: 5px; border-radius: 3px; }}
    QPushButton {{ background-color: {accent}; color: white; font-weight: bold; padding: 8px 12px; border-radius: 4px; border: none; }}
    QPushButton:hover {{ background-color: {accent}dd; }}
    QSpinBox, QDoubleSpinBox {{ background-color: {widget_bg}; border: 1px solid {border}; color: {fg}; padding: 3px; border-radius: 3px; }}
    QComboBox {{ background-color: {widget_bg}; border: 1px solid {border}; color: {fg}; padding: 4px; border-radius: 3px; }}
    QComboBox::drop-down {{ border: none; }}
    QComboBox QAbstractItemView {{ background-color: {widget_bg}; color: {fg}; border: 1px solid {border}; selection-background-color: {accent}; }}
    QSlider::groove:horizontal {{ background: {border}; height: 4px; border-radius: 2px; }}
    QSlider::handle:horizontal {{ background: {accent}; width: 12px; height: 12px; margin: -4px 0; border-radius: 6px; }}
    QCheckBox {{ color: {fg}; }}
    QMenu {{ background-color: {widget_bg}; color: {fg}; border: 1px solid {border}; }}
    QMenu::item:selected {{ background-color: {accent}; color: white; }}
    QTabWidget::pane {{ border: 1px solid {border}; }}
    QTabBar::tab {{ background: {widget_bg}; color: {fg}; padding: 8px 16px; border: 1px solid {border}; }}
    QTabBar::tab:selected {{ background: {accent}; color: white; }}
    QTabBar::tab:hover {{ background: {hover}; }}
    QScrollArea {{ border: none; }}
    QGroupBox {{ border: 1px solid {border}; border-radius: 4px; margin-top: 6px; padding-top: 6px; font-weight: bold; }}
    QGroupBox::title {{ subcontrol-origin: margin; left: 8px; }}
    """

DARK_THEME_BASE  = ("#18181b", "#26262c", "#464649", "#efeff1", "#3a3a3f")
LIGHT_THEME_BASE = ("#f0f0f0", "#ffffff", "#cccccc", "#111111", "#d0d0d0")

def get_theme(dark, accent="#9146FF"):
    base = DARK_THEME_BASE if dark else LIGHT_THEME_BASE
    return _build_theme(*base, accent)

# ===================== PLATFORM ICONS =====================
TWITCH_SVG = b"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
  <path fill="#9146FF" d="M11.571 4.714h1.715v5.143H11.57zm4.715 0H18v5.143h-1.714zM6 0L1.714 4.286v15.428h5.143V24l4.286-4.286h3.428L22.286 12V0zm14.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714z"/>
</svg>"""

YOUTUBE_SVG = b"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
  <path fill="#FF0000" d="M23.495 6.205a3.007 3.007 0 0 0-2.088-2.088c-1.87-.501-9.396-.501-9.396-.501s-7.507-.01-9.396.501A3.007 3.007 0 0 0 .527 6.205a31.247 31.247 0 0 0-.522 5.805 31.247 31.247 0 0 0 .522 5.783 3.007 3.007 0 0 0 2.088 2.088c1.868.502 9.396.502 9.396.502s7.506 0 9.396-.502a3.007 3.007 0 0 0 2.088-2.088 31.247 31.247 0 0 0 .5-5.783 31.247 31.247 0 0 0-.5-5.805zM9.609 15.601V8.408l6.264 3.602z"/>
</svg>"""

KICK_SVG = b"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
  <path fill="#00D084" d="M5 2h14v20H5V2zm2 2v16h10V4H7zm2 2h6v2H9V6zm0 4h6v2H9v-2zm0 4h4v2H9v-2z"/>
</svg>"""

TIKTOK_SVG = b"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
  <path fill="#000000" d="M19.59 6.69a4.83 4.83 0 0 1-3.77-4.25V2h-3.45v12.12a2.84 2.84 0 0 1-2.96 2.82 2.88 2.88 0 0 1-2.96-2.6H5.07a5.78 5.78 0 0 0 5.87 5.55 5.75 5.75 0 0 0 5.75-5.75V9.7a7.4 7.4 0 0 0 4.54-4.09h-3.66z"/>
</svg>"""

def _svg_to_pixmap(svg_bytes, size=16):
    from PyQt5.QtSvg import QSvgRenderer
    from PyQt5.QtCore import QByteArray
    from PyQt5.QtGui import QPainter
    renderer = QSvgRenderer(QByteArray(svg_bytes))
    pixmap = QPixmap(size, size)
    pixmap.fill(Qt.transparent)
    painter = QPainter(pixmap)
    renderer.render(painter)
    painter.end()
    return pixmap

def _platform_badge_html(platform):
    if platform == "twitch":
        svg = TWITCH_SVG
        fallback = "<span style='color:#9146FF;font-size:0.8em'>[T]</span> "
    elif platform == "youtube":
        svg = YOUTUBE_SVG
        fallback = "<span style='color:#FF0000;font-size:0.8em'>[YT]</span> "
    elif platform == "kick":
        svg = KICK_SVG
        fallback = "<span style='color:#00D084;font-size:0.8em'>[KICK]</span> "
    elif platform == "tiktok":
        svg = TIKTOK_SVG
        fallback = "<span style='color:#1DA1F2;font-size:0.8em'>[TT]</span> "
    else:
        return ""  # No badge for unknown platforms
    try:
        from PyQt5.QtCore import QBuffer, QIODevice
        pm   = _svg_to_pixmap(svg, 14)
        qbuf = QBuffer()
        qbuf.open(QIODevice.WriteOnly)
        pm.toImage().save(qbuf, "PNG")
        b64 = base64.b64encode(qbuf.data().data()).decode()
        return f"<img src='data:image/png;base64,{b64}' width='12' height='12' style='vertical-align:middle;'> "
    except Exception as e:
        print(f"[Badge error] {platform}: {e}")
        return fallback

# ===================== EVENT FORMATTERS =====================
def fmt_raid(from_user, viewer_count):
    return (f"<span style='background-color:#9146FF22; border-left:3px solid #9146FF; padding:2px 6px;'>"
            f"🚨 <b style='color:#9146FF'>{from_user}</b> is raiding with "
            f"<b style='color:#FFD700'>{viewer_count}</b> viewers!</span>")

def fmt_sub(user, months, msg=""):
    base = (f"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>"
            f"⭐ <b style='color:#FFD700'>{user}</b> subscribed")
    if months and int(months) > 1:
        base += f" (<b>{months} months</b>)"
    if msg:
        base += f" — {msg}"
    return base + "</span>"

def fmt_subgift(gifter, recipient, months=""):
    return (f"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>"
            f"🎁 <b style='color:#FFD700'>{gifter}</b> gifted a sub to "
            f"<b style='color:#FFD700'>{recipient}</b>"
            + (f" ({months} months)" if months else "") + "</span>")

def fmt_subgift_bomb(gifter, count):
    return (f"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>"
            f"🎁 <b style='color:#FFD700'>{gifter}</b> gifted "
            f"<b style='color:#FFD700'>{count}</b> subs to the community!</span>")

def fmt_announcement(user, msg, color="PRIMARY"):
    color_map = {"PRIMARY": "#9146FF", "BLUE": "#4da6ff", "GREEN": "#00e5cb",
                 "ORANGE": "#ff9a00", "PURPLE": "#9146FF"}
    c = color_map.get(color.upper(), "#9146FF")
    return (f"<span style='background-color:{c}22; border-left:3px solid {c}; padding:2px 6px;'>"
            f"📢 <b style='color:{c}'>{user}</b>: {msg}</span>")

def fmt_bits(user, bits, msg=""):
    return (f"<span style='background-color:#ff69b422; border-left:3px solid #ff69b4; padding:2px 6px;'>"
            f"💎 <b style='color:#ff69b4'>{user}</b> cheered "
            f"<b style='color:#ff69b4'>{bits} bits</b>"
            + (f" — {msg}" if msg else "") + "</span>")

def fmt_first_chat(user, msg):
    return (f"<span style='background-color:#00e5cb22; border-left:3px solid #00e5cb; padding:2px 6px;'>"
            f"👋 <b style='color:#00e5cb'>First chat!</b> "
            f"<b style='color:#00e5cb'>{user}</b>: {msg}</span>")

def fmt_watch_streak(user, months):
    return (f"<span style='background-color:#ff8c0022; border-left:3px solid #ff8c00; padding:2px 6px;'>"
            f"🔥 <b style='color:#ff8c00'>{user}</b> has been watching for "
            f"<b style='color:#ff8c00'>{months} months</b> straight!</span>")

# ===================== ICON =====================
def get_icon_path():
    base = getattr(sys, '_MEIPASS', os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(base, "ChatGate.ico")

# ===================== SETTINGS =====================
SETTINGS_DEFAULTS = {
    "twitch_channel":     "piratesoftware",
    "yt_handle":          "",
    "kick_channel":       "",
    "tiktok_handle":      "",
    "mps":                3.0,
    "opacity":            100,
    "pos_x":              100, "pos_y": 100, "width": 400, "height": 600,
    "dark_mode":          True,
    "font_size":          22,
    "minimize_to_tray":   True,
    "combined_mps":       True,
    "metrics":            True,
    "bypass_broadcaster": "Normal",
    "bypass_mod":         "Normal",
    "bypass_vip":         "Normal",
    "bypass_sub":         "Normal",
    "bypass_yt_member":    "Normal",
    "bypass_yt_subscriber": "Normal",
    "bypass_kick_verified": "Normal",
    "bypass_tiktok_follower": "Normal",
    "always_block_words":  [],
    "volume_block_words":  [],
    "user_whitelist":      [],
    "user_blacklist":      [],
    "show_raids":          True,
    "show_subs":           True,
    "show_bits":           True,
    "show_announcements":  True,
    "show_first_chat":     False,
    "show_watch_streaks":  True,
    "launch_with_obs":     False,
    "show_link_previews":  True,
    "min_words": 0,
    "allow_questions": True,
    "tts_read_messages": False,
    "tts_min_words": 1,
    "tts_user_nicknames": [],
    "tts_user_blacklist": [],
}

def migrate_settings(raw):
    migrated = dict(SETTINGS_DEFAULTS)
    for k in SETTINGS_DEFAULTS:
        if k in raw: migrated[k] = raw[k]
    bool_map = {"mod": "bypass_mod", "vip": "bypass_vip", "sub": "bypass_sub"}
    for old_key, new_key in bool_map.items():
        if old_key in raw and new_key not in raw:
            migrated[new_key] = "Always" if raw[old_key] else "Normal"
    if "channel" in raw and "twitch_channel" not in raw:
        migrated["twitch_channel"] = raw["channel"]
    return migrated

def load_settings():
    os.makedirs(os.path.dirname(SETTINGS_FILE), exist_ok=True)
    if os.path.exists(SETTINGS_FILE):
        try:
            with open(SETTINGS_FILE, "r") as f:
                raw = json.load(f)
            migrated = migrate_settings(raw)
            if migrated != raw:
                with open(SETTINGS_FILE, "w") as f:
                    json.dump(migrated, f, indent=4)
            return migrated
        except Exception:
            pass
    return dict(SETTINGS_DEFAULTS)

def save_settings_to_file(data):
    os.makedirs(os.path.dirname(SETTINGS_FILE), exist_ok=True)
    with open(SETTINGS_FILE, "w") as f:
        json.dump(data, f, indent=4)

# ===================== VIDEO ID RESOLUTION =====================
# (Moved to youtube.py module)

# ===================== UPDATER THREAD =====================
class UpdateDownloadThread(QThread):
    """Downloads the installer in the background and reports progress."""
    progress  = pyqtSignal(int)   # 0-100
    finished  = pyqtSignal(str)   # path to downloaded installer
    error     = pyqtSignal(str)

    def __init__(self, url, dest_path):
        super().__init__()
        self.url       = url
        self.dest_path = dest_path

    def run(self):
        try:
            headers = {'User-Agent': 'Mozilla/5.0 (ChatGate-Updater)'}
            req = urllib.request.Request(self.url, headers=headers)
            with urllib.request.urlopen(req, timeout=30) as resp:
                total = int(resp.headers.get('Content-Length', 0))
                downloaded = 0
                chunk_size = 65536
                with open(self.dest_path, 'wb') as f:
                    while True:
                        chunk = resp.read(chunk_size)
                        if not chunk:
                            break
                        f.write(chunk)
                        downloaded += len(chunk)
                        if total > 0:
                            self.progress.emit(int(downloaded / total * 100))
            self.finished.emit(self.dest_path)
        except Exception as e:
            self.error.emit(str(e))

# ===================== BUBBLE WIDGET =====================
class BubbleWidget(QWidget):
    removed = pyqtSignal(str)

    def __init__(self, text, accent="#9146FF", parent=None):
        super().__init__(parent)
        self.text = text
        layout = QHBoxLayout(self)
        layout.setContentsMargins(6, 2, 4, 2)
        layout.setSpacing(4)
        lbl = QLabel(text)
        lbl.setStyleSheet("color: white; background: transparent; border: none; font-size: 12px;")
        btn = QPushButton("✕")
        btn.setFixedSize(16, 16)
        btn.setStyleSheet("""
            QPushButton { background: transparent; color: white; border: none; font-size: 10px; padding: 0; font-weight: bold; }
            QPushButton:hover { color: #ffaaaa; }
        """)
        btn.clicked.connect(lambda: self.removed.emit(self.text))
        layout.addWidget(lbl)
        layout.addWidget(btn)
        self.setStyleSheet(f"BubbleWidget {{ background-color: {accent}55; border: 1px solid {accent}99; border-radius: 10px; }}")
        self.setSizePolicy(QSizePolicy.Fixed, QSizePolicy.Fixed)

class BubbleList(QWidget):
    changed = pyqtSignal(list)

    def __init__(self, placeholder="Type and press Enter...", accent="#9146FF", validator=None, error_message="Invalid item", parent=None):
        super().__init__(parent)
        self.accent = accent
        self.validator = validator
        self.error_message = error_message
        self.items  = []
        outer = QVBoxLayout(self)
        outer.setContentsMargins(0, 0, 0, 0)
        outer.setSpacing(4)
        self.scroll = QScrollArea()
        self.scroll.setWidgetResizable(True)
        self.scroll.setMinimumHeight(70)
        self.scroll.setMaximumHeight(120)
        self.scroll.setHorizontalScrollBarPolicy(Qt.ScrollBarAlwaysOff)
        self.scroll.setVerticalScrollBarPolicy(Qt.ScrollBarAsNeeded)
        self.bubble_container = QWidget()
        self.bubble_layout    = QVBoxLayout(self.bubble_container)
        self.bubble_layout.setContentsMargins(4, 4, 4, 4)
        self.bubble_layout.setSpacing(4)
        self.bubble_layout.setAlignment(Qt.AlignTop)
        self.scroll.setWidget(self.bubble_container)
        self.input = QLineEdit()
        self.input.setPlaceholderText(placeholder)
        self.input.returnPressed.connect(self._add_from_input)
        outer.addWidget(self.scroll)
        outer.addWidget(self.input)

    def _add_from_input(self):
        text = self.input.text().strip()
        if not text:
            return
        if self.validator and not self.validator(text):
            QMessageBox.warning(self, "Invalid entry", self.error_message)
            return
        self.add_item(text)
        self.input.clear()

    def add_item(self, text):
        if text in self.items: return
        self.items.append(text)
        bubble = BubbleWidget(text, self.accent)
        bubble.removed.connect(self._remove_item)
        self.bubble_layout.addWidget(bubble)
        QTimer.singleShot(50, lambda: self.scroll.verticalScrollBar().setValue(
            self.scroll.verticalScrollBar().maximum()))
        self.changed.emit(list(self.items))

    def _remove_item(self, text):
        if text in self.items: self.items.remove(text)
        for i in range(self.bubble_layout.count()):
            item = self.bubble_layout.itemAt(i)
            if item and isinstance(item.widget(), BubbleWidget) and item.widget().text == text:
                w = item.widget()
                self.bubble_layout.removeWidget(w)
                w.deleteLater()
                break
        self.changed.emit(list(self.items))

    def set_items(self, items):
        for text in items: self.add_item(text)

    def get_items(self):
        return list(self.items)

    def update_accent(self, accent):
        self.accent = accent

# ===================== CLICKABLE LABEL =====================
class ClickableLabel(QLabel):
    """A QLabel that emits a clicked signal when pressed."""
    clicked = pyqtSignal()

    def mousePressEvent(self, event):
        if event.button() == Qt.LeftButton:
            self.clicked.emit()
        super().mousePressEvent(event)

# ===================== TOOLTIP BUTTON =====================
def make_tooltip_btn(tip_text, accent="#9146FF"):
    btn = QPushButton("?")
    btn.setFixedSize(18, 18)
    btn.setToolTip(tip_text)
    btn.setStyleSheet(f"""
        QPushButton {{ background: #464649; color: #efeff1; border-radius: 9px; font-size: 10px; font-weight: bold; padding: 0; border: none; }}
        QPushButton:hover {{ background: {accent}; }}
    """)
    btn.setCursor(QCursor(Qt.WhatsThisCursor))
    return btn

# ===================== IRC THREAD =====================
# (Moved to twitch.py module)


# ===================== MAIN CONTROLLER =====================
class ChatGateMain(QWidget):
    def __init__(self):
        super().__init__()
        self.settings    = load_settings()
        self._loading_settings = True
        self.dark_mode   = self.settings.get("dark_mode", True)
        self.setWindowTitle("ChatGate")
        self.resize(500, 800)

        self.overlay         = ChatOverlay()
        self.overlay_active  = False
        self.irc             = None
        self.yt              = None
        self.kick            = None
        self.tiktok          = None
        self._current_accent = ACCENT[TAB_TWITCH]
        
        # TTS Worker setup
        self.tts_worker = TTSWorker()
        self.tts_worker.start()

        self._irc_reconnect_attempt = 0
        self._irc_reconnect_timer   = QTimer()
        self._irc_reconnect_timer.setSingleShot(True)
        self._irc_reconnect_timer.timeout.connect(self._do_irc_reconnect)
        self._last_twitch_channel   = ""
        
        try:
            from PyQt5.QtCore import pyqtSignal, QObject
            class _EmoteSignal(QObject):
                sig = pyqtSignal(int, int)
            _es = _EmoteSignal()
            global emote_progress
            emote_progress = _es.sig
            emote_progress.connect(self._on_emote_progress)
            print("[ChatGate] Connected to emote_progress signal")
        except Exception as e:
            print(f"[ChatGate] Error connecting emote_progress: {e}")

        self._yt_reconnect_attempt  = 0
        self._yt_reconnect_timer    = QTimer()
        self._yt_reconnect_timer.setSingleShot(True)
        self._yt_reconnect_timer.timeout.connect(self._do_yt_reconnect)
        self._last_yt_handle        = ""

        self._kick_reconnect_attempt = 0
        self._kick_reconnect_timer   = QTimer()
        self._kick_reconnect_timer.setSingleShot(True)
        self._kick_reconnect_timer.timeout.connect(self._do_kick_reconnect)
        self._last_kick_channel      = ""

        self._tiktok_reconnect_attempt = 0
        self._tiktok_reconnect_timer   = QTimer()
        self._tiktok_reconnect_timer.setSingleShot(True)
        self._tiktok_reconnect_timer.timeout.connect(self._do_tiktok_reconnect)
        self._last_tiktok_handle       = ""

        self._twitch_mps     = 0.0
        self._yt_mps         = 0.0
        self._kick_mps       = 0.0
        self._tiktok_mps     = 0.0
        self._latest_tag     = None
        self._latest_url     = None
        self._download_thread = None
        # Buffer for incoming stats; UI updates are throttled to once/sec
        self._pending_mps = {"twitch": 0.0, "youtube": 0.0, "kick": 0.0, "tiktok": 0.0}
        self._pending_filtering = {"twitch": False, "youtube": False, "kick": False, "tiktok": False}
        self._mps_ui_timer = QTimer()
        self._mps_ui_timer.timeout.connect(self._flush_mps_ui)
        self._mps_ui_timer.start(1000)

        self.overlay.move(self.settings.get("pos_x", 100), self.settings.get("pos_y", 100))
        self.overlay.resize(self.settings.get("width", 400), self.settings.get("height", 600))
        self.overlay.show_link_previews = self.settings.get("show_link_previews", True)

        self.init_ui()
        self.apply_theme()
        self.register_hotkey()
        self.sync_overlay()
        self.init_tray()

        QTimer.singleShot(100,  self._set_win32_icon)
        QTimer.singleShot(1000, self.check_for_updates)

    def _get_event_flags(self):
        return {
            "show_raids":         self.show_raids_check.isChecked(),
            "show_subs":          self.show_subs_check.isChecked(),
            "show_bits":          self.show_bits_check.isChecked(),
            "show_announcements": self.show_ann_check.isChecked(),
            "show_first_chat":    self.show_first_check.isChecked(),
            "show_watch_streaks": self.show_streak_check.isChecked(),
        }

    def save_settings(self):
        data = {
            "twitch_channel":     self.twitch_input.text(),
            "yt_handle":          self.yt_input.text(),
            "kick_channel":       self.kick_input.text(),
            "tiktok_handle":      self.tiktok_input.text(),
            "mps":                self.mps_spin.value(),
            "opacity":            self.alpha_slider.value(),
            "pos_x":              self.overlay.x(),
            "pos_y":              self.overlay.y(),
            "width":              self.overlay.width(),
            "height":             self.overlay.height(),
            "dark_mode":          self.dark_mode,
            "font_size":          self.font_spin.value(),
            "minimize_to_tray":   self.minimize_to_tray_check.isChecked(),
            "combined_mps":       self.combined_mps_check.isChecked(),
            "metrics":           self.metric.isChecked(),
        "launch_with_obs":   False,
            "bypass_broadcaster": self.bp_broadcaster.currentText(),
            "bypass_mod":         self.bp_mod.currentText(),
            "bypass_vip":         self.bp_vip.currentText(),
            "bypass_sub":         self.bp_sub.currentText(),
            "bypass_yt_member":    self.bp_yt_member.currentText(),
            "bypass_yt_subscriber": self.bp_yt_subscriber.currentText(),
            "bypass_kick_verified": self.bp_kick_verified.currentText(),
            "bypass_tiktok_follower": self.bp_tiktok_follower.currentText(),

            "always_block_words": self.always_block_list.get_items(),
            "volume_block_words": self.volume_block_list.get_items(),
            "user_whitelist":     self.user_whitelist.get_items(),
            "user_blacklist":     self.user_blacklist.get_items(),
            "tts_user_nicknames": self.tts_nickname_list.get_items() if hasattr(self, 'tts_nickname_list') else self.settings.get('tts_user_nicknames', []),
            "tts_user_blacklist": self.tts_user_blacklist.get_items() if hasattr(self, 'tts_user_blacklist') else self.settings.get('tts_user_blacklist', []),
            "show_link_previews": self.show_link_previews_check.isChecked(),
            "min_words":          self.min_words_spin.value() if hasattr(self, 'min_words_spin') else self.settings.get('min_words', 0),
            "allow_questions":    self.allow_questions_check.isChecked() if hasattr(self, 'allow_questions_check') else self.settings.get('allow_questions', True),
            "tts_read_messages":  self.read_messages_check.isChecked() if hasattr(self, 'read_messages_check') else False,
            "tts_min_words":      self.read_min_words_spin.value() if hasattr(self, 'read_min_words_spin') else 1,
            **self._get_event_flags(),
        }
        save_settings_to_file(data)

    def _get_twitch_bypass(self):
        return {
            "broadcaster": self.bp_broadcaster.currentText(),
            "mod":         self.bp_mod.currentText(),
            "vip":         self.bp_vip.currentText(),
            "sub":         self.bp_sub.currentText(),
        }

    def _get_filters(self):
        return {
            "always_block_words": self.always_block_list.get_items(),
            "volume_block_words": self.volume_block_list.get_items(),
            "user_whitelist":     self.user_whitelist.get_items(),
            "user_blacklist":     self.user_blacklist.get_items(),
            "min_words":          self.min_words_spin.value() if hasattr(self, 'min_words_spin') else self.settings.get('min_words', 0),
            "allow_questions":    self.allow_questions_check.isChecked() if hasattr(self, 'allow_questions_check') else self.settings.get('allow_questions', True),
        }

    def apply_theme(self, accent=None):
        if accent is None: accent = self._current_accent
        self._current_accent = accent
        self.setStyleSheet(get_theme(self.dark_mode, accent))
        self.theme_btn.setText("☀ Light Mode" if self.dark_mode else "☾ Dark Mode")



    def toggle_theme(self):
        self.dark_mode = not self.dark_mode
        self.apply_theme()
        self.save_settings()

    def _on_tts_toggle(self):
        self.settings["tts_read_messages"] = self.read_messages_check.isChecked()
        self.save_settings()

    def _on_tts_min_words_changed(self, value):
        self.settings["tts_min_words"] = value
        self.save_settings()

    def _validate_tts_nickname(self, text):
        if ":" not in text:
            return False
        user, nick = text.split(":", 1)
        return bool(user.strip()) and bool(nick.strip())

    def _get_tts_username(self, username):
        raw_nicknames = self.settings.get("tts_user_nicknames", [])
        mapping = {}
        for entry in raw_nicknames:
            if ":" in entry:
                user, nick = entry.split(":", 1)
                mapping[user.strip().lower()] = nick.strip()
        return mapping.get(username.strip().lower(), username)

    def _on_link_previews_changed(self):
        enabled = self.show_link_previews_check.isChecked()
        self.overlay.show_link_previews = enabled
        self.save_settings()

    def _on_tab_changed(self, index):
        if not hasattr(self, 'theme_btn'): return
        accent = ACCENT.get(index, "#9146FF")
        self.apply_theme(accent)
        for bl in [self.always_block_list, self.volume_block_list,
                   self.user_whitelist, self.user_blacklist, self.tts_nickname_list]:
            bl.update_accent(accent)

    def init_tray(self):
        icon = QIcon(get_icon_path())
        self.setWindowIcon(icon)
        self.tray = QSystemTrayIcon(icon, self)
        self.tray.setToolTip("ChatGate")
        menu = QMenu()
        for label, slot in [
            ("Show Controller", self.restore_from_tray),
            ("Toggle Overlay",  self._hotkey_toggle),
            (None, None),
            ("Quit",            self.quit_app),
        ]:
            if label is None: menu.addSeparator()
            else:
                a = QAction(label, self); a.triggered.connect(slot); menu.addAction(a)
        self.tray.setContextMenu(menu)
        self.tray.activated.connect(
            lambda r: self.restore_from_tray() if r == QSystemTrayIcon.DoubleClick else None)
        self.tray.show()

    def restore_from_tray(self):
        self.showNormal(); self.activateWindow(); self.raise_()

    def quit_app(self):
        """Properly shut down all threads and close the application"""
        self._stop_all_threads()
        self.overlay.hide()
        self.tray.hide()
        QApplication.quit()

    def _stop_all_threads(self):
        """Stop all chat threads gracefully"""
        if self.irc is not None and self.irc.is_running:
            self.irc.is_running = False
            try:
                self.irc.wait(timeout=2000)
            except:
                pass
        if self.yt is not None and self.yt.is_running:
            self.yt.is_running = False
            try:
                self.yt.wait(timeout=2000)
            except:
                pass
        if self.kick is not None and self.kick.is_running:
            self.kick.is_running = False
            try:
                self.kick.wait(timeout=2000)
            except:
                pass
        if self.tiktok is not None and self.tiktok.is_running:
            self.tiktok.is_running = False
            try:
                self.tiktok.wait(timeout=2000)
            except:
                pass

    def closeEvent(self, event):
        if self.minimize_to_tray_check.isChecked():
            event.ignore()
            self.hide()
            self.tray.showMessage("ChatGate",
                "Running in the background. Double-click the tray icon to restore.",
                QSystemTrayIcon.Information, 2000)
        else:
            # User wants to close, so shut everything down
            if self.tts_worker:
                self.tts_worker.stop()
            self._stop_all_threads()
            self.overlay.hide()
            self.tray.hide()
            event.accept()
            QApplication.quit()

    def _set_win32_icon(self):
        try:
            ico = get_icon_path()
            if not os.path.exists(ico): return
            hicon = ctypes.windll.user32.LoadImageW(None, ico, 1, 0, 0, 0x0010 | 0x0040)
            hwnd  = int(self.winId())
            ctypes.windll.user32.SendMessageW(hwnd, 0x0080, 0, hicon)
            ctypes.windll.user32.SendMessageW(hwnd, 0x0080, 1, hicon)
        except Exception:
            pass

    def init_ui(self):
        layout = QVBoxLayout(self)
        layout.setContentsMargins(16, 16, 16, 16)
        layout.setSpacing(10)

        header = QHBoxLayout()
        self.ver_label = ClickableLabel(f"v{CURRENT_VERSION}")
        self.ver_label.setCursor(QCursor(Qt.PointingHandCursor))
        self.ver_label.clicked.connect(self._on_update_clicked)
        hotkey_lbl = QLabel("Ctrl+Shift+O — Toggle Overlay")
        hotkey_lbl.setStyleSheet("color: #666; font-size: 11px;")
        self.mps_label = QLabel("MPS: 0.0")
        header.addWidget(self.ver_label); header.addStretch()
        header.addWidget(hotkey_lbl);    header.addStretch()
        header.addWidget(self.mps_label)
        layout.addLayout(header)

        bw_label = QLabel("⚠ Game must run in Borderless Windowed mode for overlay to appear on top.")
        bw_label.setStyleSheet("color: #888; font-size: 10px;")
        bw_label.setWordWrap(True)
        layout.addWidget(bw_label)

        self.tabs = QTabWidget()
        self.tabs.currentChanged.connect(self._on_tab_changed)
        self.tabs.addTab(self._build_twitch_tab(),  "Twitch")
        self.tabs.addTab(self._build_youtube_tab(), "YouTube")
        self.tabs.addTab(self._build_kick_tab(),    "Kick")
        self.tabs.addTab(self._build_tiktok_tab(),  "TikTok")
        self.tabs.addTab(self._build_customize_tab(), "Customize")
        layout.addWidget(self.tabs)

        layout.addWidget(self._hline())

        self.move_btn = QPushButton("UNLOCK OVERLAY TO MOVE")
        self.move_btn.setCheckable(True)
        self.move_btn.toggled.connect(self.toggle_move_mode)
        layout.addWidget(self.move_btn)

        opacity_row = QHBoxLayout()
        opacity_row.addWidget(QLabel("<b>OPACITY</b>"))
        opacity_row.addWidget(make_tooltip_btn(
            "Controls how transparent the chat overlay background is.\n"
            "100 = fully opaque, 10 = nearly invisible."))
        opacity_row.addStretch()
        layout.addLayout(opacity_row)
        self.alpha_slider = QSlider(Qt.Horizontal)
        self.alpha_slider.setRange(10, 100)
        self.alpha_slider.setValue(self.settings["opacity"])
        self.alpha_slider.valueChanged.connect(self.sync_overlay)
        layout.addWidget(self.alpha_slider)

        fm_row = QHBoxLayout()
        self.font_spin = QSpinBox()
        self.font_spin.setRange(12, 60)
        self.font_spin.setValue(self.settings["font_size"])
        self.font_spin.valueChanged.connect(self.sync_overlay)
        self.mps_spin = QDoubleSpinBox()
        self.mps_spin.setRange(0.1, 25.0)
        self.mps_spin.setValue(self.settings["mps"])
        self.mps_spin.valueChanged.connect(self.save_settings)
        fm_row.addWidget(QLabel("Font:")); fm_row.addWidget(self.font_spin)
        fm_row.addWidget(make_tooltip_btn("Font size of messages in the overlay."))
        fm_row.addSpacing(12)
        fm_row.addWidget(QLabel("MPS Limit:")); fm_row.addWidget(self.mps_spin)
        fm_row.addWidget(make_tooltip_btn(
            "Messages Per Second threshold.\n"
            "When chat exceeds this speed, the filter activates."))
        fm_row.addStretch()
        layout.addLayout(fm_row)

        cmps_row = QHBoxLayout()
        self.combined_mps_check = QCheckBox("Combined MPS calculation")
        self.combined_mps_check.setChecked(self.settings.get("combined_mps", True))
        self.combined_mps_check.stateChanged.connect(self.save_settings)
        cmps_row.addWidget(self.combined_mps_check)
        cmps_row.addWidget(make_tooltip_btn(
            "Combined: all platforms share one MPS pool.\n"
            "Separated: each platform tracks its own speed."))
        cmps_row.addStretch()
        layout.addLayout(cmps_row)

        bottom_row = QHBoxLayout()
        self.minimize_to_tray_check = QCheckBox("Minimize to tray on close")
        self.minimize_to_tray_check.setChecked(self.settings.get("minimize_to_tray", True))
        self.minimize_to_tray_check.stateChanged.connect(self.save_settings)

        self.launch_with_obs_check = QCheckBox("Launch with OBS")
        checked = self.settings.get("launch_with_obs", False)
        self.launch_with_obs_check.setChecked(False)
        self.launch_with_obs_check.hide()
        self._loading_settings = False

        self.theme_btn = QPushButton("")
        self.theme_btn.clicked.connect(self.toggle_theme)
        bottom_row.addWidget(self.minimize_to_tray_check); bottom_row.addStretch()
        bottom_row.addStretch()
        bottom_row.addWidget(self.theme_btn)
        layout.addLayout(bottom_row)

    def _hline(self):
        line = QFrame(); line.setFrameShape(QFrame.HLine)
        line.setStyleSheet("color: #464649;")
        return line

    def _bypass_combo(self, setting_key):
        cb = QComboBox(); cb.addItems(BYPASS_OPTIONS)
        cb.setCurrentText(self.settings.get(setting_key, "Normal"))
        cb.currentTextChanged.connect(self.save_settings)
        return cb

    def _build_twitch_tab(self):
        tab = QWidget()
        lay = QVBoxLayout(tab)
        lay.setContentsMargins(10, 10, 10, 10)
        lay.setSpacing(8)

        row = QHBoxLayout()
        self.twitch_input = QLineEdit(self.settings.get("twitch_channel", ""))
        self.twitch_input.setPlaceholderText("Channel name")
        self.twitch_input.textChanged.connect(self.save_settings)
        self.twitch_connect_btn = QPushButton("CONNECT")
        self.twitch_connect_btn.clicked.connect(self.start_twitch)
        row.addWidget(self.twitch_input); row.addWidget(self.twitch_connect_btn)
        lay.addLayout(row)

        self.twitch_status = QLabel("OFFLINE")
        self.twitch_status.setStyleSheet("font-weight: bold; color: #888;")
        lay.addWidget(self.twitch_status)
        
        self.twitch_emote_progress = QProgressBar()
        self.twitch_emote_progress.setMaximum(100)
        self.twitch_emote_progress.setValue(0)
        self.twitch_emote_progress.setTextVisible(True)
        self.twitch_emote_progress.setFixedHeight(25)
        self.twitch_emote_progress.setStyleSheet("""
            QProgressBar {
                border: 2px solid #9146FF;
                border-radius: 5px;
                text-align: center;
                background-color: #333;
                color: white;
            }
            QProgressBar::chunk {
                background-color: #9146FF;
                border-radius: 3px;
            }
        """)
        self.twitch_emote_progress.hide()
        lay.addWidget(self.twitch_emote_progress)
        
        lay.addWidget(self._hline())

        bh = QHBoxLayout()
        bh.addWidget(QLabel("<b>ALLOW MESSAGES</b>"))
        bh.addWidget(make_tooltip_btn(
            "Always: always show regardless of filter.\n"
            "Normal: goes through MPS filter.\nNever: always hidden."))
        bh.addStretch()
        lay.addLayout(bh)

        self.bp_broadcaster = self._bypass_combo("bypass_broadcaster")
        self.bp_mod         = self._bypass_combo("bypass_mod")
        self.bp_vip         = self._bypass_combo("bypass_vip")
        self.bp_sub         = self._bypass_combo("bypass_sub")

        for label, combo in [("Broadcaster:", self.bp_broadcaster), ("Mods:", self.bp_mod),
                              ("VIPs:", self.bp_vip), ("Subs:", self.bp_sub)]:
            r = QHBoxLayout(); lbl = QLabel(label); lbl.setFixedWidth(90)
            r.addWidget(lbl); r.addWidget(combo); r.addStretch(); lay.addLayout(r)

        lay.addWidget(self._hline())

        ev_group = QGroupBox("Channel Events")
        ev_lay   = QVBoxLayout(ev_group)
        ev_lay.setSpacing(6)

        def ev_check(label, key, default=True):
            cb = QCheckBox(label)
            cb.setChecked(self.settings.get(key, default))
            cb.stateChanged.connect(self.save_settings)
            return cb

        self.show_raids_check  = ev_check("Show Raids",                     "show_raids")
        self.show_subs_check   = ev_check("Show Subs / Resubs / Gift Subs", "show_subs")
        self.show_bits_check   = ev_check("Show Bits / Cheers",             "show_bits")
        self.show_ann_check    = ev_check("Show Announcements",             "show_announcements")
        self.show_streak_check = ev_check("Show Watch Streaks",             "show_watch_streaks")
        self.show_first_check  = ev_check("Highlight First-Time Chatters",  "show_first_chat", default=False)

        for cb in [self.show_raids_check, self.show_subs_check, self.show_bits_check,
                   self.show_ann_check, self.show_streak_check, self.show_first_check]:
            ev_lay.addWidget(cb)

        lay.addWidget(ev_group)
        lay.addStretch()
        
        # Disconnect button
        self.twitch_disconnect_btn = QPushButton("DISCONNECT")
        self.twitch_disconnect_btn.setStyleSheet("background-color: #ff4444; color: white; font-weight: bold;")
        self.twitch_disconnect_btn.clicked.connect(self._disconnect_twitch)
        self.twitch_disconnect_btn.setEnabled(False)
        lay.addWidget(self.twitch_disconnect_btn)
        
        return tab

    def _build_youtube_tab(self):
        tab = QWidget()
        lay = QVBoxLayout(tab)
        lay.setContentsMargins(10, 10, 10, 10)
        lay.setSpacing(8)

        row = QHBoxLayout()
        self.yt_input = QLineEdit(self.settings.get("yt_handle", ""))
        self.yt_input.setPlaceholderText("@handle, URL, or video ID")
        self.yt_input.textChanged.connect(self.save_settings)
        self.yt_connect_btn = QPushButton("CONNECT")
        self.yt_connect_btn.clicked.connect(self.start_youtube)
        row.addWidget(self.yt_input); row.addWidget(self.yt_connect_btn)
        lay.addLayout(row)

        self.yt_status = QLabel("OFFLINE")
        self.yt_status.setStyleSheet("font-weight: bold; color: #888;")
        lay.addWidget(self.yt_status)
        lay.addWidget(self._hline())

        bh = QHBoxLayout()
        bh.addWidget(QLabel("<b>ALLOW MESSAGES</b>"))
        bh.addWidget(make_tooltip_btn(
            "Always: member messages always show.\n"
            "Normal: members go through the MPS filter.\nNever: member messages are always hidden.",
            accent="#FF0000"))
        bh.addStretch()
        lay.addLayout(bh)

        self.bp_yt_member = self._bypass_combo("bypass_yt_member")
        r = QHBoxLayout(); lbl = QLabel("Members:"); lbl.setFixedWidth(90)
        r.addWidget(lbl); r.addWidget(self.bp_yt_member); r.addStretch()
        lay.addLayout(r)

        self.bp_yt_subscriber = self._bypass_combo("bypass_yt_subscriber")
        r = QHBoxLayout(); lbl = QLabel("Subscribers:"); lbl.setFixedWidth(90)
        r.addWidget(lbl); r.addWidget(self.bp_yt_subscriber); r.addStretch()
        lay.addLayout(r)

        if not YT_AVAILABLE:
            msg  = f"⚠ YouTube unavailable: {YT_ERROR}" if YT_ERROR else "⚠ chat-downloader not installed."
            warn = QLabel(msg)
            warn.setStyleSheet("color: #ff4444;")
            warn.setWordWrap(True)
            lay.addWidget(warn)
            self.yt_connect_btn.setEnabled(False)

        lay.addStretch()
        
        # Disconnect button
        self.yt_disconnect_btn = QPushButton("DISCONNECT")
        self.yt_disconnect_btn.setStyleSheet("background-color: #ff4444; color: white; font-weight: bold;")
        self.yt_disconnect_btn.clicked.connect(self._disconnect_youtube)
        self.yt_disconnect_btn.setEnabled(False)
        lay.addWidget(self.yt_disconnect_btn)
        
        return tab

    def _build_kick_tab(self):
        tab = QWidget()
        lay = QVBoxLayout(tab)
        lay.setContentsMargins(10, 10, 10, 10)
        lay.setSpacing(8)

        row = QHBoxLayout()
        self.kick_input = QLineEdit(self.settings.get("kick_channel", ""))
        self.kick_input.setPlaceholderText("Channel name")
        self.kick_input.textChanged.connect(self.save_settings)
        self.kick_connect_btn = QPushButton("CONNECT")
        self.kick_connect_btn.clicked.connect(self.start_kick)
        row.addWidget(self.kick_input); row.addWidget(self.kick_connect_btn)
        lay.addLayout(row)

        self.kick_status = QLabel("OFFLINE")
        self.kick_status.setStyleSheet("font-weight: bold; color: #888;")
        lay.addWidget(self.kick_status)
        lay.addWidget(self._hline())

        bh = QHBoxLayout()
        bh.addWidget(QLabel("<b>ALLOW MESSAGES</b>"))
        bh.addWidget(make_tooltip_btn(
            "Always: verified messages always show.\n"
            "Normal: verified go through the MPS filter.\nNever: verified messages are always hidden.",
            accent="#00D084"))
        bh.addStretch()
        lay.addLayout(bh)

        self.bp_kick_verified = self._bypass_combo("bypass_kick_verified")
        r = QHBoxLayout(); lbl = QLabel("Verified:"); lbl.setFixedWidth(90)
        r.addWidget(lbl); r.addWidget(self.bp_kick_verified); r.addStretch()
        lay.addLayout(r)

        if not KICK_AVAILABLE:
            msg  = f"⚠ Kick unavailable: {KICK_ERROR}" if KICK_ERROR else "⚠ Kick support not available."
            warn = QLabel(msg)
            warn.setStyleSheet("color: #ff4444;")
            warn.setWordWrap(True)
            lay.addWidget(warn)
            self.kick_connect_btn.setEnabled(False)

        lay.addStretch()
        
        # Disconnect button
        self.kick_disconnect_btn = QPushButton("DISCONNECT")
        self.kick_disconnect_btn.setStyleSheet("background-color: #ff4444; color: white; font-weight: bold;")
        self.kick_disconnect_btn.clicked.connect(self._disconnect_kick)
        self.kick_disconnect_btn.setEnabled(False)
        lay.addWidget(self.kick_disconnect_btn)
        
        return tab

    def _build_tiktok_tab(self):
        tab = QWidget()
        lay = QVBoxLayout(tab)
        lay.setContentsMargins(10, 10, 10, 10)
        lay.setSpacing(8)

        row = QHBoxLayout()
        self.tiktok_input = QLineEdit(self.settings.get("tiktok_handle", ""))
        self.tiktok_input.setPlaceholderText("@handle")
        self.tiktok_input.textChanged.connect(self.save_settings)
        self.tiktok_connect_btn = QPushButton("CONNECT")
        self.tiktok_connect_btn.clicked.connect(self.start_tiktok)
        row.addWidget(self.tiktok_input); row.addWidget(self.tiktok_connect_btn)
        lay.addLayout(row)

        self.tiktok_status = QLabel("OFFLINE")
        self.tiktok_status.setStyleSheet("font-weight: bold; color: #888;")
        lay.addWidget(self.tiktok_status)
        lay.addWidget(self._hline())

        bh = QHBoxLayout()
        bh.addWidget(QLabel("<b>ALLOW MESSAGES</b>"))
        bh.addWidget(make_tooltip_btn(
            "Always: follower messages always show.\n"
            "Normal: followers go through the MPS filter.\nNever: follower messages are always hidden.",
            accent="#000000"))
        bh.addStretch()
        lay.addLayout(bh)

        self.bp_tiktok_follower = self._bypass_combo("bypass_tiktok_follower")
        r = QHBoxLayout(); lbl = QLabel("Followers:"); lbl.setFixedWidth(90)
        r.addWidget(lbl); r.addWidget(self.bp_tiktok_follower); r.addStretch()
        lay.addLayout(r)

        if not TT_AVAILABLE:
            msg  = f"⚠ TikTok unavailable: {TT_ERROR}" if TT_ERROR else "⚠ TikTok support not available."
            warn = QLabel(msg)
            warn.setStyleSheet("color: #ff4444;")
            warn.setWordWrap(True)
            lay.addWidget(warn)
            self.tiktok_connect_btn.setEnabled(False)

        lay.addStretch()
        
        # Disconnect button
        self.tiktok_disconnect_btn = QPushButton("DISCONNECT")
        self.tiktok_disconnect_btn.setStyleSheet("background-color: #ff4444; color: white; font-weight: bold;")
        self.tiktok_disconnect_btn.clicked.connect(self._disconnect_tiktok)
        self.tiktok_disconnect_btn.setEnabled(False)
        lay.addWidget(self.tiktok_disconnect_btn)
        
        return tab

    def _build_customize_tab(self):
        tab = QWidget()
        lay = QVBoxLayout(tab)
        lay.setContentsMargins(10, 10, 10, 10)
        lay.setSpacing(10)
        accent = self._current_accent

        # Customize controls: minimum words and question passthrough
        h = QHBoxLayout()
        h.addWidget(QLabel("<b>MESSAGE CUSTOMIZATION</b>"))
        h.addWidget(make_tooltip_btn(
            "Controls for message-length gating and question passthrough."))
        h.addStretch()
        lay.addLayout(h)

        row = QHBoxLayout()
        self.min_words_spin = QSpinBox()
        self.min_words_spin.setRange(0, 50)
        self.min_words_spin.setValue(self.settings.get("min_words", 0))
        self.min_words_spin.valueChanged.connect(self.save_settings)
        row.addWidget(QLabel("Min words:"))
        row.addWidget(self.min_words_spin)
        row.addWidget(make_tooltip_btn(
            "Minimum number of words a message must have to bypass the gate."))
        row.addStretch()
        lay.addLayout(row)

        self.allow_questions_check = QCheckBox("Allow questions through (start with question word or contain '?')")
        self.allow_questions_check.setChecked(self.settings.get("allow_questions", True))
        self.allow_questions_check.stateChanged.connect(self.save_settings)
        lay.addWidget(self.allow_questions_check)
        lay.addWidget(self._hline())

        # TEXT-TO-SPEECH section
        h = QHBoxLayout()
        h.addWidget(QLabel("<b>TEXT-TO-SPEECH</b>"))
        h.addWidget(make_tooltip_btn(
            "Read messages aloud using text-to-speech.\n"
            "Format: '[username] said, [message]'"))
        h.addStretch()
        lay.addLayout(h)

        self.read_messages_check = QCheckBox("Read messages aloud")
        self.read_messages_check.setChecked(self.settings.get("tts_read_messages", False))
        self.read_messages_check.stateChanged.connect(self._on_tts_toggle)
        lay.addWidget(self.read_messages_check)

        row = QHBoxLayout()
        row.addWidget(QLabel("Minimum words:"))
        self.read_min_words_spin = QSpinBox()
        self.read_min_words_spin.setRange(1, 100)
        self.read_min_words_spin.setValue(self.settings.get("tts_min_words", 1))
        self.read_min_words_spin.valueChanged.connect(self._on_tts_min_words_changed)
        row.addWidget(self.read_min_words_spin)
        row.addWidget(make_tooltip_btn(
            "Only read messages with at least this many words."))
        row.addStretch()
        lay.addLayout(row)

        h = QHBoxLayout()
        h.addWidget(QLabel("<b>TTS NICKNAME OVERRIDES</b>"))
        h.addWidget(make_tooltip_btn(
            "Replace the username spoken by TTS. Use format: username:nickname"))
        h.addStretch()
        lay.addLayout(h)

        self.tts_nickname_list = BubbleList(
            "username:nickname", accent,
            validator=self._validate_tts_nickname,
            error_message="Nicknames must use the format username:nickname, e.g. s0ur:sour"
        )
        self.tts_nickname_list.set_items(self.settings.get("tts_user_nicknames", []))
        self.tts_nickname_list.changed.connect(lambda _: self.save_settings())
        lay.addWidget(self.tts_nickname_list)

        h = QHBoxLayout()
        h.addWidget(QLabel("<b>TTS BLOCKED USERS</b>"))
        h.addWidget(make_tooltip_btn(
            "These users will never be read by TTS, even if their messages appear in chat."))
        h.addStretch()
        lay.addLayout(h)

        self.tts_user_blacklist = BubbleList("Type and press Enter...", accent)
        self.tts_user_blacklist.set_items(self.settings.get("tts_user_blacklist", []))
        self.tts_user_blacklist.changed.connect(lambda _: self.save_settings())
        lay.addWidget(self.tts_user_blacklist)
        lay.addWidget(self._hline())

        for header_text, tip, attr, setting_key in [
            ("<b>ALWAYS BLOCK MESSAGES CONTAINING THESE WORDS</b>",
             "Messages containing any of these words will NEVER appear in the overlay.",
             "always_block_list", "always_block_words"),
            ("<b>BLOCK MESSAGES WITH THESE WORDS WHEN THE FILTER IS ACTIVE</b>",
             "Blocked only when the filter is active (chat exceeds MPS limit).",
             "volume_block_list", "volume_block_words"),
            ("<b>NEVER BLOCK MESSAGES FROM THESE USERS</b>",
             "These users always get through, bypassing all filters.",
             "user_whitelist", "user_whitelist"),
            ("<b>ALWAYS BLOCK MESSAGES FROM THESE USERS</b>",
             "These users are never shown, regardless of any other settings.",
             "user_blacklist", "user_blacklist"),
        ]:
            h = QHBoxLayout()
            h.addWidget(QLabel(header_text))
            h.addWidget(make_tooltip_btn(tip))
            h.addStretch()
            lay.addLayout(h)
            bl = BubbleList("Type and press Enter...", accent)
            bl.set_items(self.settings.get(setting_key, []))
            bl.changed.connect(lambda _: self.save_settings())
            setattr(self, attr, bl)
            lay.addWidget(bl)
            lay.addWidget(self._hline())

        # Link previews checkbox
        self.show_link_previews_check = QCheckBox("Show Link Previews (fetches metadata from URLs)")
        self.show_link_previews_check.setChecked(self.settings.get("show_link_previews", True))
        self.show_link_previews_check.stateChanged.connect(self._on_link_previews_changed)
        lay.addWidget(self.show_link_previews_check)

        # Metrics checkbox
        self.metric = QCheckBox("Enable Metrics")
        self.metric.setChecked(self.settings.get("metrics", True))
        self.metric.stateChanged.connect(self.save_settings)
        lay.addWidget(self.metric)

        lay.addStretch()
        return tab

    def sync_overlay(self):
        opacity = self.alpha_slider.value() / 100.0
        self.overlay.setWindowOpacity(opacity)
        self.overlay.update_style(self.font_spin.value(), opacity)
        self.overlay.resize(self.settings.get("width", 400), self.overlay.height())
        self.save_settings()

    def toggle_move_mode(self, unlocked):
        self.move_btn.setText("LOCK POSITION" if unlocked else "UNLOCK OVERLAY TO MOVE")
        self.overlay.set_click_through(not unlocked)
        if unlocked: self.overlay.show()
        else:        self.save_settings()

    def register_hotkey(self):
        try:
            ctypes.windll.user32.RegisterHotKey(
                int(self.winId()), HOTKEY_ID, 0x0002 | 0x0004, ord("O"))
        except: pass

    def _hotkey_toggle(self):
        self.overlay_active = not self.overlay_active
        self.overlay.show() if self.overlay_active else self.overlay.hide()
        if self.overlay_active: self.overlay.set_click_through(True)

    def nativeEvent(self, eventType, message):
        msg = wintypes.MSG.from_address(int(message))
        if msg.message == WM_HOTKEY:
            self._hotkey_toggle(); return True, 0
        return super().nativeEvent(eventType, message)

    def start_twitch(self):
        self.save_settings()
        self._irc_reconnect_attempt = 0
        self._last_twitch_channel   = self.twitch_input.text().strip()
        self._irc_reconnect_timer.stop()
        self._launch_irc()
        self._show_overlay()

    def _launch_irc(self):
        if self.irc is not None:
            self.irc.stop()
            try: self.irc.disconnected.disconnect()
            except: pass
        self.irc = IRCThread(
            self._last_twitch_channel, self.mps_spin.value(),
            self._get_twitch_bypass(), self._get_filters(), self._get_event_flags(),
            _platform_badge_html, fmt_raid, fmt_sub, fmt_subgift, fmt_subgift_bomb,
            fmt_announcement, fmt_watch_streak, fmt_bits, fmt_first_chat)
        self.irc.message.connect(self._on_message_received)
        try:
            self.irc.redeem.connect(self.overlay.add_redeem)
            print("[Main] Connected IRC redeem signal to overlay.add_redeem")
        except Exception as e:
            print(f"[Main] Failed to connect redeem signal: {e}")
        self.irc.stats_update.connect(lambda m, f: self._update_stats(m, f, "twitch"))
        self.irc.status_msg.connect(lambda s: self.twitch_status.setText(s.upper()))
        self.irc.mod_delete.connect(lambda user: self.overlay.remove_message_by_user(user))
        self.irc.disconnected.connect(self._on_irc_disconnected)
        self.irc.start()
        self.twitch_disconnect_btn.setEnabled(True)

    def _on_message_received(self, html):
        """Receive message from IRC and handle TTS if enabled"""
        self.overlay.add_message(html)
        
        # Handle TTS reading
        if self.settings.get("tts_read_messages", False):
            # Extract username and message from HTML for TTS
            username_match = re.search(r'<b>([^<]+)</b>', html)
            if username_match:
                username = username_match.group(1)
                
                # Extract plain text message by removing HTML tags
                plain_text = re.sub(r'<[^>]+>', '', html)
                
                # Remove leading/trailing whitespace and collapse multiple spaces
                plain_text = ' '.join(plain_text.split())
                
                # The message starts after the username
                username_index = plain_text.find(username)
                if username_index != -1:
                    message_text = plain_text[username_index + len(username):].strip()
                else:
                    message_text = plain_text.strip()
                
                # Skip TTS for blacklisted users
                blacklist = [u.strip().lower() for u in self.settings.get("tts_user_blacklist", []) if u.strip()]
                if username.lower() in blacklist:
                    return

                username = self._get_tts_username(username)

                # Check word count
                word_count = len(message_text.split())
                min_words = self.settings.get("tts_min_words", 1)
                
                if word_count >= min_words and message_text:
                    self.tts_worker.queue_message(username, message_text)

    def _disconnect_twitch(self):
        if self.irc is not None:
            self.irc.stop()
            self.irc.is_running = False
            try:
                self.irc.wait(timeout=1000)
            except:
                pass
        self.twitch_disconnect_btn.setEnabled(False)
        self.twitch_status.setText("OFFLINE")
        self.twitch_status.setStyleSheet("font-weight: bold; color: #888;")
        self._irc_reconnect_attempt = 0
        self._irc_reconnect_timer.stop()

    def _on_irc_disconnected(self):
        delay = RECONNECT_DELAYS[min(self._irc_reconnect_attempt, len(RECONNECT_DELAYS) - 1)]
        self._irc_reconnect_attempt += 1
        self.twitch_status.setText(f"RECONNECTING IN {delay}s...")
        self._irc_reconnect_timer.start(delay * 1000)

    def _on_emote_progress(self, current, total):
        print(f"[ChatGate] Emote progress: {current}/{total}, visible={self.twitch_emote_progress.isVisible()}")
        if total > 0:
            self.twitch_emote_progress.setMaximum(total)
            self.twitch_emote_progress.setValue(current)
            if current == 1:
                self.twitch_emote_progress.setVisible(True)
                self.twitch_emote_progress.show()
                # Only show loading if IRC thread is still running
                if self.irc is not None and getattr(self.irc, 'is_running', False):
                    self.twitch_status.setText("LOADING EMOTES...")
                print("[ChatGate] Progress bar should now be visible")
            elif current >= total:
                # Only mark connected if the IRC thread is still active
                if self.irc is not None and getattr(self.irc, 'is_running', False):
                    self.twitch_status.setText("CONNECTED")
                self.twitch_emote_progress.hide()
            else:
                if self.irc is not None and getattr(self.irc, 'is_running', False):
                    self.twitch_status.setText(f"LOADING EMOTES ({current}/{total})...")

    def _do_irc_reconnect(self):
        if self._last_twitch_channel: self._launch_irc()

    def start_youtube(self):
        if not YT_AVAILABLE: return
        self.save_settings()
        self._yt_reconnect_attempt = 0
        self._last_yt_handle       = self.yt_input.text().strip()
        self._yt_reconnect_timer.stop()
        self._launch_yt()
        self._show_overlay()

    def _launch_yt(self):
        if self.yt is not None:
            self.yt.stop()
            try: self.yt.disconnected.disconnect()
            except: pass
        self.yt = YouTubeThread(
            self._last_yt_handle, 
            self.mps_spin.value(),
            self.bp_yt_member.currentText(), 
            self._get_filters(),
            _platform_badge_html)
        self.yt.message.connect(self.overlay.add_message)
        self.yt.stats_update.connect(lambda m, f: self._update_stats(m, f, "youtube"))
        self.yt.status_msg.connect(lambda s: self.yt_status.setText(s.upper()))
        self.yt.disconnected.connect(self._on_yt_disconnected)
        self.yt.start()
        self.yt_disconnect_btn.setEnabled(True)

    def _disconnect_youtube(self):
        if self.yt is not None:
            self.yt.stop()
            self.yt.is_running = False
            try:
                self.yt.wait(timeout=1000)
            except:
                pass
        self.yt_disconnect_btn.setEnabled(False)
        self.yt_status.setText("OFFLINE")
        self.yt_status.setStyleSheet("font-weight: bold; color: #888;")
        self._yt_reconnect_attempt = 0
        self._yt_reconnect_timer.stop()

    def _on_yt_disconnected(self):
        delay = RECONNECT_DELAYS[min(self._yt_reconnect_attempt, len(RECONNECT_DELAYS) - 1)]
        self._yt_reconnect_attempt += 1
        self.yt_status.setText(f"RECONNECTING IN {delay}s...")
        self._yt_reconnect_timer.start(delay * 1000)

    def _do_yt_reconnect(self):
        if self._last_yt_handle: self._launch_yt()

    def start_kick(self):
        if not KICK_AVAILABLE or KickThread is None: return
        self.save_settings()
        self._kick_reconnect_attempt = 0
        self._last_kick_channel      = self.kick_input.text().strip()
        self._kick_reconnect_timer.stop()
        self._launch_kick()
        self._show_overlay()

    def _launch_kick(self):
        if self.kick is not None:
            self.kick.stop()
            try: self.kick.disconnected.disconnect()
            except: pass
        self.kick = KickThread(
            self._last_kick_channel,
            self.mps_spin.value(),
            self.bp_kick_verified.currentText(),
            self._get_filters())
        self.kick.message.connect(self.overlay.add_message)
        self.kick.stats_update.connect(lambda m, f: self._update_stats(m, f, "kick"))
        self.kick.status_msg.connect(lambda s: self.kick_status.setText(s.upper()))
        self.kick.disconnected.connect(self._on_kick_disconnected)
        self.kick.start()
        self.kick_disconnect_btn.setEnabled(True)

    def _disconnect_kick(self):
        if self.kick is not None:
            self.kick.stop()
            self.kick.is_running = False
            try:
                self.kick.wait(timeout=1000)
            except:
                pass
        self.kick_disconnect_btn.setEnabled(False)
        self.kick_status.setText("OFFLINE")
        self.kick_status.setStyleSheet("font-weight: bold; color: #888;")
        self._kick_reconnect_attempt = 0
        self._kick_reconnect_timer.stop()

    def _on_kick_disconnected(self):
        delay = RECONNECT_DELAYS[min(self._kick_reconnect_attempt, len(RECONNECT_DELAYS) - 1)]
        self._kick_reconnect_attempt += 1
        self.kick_status.setText(f"RECONNECTING IN {delay}s...")
        self._kick_reconnect_timer.start(delay * 1000)

    def _do_kick_reconnect(self):
        if self._last_kick_channel: self._launch_kick()

    def start_tiktok(self):
        if not TT_AVAILABLE or TikTokThread is None: return
        self.save_settings()
        self._tiktok_reconnect_attempt = 0
        self._last_tiktok_handle       = self.tiktok_input.text().strip()
        self._tiktok_reconnect_timer.stop()
        self._launch_tiktok()
        self._show_overlay()

    def _launch_tiktok(self):
        if self.tiktok is not None:
            self.tiktok.stop()
            try: self.tiktok.disconnected.disconnect()
            except: pass
        self.tiktok = TikTokThread(
            self._last_tiktok_handle,
            self.mps_spin.value(),
            self.bp_tiktok_follower.currentText(),
            self._get_filters(),
            _platform_badge_html)
        self.tiktok.message.connect(self.overlay.add_message)
        self.tiktok.stats_update.connect(lambda m, f: self._update_stats(m, f, "tiktok"))
        self.tiktok.status_msg.connect(lambda s: self.tiktok_status.setText(s.upper()))
        self.tiktok.disconnected.connect(self._on_tiktok_disconnected)
        self.tiktok.start()
        self.tiktok_disconnect_btn.setEnabled(True)

    def _disconnect_tiktok(self):
        if self.tiktok is not None:
            self.tiktok.stop()
            self.tiktok.is_running = False
            try:
                self.tiktok.wait(timeout=1000)
            except:
                pass
        self.tiktok_disconnect_btn.setEnabled(False)
        self.tiktok_status.setText("OFFLINE")
        self.tiktok_status.setStyleSheet("font-weight: bold; color: #888;")
        self._tiktok_reconnect_attempt = 0
        self._tiktok_reconnect_timer.stop()

    def _on_tiktok_disconnected(self):
        delay = RECONNECT_DELAYS[min(self._tiktok_reconnect_attempt, len(RECONNECT_DELAYS) - 1)]
        self._tiktok_reconnect_attempt += 1
        self.tiktok_status.setText(f"RECONNECTING IN {delay}s...")
        self._tiktok_reconnect_timer.start(delay * 1000)

    def _do_tiktok_reconnect(self):
        if self._last_tiktok_handle: self._launch_tiktok()

    def _show_overlay(self):
        if not self.overlay_active:
            self.overlay_active = True
            self.overlay.show()
            self.overlay.set_click_through(True)

    def _update_stats(self, mps, filtering, platform):
        # Throttle UI updates: store latest values and update UI once/sec
        combined  = self.combined_mps_check.isChecked()
        threshold = self.mps_spin.value()

        # Update thread thresholds so filters keep using current setting
        if self.irc is not None: self.irc.threshold = threshold
        if self.yt  is not None: self.yt.threshold  = threshold
        if self.kick is not None: self.kick.threshold = threshold
        if self.tiktok is not None: self.tiktok.threshold = threshold

        # Store latest measurements; UI will be updated by _flush_mps_ui
        if platform == "twitch":
            self._twitch_mps = mps
        elif platform == "youtube":
            self._yt_mps = mps
        elif platform == "kick":
            self._kick_mps = mps
        elif platform == "tiktok":
            self._tiktok_mps = mps

        self._pending_mps[platform] = mps
        self._pending_filtering[platform] = bool(filtering)

    def _flush_mps_ui(self):
        """Called once per second to update MPS and per-platform status labels."""
        try:
            combined = self.combined_mps_check.isChecked()
            threshold = self.mps_spin.value()

            if combined:
                mps_val = max(self._pending_mps.values()) if self._pending_mps else 0.0
                is_filtering = mps_val >= threshold
                gate_color = "#ff4444" if is_filtering else "#44cc44"
                gate_text = "🔴 GATE CLOSED" if is_filtering else "🟢 GATE OPEN"
                status_text = f"CONNECTED  |  {gate_text}  |  MPS: {mps_val:.1f}"

                self.mps_label.setText(f"MPS: {mps_val:.1f}")
                self.mps_label.setStyleSheet(f"color: {gate_color}; font-weight: bold;")

                if self.irc is not None and getattr(self.irc, 'is_running', False):
                    self.twitch_status.setText(status_text)
                    self.twitch_status.setStyleSheet(f"font-weight: bold; color: {gate_color};")
                if self.yt is not None and getattr(self.yt, 'is_running', False):
                    self.yt_status.setText(status_text)
                    self.yt_status.setStyleSheet(f"font-weight: bold; color: {gate_color};")
            else:
                # Update per-platform status labels if active
                # Twitch
                if self.irc is not None and getattr(self.irc, 'is_running', False):
                    m = self._pending_mps.get('twitch', 0.0)
                    is_filtering = m >= threshold
                    gate_color = "#ff4444" if is_filtering else "#44cc44"
                    gate_text = "🔴 GATE CLOSED" if is_filtering else "🟢 GATE OPEN"
                    status_text = f"CONNECTED  |  {gate_text}  |  MPS: {m:.1f}"
                    self.twitch_status.setText(status_text)
                    self.twitch_status.setStyleSheet(f"font-weight: bold; color: {gate_color};")
                # YouTube
                if self.yt is not None and getattr(self.yt, 'is_running', False):
                    m = self._pending_mps.get('youtube', 0.0)
                    is_filtering = m >= threshold
                    gate_color = "#ff4444" if is_filtering else "#44cc44"
                    gate_text = "🔴 GATE CLOSED" if is_filtering else "🟢 GATE OPEN"
                    status_text = f"CONNECTED  |  {gate_text}  |  MPS: {m:.1f}"
                    self.yt_status.setText(status_text)
                    self.yt_status.setStyleSheet(f"font-weight: bold; color: {gate_color};")

                twitch_active = self.irc is not None and getattr(self.irc, 'is_running', False)
                yt_active = self.yt is not None and getattr(self.yt, 'is_running', False)
                kick_active = self.kick is not None and getattr(self.kick, 'is_running', False)
                tt_active = self.tiktok is not None and getattr(self.tiktok, 'is_running', False)

                display_mps = max(
                    (self._pending_mps.get('twitch', 0.0) if twitch_active else 0.0),
                    (self._pending_mps.get('youtube', 0.0) if yt_active else 0.0),
                    (self._pending_mps.get('kick', 0.0) if kick_active else 0.0),
                    (self._pending_mps.get('tiktok', 0.0) if tt_active else 0.0),
                )
                self.mps_label.setText(f"MPS: {display_mps:.1f}")
                self.mps_label.setStyleSheet("color: #888; font-weight: bold;")
        except Exception:
            pass

    # ===================== UPDATE SYSTEM =====================
    def check_for_updates(self):
        """Check GitHub tags for a newer version. Runs in a background thread."""
        def _check():
            try:
                print("\n=== UPDATE CHECK START ===")

                headers = {'User-Agent': 'Mozilla/5.0 (ChatGate-Updater)'}

                current_v_str = CURRENT_VERSION.lower().replace("v", "").strip()
                current_v = version.parse(current_v_str)

                print("Current version (raw):", CURRENT_VERSION)
                print("Current version (parsed):", current_v)

                req = urllib.request.Request(
                    f"https://api.github.com/repos/{GITHUB_REPO}/tags",
                    headers=headers
                )

                with urllib.request.urlopen(req, timeout=8) as r:
                    raw = r.read().decode()
                    print("Raw response length:", len(raw))
                    tags = json.loads(raw)

                print("Tags received:", [t.get("name") for t in tags])

                latest_v = current_v
                latest_tag = None

                for tag_obj in tags:
                    name = tag_obj.get("name", "")
                    print("\n--- Checking tag:", name)

                    try:
                        parsed_name = name.lower().replace("v", "").strip()
                        v = version.parse(parsed_name)

                        print("Parsed tag version:", v)
                        print("Compare:", v, ">", current_v, "=", v > current_v)

                        if v > latest_v:
                            print("NEW LATEST FOUND:", name)
                            latest_v = v
                            latest_tag = name

                    except Exception as e:
                        print("Failed to parse tag:", name, "| Error:", e)
                        continue

                print("\nFinal latest_tag:", latest_tag)

                if latest_tag:
                    dl_url = (
                        f"https://github.com/{GITHUB_REPO}/releases/download/"
                        f"{latest_tag}/ChatGate_Setup.exe"
                    )

                    print("Download URL:", dl_url)
                    print("UI: UPDATE AVAILABLE triggered")

                    # Use thread-safe method invocation
                    self._latest_tag = latest_tag
                    self._latest_url = dl_url
                    QMetaObject.invokeMethod(self, "_show_update_available", Qt.QueuedConnection, Q_ARG(str, latest_tag))
                else:
                    print("No update found — already latest")
                    QMetaObject.invokeMethod(self, "_show_latest", Qt.QueuedConnection)

                print("=== UPDATE CHECK END ===\n")

            except Exception as e:
                print("Update check FAILED:", e)
                QMetaObject.invokeMethod(self, "_show_latest", Qt.QueuedConnection)

        threading.Thread(target=_check, daemon=True).start()

    @pyqtSlot()
    def _show_latest(self):
        self.ver_label.setText(f"v{CURRENT_VERSION} (Latest)")
        self.ver_label.setStyleSheet("")

    @pyqtSlot(str)
    def _show_update_available(self, tag):
        self.ver_label.setText(f"⬆ UPDATE AVAILABLE: {tag}  (click to install)")
        self.ver_label.setStyleSheet("color: #00ff7f; font-weight: bold;")

    def _on_update_clicked(self):
        """Called when the user clicks the version label."""
        if not self._latest_tag:
            return  # no update pending, do nothing

        reply = QMessageBox.question(
            self, "Update ChatGate",
            f"A new version ({self._latest_tag}) is available.\n\n"
            f"Download and run the installer now?\n"
            f"ChatGate will close automatically when the installer launches.",
            QMessageBox.Yes | QMessageBox.No,
            QMessageBox.Yes
        )
        if reply != QMessageBox.Yes:
            return

        url = self._latest_url
        if not url:
            import webbrowser
            webbrowser.open(f"https://github.com/{GITHUB_REPO}/tags")
            return

        # Download the installer to a temp file then launch it
        import tempfile
        dest = os.path.join(tempfile.gettempdir(), f"ChatGate_Setup_{self._latest_tag}.exe")

        self._progress_dlg = QProgressDialog(
            f"Downloading ChatGate {self._latest_tag}...", "Cancel", 0, 100, self)
        self._progress_dlg.setWindowTitle("Updating ChatGate")
        self._progress_dlg.setWindowModality(Qt.WindowModal)
        self._progress_dlg.setMinimumDuration(0)
        self._progress_dlg.setValue(0)

        self._download_thread = UpdateDownloadThread(url, dest)
        self._download_thread.progress.connect(self._progress_dlg.setValue)
        self._download_thread.finished.connect(self._on_download_finished)
        self._download_thread.error.connect(self._on_download_error)
        self._progress_dlg.canceled.connect(self._download_thread.terminate)
        self._download_thread.start()

    def _on_download_finished(self, path):
        self._progress_dlg.close()
        # Launch the installer, then quit ChatGate
        import subprocess
        subprocess.Popen([path])
        QApplication.quit()

    def _on_download_error(self, err):
        self._progress_dlg.close()
        QMessageBox.warning(self, "Download Failed",
            f"Could not download the update:\n{err}\n\n"
            f"You can download it manually from:\n"
            f"https://github.com/{GITHUB_REPO}/releases")

# ===================== ENTRY =====================
def run_app():
    app = QApplication(sys.argv)
    app.setApplicationName("ChatGate")
    app.setOrganizationName("ChatGate")
    app.setWindowIcon(QIcon(get_icon_path()))
    app.setQuitOnLastWindowClosed(False)
    w = ChatGateMain()
    w.show()
    sys.exit(app.exec_())

if __name__ == "__main__":
    try:
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("ChatGate.App")
    except Exception:
        pass

    try:
        run_app()
    except Exception as e:
        log_dir = os.path.join(os.environ.get('APPDATA', '.'), 'ChatGate')
        os.makedirs(log_dir, exist_ok=True)
        with open(os.path.join(log_dir, 'crash.log'), 'w') as f:
            f.write(f"{time.strftime('%Y-%m-%d %H:%M:%S')}\n")
            f.write(str(e) + "\n")
            import traceback
            traceback.print_exc(file=f)
        raise