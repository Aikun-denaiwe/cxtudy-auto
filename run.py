#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""学习通（cxstudy）桌面客户端自动化：看视频 → 章节测验 → 下一节。

典型用法：
    python run.py --dry-run                        # 只打印所有坐标，不操作鼠标
    python run.py --probe                          # 鼠标逐点移动（不点击），人工核对坐标
    python run.py --max-sections 1 --answer-mode manual   # 先跑一节，手动答题
    python run.py --max-sections 0 --answer-mode auto     # 一直跑到没有未完成章节

注意：
    * 脚本会真实移动鼠标、点击键盘所在的桌面，运行前请先读 README.md 的“校准”一节。
    * 学习通客户端是 Chromium 内嵌，窗口失焦时视频会自动暂停，运行期间不要切窗口。
    * 仅用于个人学习辅助，请遵守平台规则，风险自负。
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import hashlib
import json
import logging
import os
import re
import sys
import time
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from typing import Any, Iterable, Optional

from PIL import Image, ImageChops

if os.name != "nt":
    sys.exit("本脚本只支持 Windows。")

try:
    import pyautogui
except Exception as exc:  # pragma: no cover - 运行环境问题
    sys.exit(f"缺少 pyautogui，请先执行 pip install -r requirements.txt（{exc}）")

try:
    import pygetwindow as gw
except Exception:  # pragma: no cover
    gw = None


# --------------------------------------------------------------------------- #
# CONFIG：所有“设计像素”都以 2560x1600 的实测截图为基准。
# 实际点击点 = (设计像素 x / 2560 * 当前屏宽, 设计像素 y / 1600 * 当前屏高)
# 换分辨率时不用改这里，脚本会自动换算；只有控件挪位时才需要改像素值。
# --------------------------------------------------------------------------- #

REF_W, REF_H = 2560, 1600          # 参考分辨率（实测截图）
TARGET_TITLE = "学习通"             # 窗口标题关键字
TARGET_PROCESS = "cxstudy"         # 进程名关键字

# 单击点（设计像素）
POINTS_PX: dict[str, tuple[int, int]] = {
    "tab_video":      (243, 215),   # 顶部 Tab：1 视频
    "tab_quiz":       (322, 215),   # 顶部 Tab：2 章节测验
    "back_course":    (250, 131),   # 左上“返回课程”
    "video_center":   (650, 553),   # 视频中央：播放/暂停（实测有效点）
    "prev_section":   (870, 1112),  # 页面底部“上一节”
    "next_section":   (965, 1112),  # 页面底部“下一节”
    "submit":         (707, 833),   # 测验“提交”按钮
    "confirm_submit": (988, 600),   # “确认提交?”弹窗里的“提交”
}

POINT_LABELS: dict[str, str] = {
    "tab_video": "顶部 Tab 1 视频",
    "tab_quiz": "顶部 Tab 2 章节测验",
    "back_course": "左上 返回课程",
    "video_center": "视频中央（播放/暂停）",
    "prev_section": "底部 上一节",
    "next_section": "底部 下一节",
    "submit": "测验 提交",
    "confirm_submit": "弹窗 确认提交",
}

# 截图区域（设计像素，x1, y1, x2, y2）
REGIONS_PX: dict[str, tuple[int, int, int, int]] = {
    "task_done":    (140, 266, 380, 312),    # “任务点已完成”绿色提示（约 210,289）
    "duration":     (240, 792, 480, 826),    # 视频时长 “mm:ss / mm:ss”（约 300,809）
    "video_player": (208, 284, 1097, 748),   # 视频画面区域
    "tab_strip":    (200, 180, 1400, 265),   # 顶部 Tab / 标题行
    "quiz_content": (240, 260, 1150, 1100),  # 测验正文区域（白底内容）
    "quiz_question": (240, 270, 1150, 540),  # 题干区域（OCR 判断题型用）
    "quiz_dialog":  (600, 380, 1500, 760),   # 确认提交弹窗可能出现的中部区域
}

# 右侧目录（设计像素）
CATALOG_FIRST_Y_PX = 365      # 第 1 行中心 y
CATALOG_ROW_H_PX = 43         # 行高
CATALOG_MAX_ROWS = 14         # 最多扫多少行
CATALOG_LAST_Y_PX = 1105      # 超过这个 y 不再扫
CATALOG_CLICK_X_PX = 1280     # 点章节行的 x
CATALOG_ORANGE_X1_PX = 1430   # 橙色数字所在横条
CATALOG_ORANGE_X2_PX = 1620
CATALOG_TITLE_X1_PX = 1205    # 章节标题（OCR 用）
CATALOG_TITLE_X2_PX = 1430
CATALOG_ORANGE_MIN_PIXELS = 18  # 一行里橙色像素超过这个数视为“未完成”

