import * as path from "node:path";
import * as vscode from "vscode";
import { runFormatter } from "./runFormatter";

const selector: vscode.DocumentSelector = [
  { language: "razor" },
  { language: "aspnetcorerazor" },
  { scheme: "file", pattern: "**/*.{razor,cshtml}" },
  { scheme: "untitled", pattern: "**/*.{razor,cshtml}" },
];

export function activate(context: vscode.ExtensionContext): void {
  const output = vscode.window.createOutputChannel("Razorpier");
  context.subscriptions.push(
    output,
    vscode.languages.registerDocumentFormattingEditProvider(selector, {
      provideDocumentFormattingEdits: (document) => format(document, output),
    }),
  );
}

export function deactivate(): void {}

async function format(document: vscode.TextDocument, output: vscode.OutputChannel): Promise<vscode.TextEdit[]> {
  const extension = path.extname(document.fileName).toLowerCase();
  if (extension !== ".razor" && extension !== ".cshtml") {
    return []; // Razorpier picks the file kind from the extension
  }

  const configuration = vscode.workspace.getConfiguration("razorpier", document.uri);
  const folder = vscode.workspace.getWorkspaceFolder(document.uri);
  const text = document.getText();
  const result = await runFormatter({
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

  const end = document.lineAt(document.lineCount - 1).range.end;
  return [vscode.TextEdit.replace(new vscode.Range(new vscode.Position(0, 0), end), result.text)];
}
