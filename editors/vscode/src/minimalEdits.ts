export interface TextChange {
  start: number;
  end: number;
  newText: string;
}

interface Line {
  start: number;
  end: number;
  full: string;
}

const maxLcsCells = 2_000_000;
const maxLocalChanges = 64;

/**
 * Computes non-overlapping edits that turn the original text into the formatted text. Unchanged lines are left
 * untouched so the editor keeps the cursor and selection outside changed regions.
 */
export function computeTextChanges(original: string, formatted: string): TextChange[] {
  if (original === formatted) {
    return [];
  }

  const oldLines = splitLines(original);
  const newLines = splitLines(formatted);

  let prefix = 0;
  while (
    prefix < oldLines.length &&
    prefix < newLines.length &&
    oldLines[prefix].full === newLines[prefix].full
  ) {
    prefix++;
  }

  let suffix = 0;
  while (
    suffix < oldLines.length - prefix &&
    suffix < newLines.length - prefix &&
    oldLines[oldLines.length - 1 - suffix].full === newLines[newLines.length - 1 - suffix].full
  ) {
    suffix++;
  }

  const oldEndLine = oldLines.length - suffix;
  const newEndLine = newLines.length - suffix;
  const oldCount = oldEndLine - prefix;
  const newCount = newEndLine - prefix;
  if (oldCount === 0 && newCount === 0) {
    return [{ start: 0, end: original.length, newText: formatted }];
  }

  if (oldCount * newCount > maxLcsCells) {
    const oldStart = oldLines[prefix].start;
    const oldEnd = oldEndLine < oldLines.length ? oldLines[oldEndLine].start : original.length;
    const newStart = newLines[prefix].start;
    const newEnd = newEndLine < newLines.length ? newLines[newEndLine].start : formatted.length;
    return [{ start: oldStart, end: oldEnd, newText: formatted.slice(newStart, newEnd) }];
  }

  const width = newCount + 1;
  const lcs = new Uint32Array((oldCount + 1) * width);
  for (let i = oldCount - 1; i >= 0; i--) {
    for (let j = newCount - 1; j >= 0; j--) {
      lcs[i * width + j] =
        oldLines[prefix + i].full === newLines[prefix + j].full
          ? lcs[(i + 1) * width + j + 1] + 1
          : Math.max(lcs[(i + 1) * width + j], lcs[i * width + j + 1]);
    }
  }

  const changes: TextChange[] = [];
  let oldIndex = prefix;
  let newIndex = prefix;
  let blockOldStart = -1;
  let blockNewStart = -1;

  const flush = () => {
    if (blockOldStart < 0) {
      return;
    }

    const start = blockOldStart < oldLines.length ? oldLines[blockOldStart].start : original.length;
    const end = oldIndex < oldLines.length ? oldLines[oldIndex].start : original.length;
    const newStart = blockNewStart < newLines.length ? newLines[blockNewStart].start : formatted.length;
    const newEnd = newIndex < newLines.length ? newLines[newIndex].start : formatted.length;
    changes.push({ start, end, newText: formatted.slice(newStart, newEnd) });
    blockOldStart = -1;
    blockNewStart = -1;
  };

  while (oldIndex < oldEndLine || newIndex < newEndLine) {
    if (
      oldIndex < oldEndLine &&
      newIndex < newEndLine &&
      oldLines[oldIndex].full === newLines[newIndex].full
    ) {
      flush();
      oldIndex++;
      newIndex++;
      continue;
    }

    if (blockOldStart < 0) {
      blockOldStart = oldIndex;
      blockNewStart = newIndex;
    }

    const oldMid = oldIndex - prefix;
    const newMid = newIndex - prefix;
    if (
      newIndex >= newEndLine ||
      (oldIndex < oldEndLine &&
        lcs[(oldMid + 1) * width + newMid] >= lcs[oldMid * width + newMid + 1])
    ) {
      oldIndex++;
    } else {
      newIndex++;
    }
  }
  flush();

  return changes.length > maxLocalChanges
    ? [{ start: 0, end: original.length, newText: formatted }]
    : changes;
}

function splitLines(text: string): Line[] {
  const lines: Line[] = [];
  let start = 0;
  while (start < text.length) {
    const newline = text.indexOf("\n", start);
    const end = newline < 0 ? text.length : newline + 1;
    lines.push({ start, end, full: text.slice(start, end) });
    start = end;
  }
  return lines;
}
