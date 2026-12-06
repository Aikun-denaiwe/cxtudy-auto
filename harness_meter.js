"use strict";

const { execFileSync } = require("node:child_process");
const fs = require("node:fs");
const path = require("node:path");

const PRICING_URL = "https://api-docs.deepseek.com/zh-cn/quick_start/pricing/";
const RATES = {
  peak: { uncached: 2, cached: 0.04, output: 8 },
  "off-peak": { uncached: 1, cached: 0.02, output: 4 },
};

function beijingTime(epochMs) {
  return new Date(epochMs + 8 * 60 * 60 * 1000);
}

function plannedTier(epochMs, publicHoliday = false) {
  const local = beijingTime(epochMs);
  const day = local.getUTCDay();
  const hour = local.getUTCHours();
  const peak = (hour >= 9 && hour < 12) || (hour >= 14 && hour < 18);
  return !publicHoliday && day >= 1 && day <= 5 && peak ? "peak" : "off-peak";
}

function verifiedCount(value) {
  return Number.isSafeInteger(value) && value >= 0 ? value : null;
}

function usageRow(event, { publicHoliday = false } = {}) {
  const { message, turn, step } = event.data ?? {};
  const usage = event.data?.usage ?? {};
  const model = message?.source?.model ?? null;
  const validTime = Number.isFinite(event.time) && Number.isFinite(beijingTime(event.time).getTime());
  const tier = validTime ? plannedTier(event.time, publicHoliday) : null;
  const uncachedInputTokens = verifiedCount(usage.inputTokens);
  const cachedInputTokens = verifiedCount(usage.cacheReadTokens);
  const outputTokens = verifiedCount(usage.outputTokens);
  const cacheWriteTokens = verifiedCount(usage.cacheWriteTokens);
  const rate = RATES[tier];
  const canPrice = validTime && model === "deepseek-flash"
    && [uncachedInputTokens, cachedInputTokens, outputTokens].every((count) => count !== null)
    && (cacheWriteTokens === 0 || usage.cacheWriteTokens == null);
  const cost = canPrice
    ? (uncachedInputTokens * rate.uncached
      + cachedInputTokens * rate.cached
      + outputTokens * rate.output) / 1_000_000 : null;
  return {
    eventSeq: event.seq,
    turn,
    step,
    at: validTime ? beijingTime(event.time).toISOString().replace("Z", "+08:00") : null,
    model,
    tier,
    uncachedInputTokens,
    cachedInputTokens,
    outputTokens,
    cacheWriteTokens,
    estimatedCny: cost === null ? null : Number(cost.toFixed(10)),
    pricing: PRICING_URL,
  };
}

function parseHeadlessResult(jsonl) {
  const final = jsonl.split(/\r?\n/).filter(Boolean).map((line) => JSON.parse(line))
    .findLast((item) => item.type === "final");
  if (final?.reason?.kind !== "completed" || typeof final.sessionId !== "string"
      || typeof final.text !== "string" || !final.text.trim()) {
    throw new Error("Harness 未返回可核对的完成结果");
  }
  return final;
}

function readSession(home, sessionId) {
  if (!/^session-[0-9a-f-]{36}$/i.test(sessionId)) throw new Error("会话 ID 格式无效");
  const root = path.join(home, "sessions");
  const matches = fs.readdirSync(root, { recursive: true }).filter((name) =>
    path.basename(path.dirname(name)) === sessionId && name.endsWith(".zstd"));
  if (matches.length !== 1) throw new Error("未找到唯一的 Harness 会话日志");
  const data = execFileSync("zstd", ["-q", "-d", "-c", "--", path.join(root, matches[0])],
    { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  return data.trimEnd().split("\n").filter(Boolean).map((line) => JSON.parse(line));
}

function summarizeSession(log, { sessionId, course, chapter, purpose, publicHoliday = false }) {
  const events = log.filter((event) => event.type === "assistant/message");
  if (events.length === 0) throw new Error("会话日志暂未记录模型用量");
  const rows = events.map((event) => ({
    course, chapter, purpose, sessionId, ...usageRow(event, { publicHoliday }),
  }));
  return {
    course,
    chapter,
    sessionId,
    modelCalls: rows.length,
    incompleteCalls: rows.filter((row) => row.estimatedCny === null).length,
    pricedCny: Number(rows.reduce((sum, row) => sum + (row.estimatedCny ?? 0), 0).toFixed(10)),
    rows,
  };
}

function recordSession(options) {
  const { home, sessionId } = options;
  const report = summarizeSession(readSession(home, sessionId), options);
  const logs = path.join(__dirname, "logs");
  fs.mkdirSync(logs, { recursive: true });
  const file = path.join(logs, `model-cost-${sessionId}.json`);
  fs.writeFileSync(file, JSON.stringify(report, null, 2) + "\n");
  return { file, ...report };
}

module.exports = { usageRow, parseHeadlessResult, summarizeSession, recordSession };
