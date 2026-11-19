"""Verify video completion in the foreground learning client using Windows OCR."""

from __future__ import annotations

import argparse
import json
import re
import sys
import time
import unicodedata
from collections import deque
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parent

# Coordinates inside the visible client image, checked against the live layout.
AREAS = {
    "title": (0.11, 0.144, 0.67, 0.222),
    "tabs": (0.11, 0.215, 0.43, 0.285),
    "marker": (0.12, 0.287, 0.46, 0.352),
    "directory": (0.727, 0.19, 0.98, 0.99),
}
POLL_SECONDS = 10
LABOR_PLAYLIST = [
    tuple(section)
    for section in json.loads((ROOT / "labor_video_playlist.json").read_text(encoding="utf-8"))
]


@dataclass(frozen=True)
class Line:
    text: str
    left: int
    top: int
    right: int
    bottom: int


def normalized(text: str) -> str:
    return "".join(unicodedata.normalize("NFKC", text).split())


def task_done(lines: list[Line]) -> bool:
    return any("任务点已完成" in normalized(line.text) for line in lines)


def chapter_row(lines: list[Line], number: str, title: str) -> Line | None:
    pattern = re.compile(rf"^{re.escape(number)}(?!\d)")
    title_prefix = normalized(title)[:5]
    for line in lines:
        text = normalized(line.text)
        match = pattern.match(text)
        if match and text[match.end():].startswith(title_prefix):
            return line
    return None


def find_play_control(image) -> tuple[int, int] | None:
    """Match the client's gray play circle and dark triangle on a black poster."""
    width, height = image.size
    left, top = int(width * 0.44), int(height * 0.61)
    right, bottom = int(width * 0.60), int(height * 0.85)
    crop = image.crop((left, top, right, bottom)).convert("RGB")
    pixels = crop.load()

    def gray(x, y):
        channels = pixels[x, y]
        return 88 <= channels[0] <= 225 and max(channels) - min(channels) <= 20

    def dark(x, y):
        return max(pixels[x, y]) <= 45

    seen = set()
    controls = []
    for y in range(crop.height):
        for x in range(crop.width):
            block = (x, y)
            if block in seen or not gray(x, y):
                continue
            seen.add(block)
            queue = deque([block])
            area = 0
            x1 = x2 = x
            y1 = y2 = y
            while queue:
                px, py = queue.popleft()
                area += 1
                x1, x2, y1, y2 = min(x1, px), max(x2, px), min(y1, py), max(y2, py)
                for nx, ny in ((px+1, py), (px-1, py), (px, py+1), (px, py-1)):
                    if 0 <= nx < crop.width and 0 <= ny < crop.height and (nx, ny) not in seen and gray(nx, ny):
                        seen.add((nx, ny))
                        queue.append((nx, ny))
            bw, bh = x2 - x1 + 1, y2 - y1 + 1
            if not (width * 0.041 <= bw <= width * 0.064 and 0.89 <= bw / bh <= 1.12):
                continue
            if not 0.51 <= area / (bw * bh) <= 0.81:
                continue
            cx, cy = (x1 + x2) // 2, (y1 + y2) // 2
            margin = max(3, int(bw * 0.13))
            if not (x1 >= margin and x2 + margin < crop.width and y1 >= margin and y2 + margin < crop.height):
                continue
            if not all(dark(px, py) for px, py in
                       ((x1 - margin, cy), (x2 + margin, cy), (cx, y1 - margin), (cx, y2 + margin))):
                continue
            if dark(cx, cy) and gray(cx - int(bw * 0.34), cy) and gray(cx + int(bw * 0.34), cy):
                controls.append((left + cx, top + cy))
    return controls[0] if len(controls) == 1 else None

class LayoutError(RuntimeError):
    """The current window cannot be verified."""