# 视频检测
GREEN_RGB = (82, 196, 26)     # “任务点已完成”绿色文字
GREEN_TOL = 60                # 单通道容差
DONE_GREEN_RATIO = 0.006      # 区域里绿色像素占比达到该值视为出现
VIDEO_POLL_SECONDS = 5.0      # 每 5 秒检测一次
VIDEO_TIMEOUT_SECONDS = 3 * 3600
VIDEO_START_GRACE = 4.0       # 点播放后先等几秒再开始计数

# 测验
QUIZ_LOAD_TIMEOUT_SECONDS = 30
QUIZ_CONTENT_MAX_DARK = 0.35  # 测验页是白底，暗像素占比低于该值才算“已加载”
QUIZ_FINISH_TIMEOUT_SECONDS = 45
SUBMIT_DIALOG_WAIT_SECONDS = 1.6

# 测验选项默认坐标（设计像素）——必须按你的实际界面校准！
QUIZ_OPTION_X_PX = 360        # 选项行点击 x
QUIZ_OPTION_Y0_PX = 560       # 第 1 题 A 选项 y
QUIZ_OPTION_DY_PX = 56        # 选项行间距
QUIZ_QUESTION_COUNT = 1       # 同屏显示几题（默认 1）
QUIZ_QUESTION_DY_PX = 0       # 多题时每题之间的 y 偏移
QUIZ_AUTO_OPTIONS = [0, 1, 2, 3]  # 无答案时的“全选”策略：A/B/C/D 全点

# 通用交互
MOVE_DURATION = 0.3           # 点击前移动到位耗时
CLICK_SETTLE = 0.5            # 点击后等待
STALL_LIMIT = 3               # 连续 N 次无状态变化 → 截图退出
PAUSE_BEFORE_START = 1.0      # 开始前的缓冲

ROOT = Path(__file__).resolve().parent
DEBUG_DIR = ROOT / "debug"
LOG_DIR = ROOT / "logs"
QUIZ_DB = ROOT / "quizzes.json"

# 关闭鼠标移到屏幕角落的中断（见 README 风险提示）
pyautogui.FAILSAFE = False
pyautogui.PAUSE = 0.05

try:
    RESAMPLE = Image.Resampling.LANCZOS
except AttributeError:  # Pillow < 9.1
    RESAMPLE = Image.LANCZOS


# --------------------------------------------------------------------------- #
# Win32：窗口查找 / 置前 / 前台判断
# --------------------------------------------------------------------------- #

user32 = ctypes.WinDLL("user32", use_last_error=True)
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

user32.GetForegroundWindow.restype = wt.HWND
user32.GetForegroundWindow.argtypes = []
user32.GetWindowThreadProcessId.argtypes = [wt.HWND, ctypes.POINTER(wt.DWORD)]
user32.GetWindowThreadProcessId.restype = wt.DWORD
user32.IsIconic.argtypes = [wt.HWND]
user32.IsIconic.restype = wt.BOOL
user32.ShowWindow.argtypes = [wt.HWND, ctypes.c_int]
user32.ShowWindow.restype = wt.BOOL
user32.BringWindowToTop.argtypes = [wt.HWND]
user32.BringWindowToTop.restype = wt.BOOL
user32.SetForegroundWindow.argtypes = [wt.HWND]
user32.SetForegroundWindow.restype = wt.BOOL
user32.AttachThreadInput.argtypes = [wt.DWORD, wt.DWORD, wt.BOOL]
user32.AttachThreadInput.restype = wt.BOOL

kernel32.GetCurrentThreadId.restype = wt.DWORD
kernel32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
kernel32.OpenProcess.restype = wt.HANDLE
kernel32.QueryFullProcessImageNameW.argtypes = [
    wt.HANDLE, wt.DWORD, wt.LPWSTR, ctypes.POINTER(wt.DWORD)
]
kernel32.QueryFullProcessImageNameW.restype = wt.BOOL
kernel32.CloseHandle.argtypes = [wt.HANDLE]
kernel32.CloseHandle.restype = wt.BOOL

SW_SHOW = 5
SW_RESTORE = 9


@dataclass
class TargetWindow:
    hwnd: int
    pid: int
    exe: str
    title: str


class AutomationError(RuntimeError):
    """脚本无法继续时抛出（会保存调试截图）。"""


def _window_pid(hwnd: int) -> int:
    pid = wt.DWORD(0)
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return int(pid.value)


def _process_exe(pid: int) -> str:
    if not pid:
        return ""
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    handle = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not handle:
        return ""
    try:
        buf = ctypes.create_unicode_buffer(1024)
        size = wt.DWORD(len(buf))
        if kernel32.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(size)):
            return os.path.basename(buf.value)
        return ""
    finally:
        kernel32.CloseHandle(handle)


def enable_dpi_awareness() -> None:
    """让 pyautogui.size() 返回物理像素，避免 125%/150% 缩放下坐标整体偏移。"""
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)  # Per-Monitor V2
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


