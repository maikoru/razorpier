# Razorpier for VS Code

Formats `.razor` and `.cshtml` files with [Razorpier](../../README.md) through VS Code's formatting commands
(**Format Document**, and format on save with `"editor.formatOnSave": true`).

The extension pipes the editor buffer through `razorpier format --stdin-path <file>`, so the CLI must be installed:

```bash
dotnet tool install --global Razorpier.Cli
```

To make Razorpier the formatter for Razor files, add to your settings:

```json
"[razor]": { "editor.defaultFormatter": "razorpier.razorpier" },
"[aspnetcorerazor]": { "editor.defaultFormatter": "razorpier.razorpier" }
```

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `razorpier.command` | `["razorpier"]` | The program and its arguments. Use `["dotnet", "razorpier"]` for a local tool from a tool manifest, or an absolute path to the executable. Machine-scoped, so workspace settings cannot change it. |
| `razorpier.timeoutSeconds` | `10` | How long to wait for the CLI before giving up. |
| `razorpier.useServer` | `true` | Keep one `razorpier serve` process running to avoid startup cost per format; falls back to one-shot calls if it fails. |

The extension is disabled in untrusted workspaces because formatting runs the configured CLI command. Formatting
returns localized text edits for changed regions instead of replacing the whole buffer, so the cursor and selection
outside those regions are preserved.

Configuration (`.razorpierrc`, `.editorconfig`) is found from the file's path, as with the CLI. If Razorpier cannot
format a file (for example a parse error), the buffer is left unchanged, the status bar says so, and the error is
written to **Output > Razorpier**.

## Development

```bash
npm install
npm test                      # builds and runs the tests with a fake CLI
RAZORPIER_CLI=<path> npm test # also runs them against a built Razorpier.Cli executable
npx @vscode/vsce package      # builds razorpier-<version>.vsix
```
