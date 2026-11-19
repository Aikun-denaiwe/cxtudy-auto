import unittest

from PIL import Image, ImageDraw

from course_video import Line, chapter_row, find_play_control, task_done


class LayoutTests(unittest.TestCase):
    def test_completed_marker(self):
        self.assertTrue(task_done([Line("任 务 点 已 完 成", 10, 10, 60, 22)]))

    def test_pending_marker_does_not_count_as_complete(self):
        self.assertFalse(task_done([
            Line("任务点", 10, 10, 40, 22),
            Line("完成条件：观看时长需达到90%", 50, 10, 300, 22),
            Line("未完成任务点前不可拖拽", 302, 10, 400, 22),
        ]))

    def test_first_ocr_prefix_must_match_chapter(self):
        correct = Line("3 ． 1 传 统 文 化 中 的 劳 动 观", 70, 50, 251, 64)
        wrong = Line("3 ． 10 其他", 70, 28, 251, 42)
        self.assertIs(chapter_row([wrong, correct], "3.1", "传统文化中的劳动观"), correct)

    def test_mismatched_chapter_title_weak_or_obscured_is_not_clicked(self):
        self.assertIsNone(chapter_row(
            [Line("3 ． 1", 70, 50, 170, 64)], "3.1", "传统文化中的劳动观"
        ))


    def test_recognizes_the_paused_player_control(self):
        image = Image.new("RGB", (1733, 1125), "black")
        draw = ImageDraw.Draw(image)
        x, y, radius = 896, 817, 45
        draw.ellipse((x-radius, y-radius, x+radius, y+radius), fill="#a1a1a1")
        draw.polygon([(x-11, y-18), (x-11, y+18), (x+20, y)], fill="#101010")
        found = find_play_control(image)
        self.assertIsNotNone(found)
        self.assertLess(abs(found[0]-x), 5)
        self.assertLess(abs(found[1]-y), 5)

    def test_does_not_click_a_blank_player_or_a_full_video_frame(self):
        for color in ["black", "#a1a1a1", "#1d7896"]:
            self.assertIsNone(find_play_control(Image.new("RGB", (1733, 1125), color)))

if __name__ == "__main__":
    unittest.main()
