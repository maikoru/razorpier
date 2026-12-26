import { spawn, type ChildProcessWithoutNullStreams } from "node:child_process";
import * as readline from "node:readline";
import { type FormatRequest, type FormatResult } from "./runFormatter";

interface Pending {
  resolve: (result: FormatResult) => void;
  reject: (error: Error) => void;
  timer: NodeJS.Timeout;
}

interface ServerResponse {
  id?: number;
  ok?: boolean;
  text?: string;
  error?: string;
}

export class FormatterServerClient {
  private readonly child: ChildProcessWithoutNullStreams;
  private readonly lines: readline.Interface;
  private readonly pending = new Map<number, Pending>();
  private nextId = 1;
  private disposed = false;
  private failure: Error | undefined;

  constructor(command: readonly string[], cwd: string) {
    const [program, ...prefix] = command;
    if (!program) {
      throw new Error("razorpier.command is empty.");
    }

    this.child = spawn(program, [...prefix, "serve"], {
      cwd,
      stdio: ["pipe", "pipe", "pipe"],
      windowsHide: true,
      shell: false,
    });
    this.lines = readline.createInterface({ input: this.child.stdout });
    this.lines.on("line", (line) => this.handleLine(line));
    this.child.stderr.resume();
    this.child.on("error", (error) => this.fail(error));
    this.child.on("exit", (code, signal) =>
      this.fail(new Error(`Razorpier server exited (${code ?? signal ?? "unknown"}).`)),
    );
  }

  format(request: FormatRequest): Promise<FormatResult> {
    if (this.failure) {
      return Promise.reject(this.failure);
    }

    return new Promise((resolve, reject) => {
      const id = this.nextId++;
      const timer = setTimeout(() => {
        this.fail(
          new Error(`Razorpier server did not finish within ${request.timeoutMs / 1000} s.`),
        );
        this.dispose();
      }, request.timeoutMs);
      this.pending.set(id, { resolve, reject, timer });

      const line = JSON.stringify({ id, path: request.filePath, text: request.text }) + "\n";
      try {
        this.child.stdin.write(line, "utf8", (error) => {
          if (error) {
            this.settleFailure(id, error);
          }
        });
      } catch (error) {
        this.settleFailure(id, error instanceof Error ? error : new Error(String(error)));
      }
    });
  }

  dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    this.lines.close();
    this.fail(new Error("Razorpier server closed."));
    if (!this.child.killed) {
      this.child.kill();
    }
  }

  private handleLine(line: string): void {
    if (line.trim().length === 0) {
      return;
    }

    let response: ServerResponse;
    try {
      response = JSON.parse(line) as ServerResponse;
    } catch {
      this.fail(new Error("Razorpier server sent invalid JSON."));
      this.dispose();
      return;
    }

    if (typeof response.id !== "number") {
      return;
    }
    const pending = this.pending.get(response.id);
    if (!pending) {
      return;
    }
    clearTimeout(pending.timer);
    this.pending.delete(response.id);
    pending.resolve(
      response.ok === true && typeof response.text === "string"
        ? { ok: true, text: response.text }
        : { ok: false, message: response.error ?? "Razorpier server returned no error." },
    );
  }

  private settleFailure(id: number, error: Error): void {
    const pending = this.pending.get(id);
    if (!pending) {
      return;
    }
    clearTimeout(pending.timer);
    this.pending.delete(id);
    pending.reject(error);
  }

  private fail(error: Error): void {
    this.failure ??= error;
    for (const [id, pending] of [...this.pending]) {
      clearTimeout(pending.timer);
      this.pending.delete(id);
      pending.reject(error);
    }
  }
}