def activate_hwnd(hwnd: int) -> bool:
    """把窗口切到前台；SetForegroundWindow 被系统拒绝时用 AttachThreadInput 兜底。"""
    if user32.IsIconic(hwnd):
        user32.ShowWindow(hwnd, SW_RESTORE)
    else:
        user32.ShowWindow(hwnd, SW_SHOW)
    user32.BringWindowToTop(hwnd)
    if user32.SetForegroundWindow(hwnd):
        time.sleep(0.25)
        return user32.GetForegroundWindow() == hwnd

    fg = user32.GetForegroundWindow()
    fg_tid = user32.GetWindowThreadProcessId(fg, None)
    cur_tid = kernel32.GetCurrentThreadId()
    if fg_tid and fg_tid != cur_tid:
        user32.AttachThreadInput(cur_tid, fg_tid, True)
        try:
            user32.BringWindowToTop(hwnd)
            user32.SetForegroundWindow(hwnd)
        finally:
            user32.AttachThreadInput(cur_tid, fg_tid, False)
    time.sleep(0.25)
    return user32.GetForegroundWindow() == hwnd


def find_target_window() -> TargetWindow:
    if gw is None:
        raise AutomationError("缺少 pygetwindow，请先执行 pip install -r requirements.txt")
    best: Optional[tuple[int, TargetWindow]] = None
    try:
        windows = gw.getAllWindows()
    except Exception as exc:
        raise AutomationError(f"枚举窗口失败：{exc}")

    for win in windows:
        try:
            title = (win.title or "").strip()
            if not title or not win.visible:
                continue
            hwnd = int(win._hWnd)
        except Exception:
            continue
        pid = _window_pid(hwnd)
        exe = _process_exe(pid)
        score = 0
        if TARGET_TITLE and TARGET_TITLE in title:
            score += 3
        if TARGET_PROCESS and TARGET_PROCESS in exe.lower():
            score += 4
        if score <= 0:
            continue
        if best is None or score > best[0]:
            best = (score, TargetWindow(hwnd=hwnd, pid=pid, exe=exe, title=title))

    if best is None:
        raise AutomationError(
            f"没找到学习通窗口（标题含 {TARGET_TITLE!r} 或进程名含 {TARGET_PROCESS!r}）。"
            "请先打开客户端并进入课程页面。"
        )
    return best[1]


# --------------------------------------------------------------------------- #
# 图像分析（只用 PIL：绿色检测 / 橙色检测 / 明暗 / 帧差）
# --------------------------------------------------------------------------- #

def green_ratio(img: Image.Image, tol: int = GREEN_TOL) -> float:
    """区域里与“任务点已完成”绿色接近的像素占比。"""
    rgb = img.convert("RGB")
    pixels = rgb.load()
    width, height = rgb.size
    tr, tg, tb = GREEN_RGB
    hits = 0
    for y in range(height):
        for x in range(width):
            r, g, b = pixels[x, y]
            if abs(r - tr) <= tol and abs(g - tg) <= tol and abs(b - tb) <= tol:
                hits += 1
    return hits / float(max(1, width * height))


def orange_count(img: Image.Image) -> int:
    """数一个横条里的橙色像素（目录里的剩余任务点数）。"""
    rgb = img.convert("RGB")
    pixels = rgb.load()
    width, height = rgb.size
    hits = 0
    for y in range(height):
        for x in range(width):
            r, g, b = pixels[x, y]
            if r > 175 and 60 <= g <= 200 and b < 110 and (r - g) > 35 and (g - b) > 20:
                hits += 1
    return hits


def dark_ratio(img: Image.Image, threshold: int = 200) -> float:
    """暗像素占比：视频画面高，白底测验页低。"""
    gray = img.convert("L")
    hist = gray.histogram()
    total = sum(hist)
    return sum(hist[:threshold]) / float(max(1, total))


def diff_ratio(a: Image.Image, b: Image.Image, threshold: int = 25) -> float:
    """两帧差异像素占比，用来判断“页面有没有变化”。"""
    if a.size != b.size:
        b = b.resize(a.size)
    diff = ImageChops.difference(a.convert("RGB"), b.convert("RGB")).convert("L")
    hist = diff.histogram()
    total = sum(hist)
    return sum(hist[threshold:]) / float(max(1, total))


DURATION_RE = re.compile(r"(\d{1,2})\s*:\s*(\d{2})\s*/\s*(\d{1,2})\s*:\s*(\d{2})")


def parse_duration(text: str) -> Optional[tuple[int, int]]:
    match = DURATION_RE.search(text or "")
    if not match:
        return None
    current = int(match.group(1)) * 60 + int(match.group(2))
    total = int(match.group(3)) * 60 + int(match.group(4))
    return current, total


