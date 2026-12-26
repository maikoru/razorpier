import * as path from "node:path";
import * as vscode from "vscode";
import { FormatterService } from "./formatterService";
import { computeTextChanges } from "./minimalEdits";

const selector: vscode.DocumentSelector = [
  { language: "razor" },
  { language: "aspnetcorerazor" },
  { scheme: "file", pattern: "**/*.{razor,cshtml}" },
  { scheme: "untitled", pattern: "**/*.{razor,cshtml}" },
];

export function activate(context: vscode.ExtensionContext): void {
  const output = vscode.window.createOutputChannel("Razorpier");
  const formatter = new FormatterService();
  context.subscriptions.push(
    output,
    { dispose: () => formatter.dispose() },
    vscode.languages.registerDocumentFormattingEditProvider(selector, {
      provideDocumentFormattingEdits: (document) => format(document, output, formatter),
    }),
  );
}

export function deactivate(): void {}

async function format(
  document: vscode.TextDocument,
  output: vscode.OutputChannel,
  formatter: FormatterService,
): Promise<vscode.TextEdit[]> {
  const extension = path.extname(document.fileName).toLowerCase();
  if (extension !== ".razor" && extension !== ".cshtml") {
    return []; // Razorpier picks the file kind from the extension
  }

  const configuration = vscode.workspace.getConfiguration("razorpier", document.uri);
  const folder = vscode.workspace.getWorkspaceFolder(document.uri);
  const text = document.getText();
  formatter.setUseServer(configuration.get<boolean>("useServer", true));
  const result = await formatter.format({
    command: configuration.get<string[]>("command", ["razorpier"]),
    filePath: document.fileName,
    text,
    cwd: folder?.uri.fsPath ?? path.dirname(document.fileName),
    timeoutMs: configuration.get<number>("timeoutSeconds", 10) * 1000,
  });

  if (!result.ok) {
    output.appendLine(`${document.fileName}: ${result.message}`);
    vscode.window.setStatusBarMessage("$(warning) Razorpier could not format this file (see Output > Razorpier)", 5000);
    return [];
  }

  if (result.text === text) {
    return [];
  }

  return computeTextChanges(text, result.text).map((change) =>
    vscode.TextEdit.replace(
      new vscode.Range(document.positionAt(change.start), document.positionAt(change.end)),
      change.newText,
    ),
  );
}
