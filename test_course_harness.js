const test = require("node:test");
const assert = require("node:assert/strict");
const { validateAnswers } = require("./course_harness");

const questions = [
  { id: "1", type: "single", text: "测试题一", options: ["选项甲", "选项乙"] },
  { id: "2", type: "multiple", text: "测试题二", options: ["选项丙", "选项丁"] },
];

test("matches option text to the actual displayed options by question ID", () => {
  const answers = validateAnswers(questions, { answers: [
    { id: "2", choices: ["选项丁", "选项丙"] },
    { id: "1", choices: ["选项乙"] },
  ] });
  assert.deepEqual(answers.map((item) => item.selected), [[1], [1, 0]]);
});

test("refuses a fabricated answer and multiple answers to a single-choice question", () => {
  for (const choices of [["A"], ["选项甲", "选项乙"]]) {
    assert.throws(() => validateAnswers(questions, {
      answers: [{ id: "1", choices }, { id: "2", choices: ["选项丙"] }],
    }));
  }
});

test("refuses a missing or duplicate question result", () => {
  for (const answers of [
    [{ id: "1", choices: ["选项甲"] }],
    [{ id: "1", choices: ["选项甲"] }, { id: "1", choices: ["选项乙"] }],
  ]) assert.throws(() => validateAnswers(questions, { answers }));
});
