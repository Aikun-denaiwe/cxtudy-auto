"""Offline checks. Never import the real keyboard or mouse driver."""
import sys
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

with patch.dict(sys.modules, {"pyautogui": Mock(), "pygetwindow": Mock()}):
    import run


class LegacyTests(unittest.TestCase):
    def setUp(self):
        self.app = run.Automation.__new__(run.Automation)
        self.app.args = SimpleNamespace(answer_mode="auto")
        self.app.answers = {}
        self.app.ocr = SimpleNamespace(available=False)
        for method in ("log", "ensure_foreground", "click_options", "grab", "save_debug"):
            setattr(self.app, method, Mock())

    def test_default_manual(self):
        self.assertEqual(run.build_parser().parse_args([]).answer_mode, "manual")

    def test_missing_invalid_or_generic_answer_never_clicks(self):
        for item in (None, [], [True], [4], [0, 0], {"tf": "unknown"}):
            self.app.answers = {"a": item, "default": [0]}
            with self.assertRaises(run.AutomationError):
                self.app.answer_quiz("a", 1)
        self.app.answers = {"default": [0]}
        with self.assertRaises(run.AutomationError):
            self.app.answer_quiz("unmatched", 4)
        self.app.click_options.assert_not_called()

    def test_known_selection(self):
        self.app.answers = {"a": [0, 2]}
        self.app.answer_quiz("a", 1)
        self.app.click_options.assert_called_once_with([0, 2])

    def test_eof_cancels(self):
        with patch("builtins.input", side_effect=EOFError), patch("builtins.print"), patch.object(run.time, "sleep"):
            with self.assertRaises(run.AutomationError):
                self.app.manual_answer()

    def test_changed_picture_is_not_receipt(self):
        self.app.ocr = SimpleNamespace(available=True, text=lambda _: "提交失败")
        with patch.object(run.time, "sleep"), patch.object(run.time, "time", side_effect=[0, 1, 1000]), patch.object(run, "diff_ratio", return_value=.5):
            with self.assertRaises(run.AutomationError):
                self.app.wait_quiz_finished()

    def test_partial_completion_is_not_a_receipt(self):
        self.app.ocr = SimpleNamespace(available=True, text=lambda _: "已完成 1/3 题")
        with patch.object(run.time, "sleep"), patch.object(run.time, "time", side_effect=[0, 1, 1000]):
            with self.assertRaises(run.AutomationError):
                self.app.wait_quiz_finished()

    def test_explicit_receipt(self):
        self.app.ocr = SimpleNamespace(available=True, text=lambda _: "提交成功")
        with patch.object(run.time, "sleep"), patch.object(run.time, "time", side_effect=[0, 1, 1000]):
            self.app.wait_quiz_finished()