class Ocr:
    """可选 OCR：装了 pytesseract 且系统里有 tesseract 才启用。"""

    def __init__(self) -> None:
        self._pytesseract = None
        self.available = False
        try:
            import pytesseract  # type: ignore

            pytesseract.get_tesseract_version()
            self._pytesseract = pytesseract
            self.available = True
        except Exception:
            self.available = False

    def text(self, img: Image.Image) -> str:
        if not self.available or self._pytesseract is None:
            return ""
        try:
            big = img.convert("L").resize(
                (max(1, img.width * 2), max(1, img.height * 2)), RESAMPLE
            )
            return str(self._pytesseract.image_to_string(big, lang="chi_sim+eng") or "")
        except Exception:
            return ""


class StallGuard:
    """连续 N 次指纹相同 → 判定卡住。"""

    def __init__(self, limit: int = STALL_LIMIT) -> None:
        self.limit = max(2, int(limit))
        self._last: Any = object()
        self.count = 0

    def observe(self, signature: Any) -> bool:
        if signature == self._last:
            self.count += 1
        else:
            self._last = signature
            self.count = 1
        return self.count >= self.limit


# --------------------------------------------------------------------------- #
# 日志 / 配置加载
# --------------------------------------------------------------------------- #

LOG = logging.getLogger("cxstudy")


def setup_logging(verbose: bool = False) -> None:
    LOG.setLevel(logging.DEBUG if verbose else logging.INFO)
    LOG.handlers.clear()
    fmt = logging.Formatter("%(asctime)s [%(levelname)s] %(message)s", "%H:%M:%S")
    stream = logging.StreamHandler(sys.stdout)
    stream.setFormatter(fmt)
    LOG.addHandler(stream)
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    file_handler = logging.FileHandler(
        LOG_DIR / f"run-{datetime.now():%Y%m%d-%H%M%S}.log", encoding="utf-8"
    )
    file_handler.setFormatter(fmt)
    LOG.addHandler(file_handler)


def load_answers() -> dict[str, Any]:
    if not QUIZ_DB.exists():
        LOG.info("未找到 quizzes.json，全部章节按“无答案”处理")
        return {}
    try:
        data = json.loads(QUIZ_DB.read_text(encoding="utf-8"))
    except Exception as exc:
        LOG.warning("quizzes.json 解析失败（%s），忽略该文件", exc)
        return {}
    if not isinstance(data, dict):
        LOG.warning("quizzes.json 顶层必须是对象，已忽略")
        return {}
    return data


def normalize_answer(value: Any) -> Optional[list[int]]:
    """把 quizzes.json 里的一条答案统一成选项下标列表。"""
    if isinstance(value, list) and value and all(isinstance(v, int) for v in value):
        return [int(v) for v in value]
    if isinstance(value, dict):
        options = value.get("options")
        if isinstance(options, list) and options and all(isinstance(v, int) for v in options):
            return [int(v) for v in options]
        tf = value.get("tf")
        if tf is not None:
            return [0] if str(tf).strip() in ("对", "true", "True", "1", "T", "t") else [1]
    return None


# --------------------------------------------------------------------------- #
# 主流程
# --------------------------------------------------------------------------- #

@dataclass
class CatalogRow:
    index: int
    y: int
    orange: int
    title: str


