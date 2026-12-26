import * as assert from "node:assert/strict";
import * as fs from "node:fs";
import * as path from "node:path";
import { test } from "node:test";
import { runFormatter } from "../src/runFormatter";

// Compiled to out/test/, so the fake CLI (plain JavaScript) is two levels up in test/.
const fake = path.resolve(__dirname, "..", "..", "test", "fakeRazorpier.js");
const command = [process.execPath, fake];
const base = { command, filePath: "Pages/Index.razor", cwd: process.cwd(), timeoutMs: 10_000 };

test("returns the formatted text", async () => {
  const result = await runFormatter({ ...base, text: "<p>héllo</p>\n" });
  assert.deepEqual(result, { ok: true, text: "<P>HÉLLO</P>\n" });
});

test("reports the error from stderr when formatting fails", async () => {
  const result = await runFormatter({ ...base, text: "fail" });
  assert.deepEqual(result, { ok: false, message: "Pages/Index.razor(1,1): error RZP0001: broken" });
});

test("reports a missing program", async () => {
  const result = await runFormatter({ ...base, command: ["razorpier-does-not-exist"], text: "x" });
  assert.equal(result.ok, false);
  assert.match(!result.ok ? result.message : "", /Could not start 'razorpier-does-not-exist'/);
});

test("reports an empty command", async () => {
  const result = await runFormatter({ ...base, command: [], text: "x" });
  assert.deepEqual(result, { ok: false, message: "razorpier.command is empty." });
});

test("gives up after the timeout", async () => {
  const result = await runFormatter({ ...base, text: "hang", timeoutMs: 500 });
  assert.deepEqual(result, { ok: false, message: "Razorpier did not finish within 0.5 s." });
});

test("manifest requires trust and machine-scopes the command setting", () => {
  const manifest = JSON.parse(
    fs.readFileSync(path.resolve(__dirname, "..", "..", "package.json"), "utf8"),
  ) as {
    capabilities?: { untrustedWorkspaces?: { supported?: boolean } };
    contributes?: {
      configuration?: { properties?: Record<string, { scope?: string }> };
    };
  };
  assert.equal(manifest.capabilities?.untrustedWorkspaces?.supported, false);
  assert.equal(manifest.contributes?.configuration?.properties?.["razorpier.command"]?.scope, "machine");
});

// With RAZORPIER_CLI set to the built CLI executable, run the real thing too.
const cli = process.env.RAZORPIER_CLI;
test("formats with the real CLI", { skip: !cli && "RAZORPIER_CLI is not set" }, async () => {
  const formatted = await runFormatter({ ...base, command: [cli!], text: "<div   class=\"x\"  >hi</div>\n" });
  assert.deepEqual(formatted, { ok: true, text: "<div class=\"x\">hi</div>\n" });

  const broken = await runFormatter({ ...base, command: [cli!], text: "<div>@{\n" });
  assert.equal(broken.ok, false);
  assert.match(!broken.ok ? broken.message : "", /RZP0001/);
});
