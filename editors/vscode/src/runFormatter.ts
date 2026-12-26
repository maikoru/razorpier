import { spawn } from "node:child_process";

export interface FormatRequest {
  /** The program followed by its arguments, for example ["razorpier"] or ["dotnet", "razorpier"]. */
  command: readonly string[];
  /** Path of the document; selects the file kind and the configuration. It does not need to exist. */
  filePath: string;
  /** The document text. */
  text: string;
  /** Working directory for the process. */
  cwd: string;
  timeoutMs: number;
}

export type FormatResult = { ok: true; text: string } | { ok: false; message: string };

/**
 * Pipes the text through `razorpier format --stdin-path <file>`. Razorpier writes the formatted text to stdout and
 * exits with 0; on a parse or format error it writes the error to stderr and exits with 1.
 */
export function runFormatter(request: FormatRequest): Promise<FormatResult> {
  const [program, ...prefix] = request.command;
  if (!program) {
    return Promise.resolve({ ok: false, message: "razorpier.command is empty." });
  }

  return new Promise((resolve) => {
    let settled = false;
    const finish = (result: FormatResult) => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        resolve(result);
      }
    };

    const child = spawn(program, [...prefix, "format", "--stdin-path", request.filePath], {
      cwd: request.cwd,
      stdio: ["pipe", "pipe", "pipe"],
      windowsHide: true,
      shell: false,
    });

    const stdout: Buffer[] = [];
    const stderr: Buffer[] = [];
    child.stdout.on("data", (chunk: Buffer) => stdout.push(chunk));
    child.stderr.on("data", (chunk: Buffer) => stderr.push(chunk));

    const timer = setTimeout(() => {
      child.kill();
      finish({ ok: false, message: `Razorpier did not finish within ${request.timeoutMs / 1000} s.` });
    }, request.timeoutMs);

    child.on("error", (error: NodeJS.ErrnoException) => {
      finish({
        ok: false,
        message:
          error.code === "ENOENT"
            ? `Could not start '${program}'. Install the CLI with 'dotnet tool install --global Razorpier.Cli' or set razorpier.command.`
            : `Could not start '${program}': ${error.message}`,
      });
    });

    child.on("close", (code) => {
      if (code === 0) {
        finish({ ok: true, text: Buffer.concat(stdout).toString("utf8") });
      } else {
        const message = Buffer.concat(stderr).toString("utf8").trim();
        finish({ ok: false, message: message || `Razorpier exited with code ${code}.` });
      }
    });

    // A process that exits before reading all input closes the pipe; the exit code reports the failure.
    child.stdin.on("error", () => {});
    child.stdin.end(request.text, "utf8");
  });
}
