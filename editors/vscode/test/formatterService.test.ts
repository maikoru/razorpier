import * as assert from "node:assert/strict";
import * as path from "node:path";
import { test } from "node:test";
import { FormatterService } from "../src/formatterService";

const fake = path.resolve(__dirname, "..", "..", "test", "fakeRazorpier.js");
const base = {
  command: [process.execPath, fake],
  filePath: "Pages/Index.razor",
  cwd: process.cwd(),
  timeoutMs: 2_000,
};

test("uses the persistent server for multiple requests", async () => {
  const service = new FormatterService();
  try {
    assert.deepEqual(await service.format({ ...base, text: "one" }), { ok: true, text: "ONE" });
    assert.deepEqual(await service.format({ ...base, text: "two" }), { ok: true, text: "TWO" });
  } finally {
    service.dispose();
  }
});

test("falls back to one-shot calls when the server crashes", async () => {
  const service = new FormatterService();
  try {
    assert.deepEqual(await service.format({ ...base, text: "one" }), { ok: true, text: "ONE" });
    assert.deepEqual(await service.format({ ...base, text: "crash" }), {
      ok: true,
      text: "CRASH",
    });
    assert.deepEqual(await service.format({ ...base, text: "two" }), { ok: true, text: "TWO" });
  } finally {
    service.dispose();
  }
});

test("returns formatter errors from the server", async () => {
  const service = new FormatterService();
  try {
    const result = await service.format({ ...base, text: "fail" });
    assert.equal(result.ok, false);
    assert.match(!result.ok ? result.message : "", /RZP0001/);
  } finally {
    service.dispose();
  }
});

test("can disable the server and use one-shot calls", async () => {
  const service = new FormatterService();
  service.setUseServer(false);
  try {
    assert.deepEqual(await service.format({ ...base, text: "one" }), { ok: true, text: "ONE" });
  } finally {
    service.dispose();
  }
});

const cli = process.env.RAZORPIER_CLI;
test("formats with the real CLI server", { skip: !cli && "RAZORPIER_CLI is not set" }, async () => {
  const service = new FormatterService();
  try {
    const request = {
      ...base,
      command: [cli!],
      filePath: path.join(process.cwd(), "Pages", "Index.razor"),
    };
    assert.deepEqual(await service.format({ ...request, text: "<div   class=\"x\"  >hi</div>\n" }), {
      ok: true,
      text: "<div class=\"x\">hi</div>\n",
    });
    assert.deepEqual(await service.format({ ...request, text: "<p   >two</p>\n" }), {
      ok: true,
      text: "<p>two</p>\n",
    });
  } finally {
    service.dispose();
  }
});
