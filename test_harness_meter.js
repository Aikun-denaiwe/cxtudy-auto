const test = require("node:test");
const assert = require("node:assert/strict");
const { usageRow, parseHeadlessResult } = require("./harness_meter");

function event(date, seq, usage, model = "deepseek-flash") {
  return {
    type: "assistant/message", seq, time: Date.parse(date),
    data: { turn: 3, step: 1, message: { source: { model } }, usage },
  };
}

test("separates existing cache usage and normal usage at peak prices", () => {
  const row = usageRow(event("2026-11-19T10:00:00+08:00", 17, {
    inputTokens: 1000, cacheReadTokens: 2000, outputTokens: 100, cacheWriteTokens: 0,
  }));
  assert.equal(row.estimatedCny, 0.00288);
  assert.equal(row.tier, "peak");
  assert.equal(row.uncachedInputTokens, 1000);
});

test("records missing usage as unknown", () => {
  const row = usageRow(event("2026-11-19T13:00:00+08:00", 17, {
    inputTokens: 1000, outputTokens: 100,
  }));
  assert.equal(row.estimatedCny, null);
  assert.equal(row.tier, "off-peak");
});

test("does not price a different route as deepseek-flash", () => {
  const row = usageRow(event("2026-11-19T13:00:00+08:00", 17, {
    inputTokens: 1000, cacheReadTokens: 0, outputTokens: 100,
  }, "other-model"));
  assert.equal(row.estimatedCny, null);
});

test("only accepts a completed headless result with a session ID", () => {
  const packet = { type: "final", sessionId: "session-123", reason: { kind: "completed" }, text: "{}" };
  assert.equal(parseHeadlessResult(JSON.stringify(packet)).sessionId, "session-123");
  assert.throws(() => parseHeadlessResult(JSON.stringify({ ...packet, reason: { kind: "error" } })));
});