class Automation:
    def __init__(self, args: argparse.Namespace) -> None:
        self.args = args
        self.screen = pyautogui.size()
        self.sx = self.screen.width / float(REF_W)
        self.sy = self.screen.height / float(REF_H)
        self.window: Optional[TargetWindow] = None
        self.answers = load_answers()
        self.ocr = Ocr()
        self.visited_rows: set[int] = set()
        self.debug_seq = 0

    # ---------------- 基础工具 ----------------
    def log(self, message: str, level: int = logging.INFO) -> None:
        LOG.log(level, message)

    def abs_xy(self, x_px: float, y_px: float) -> tuple[int, int]:
        return (
            int(round(x_px * self.sx)),
            int(round(y_px * self.sy)),
        )

    def abs_region(self, region: tuple[int, int, int, int]) -> tuple[int, int, int, int]:
        x1, y1, x2, y2 = region
        ax1, ay1 = self.abs_xy(x1, y1)
        ax2, ay2 = self.abs_xy(x2, y2)
        width, height = self.screen.width, self.screen.height
        ax1 = max(0, min(ax1, width - 1))
        ay1 = max(0, min(ay1, height - 1))
        ax2 = max(ax1 + 1, min(ax2, width))
        ay2 = max(ay1 + 1, min(ay2, height))
        return ax1, ay1, ax2, ay2

    def grab(self, region: tuple[int, int, int, int]) -> Image.Image:
        ax1, ay1, ax2, ay2 = self.abs_region(region)
        return pyautogui.screenshot(region=(ax1, ay1, ax2 - ax1, ay2 - ay1))

    def save_debug(self, tag: str) -> Path:
        DEBUG_DIR.mkdir(parents=True, exist_ok=True)
        self.debug_seq += 1
        path = DEBUG_DIR / f"{datetime.now():%Y%m%d-%H%M%S}-{self.debug_seq:02d}-{tag}.png"
        try:
            pyautogui.screenshot().save(path)
            self.log(f"调试截图已保存：{path}", logging.WARNING)
        except Exception as exc:
            self.log(f"保存调试截图失败：{exc}", logging.ERROR)
        return path

    def ensure_foreground(self) -> None:
        if self.window is None:
            raise AutomationError("窗口尚未初始化")
        for _ in range(3):
            if user32.GetForegroundWindow() == self.window.hwnd:
                return
            activate_hwnd(self.window.hwnd)
            time.sleep(0.2)
            if user32.GetForegroundWindow() == self.window.hwnd:
                return
        raise AutomationError("无法把“学习通”切到前台：窗口可能被别的程序抢占，视频会因此暂停。")

    def click_xy(self, x_px: float, y_px: float, label: str = "") -> None:
        ax, ay = self.abs_xy(x_px, y_px)
        if self.args.dry_run:
            self.log(f"[DRY-RUN] {label or '点击'} → 实际像素 ({ax},{ay})")
            return
        self.ensure_foreground()
        pyautogui.moveTo(ax, ay, duration=MOVE_DURATION)
        time.sleep(0.05)
        pyautogui.click()
        time.sleep(CLICK_SETTLE)

    def click_point(self, key: str, label: str = "") -> None:
        x, y = POINTS_PX[key]
        self.click_xy(x, y, label or POINT_LABELS.get(key, key))

    # ---------------- 页面判断 ----------------
    def looks_like_section_page(self) -> bool:
        text = self.ocr.text(self.grab(REGIONS_PX["tab_strip"]))
        if text:
            if "章节测验" in text or "测验" in text:
                return True
            if "课程" in text:
                return False
        player_dark = dark_ratio(self.grab(REGIONS_PX["video_player"]))
        return player_dark > 0.20

    # ---------------- 目录扫描 / 选章 ----------------
    def scan_catalog(self) -> list[CatalogRow]:
        rows: list[CatalogRow] = []
        for index in range(CATALOG_MAX_ROWS):
            y = CATALOG_FIRST_Y_PX + index * CATALOG_ROW_H_PX
            if y > CATALOG_LAST_Y_PX:
                break
            orange = orange_count(
                self.grab((CATALOG_ORANGE_X1_PX, y - 20, CATALOG_ORANGE_X2_PX, y + 20))
            )
            title = ""
            if self.ocr.available:
                title = self.ocr.text(
                    self.grab((CATALOG_TITLE_X1_PX, y - 18, CATALOG_TITLE_X2_PX, y + 18))
                ).strip().replace("\n", " ")
            rows.append(CatalogRow(index=index, y=y, orange=orange, title=title))
        return rows

    def pick_next_section(self) -> Optional[CatalogRow]:
        rows = self.scan_catalog()
        self.log("目录扫描：" + "  ".join(f"行{r.index + 1}={r.orange}" for r in rows))
        candidates = [
            r for r in rows
            if r.orange >= CATALOG_ORANGE_MIN_PIXELS and r.index not in self.visited_rows
        ]
        if not candidates:
            self.log("目录里没有未完成（橙色数字）章节了")
            return None
        row = candidates[0]
        self.log(f"选择第 {row.index + 1} 行（橙色像素 {row.orange}，标题：{row.title or '未识别'}）")
        self.click_xy(CATALOG_CLICK_X_PX, row.y, f"目录第 {row.index + 1} 行")
        time.sleep(2.0)
        self.visited_rows.add(row.index)
        return row

    def begin_next_section(self) -> bool:
        before = pyautogui.screenshot()
        self.click_point("next_section", "底部 下一节")
        time.sleep(2.0)
        after = pyautogui.screenshot()
        if diff_ratio(before, after) > 0.012:
            self.log("已切换到下一节")
            return True
        self.log("点击“下一节”后页面没有变化，改为从目录选择", logging.WARNING)
        if self.looks_like_section_page():
            self.click_point("back_course", "左上 返回课程")
            time.sleep(2.0)
        return self.pick_next_section() is not None

    # ---------------- 视频 ----------------
    def is_task_done(self) -> bool:
        return green_ratio(self.grab(REGIONS_PX["task_done"])) >= DONE_GREEN_RATIO

    def watch_video(self) -> None:
        self.log("步骤：切到视频 Tab，开始看视频")
        self.click_point("tab_video", "顶部 Tab 1 视频")
        time.sleep(0.8)
        if self.is_task_done():
            self.log("页面上已经显示“任务点已完成”，跳过播放")
            return

        self.click_point("video_center", "视频中央（播放/暂停）")
        time.sleep(VIDEO_START_GRACE)

        guard = StallGuard(STALL_LIMIT)
        deadline = time.time() + VIDEO_TIMEOUT_SECONDS
        last_report = 0.0
        while time.time() < deadline:
            done_img = self.grab(REGIONS_PX["task_done"])
            ratio = green_ratio(done_img)
            duration_img = self.grab(REGIONS_PX["duration"])
            duration_text = self.ocr.text(duration_img).strip().replace("\n", " ")
            progress = parse_duration(duration_text)
            fingerprint = hashlib.md5(duration_img.tobytes()).hexdigest()[:12]

            now = time.time()
            if now - last_report >= 5.0 or ratio >= DONE_GREEN_RATIO:
                self.log(
                    f"视频检测：绿色占比={ratio:.4f}  时长={duration_text or '未识别'}  指纹={fingerprint}"
                )
                last_report = now

            if ratio >= DONE_GREEN_RATIO:
                self.log("检测到“任务点已完成”")
                return
            if progress and progress[1] > 0 and progress[0] >= max(0, progress[1] - 2):
                self.log("视频播放到末尾，视为完成")
                return
            if guard.observe(fingerprint):
                self.save_debug("video_stalled")
                raise AutomationError(
                    "连续 3 次检测不到视频状态变化（可能窗口失焦、视频暂停或未开始播放）。"
                    "请看 debug/ 截图，必要时重新校准视频坐标。"
                )
            time.sleep(VIDEO_POLL_SECONDS)

        self.save_debug("video_timeout")
        raise AutomationError("等待视频完成超时（可调整 VIDEO_TIMEOUT_SECONDS）。")

    # ---------------- 测验 ----------------
    def wait_quiz_loaded(self) -> None:
        self.log("步骤：等待章节测验加载（最多 30 秒）")
        deadline = time.time() + QUIZ_LOAD_TIMEOUT_SECONDS
        previous: Optional[Image.Image] = None
        stable = 0
        while time.time() < deadline:
            img = self.grab(REGIONS_PX["quiz_content"])
            dark = dark_ratio(img)
            diff = 1.0 if previous is None else diff_ratio(previous, img)
            previous = img
            if diff < 0.004 and dark < QUIZ_CONTENT_MAX_DARK:
                stable += 1
                if stable >= 2:
                    self.log(f"测验页面已稳定（暗色占比 {dark:.3f}），视为加载完成")
                    return
            else:
                stable = 0
            time.sleep(1.0)
        self.save_debug("quiz_load_timeout")
        raise AutomationError("等待章节测验加载超时（30 秒）：请检查 Tab 坐标和网络。")

    def auto_options(self) -> list[int]:
        if self.ocr.available:
            text = self.ocr.text(self.grab(REGIONS_PX["quiz_question"]))
            if "判断" in text:
                self.log("识别为判断题，默认选“对”（第一项）")
                return [0]
            if "多选" in text:
                self.log("识别为多选题，按全选处理")
                return list(QUIZ_AUTO_OPTIONS)
        return list(QUIZ_AUTO_OPTIONS)

    def click_options(self, options: Iterable[int]) -> None:
        options = list(options)
        self.log(f"开始点击选项：{options}（共 {QUIZ_QUESTION_COUNT} 题）")
        for q in range(QUIZ_QUESTION_COUNT):
            base_y = QUIZ_OPTION_Y0_PX + q * QUIZ_QUESTION_DY_PX
            for index in options:
                y = base_y + index * QUIZ_OPTION_DY_PX
                if index < 0 or index > 3:
                    self.log(f"忽略非法选项下标 {index}", logging.WARNING)
                    continue
                self.click_xy(
                    QUIZ_OPTION_X_PX, y, f"第 {q + 1} 题 选项 {chr(65 + index)}"
                )
        time.sleep(0.5)

    def manual_answer(self) -> None:
        self.log("模式 manual：请在“学习通”窗口里手动完成测验（可查资料/翻书）。", logging.WARNING)
        print("\a", end="", flush=True)
        try:
            input("完成后回到本终端按回车，脚本继续提交 >>> ")
        except EOFError:
            self.log("没有可交互的终端，等待 60 秒后继续…", logging.WARNING)
            time.sleep(60)
        self.ensure_foreground()

    def answer_quiz(self, section_key: str, section_index: int) -> None:
        if self.args.answer_mode == "manual":
            self.manual_answer()
            return

        entry: Any = None
        used_key = ""
        for key in (section_key, f"section_{section_index}", "default"):
            if key and key in self.answers:
                entry = self.answers[key]
                used_key = key
                break

        options = normalize_answer(entry)
        if options is None:
            self.log("quizzes.json 里没有本章答案，按“全选模式”（模式 a）处理", logging.WARNING)
            options = self.auto_options()
        else:
            self.log(f"使用 quizzes.json 的答案：{used_key} → {options}")
        self.click_options(options)

    def submit_quiz(self) -> None:
        self.log("步骤：提交测验")
        dialog_region = REGIONS_PX["quiz_dialog"]
        before = self.grab(dialog_region)
        self.click_point("submit", "测验 提交")
        time.sleep(SUBMIT_DIALOG_WAIT_SECONDS)
        after = self.grab(dialog_region)
        changed = diff_ratio(before, after) > 0.015
        if not changed:
            time.sleep(1.0)
            after = self.grab(dialog_region)
            changed = diff_ratio(before, after) > 0.015
        if not changed:
            self.save_debug("confirm_dialog_missing")
            raise AutomationError(
                "点击“提交”后没有检测到确认弹窗：请校准提交/确认按钮坐标，"
                "或手动提交后重新运行。"
            )
        self.log("检测到确认弹窗，点击弹窗里的“提交”")
        self.click_point("confirm_submit", "弹窗 确认提交")

    def wait_quiz_finished(self) -> None:
        self.log("步骤：等待测验提交结果")
        deadline = time.time() + QUIZ_FINISH_TIMEOUT_SECONDS
        base = self.grab(REGIONS_PX["quiz_content"])
        while time.time() < deadline:
            time.sleep(2.0)
            img = self.grab(REGIONS_PX["quiz_content"])
            text = self.ocr.text(img)
            if "已完成" in text:
                self.log("页面出现“已完成”")
                return
            if diff_ratio(base, img) > 0.02:
                self.log("页面已发生变化，按提交成功处理")
                return
        self.save_debug("quiz_finish_timeout")
        raise AutomationError(
            "提交后未检测到“已完成”：可能确认弹窗没点到，或题目没答完。"
            "请看 debug/ 截图。"
        )

    def do_quiz(self, section_key: str, section_index: int) -> None:
        self.log("步骤：切到章节测验 Tab")
        self.click_point("tab_quiz", "顶部 Tab 2 章节测验")
        self.wait_quiz_loaded()

        if self.ocr.available:
            text = self.ocr.text(self.grab(REGIONS_PX["quiz_content"]))
            if "已完成" in text:
                self.log("本章测验已经显示“已完成”，跳过")
                return

        self.answer_quiz(section_key, section_index)
        self.submit_quiz()
        self.wait_quiz_finished()

    # ---------------- 主循环 ----------------
    def run(self) -> None:
        self.window = find_target_window()
        self.log(f"找到窗口：{self.window.title!r}（pid={self.window.pid}, exe={self.window.exe}）")
        if not activate_hwnd(self.window.hwnd):
            raise AutomationError("窗口无法置前，请手动点一下“学习通”窗口后重试。")
        self.log_screen_info()
        self.log(f"OCR：{'可用' if self.ocr.available else '不可用（只用颜色/像素判断）'}")
        self.log(f"答案文件：{'已加载' if self.answers else '无'}")
        self.log("提示：运行期间不要切窗口；Ctrl+C 可中止。")
        time.sleep(PAUSE_BEFORE_START)

        processed = 0
        max_sections = self.args.max_sections
        while max_sections <= 0 or processed < max_sections:
            self.log("=" * 62)
            self.log(f"开始第 {processed + 1} 个章节（上限：{'不限' if max_sections <= 0 else max_sections}）")

            section_key = ""
            if not self.looks_like_section_page():
                row = self.pick_next_section()
                if row is None:
                    self.log("没有可选的未完成章节，流程结束。")
                    break
                section_key = row.title
            else:
                self.log("当前已在章节详情页，直接处理这个章节")

            self.watch_video()
            self.do_quiz(section_key, processed + 1)
            processed += 1

            if max_sections > 0 and processed >= max_sections:
                break
            if not self.begin_next_section():
                break

        self.log(f"结束：共处理 {processed} 个章节。")
        self.log("如果还有未完成章节，可再次运行；已完成的章节会自动跳过（绿色勾）。")

    # ---------------- 调试 / 校准 ----------------
    def log_screen_info(self) -> None:
        self.log(
            f"屏幕 {self.screen.width}x{self.screen.height}，参考 {REF_W}x{REF_H}，"
            f"换算比例 x={self.sx:.4f} y={self.sy:.4f}"
        )

    def print_points(self) -> None:
        print("=" * 88)
        print("DRY-RUN：只打印坐标，不点击、不操作窗口。")
        self.log_screen_info()
        print("比例换算：实际像素 = (设计像素 / 2560 * 屏宽, 设计像素 / 1600 * 屏高)")
        print("-" * 88)
        print(f"{'名称':<18}{'设计像素':<18}{'比例':<24}{'实际像素':<18}说明")
        for key, (x, y) in POINTS_PX.items():
            ax, ay = self.abs_xy(x, y)
            print(
                f"{key:<18}({x:>4},{y:>4})      "
                f"({x / REF_W:.4f},{y / REF_H:.4f})       "
                f"({ax:>4},{ay:>4})      {POINT_LABELS.get(key, '')}"
            )
        print("-" * 88)
        print("右侧目录行（设计像素 y = 365 + 行号 * 43）：")
        for n in range(4):
            y = CATALOG_FIRST_Y_PX + n * CATALOG_ROW_H_PX
            ax, ay = self.abs_xy(CATALOG_CLICK_X_PX, y)
            print(f"  第 {n + 1} 行  y={y:>4}  →  实际 ({ax},{ay})")
        print("-" * 88)
        print(
            "测验选项（设计像素：x=%d，首行 y=%d，行距 %d）："
            % (QUIZ_OPTION_X_PX, QUIZ_OPTION_Y0_PX, QUIZ_OPTION_DY_PX)
        )
        for q in range(QUIZ_QUESTION_COUNT):
            for i, name in enumerate("ABCD"):
                y = QUIZ_OPTION_Y0_PX + q * QUIZ_QUESTION_DY_PX + i * QUIZ_OPTION_DY_PX
                ax, ay = self.abs_xy(QUIZ_OPTION_X_PX, y)
                print(f"  第 {q + 1} 题 {name}: ({QUIZ_OPTION_X_PX},{y}) → ({ax},{ay})")
        print("-" * 88)
        print("截图区域（设计像素）：")
        for key, region in REGIONS_PX.items():
            print(f"  {key:<14}{region}")
        print("=" * 88)
        print("主循环步骤：")
        print("  1) 激活“学习通”窗口")
        print("  2) 不在章节页 → 按目录橙色数字选未完成章节")
        print("  3) 点视频中央播放，每 5 秒检测“任务点已完成”（绿色像素）")
        print("  4) 点“2 章节测验”，等待加载（≤30 秒）")
        print(f"  5) 答题：quizzes.json 有答案用答案，否则全选模式；--answer-mode manual 则暂停等你作答")
        print("  6) 点“提交”→ 弹窗“提交”")
        print("  7) 等“已完成”→ 点“下一节”→ 回到步骤 2")
        print("=" * 88)
        print("若以上坐标与实际界面不符，请修改 run.py 顶部的 POINTS_PX / REGIONS_PX / 测验选项常量。")

    def probe_points(self) -> None:
        self.window = find_target_window()
        if not activate_hwnd(self.window.hwnd):
            raise AutomationError("窗口无法置前，请手动点一下“学习通”窗口后重试。")
        self.log("PROBE：鼠标会依次移动到各坐标点（不点击），请观察落点是否正确。")
        for key in POINTS_PX:
            ax, ay = self.abs_xy(*POINTS_PX[key])
            self.log(f"移动到 {key:<14} → ({ax},{ay})")
            pyautogui.moveTo(ax, ay, duration=0.25)
            time.sleep(1.0)
        self.log("完成。落点不对就改 run.py 顶部对应的设计像素值。")