class Desktop:
    def __init__(self) -> None:
        sys.path.insert(0, str(ROOT / ".ocr-vendor"))
        import run
        import winocr
        from PIL import ImageGrab

        self.base = run
        self.base.pyautogui.FAILSAFE = True
        self.base.enable_dpi_awareness()
        self.focus = self._foreground()
        self.grab = ImageGrab.grab
        self.recognize = winocr.recognize_pil_sync

    def _foreground(self) -> int:
        hwnd = self.base.user32.GetForegroundWindow()
        if not hwnd:
            raise LayoutError("当前没有可核对的前台窗口")
        process = self.base._process_exe(self.base._window_pid(hwnd))
        if Path(process).name.casefold() != "cxstudy.exe":
            raise LayoutError("请保持学习通客户端在前台")
        return hwnd

    def capture(self):
        if self._foreground() != self.focus:
            raise LayoutError("当前学习通窗口发生变化")
        window = self.base.gw.Win32Window(self.focus)
        left, top, width, height = window.box
        screen = self.base.pyautogui.size()
        bounds = (max(0, left), max(0, top), min(left + width, screen.width),
                  min(top + height, screen.height))
        if bounds[2] - bounds[0] < 1050 or bounds[3] - bounds[1] < 650:
            raise LayoutError("课程窗口的可见尺寸不足，无法可靠识别布局")
        image = self.grab(bounds)
        if self._foreground() != self.focus:
            raise LayoutError("截图期间前台窗口发生变化")
        return image, bounds

    def read(self, image, area: str) -> list[Line]:
        fx1, fy1, fx2, fy2 = AREAS[area]
        left, top = int(fx1 * image.width), int(fy1 * image.height)
        right, bottom = int(fx2 * image.width), int(fy2 * image.height)
        result = self.recognize(image.crop((left, top, right, bottom)), "zh-Hans")
        lines = []
        for entry in result.get("lines", []):
            words = entry.get("words", [])
            if not words:
                continue
            boxes = [word["bounding_rect"] for word in words]
            lines.append(Line(
                "".join(word["text"] for word in words),
                left + int(min(box["x"] for box in boxes)),
                top + int(min(box["y"] for box in boxes)),
                left + int(max(box["x"] + box["width"] for box in boxes)),
                top + int(max(box["y"] + box["height"] for box in boxes)),
            ))
        return lines

    def position_for_input(self, x: int, y: int) -> None:
        if self._foreground() != self.focus:
            raise LayoutError("桌面输入前前台窗口发生变化")
        if not self.base.user32.SetCursorPos(x, y):
            raise LayoutError("当前运行环境无法向 Windows 桌面发送鼠标输入")
        if tuple(self.base.pyautogui.position()) != (x, y):
            raise LayoutError("Windows 未确认鼠标到达目标位置")

    def click(self, x: int, y: int) -> None:
        self.position_for_input(x, y)
        self.base.pyautogui.click()

    def find_chapter(self, number: str, title: str, *, allow_scroll: bool) -> tuple[Line, tuple]:
        positions = [0, 5, 5, 5, -6, -6, -6, -6] if allow_scroll else [0]
        for scroll in positions:
            image, bounds = self.capture()
            if scroll:
                if self._foreground() != self.focus:
                    raise LayoutError("目录滚动前前台窗口发生变化")
                x = bounds[0] + int(image.width * 0.92)
                y = bounds[1] + int(image.height * 0.68)
                self.position_for_input(x, y)
                self.base.pyautogui.scroll(scroll)
                time.sleep(0.75)
                image, bounds = self.capture()
            lines = self.read(image, "directory")
            row = chapter_row(lines, number, title)
            if row:
                time.sleep(0.4)
                next_image, next_bounds = self.capture()
                next_row = chapter_row(self.read(next_image, "directory"), number, title)
                if next_row and bounds == next_bounds and abs(row.top - next_row.top) <= 3:
                    return next_row, next_bounds
        raise LayoutError(f"右侧目录没有核对到 {number} {title}")

    def open_chapter(self, current_title: str, number: str, next_title: str) -> None:
        if self.state(current_title) != "已完成":
            raise LayoutError("当前视频尚未完成，保留在本节")
        row, bounds = self.find_chapter(number, next_title, allow_scroll=True)
        if self._foreground() != self.focus:
            raise LayoutError("点击前前台窗口发生变化")
        self.click(
            bounds[0] + (row.left + row.right) // 2,
            bounds[1] + (row.top + row.bottom) // 2,
        )
        for _ in range(10):
            time.sleep(0.6)
            if self._foreground() != self.focus:
                raise LayoutError("切章期间前台窗口发生变化")
            try:
                state = self.state(next_title)
            except LayoutError:
                continue
            log(f"{number} {next_title}：{state}")
            return
        raise LayoutError(f"切章后未核对到 {number} {next_title}")

    def state(self, title: str) -> str:
        image, _ = self.capture()
        current = "".join(normalized(line.text) for line in self.read(image, "title"))
        if normalized(title) not in current:
            raise LayoutError("当前页面标题与指定章节不一致")
        tabs = "".join(normalized(line.text) for line in self.read(image, "tabs"))
        if "视频" not in tabs:
            raise LayoutError("当前页面没有识别到视频入口")
        marker = self.read(image, "marker")
        if task_done(marker):
            return "已完成"
        if any("任务点" in normalized(line.text) for line in marker):
            return "待完成"
        raise LayoutError("暂时未识别到视频任务点标记")


    def play(self, title: str) -> None:
        if self.state(title) == "已完成":
            return
        for _ in range(4):
            time.sleep(0.8)
            image, bounds = self.capture()
            button = find_play_control(image)
            if not button:
                continue
            second, current_bounds = self.capture()
            if bounds != current_bounds or find_play_control(second) != button:
                continue
            if self._foreground() != self.focus:
                raise LayoutError("开始播放前前台窗口发生变化")
            x, y = button
            self.click(bounds[0] + x, bounds[1] + y)
            time.sleep(2)
            image, _ = self.capture()
            if find_play_control(image) == button:
                raise LayoutError("点击播放后仍看到暂停时的播放按钮")
            log(f"{title}：已点击播放器原生播放按钮")
            return
        raise LayoutError(f"{title}：未确认到可点击的播放器按钮")


