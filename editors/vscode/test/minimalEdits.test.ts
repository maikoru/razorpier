import * as assert from "node:assert/strict";
import { test } from "node:test";
import { computeTextChanges, type TextChange } from "../src/minimalEdits";

function applyChanges(original: string, changes: TextChange[]): string {
  let result = "";
  let offset = 0;
  for (const change of changes) {
    assert.ok(change.start >= offset, "changes must be ordered and non-overlapping");
    result += original.slice(offset, change.start) + change.newText;
    offset = change.end;
  }
  return result + original.slice(offset);
}

test("returns no changes for equal text", () => {
  assert.deepEqual(computeTextChanges("same\n", "same\n"), []);
});

test("replaces only the changed line", () => {
  const original = "a\nold\nc\n";
  const changes = computeTextChanges(original, "a\nnew\nc\n");
  assert.deepEqual(changes, [{ start: 2, end: 6, newText: "new\n" }]);
  assert.equal(applyChanges(original, changes), "a\nnew\nc\n");
});

test("keeps separate changed regions as separate edits", () => {
  const original = "a\nold1\nkeep\nold2\nend\n";
  const formatted = "a\nnew1\nkeep\nnew2\nend\n";
  const changes = computeTextChanges(original, formatted);
  assert.equal(changes.length, 2);
  assert.deepEqual(changes, [
    { start: 2, end: 7, newText: "new1\n" },
    { start: 12, end: 17, newText: "new2\n" },
  ]);
  assert.equal(applyChanges(original, changes), formatted);
});

test("handles insertions and deletions", () => {
  const inserted = computeTextChanges("a\nb\n", "a\nx\nb\n");
  assert.deepEqual(inserted, [{ start: 2, end: 2, newText: "x\n" }]);
  assert.equal(applyChanges("a\nb\n", inserted), "a\nx\nb\n");

  const deleted = computeTextChanges("a\nx\nb\n", "a\nb\n");
  assert.deepEqual(deleted, [{ start: 2, end: 4, newText: "" }]);
  assert.equal(applyChanges("a\nx\nb\n", deleted), "a\nb\n");
});

test("handles line-ending changes exactly", () => {
  const original = "a\r\nb\r\n";
  const formatted = "a\nb\n";
  const changes = computeTextChanges(original, formatted);
  assert.equal(applyChanges(original, changes), formatted);
});

test("falls back to a full replace when many regions change", () => {
  const oldLines = Array.from({ length: 150 }, (_, i) => `old-${i}\n`);
  const newLines = Array.from({ length: 150 }, (_, i) => `new-${i}\n`);
  const original = oldLines.join("");
  const formatted = newLines.join("");
  const changes = computeTextChanges(original, formatted);
  assert.deepEqual(changes, [{ start: 0, end: original.length, newText: formatted }]);
  assert.equal(applyChanges(original, changes), formatted);
});