# --------------------------------------------------------------------------- #
# CLI
# --------------------------------------------------------------------------- #

def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="学习通（cxstudy）看视频 → 章节测验 自动化脚本",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog=(
            "示例：\n"
            "  python run.py --dry-run\n"
            "  python run.py --probe\n"
            "  python run.py --max-sections 1 --answer-mode manual\n"
            "  python run.py --max-sections 0 --answer-mode auto\n"
        ),
    )
    parser.add_argument("--dry-run", action="store_true", help="只打印将点击的位置，不产生鼠标操作")
    parser.add_argument(
        "--probe", action="store_true", help="把鼠标依次移到各坐标点做人工校准（不点击）"
    )
    parser.add_argument(
        "--max-sections",
        type=int,
        default=0,
        help="最多处理多少个章节；0 表示一直处理到没有未完成章节（默认 0）",
    )
    parser.add_argument(
        "--answer-mode",
        choices=["auto", "manual"],
        default="auto",
        help="auto=按 quizzes.json 或全选策略作答；manual=暂停等人工作答（默认 auto）",
    )
    parser.add_argument("--verbose", action="store_true", help="输出更详细的日志")
    return parser


def _save_screen(tag: str) -> None:
    try:
        DEBUG_DIR.mkdir(parents=True, exist_ok=True)
        path = DEBUG_DIR / f"{datetime.now():%Y%m%d-%H%M%S}-{tag}.png"
        pyautogui.screenshot().save(path)
        LOG.warning("调试截图：%s", path)
    except Exception:
        pass


def main(argv: Optional[list[str]] = None) -> int:
    args = build_parser().parse_args(argv)
    setup_logging(args.verbose)
    enable_dpi_awareness()

    try:
        if args.dry_run:
            Automation(args).print_points()
            return 0
        if args.probe:
            Automation(args).probe_points()
            return 0
        Automation(args).run()
        return 0
    except KeyboardInterrupt:
        LOG.warning("收到 Ctrl+C，保存调试截图后退出 …")
        _save_screen("interrupted")
        return 130
    except AutomationError as exc:
        LOG.error("失败：%s", exc)
        _save_screen("error")
        return 1
    except Exception as exc:  # 兜底：打印栈并留一张截图
        LOG.exception("未处理的异常：%s", exc)
        _save_screen("unexpected")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