def wait_for_completion(screen: Desktop, title: str, timeout_minutes: int) -> None:
    state = screen.state(title)
    log(f"{title}：{state}")
    if state == "已完成":
        return
    deadline = time.monotonic() + timeout_minutes * 60
    consecutive = 0
    next_status = time.monotonic() + 60
    while time.monotonic() < deadline:
        time.sleep(POLL_SECONDS)
        try:
            state = screen.state(title)
            consecutive = 0
        except LayoutError as exc:
            consecutive += 1
            log(f"界面校验 {consecutive}/3：{exc}")
            if consecutive == 3:
                raise
            continue
        if state == "已完成":
            log(f"{title}：客户端显示任务点已完成")
            return
        if time.monotonic() >= next_status:
            log(f"{title}：等待平台结算")
            next_status = time.monotonic() + 60
    raise LayoutError(f"{title}：等待平台完成标记超时")

def log(message: str) -> None:
    print(f"{datetime.now():%Y-%m-%d %H:%M:%S} {message}", flush=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("title", help="当前视频章节的完整标题")
    actions = parser.add_mutually_exclusive_group()
    actions.add_argument("--watch", action="store_true", help="等待客户端的完成标记")
    actions.add_argument("--locate", nargs=2, metavar=("编号", "标题"), help="只核对当前目录里的目标")
    actions.add_argument("--open-after", nargs=2, metavar=("编号", "标题"),
                         help="当前视频完成时，按右侧目录打开指定章节")
    actions.add_argument("--labor-video-pass", action="store_true", help="从当前章节继续已核对的劳动教育视频目录")
    actions.add_argument("--detect-play", action="store_true", help="只检查当前页面是否存在播放按钮")
    parser.add_argument("--timeout-minutes", type=int, default=60)
    args = parser.parse_args()
    if args.timeout_minutes <= 0:
        parser.error("--timeout-minutes 必须大于零")
    try:
        screen = Desktop()
        if args.locate:
            row, _ = screen.find_chapter(*args.locate, allow_scroll=False)
            log(f"目标准确匹配到目录文字：{row.text}")
            return 0
        if args.open_after:
            screen.open_chapter(args.title, *args.open_after)
            return 0
        if args.detect_play:
            frame, _ = screen.capture()
            log(f"已识别播放按钮位置：{find_play_control(frame)}")
            return 0
        if args.labor_video_pass:
            titles = [title for _, title in LABOR_PLAYLIST]
            if args.title not in titles:
                raise LayoutError("当前章节不在已核对的劳动教育续播目录")
            current = args.title
            if screen.state(current) != "已完成":
                frame, _ = screen.capture()
                if find_play_control(frame):
                    screen.play(current)
            wait_for_completion(screen, current, args.timeout_minutes)
            for number, title in LABOR_PLAYLIST[titles.index(current) + 1:]:
                screen.open_chapter(current, number, title)
                screen.play(title)
                wait_for_completion(screen, title, args.timeout_minutes)
                current = title
            log("已核完劳动理论教育配置内的视频目录")
            return 0
        if args.watch:
            wait_for_completion(screen, args.title, args.timeout_minutes)
        else:
            log(f"{args.title}：{screen.state(args.title)}")
        return 0
    except (LayoutError, ImportError) as exc:
        log(str(exc))
        return 2
    except KeyboardInterrupt:
        log("已按用户指令停止")
        return 130


if __name__ == "__main__":
    raise SystemExit(main())
