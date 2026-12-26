import { runFormatter, type FormatRequest, type FormatResult } from "./runFormatter";
import { FormatterServerClient } from "./serverClient";

export class FormatterService {
  private server: FormatterServerClient | undefined;
  private serverKey: string | undefined;
  private serverFailed = false;
  private useServer = true;

  setUseServer(enabled: boolean): void {
    if (enabled === this.useServer) {
      return;
    }
    this.useServer = enabled;
    this.disposeServer();
    this.serverFailed = false;
  }

  async format(request: FormatRequest): Promise<FormatResult> {
    if (this.useServer && !this.serverFailed) {
      const key = JSON.stringify([request.command, request.cwd]);
      try {
        if (!this.server || this.serverKey !== key) {
          this.disposeServer();
          this.server = new FormatterServerClient(request.command, request.cwd);
          this.serverKey = key;
        }
        return await this.server.format(request);
      } catch {
        this.serverFailed = true;
        this.disposeServer();
      }
    }

    return runFormatter(request);
  }

  dispose(): void {
    this.serverFailed = true;
    this.disposeServer();
  }

  private disposeServer(): void {
    this.server?.dispose();
    this.server = undefined;
    this.serverKey = undefined;
  }
}
