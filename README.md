# Razorpier

Razorpier is an opinionated formatter for Razor files (`.razor` and `.cshtml`). It does for Razor what
[CSharpier](https://github.com/belav/csharpier) does for C#: it reprints each file to a fixed width with very few options,
so formatting is never a code-review topic. C# inside `@code`, `@functions`, `@{ }` and control-flow blocks is formatted
by CSharpier itself.

## Safety

- Razorpier writes a file only after verifying the result. The formatted output is re-parsed and compared with the
  original, using the same whitespace rules the printer follows (see [Whitespace](#whitespace)).
- If the comparison finds a difference, the original file is kept and an error (`RZP0006`) is reported.
- Parse errors, internal errors and invalid options never modify source files.
- Attributes are never reordered, whitespace is never added where there was none, and whitespace that can be visible is
  never removed.

The comparison is structural: it checks Razorpier's own parse of the file, not the output of the Razor compiler.

For a second, independent check, turn on the compile check with `--verify-compile` or `"verifyCompile": true` in
`.razorpierrc`. Use it for high-confidence runs such as unfamiliar codebases or releases; it is off by default because
it needs a matching .NET SDK and is slower. Each changed file is then compiled before and after formatting with the
Razor compiler of the installed .NET SDK, and the generated code must render the same: markup literals are compared
with whitespace normalised the way HTML renders it (exactly inside `pre`, `textarea`, `listing`, `xmp` and the like),
C# tokens are compared exactly, and differences Razor itself makes irrelevant are ignored (see
[Development](#development)). If it differs, or the check cannot run, the file is left unchanged and `RZP0007` is
reported. Notes:

- It needs a .NET SDK with the runtime's major version (the one `dotnet --version` selects in the current directory,
  so `global.json` is honoured; otherwise the newest installed one).
- Each file is compiled on its own, with the default imports of a Blazor project (`Microsoft.AspNetCore.Components`,
  `.Forms`, `.Web`) or an MVC project (the MVC tag helpers). Components and tag helpers from your own project are not
  known, so their elements compile as plain markup in both versions.
- It is slower: about a second to start, then milliseconds per changed file (the 56 changed test samples took 1.7 s
  instead of 0.7 s). Files that are already formatted are not compiled.
- It does not prevent line breaks inside inline text, which render the same; use `preserveClasses` for text styled
  with `white-space: pre*`.

## Compatibility

Razorpier formats files that parse according to its own Razor grammar. Files that use constructs it does not support
are left unchanged and reported with `RZP0001`, so an unsupported file costs you a skipped file, never a broken one.

- `.razor` (Blazor components) is the primary target and the most tested.
- `.cshtml` (MVC views and Razor Pages) uses the same parser. Tag helpers (`asp-for`, `asp-route-*`, ...) are ordinary
  attributes to a formatter and are kept as written; `@section`, layouts, partials and `_ViewImports` are supported.
  `.cshtml` has seen less real-world testing than `.razor`; please report files that fail.
- **C# expressions in markup:** explicit expressions `@(...)` (in text and in attribute values) and the values of
  C#-only directive attributes (`@onclick` and other `@on...` events, `@bind`, `@bind-Value`, `@bind-Value:after`,
  `@key`, `@ref`, `@attributes`, `@rendermode`) are formatted by CSharpier: on one line when they fit, otherwise with
  CSharpier's line breaks. Implicit expressions (`@Foo(a,b)` → `@Foo(a, b)`) get CSharpier's spacing on one line when Razor would still read them the same way (never in unquoted attribute values), and break at CSharpier's line breaks when every break stays inside balanced delimiters so Razor still scans the whole expression; component parameters without `@`
  (`Title="a+b"` may be a string) and string-valued modifiers such as `@bind:format` are kept exactly as written. Directive attribute values are formatted in `.razor` files only. `@on...` events and `@bind...` on HTML elements need
  `Microsoft.AspNetCore.Components.Web`: the CLI and MSBuild package look for an `@using Microsoft.AspNetCore.Components.Web`
  directive anywhere in the file (Razor honours it wherever it sits, also inside an element or `@if`) or in an
  `_Imports.razor` in its folder or a parent folder up to the project. A C# `using` statement (in `@{ }` or `@code`) is
  not a directive and does not count, as Razor itself ignores it for this purpose. Without the import those values are
  kept as written (Razor treats them as plain text). Library users set `RazorFormatterOptions.ComponentsWebImported`
  (default `true`). In `.cshtml` files directive attributes are kept as written.

## Non-goals

- Attribute reordering
- Component-specific formatting rules
- Style enforcement or linting (see [RazorStyle](https://github.com/PinguApps/RazorStyle) for that)
- Refactoring Razor or C# code
- C# style decisions beyond those CSharpier makes

## Packages

| Package | Use |
| --- | --- |
| `Razorpier.Cli` | dotnet tool `razorpier` for local use, scripts and CI |
| `Razorpier.MsBuild` | formats on local builds, checks on CI builds |
| `Razorpier.Core` | the formatter as a library |

## CLI

```bash
dotnet tool install --global Razorpier.Cli
razorpier format .            # format files in place
razorpier check .             # exit code 1 if any file failed or is not formatted
razorpier diff .              # print unified differences; exit code 1 if any file is not formatted
```

`format` rewrites files; `check` and `diff` never write. When `check` finds an unformatted file, it reports
`RZP0002` and prints up to 10 changed lines, each with its old or new line number (`-` old, `+` new); if more
differences exist, it says so. `diff` prints a unified diff to stdout and exits 1 if any file is not formatted.

`razorpier serve` runs a line-delimited JSON formatter server on stdin/stdout for editor integrations. Each line is
`{"id":1,"path":"Pages/Index.razor","text":"..."}`; the response is `{"id":1,"ok":true,"text":"..."}` or
`{"id":1,"ok":false,"error":"..."}`. It accepts `--config-path` and `--verify-compile`.

### Editor integration (stdin)

Editors pipe the buffer through `--stdin-path`. The path does not need to exist; it selects the configuration
(`.razorpierrc` / `.editorconfig`) and the file kind. The result goes to stdout.

```bash
razorpier format --stdin-path Pages/Index.razor < Pages/Index.razor
cat Component.razor | razorpier format --stdin-path Component.razor
```

`--stdin-path` is required to read stdin: `razorpier format` with no paths formats the current directory instead. If
the input cannot be parsed or formatted, the error goes to stderr, the exit code is 1, and stdout receives the input
unchanged, so an editor can safely replace the buffer with stdout.

**VS Code:** the extension in [`editors/vscode`](editors/vscode/README.md) registers Razorpier as a formatter for
`.razor` and `.cshtml` files (**Format Document**, format on save) through `--stdin-path`. It keeps one `razorpier
serve` process per session and falls back to one-shot calls if the server fails. It requires a trusted workspace, and
its `razorpier.command` setting is machine-scoped.

**Rider:** add a File Watcher (Settings > Tools > File Watchers) for each file type Rider uses for `.razor` and
`.cshtml` files, with program `razorpier`, arguments `format $FilePath$` and working directory `$ProjectFileDir$`.
Under advanced options, clear "Auto-save edited files to trigger the watcher" so it runs when you save, not while you
type, and clear "Trigger the watcher on external changes". Rider reloads the file after Razorpier rewrites it. For
on-demand formatting instead, add the same program and arguments as an External Tool (Settings > Tools > External
Tools) and bind it to a shortcut.

**Visual Studio:** add an External Tool (Tools > External Tools) with command
`%USERPROFILE%\.dotnet\tools\razorpier.exe`, arguments `format "$(ItemPath)"`, initial directory `$(ItemDir)` and "Use
Output window" checked, then bind it to a shortcut (Tools > Options > Environment > Keyboard, command
`Tools.ExternalCommandN`). Save the file first; Visual Studio reloads it after Razorpier rewrites it.

Options: `--config-path <file>`, `--log-level <Error|Warning|Information|Debug>`, `--errors-as-warnings` (report
RZP0001/RZP0003/RZP0004/RZP0006/RZP0007 as warnings that do not change the exit code), `--verify-compile` (the compile
check, see [Safety](#safety)). Files are UTF-8, or UTF-16 or UTF-32 when
they start with that byte order mark; a rewritten file keeps its encoding and its byte order mark. stdin and stdout
are always UTF-8, and stdout never has a byte order mark.
Files are replaced atomically (written to a temporary file next to them, then moved over the original). So a symlink or
hard link becomes a regular file, the file gets default permissions/ACLs, and a file locked by an editor reports
RZP0003.
`bin/`, `obj/`, `.git/` and `node_modules/` are skipped. Add a `.razorpierignore` (gitignore syntax) to skip more.

## Errors and exit codes

Errors use MSBuild's canonical format, for example `Pages/Index.razor(3,5): error RZP0001: ...`.

| Code | Meaning |
| --- | --- |
| `RZP0001` | parse or format error, with line and column |
| `RZP0002` | file is not formatted (`check`) |
| `RZP0003` | I/O error: unreadable file, invalid UTF-8 (or invalid UTF-16/UTF-32 after that byte order mark), path not found |
| `RZP0004` | invalid configuration |
| `RZP0006` | formatted output failed verification; file left unchanged (a Razorpier bug, please report) |
| `RZP0007` | compile check (`--verify-compile`) found a difference or could not run; file left unchanged |

Both `format` and `check` exit with 1 if any file failed (unless `--errors-as-warnings` is set). `check` also exits 1 if
any file is not formatted. Otherwise they exit with 0.

## MSBuild

```bash
dotnet add package Razorpier.MsBuild
```

Local builds run `format`, like CSharpier.MsBuild; builds with `ContinuousIntegrationBuild=true` run `check` and fail
on unformatted files. The package is enabled by default once installed, so every non-CI build formats files.

If you do not want builds to modify source files, set `<RazorpierFormatOnBuild>false</RazorpierFormatOnBuild>`: local
builds then run `check` and report unformatted files as warnings (`warning RZP0002`) without touching them. CI builds
still fail. Set `<RazorpierEnabled>false</RazorpierEnabled>` to turn Razorpier off entirely.

In `format` builds, files Razorpier cannot parse or format are reported as build warnings (`warning RZP0001`, `RZP0006`) and do
not fail the build; `check` builds fail on them. Razorpier runs exactly once per build of a project and is skipped in design-time builds. For multi-target projects it
runs in the outer build and the inner builds it dispatches skip it, so `dotnet build -f <tfm>` (any target framework)
also runs it once.

```xml
<PropertyGroup>
  <RazorpierEnabled>true</RazorpierEnabled>
  <RazorpierFormatOnBuild>true</RazorpierFormatOnBuild>   <!-- false: local builds warn instead of formatting -->
  <RazorpierCommand>check</RazorpierCommand>   <!-- format | check; overrides the defaults above (errors fail the build) -->
  <RazorpierLogLevel>Warning</RazorpierLogLevel>
</PropertyGroup>
```

## Configuration

The nearest file wins: `.razorpierrc` (JSON or YAML), `.razorpierrc.json`, `.razorpierrc.yaml` or `.razorpierrc.yml`:

```json
{ "printWidth": 100, "useTabs": false, "indentSize": 4, "endOfLine": "auto" }
```

`preserveContent` (`.razorpierrc` only) lists element names, case-insensitive, whose content is kept exactly as
written, in `.razor` and `.cshtml` files. Use it for tag helpers or components that read their child content, which
Razorpier cannot know about (`<option>` is always kept):

```json
{ "preserveContent": ["admin-list", "my-select"] }
```

```yaml
preserveContent:
  - admin-list
```

A value that is not an array of names is reported as `RZP0004`. Library users set
`RazorFormatterOptions.PreserveContentElements`.

`preserveClasses` (`.razorpierrc` only) does the same for elements by class. Use it for classes that make whitespace
visible through CSS `white-space: pre`, `pre-wrap` or `pre-line` (Tailwind's `whitespace-pre*`), where a line break
added inside text would show in the browser. Patterns are matched against each class name written literally in the
`class` attribute, case-sensitively; `*` matches any run of characters, so `*:whitespace-pre*` covers responsive
variants such as `md:whitespace-pre`. Classes added by Razor code (`class="@cls"`) cannot be seen:

```json
{ "preserveClasses": ["whitespace-pre*", "*:whitespace-pre*"] }
```

Library users set `RazorFormatterOptions.PreserveContentClasses`.

`keepInlineText` (`.razorpierrc` only, `true` or `false`, default `false`) adds no line break inside the content of
inline HTML elements (`span`, `a`, `strong`, `code`, ...): a space there stays a space, and the line breaks already in
it are kept. The element as a whole can still move to its own line, and text directly in block elements is still
refilled. A browser renders both the same, but tests that compare rendered markup as text (for example
`<span>© 2026 Company</span>`) see the difference. When the kept text is too long for the line, the attributes of the
element's start tag go on their own lines. Library users set `RazorFormatterOptions.KeepInlineText`.

```json
{ "keepInlineText": true }
```

`verifyCompile` (`.razorpierrc` only, `true` or `false`) turns on the compile check for everyone who uses the file,
including the MSBuild package; see [Safety](#safety). Library users can plug in a check of their own with
`RazorFormatterOptions.Verifier`.

Without a `.razorpierrc`, `.editorconfig` is used (`max_line_length`, `indent_style`, `indent_size`, `tab_width`, `end_of_line`). An `.editorconfig` section whose glob is invalid is ignored.

C# blocks (`@code`, `@functions`, `@{ }` and control-flow bodies) wrap at the width CSharpier would use for a .cs file
next to the Razor file, so they match the project's .cs files. As in CSharpier (checked against CSharpier 1.3):

- the nearest `.csharpierrc`, `.csharpierrc.json`, `.csharpierrc.yaml` or `.csharpierrc.yml` wins, even over a closer
  `.editorconfig`. The last entry of its `overrides` whose `files` match the .cs file sets the width (100 when that
  entry has no `printWidth`); without a match, its top-level `printWidth`;
- without one, the `max_line_length` that `.editorconfig` sets for the .cs file (so `[*.cs]` sections apply).

When neither sets a width, C# blocks use the Razorpier width. C# expressions in markup
lines (`@(...)`, attribute values) keep the Razorpier width of the line they are on. A `.csharpierrc` that cannot be
read is reported as `RZP0004`. Library users set `RazorFormatterOptions.CSharpWidth`.
Defaults match CSharpier: width 100, 4 spaces, line endings detected from the file. To use one width for both tools,
set `printWidth` in `.razorpierrc` (or, without one, `max_line_length` in `.editorconfig`) to the same width CSharpier
uses; C# blocks already resolve CSharpier's width from `.csharpierrc` and its `overrides`.

## Style

- Start tags that fit stay on one line; otherwise each attribute goes on its own line. Print width is a target, not a hard
  limit: long string literals, identifiers and attribute values can exceed it.
- When a component (or other whitespace-sensitive element) start tag breaks, its child content stays glued to `>`,
  because a newline there would render as whitespace.
- Line breaks you put between elements are kept (at most one blank line); text wraps at the print width.
- Directives stay in their original order, one per line.
- `@code { }` and `@section X { }` keep the brace on the same line; `@if`, `@foreach` and friends put braces on their own lines.
- `do { } while (x);` is formatted like `@if`: braces on their own lines, and `while (...)` stays on the closing brace's line (`} while (x);`). A `;` is kept only if it was there.
- `@switch` bodies are formatted like other code blocks: `case`/`default` labels one level in (one per line), the code under each label one level further in. Label text is kept as written, except that continuation lines of a multi-line label (`case Foo f` / `when f.X > 0:`) are trimmed and indented one level deeper than the label.
- `<pre>`, `<listing>`, `<xmp>`, `<plaintext>`, `<textarea>`, `<script>` and `<style>` contents, comments, and C# that
  CSharpier cannot format are left exactly as written.
- HTML optional end tags are understood: `<li>`, `<option>`, `<optgroup>`, `<p>`, `<dt>`/`<dd>`, `<tr>`/`<td>`/`<th>`
  and table sections without end tags are closed where HTML closes them, so a list of `<li>` items without `</li>`
  keeps all items at the same indent. Missing end tags are never added.
- Brace-less control flow inside code blocks (`@{ if (x) return; }`, `if (a) b(); else c();`) is formatted as plain C#.
- A file without a final newline keeps it that way (Razor renders a trailing newline); otherwise files end with exactly one newline.
  Razor renders whitespace at the edges of a file, so a file that starts with a blank line keeps one newline at its
  start, and a file whose last line swallows its newline (a directive, the `}` of `@{ }`, control flow or
  `@section`, a Razor comment line) and is followed by more whitespace ends with one blank line.
- A comment between a control-flow header and its brace (`@for (...) // note`) stays on the header line.
- C# modifiers may be reordered by CSharpier (`required public` → `public required`); the verifier accepts any order of
  the same modifiers.
- In `.cshtml` files an `@`-name at an attribute position followed by spaced `=` (`<div @(x) = "y">`, `<div @name = "z">`)
  is kept exactly as written: Razor writes the expression and treats ` = "y"` as markup. Control flow at an attribute
  position (`<input @if (x) { <text>checked</text> } />`) is kept exactly as written as well; if it writes a `>` or is
  glued to an attribute on the next line, the whole start tag and the element's content are kept exactly as written.

## Whitespace

- Whitespace at the edges of, and next to, known HTML block elements (`div`, `p`, `ul`, `li`, `table` parts, headings,
  `section`, `form`, ...) may be added at a line break or removed.
- Everything else is whitespace-sensitive: text, inline elements, unknown and custom elements, Razor components and `<text>`.
  There a space may become a line break and vice versa, but whitespace is never added or removed. Elements hidden by
  default (`script`, `style`, `template`, `meta`, ...) count as inline, because whitespace around them still separates
  the text on either side.
- Next to Razor code (`@if`, `@foreach`, `@{ }`, `@code`, `@section`, ...) and Razor comments, the kind of whitespace is
  kept exactly: none stays none, a space stays a space, a line break stays a line break. Razor treats these differently.
- Razor swallows the line ending after such code (and after a directive line or a Razor comment on its own line), also
  in the middle of a line. When the output before the code does not end in whitespace, only what follows the
  swallowed newline renders: content at column 0 of the next line is glued to what came before
  (`<p>a@{ var y = 1; }` / `t</p>` renders `at`). Such content is printed right after the closing `}` (or the `;` of
  `do { } while (x);`), which renders the same, and otherwise stays at column 0; whitespace after the newline is kept.
- `pre`, `listing`, `xmp`, `plaintext` (to the end of the file), `textarea`, `script` and `style` keep their content
  exactly.
- A whitespace-only file is left unchanged.
- Inside `@{ }` and control-flow blocks, inline markup that is glued to its neighbour or to the braces stays glued
  (`{<span>@i</span>}`), and markup at column 0 stays at column 0, because Razor emits that whitespace.
- In `.cshtml` files, the indentation before the first rendered inline content (text, an expression, an HTML comment
  or an inline element), at the start of the file or after lines that render nothing (directives, markup-free `@{ }`,
  Razor comments, also with blank lines between them), is rendered by Razor. It is kept as one space
  (`@{ ... }` / ` <span>a</span>`).
- The content of an `<option>` is kept exactly as written: in `.cshtml` files MVC's `OptionTagHelper` compares the
  content of an option without a `value` with the selected values, and in `.razor` files the content is emitted as
  written.
- A self-closing `/>` right after an unquoted value or a value-less `@` attribute (`<img a=b/>`, `<input @x = y/>`,
  `<a @if (x) { <text>href=/a</text> }/>`) stays glued: HTML gives the `/` to the value.

## Ignoring code

```razor
@* razorpier-ignore *@
<div   keep="this"   >as is</div>

<!-- razorpier-ignore-start -->
<p>everything here</p>
<p>stays as written</p>
<!-- razorpier-ignore-end -->
```

`razorpier-ignore` also works before a statement or element inside `@{ }` and control-flow blocks. Ranges work between
markup siblings.

`@* razorpier-ignore-file *@` (or `<!-- razorpier-ignore-file -->`) anywhere in a file keeps the whole file as
written, even when Razorpier cannot parse it. To skip files without touching them, list them in `.razorpierignore`.

## Known limitations (v1)

- Component parameters without `@` are not reformatted, and expressions containing a
  multi-line token (such as a verbatim string spanning lines) are kept as written (see [Compatibility](#compatibility)).
- `@if` and friends in markup must use braces (Razor requires them there too); brace-less forms are supported inside code blocks only.
- Nesting up to 4096 levels of elements or code blocks is formatted; beyond that the file is reported as an error and
  left unchanged. Files deeper than 128 levels run on a dedicated large-stack worker.
- Tags that follow Razor's component naming conventions are treated as components. The exact rule: a tag is a
  component when it starts with an upper-case letter and contains a lower-case letter, or contains a `.`; all-caps
  names such as `<DIV>` are treated as HTML.
- Markup templates inside `@code`/`@functions`, `@{ }`, control-flow and `@switch` bodies (`RenderFragment F => @<p>...</p>;`)
  are formatted like markup where CSharpier puts them: the element follows the markup rules (attributes on one line, or one
  per line one level in; children one level in), and its lines after the first are indented from the line the template
  starts on, not from the `@`. The whitespace after a template (Razor renders it) is kept as written. A template whose
  line is not indented in whole levels, or whose formatted markup the verifier would reject, is kept as written, with the
  lines inside its start tag moved along when the template moves. If a template cannot be delimited exactly (for example
  a missing end tag), the whole block is printed as written.
- A start tag Razorpier cannot parse (for example stray quotes such as `<p class="x""y">`, or, in `.razor` files, a Razor code block at an attribute position such as `<input @if (x) { <text>checked</text> } />`) is reported as `RZP0001` and the file is left unchanged. Razor components treat control flow text inside a start tag as literal markup, not as a conditional attribute; only `.cshtml` views interpret it that way, and there it is supported and kept exactly as written. When it writes a
  `>`, which ends the start tag early, or is followed by an attribute at the start of
  the next line (Razor swallows the line ending, gluing the two), the whole start tag and the element's content are
  kept exactly as written. It is still `RZP0001` when the control flow leaves a quote open (the rest of the file could
  render inside an attribute value), when what it writes is not valid attribute text for the HTML tokenizer (a quote,
  `<`, `=` or backtick in an attribute name or unquoted value, such as `a=x"y`, or a tag before its `>`), when what it
  writes after its `>` is anything but text and simple phrasing tags (`b`, `i`, `span`, `em`, ...; a comment, a block or raw-text tag would make the
  content's whitespace significant or change the element structure), when the `>` comes before another attribute, or
  in a void, self-closing or unclosed element.

## Development

The main suite is `dotnet run --project tests/Razorpier.Tests`.

`tests/Razorpier.Oracle.Tests` checks Razorpier against the real Razor compiler from the installed .NET SDK: every
golden sample is formatted and both versions are compiled; the generated code must be equivalent. The comparison lives
in `src/Razorpier.Verification`, which the CLI's compile check (`--verify-compile`) uses too. C# is compared token
by token (whitespace and comments aside), and markup text is compared after normalising only what HTML renders the same:

- whitespace runs in text collapse to one space, except in `pre`/`listing`/`xmp`/`textarea`/`script`/`style` (including
  across the Razor expressions inside them, and tag helper elements of those names; a self-closing `<script />` opens
  such an element too, because HTML ignores the slash there) and after a `<plaintext>` start tag (to the end of the
  file), in the content of an `<option>` (in `.cshtml` files an `OptionTagHelper` without a `value` attribute matches
  that text against the selected values) and inside quoted attribute values, which are compared exactly;
- spacing next to default-display block tags (`div`, `p`, `li`, ...) is ignored, also next to a start tag that an
  attribute with Razor code splits across markup chunks (`<div class="@x">`), and around and at the edges of the
  content of a block tag helper element whose tag helpers are known to write nothing visible there (`<form>` with
  `FormTagHelper`, `RenderAtEndOfFormTagHelper` and `UrlResolutionTagHelper`, whose only additions are hidden inputs
  at the end of the content, and `<head>`); not for `<body>` (an app's tag helper component could append visible
  content) or other tag helpers; like the rule for markup, this assumes the document nests as written;
- whitespace around the `=` of an attribute is ignored when the attribute name is literal markup after whitespace in
  the same chunk (`<i class ="x">`); after Razor code (`<div @(x) = "y">`) it stays exact, because with `x` empty it
  changes the attributes;
- a component's text content (`AddContent`, which the compiler emits decoded) is HTML-encoded before comparing, so
  unchanged text with entities (`HashSet&lt;string&gt;`) compares equal whether the compiler emits it as content or as
  markup (it uses markup when the text holds a newline); inside `script`/`style` it is compared as written;
- in simple views that never touch the output writer machinery or reflection (the framework base class, no
  `@functions`, `@inherits` or `using static`, no lambdas other than section bodies and side-effect-free lambdas inside
  a written expression, local functions, method groups of writers, try/goto/yield, early loop exits or calling `using`
  headers, only known receiver-less calls outside a written expression, no call from the view's own code to the
  markup writers `WriteLiteral`, `BeginWriteAttribute`, `WriteAttributeValue` or `EndWriteAttribute` (they write
  markup the text scan cannot see, such as `@{ WriteLiteral("<pre>"); }`), no mention of `Output`, `Writer`,
  `ViewContext`, `SectionWriters`, `HtmlEncoder`, `Url`, `Context`, `Html`, `this` and the like except in an expression
  that is written directly, no reflection or delegate `Invoke`, no injected writer-like service, and no stored result
  of a writer call), whitespace at a markup chunk's edge is dropped when a conservative flow analysis of the generated
  code shows that, on every path, it meets other whitespace (or a block tag) across C# that cannot write output (a
  tag helper element counts as one statement of unknown output: its generated code must match the shapes Razor
  emits, its attribute values follow the same rules as written expressions and may not name a possible method group
  (`Model` is taken to be the model property, never one: `model="Model"` and `asp-for="@Model.Name"` are admitted;
  this assumes the view's base class is the framework one, since a base class set by `@inherits` in an unseen
  `_ViewImports.cshtml` could hide `Model` with a method), the
  normaliser must be in plain text before and after it, or inside a raw element at both ends (a tag helper inside
  `<pre>`), its content must start and end in plain text or hold no markup with a `<` (the content of an inline
  `<script>`, a `<textarea>`, an `<option>` without `value`, or any content inside `<pre>`, which is compared exactly
  and then cannot change the HTML state after the element; `<plaintext>` is never admitted, its end tag does not end
  it), or, for a `<script>`, `<style>`, `<xmp>` or `<textarea>` tag helper in plain text, hold only markup and written
  values (`@x`) where no markup chunk contains `</` or `<!`, ends with `<` or starts with `/` or `!` (a written
  value before it could supply the `<`; `if (a < b)` is fine: only an end tag
  or, in a script, `<!` can leave that raw text state; an attribute written by code, a nested tag helper or other
  code in it is not admitted, and neither is such content inside `<pre>`), its content runs to the end, and whitespace inside it is never dropped, since its content is a lambda that runs
  inside the tag helper, possibly several times or never; this assumes a tag helper writes only in place, and a start
  tag with its matching end tag or nothing, and that a written value does not change the HTML state: an `IHtmlContent` written as is, such as
  `@Html.Raw("<pre>")`, could open an element and change how later whitespace renders, which the check cannot see); `Html` and
  `Url` stay excluded as non-string tag helper property values, since a tag helper could keep them and write through
  them later, except `Html.GetEnumSelectList<T>()` and `Html.GetEnumSelectList(typeof(T))` as the whole value
  (`asp-items`): the call runs in place inside the element, whose output is already unknown, and the tag helper keeps
  only the framework's list of `SelectListItem`; this assumes `Html` is the framework `IHtmlHelper<T>` Razor injects
  (a view whose `Html` property has another type, from an `@inject ... Html`, is not admitted; an `@inject` of `Html`
  in an unseen `_ViewImports.cshtml` is not visible to the check); inside a written expression (`@Html.HiddenFor(o => o.Name)`, `@await DisplayAsync(x)`) a
  receiver-less call whose value is written directly is allowed, because it runs right before the write, where the
  output is already unknown, and so is a lambda whose body only reads members, literals and operators (no call,
  assignment, `new`, `await` or nested lambda), because it cannot write even if it is kept and called later; a bare
  name used as a value where a method group could go, anywhere in the view (`@{ Action a = Stars; }`,
  `@Stash(Stars)`, `@Model.Keep(new Action(Stars))`), is not admitted unless it is a local or `Model`, since it may be a
  base-class method group that is kept and invoked later; operands, conditions, assignment targets and a whole written
  value (`@Model`) are exempt, because a method group does not compile there; the
  remaining assumptions are that calls on other objects, such as `Model` or injected services, do not write unless
  they are handed such an object, that a base-class property read in such a lambda (`m => !Flag`, where a method group
  is not valid) does not write, and that code inside a written expression (an `Html` helper, a base-class method)
  writes only in place, without keeping the writer or redirecting later output;
- the gap before an attribute name is ignored;
- `#line` pragmas, the source checksum, source offsets and lengths of attribute writers (`BeginWriteAttribute`,
  `WriteAttributeValue`, and `AddHtmlAttributeValue` on tag helper elements), tag helper unique ids (the checksum plus
  a number that moves with the generated code) and Blazor builder sequence numbers are ignored;
- trailing commas in initializers and similar lists are ignored.

Views compile as in an MVC or Razor Pages project: with the MVC extensions and the ASP.NET Core MVC tag helpers. The
tag helpers of `Microsoft.AspNetCore.Mvc.TagHelpers` (`asp-*`, `<environment>`, `<partial>`, `<cache>`, ...) and
`Microsoft.AspNetCore.Mvc.Razor` (the `head`/`body` and `~/` URL tag helpers the MVC extensions import by default) are
discovered once from the shared framework, and an in-memory `/_ViewImports.cshtml` adds `@using
Microsoft.AspNetCore.Mvc`, `@using Microsoft.AspNetCore.Mvc.Rendering` and `@addTagHelper *,
Microsoft.AspNetCore.Mvc.TagHelpers`. Tag helper attributes are therefore compared as C# and string values, and the
content of a tag helper element is compared like other markup. Tag helpers of the project itself (for example
OrchardCore's) are unknown, so their elements stay plain markup. Components compile as in a Blazor project: the test project
references the ASP.NET Core shared framework, the Blazor component tag helpers (components, `@on...`, `@bind...`,
`@key`, `@ref`, ...) are discovered once from `Microsoft.AspNetCore.Components*.dll` through the compiler's
`CompilationTagHelperFeature`, and an in-memory `_Imports.razor` adds `@using` for `Microsoft.AspNetCore.Components`,
`.Forms` and `.Web`. Directive attribute values are therefore compared as C# tokens.

Both projects have an opt-in corpus check. Set `RAZORPIER_CORPUS` to a directory of Razor files (for example projects
from `dotnet new blazor`, `mvc` and `razor`): `CorpusTests` requires every file to format without errors and
idempotently, and `CorpusOracleTests` requires every formatted file to compile to equivalent code. Without the variable
both pass trivially.

`bench/Razorpier.Benchmarks` measures performance. `dotnet run -c Release --project bench/Razorpier.Benchmarks` runs
the BenchmarkDotNet suite (every golden sample, a generated table of 100 and 1000 rows, and generated nesting of depth
20 and 100); pass BenchmarkDotNet options after `--`, for example `-- --filter '*Table*'`. `dotnet run -c Release
--project bench/Razorpier.Benchmarks -- corpus <dir> [--passes N] [--summary FILE]` formats every Razor file under a
directory after two warm-up passes and reports files per second, MB per second and the slowest files (median per file
over the passes; `--summary` appends the report as Markdown). On a desktop machine the real-app corpora below run at
between about 300 and 1,800 files per second (0.5 to 3 MB per second), and no file takes more than 20 ms.

CI runs in two weights: `.github/workflows/ci.yml` (pull requests and manual dispatch) is exactly `./verify.ps1`
(format gate, Release build, unit tests), while `.github/workflows/ci-full.yml` (pushes to `main`, `release/**` and
`hotfix/**`, manual dispatch) builds and runs both suites on Linux and Windows, runs the MSBuild package end-to-end
script `tests/msbuild/verify.ps1` on Windows, and runs the corpus check on the Razor files of eShopOnWeb, OrchardCore,
MudBlazor, eShop and nopCommerce at pinned commits, and on fresh `dotnet new blazor`, `mvc` and `webapp` projects (also
formatted and checked through the CLI). Each corpus job also adds a throughput report to the job summary; it never
fails the build, because timings on shared runners are too noisy. To move a corpus to a
newer commit, change its `ref` in the workflow. Contributors should read
[CONTRIBUTING.md](CONTRIBUTING.md) first.
