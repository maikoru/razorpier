# Changelog

All notable changes to Razorpier are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow
[Semantic Versioning](https://semver.org/). Versions come from git tags (MinVer). Until 1.0,
breaking changes ship freely: each is flagged, kept small, and carries a plain-language
migration note in its section.

## [Unreleased]

## [0.2.0] - 2026-12-26

### Added

- `razorpier serve` runs a line-delimited JSON formatter server on stdin/stdout for editor integrations, with the same
  configuration and verification options as the command line.
- The VS Code extension keeps one `razorpier serve` process per session and falls back to one-shot CLI calls if the
  server fails.
- `razorpier diff` prints unified diffs to stdout, exits 1 when files need formatting, and never writes files.
- `check` now prints a compact diff after `RZP0002`: up to 10 changed lines with old and new line numbers, plus a note
  when more differences are omitted.

### Fixed

- The VS Code extension now requires a trusted workspace and keeps `razorpier.command` machine-scoped, so workspace
  settings cannot choose the executable used for formatting.
- The VS Code extension now applies localized text edits for changed line regions instead of replacing the whole
  buffer, preserving the cursor and selection outside changed regions.

## [0.1.0] - 2026-12-24

### Changed

- Markup templates inside `@{ }`, control-flow and `@switch` bodies are formatted like templates in
  `@code`/`@functions`: C# statement spacing is formatted, templates are laid out with markup rules, and templates are
  put back verbatim when the verifier or placeholder rules cannot prove equivalence.
- Implicit expressions (`@Foo(a, b)`) now break across lines at CSharpier's line breaks when balanced delimiters keep
  Razor scanning the same expression; forms that would end at a top-level newline stay on one line.
- Nesting up to 4096 levels is formatted; files beyond 128 levels run on a dedicated large-stack worker instead of the
  old fixed 256-level parser limit. Deeper files still fail with `RZP0001` and remain unchanged.
- Clarified the `.razor` attribute-position control-flow limitation: Razor components treat that text as literal
  markup rather than conditional attributes, so such ambiguous start tags remain `RZP0001` and the file is left
  unchanged.

## [0.1.0-preview.3] - 2026-12-23

### Added

- **`razorpier-ignore-file`**: a `@* razorpier-ignore-file *@` or `<!-- razorpier-ignore-file -->` comment anywhere in
  a file keeps the whole file as written, even when it does not parse.
- **C# blocks use CSharpier's `printWidth`.** The nearest `.csharpierrc` (JSON or YAML) sets the width of `@code`,
  `@functions` and `@{ }` blocks (`RazorFormatterOptions.CSharpWidth`), so C# in Razor files wraps like the
  project's .cs files. CSharpier's `overrides` (matched against a .cs file next to the Razor file; the last match
  wins) are followed, and without a `.csharpierrc` the `.editorconfig` `max_line_length` for .cs files is used, as
  CSharpier 1.3 does.
- **`keepInlineText` setting**: no line break is added inside the content of inline HTML elements (`span`, `a`,
  `strong`, `code`, ...), so tests that compare rendered markup as text keep passing.
- **`preserveClasses` setting**: elements with a matching class (`"whitespace-pre*"`, `*` matches any run of
  characters) keep their content exactly as written, so no line break is added inside text that CSS
  `white-space: pre*` would show.
- **Compile check** (`--verify-compile`, or `"verifyCompile": true` in `.razorpierrc`): each changed file is compiled
  before and after formatting with the Razor compiler of the installed .NET SDK, and is left unchanged (`RZP0007`) if
  the generated code renders differently or the check cannot run. `RazorFormatterOptions.Verifier` lets library users
  add a check of their own.
- **UTF-16 and UTF-32 files** (with a byte order mark, little or big endian) are formatted and written back in the
  same encoding with the same mark. They used to be skipped with `RZP0003`.
- **VS Code extension** (`editors/vscode`): formats `.razor` and `.cshtml` files through the CLI's `--stdin-path` mode
  (Format Document, format on save). The README also describes setting up Rider and Visual Studio.
- **C# expressions in markup are formatted by CSharpier.** Explicit expressions `@(...)` in text and attribute values,
  and the values of C#-only directive attributes (`@onclick` and other `@on...` events, `@bind`, `@bind-Value`,
  `@bind-Value:after`, `@key`, `@ref`, `@attributes`, `@rendermode`) are printed on one line when they fit and with
  CSharpier's line breaks otherwise.
- **Implicit expression arguments are formatted:** `@Foo(a,b)` becomes `@Foo(a, b)`, always on one line and only when
  Razor still reads the expression the same way. Unquoted attribute values are never touched.
- **`@switch` bodies are formatted** like other code blocks: `case`/`default` labels one level in, one per line, the
  code under each label one level further in. Label text is kept as written. Markup containing an apostrophe inside a
  switch (`<p>Don't</p>`) no longer fails to parse, and markup inside bare `{ }` blocks in code now parses too.
- **`do { } while` blocks are formatted** like other control flow (`@do` in markup and `do` in code): the body is
  code content (markup allowed) and `while (...)` stays on the closing brace's line (`} while (x);`). They used to be
  printed as written.
- **`@code` blocks with markup templates are formatted.** `RenderFragment F => @<p>x</p>;` and
  `RenderFragment<T> G => item => @<li>@item</li>;` no longer keep the whole block as written: the C# around them is
  formatted by CSharpier and each template is laid out like markup (and compared as markup by the verifier).
- **Multi-line switch labels are indented:** continuation lines (`case Foo f` / `when f.X > 0:`) are trimmed and
  indented one level deeper than the label instead of keeping their original column.
- **`RZP0006`:** formatted output that fails verification is reported with its own code (a Razorpier bug, please
  report it) instead of `RZP0001`. The file is left unchanged. It is a warning with `--errors-as-warnings` and in local
  MSBuild builds.
- **`RazorpierFormatOnBuild`** MSBuild property. Set it to `false` to make local builds report unformatted files as
  warnings (`RZP0002`) instead of rewriting them. CI builds still fail on unformatted files.
- **`Microsoft.AspNetCore.Components.Web` import detection.** The CLI and MSBuild package format `@on...` values and
  `@bind...` on HTML elements only when `@using Microsoft.AspNetCore.Components.Web` is in the file or in an
  `_Imports.razor` in its folder or a parent folder up to the project. Without the import Razor treats them as plain
  text, so they are kept as written. Library users set `RazorFormatterOptions.ComponentsWebImported` (default `true`).
- **Razor-compiler equivalence tests** (`tests/Razorpier.Oracle.Tests`): every golden sample, and optionally a corpus,
  is compiled by the Razor compiler from the installed SDK before and after formatting, and the generated code must be
  equivalent. Components compile with the Blazor component tag helpers and the usual `_Imports.razor` usings, so
  components and directive attributes (`@onclick`, `@bind-Value`, ...) are checked as C#. Views compile with the
  ASP.NET Core MVC tag helpers and an in-memory `_ViewImports.cshtml` (`@addTagHelper *,
  Microsoft.AspNetCore.Mvc.TagHelpers`), so `asp-for`, `asp-action`, `<environment>`, `<partial>` and friends are
  checked as tag helpers rather than plain markup. Whitespace next to a block tag is also ignored around block tag
  helper elements with known output (`<form>`, `<head>`) and next to start tags split by an attribute with code, and
  whitespace around a literal attribute's `=` is ignored. A component's text content is compared encoded, so
  unchanged text with entities no longer differs when the compiler switches between `AddContent` and
  `AddMarkupContent`; this also makes the check reject `&amp;lt;` changed to `&lt;`, which it used to accept there.
  The whitespace-boundary rule for views also admits code inside a written expression: a receiver-less call whose
  value is written directly (`@await DisplayAsync(x)`, a base-class method) and a lambda whose body only reads members,
  literals and operators (`@Html.HiddenFor(o => o.Name)`). Lambdas that call, assign, create, await or return a bare
  name, and receiver-less calls outside a written expression stay excluded. Views with tag helper elements are
  admitted too: each element is one unit of unknown output whose generated statements must match the shapes Razor
  emits, and whitespace inside it stays exact (this removes the false positive on OrchardCore
  `NotificationsAdminList.cshtml`). The rule also admits views with `asp-for="@Model.X"`, `model="Model"`, tag helper
  elements whose content is compared exactly (an inline `<script>`, a `<textarea>`, an `<option>` without `value`)
  when that content holds no markup with a `<`, and tag helper elements inside `<pre>` under the same condition;
  Raw text tag helper content (`<script>`, `<style>`, `<xmp>`, `<textarea>`) may also hold a `<` as long as no chunk
  contains `</` or `<!` or ends with `<`, and `asp-items="Html.GetEnumSelectList<T>()"` (or `(typeof(T))`) is
  admitted as a whole property value; other uses of `Html` and `Url` as non-string tag helper property values stay
  excluded.
- **`preserveContent` setting.** `.razorpierrc` (JSON or YAML) takes an array of element names whose content is kept
  exactly as written, in `.razor` and `.cshtml` files, for tag helpers and components that read their child content
  (`{ "preserveContent": ["admin-list"] }`); the verifier compares that content exactly. Names are case-insensitive;
  a value that is not an array of names is `RZP0004`. `<option>` in views stays built in. Library users set
  `RazorFormatterOptions.PreserveContentElements` (default empty).

### Changed

- **A file without a final newline keeps it that way.** Razor renders a trailing newline, so adding one could add
  whitespace where a partial view is rendered inline. Files that end with whitespace still end with exactly one
  newline. This also applies to stdin output.
- **Blank lines at the start and end of a file** around directives and `}` are kept where Razor renders them. Normal
  files (directives, a blank line, then content) format as before. A file that starts with whitespace containing a
  newline always starts with exactly one newline (it used to be dropped before a first block element, as after the
  `@{ }` in OrchardCore `RegistrationPending.cshtml`), and a file whose last line swallows its newline and is followed
  by more whitespace always ends with one blank line (it used to be dropped when rendered markup and a newline came
  before that line, as before the final `@section` in eShopOnWeb `Views/Manage/_Layout.cshtml`).
- **Start tags Razorpier cannot parse are reported as `RZP0001`** and the file is left unchanged, instead of being
  treated as text. Example: stray quotes such as `<p class="x""y">`. A `<` that is never closed by `>` is still plain
  text.
- **`<img a=b/>` keeps no space before `/>`** when the last attribute value is unquoted, because in HTML the `/`
  belongs to the value. Other self-closing tags still get ` />`.
- **`<option>` content is kept exactly in `.razor` files too,** as it already was in `.cshtml` files. The Razor
  compiler emits the text as written, and an option without a `value` takes its text as the value.
- **Directive attribute values are formatted in `.razor` files only;** in `.cshtml` files directive attributes do not
  exist and their values are kept as written.
- **Faster on files with many C# expressions.** A plain member chain such as `@Model.Customer.Name` no longer goes
  through Roslyn and CSharpier, a repeated expression is formatted once per file, and the parse that checks an
  expression is the one CSharpier formats. A generated 2,000-row table formats in about half the time with a third
  less memory, and the five real applications format about a third faster. Output is unchanged.

### Fixed

- **A template in `@code` with a line break inside an attribute value parses.** `@<button class="a
  b">` (or an apostrophe in the template's text) was read as an unterminated C# string, so the file failed with
  "Missing closing brace for @code block" (`RZP0001`), or with `RZP0006` when formatting produced such a template.
  The same template in an `@{ }` block or a `@switch` section failed with "Unterminated string literal" and now
  parses too.
- **Templates in `@code` follow the markup rules.** `@<Tag ...>` used to be put back verbatim, so its content kept
  its old column and, after a move, its attributes ended up in a third layout. A template is now printed like markup:
  attributes on one line or one per line one level in, children one level in, indented from the line the template
  starts on, so renaming a field no longer re-indents it. The verifier compares templates as markup.
- **`dotnet build -f <tfm>` on a multi-target project runs Razorpier** (once). The outer build marks the inner builds it
  dispatches so they skip it; a `-f` build has no outer build and runs it itself.
- **`@using Microsoft.AspNetCore.Components.Web` is detected anywhere in a component** (after its use, inside an element,
  `@if` or `@{ }`), as the Razor compiler honours it. C# `using` statements still do not count.
- Razor implicit expressions at an attribute position (`<td @Html.Attr(a, b)>`, `<option @Model.Sel(x, "y")>`,
  `<p @await Foo(a, b)>`) are read whole, over balanced brackets, like Razor reads them, and kept as written. They no
  longer fail with `RZP0001`. Such an expression followed by ` = "x"` is still `RZP0001`: Razor writes that as markup.
- `@` transitions follow Razor's rules everywhere: `@@` is an escape first; `@(` is always code, also right after a
  letter (`class="collapse@(Model.X ? " show" : "")"`, `mail@(b)`); an `@` after a letter or digit is email text only
  when a letter or digit also follows (`k@{ ... }`, `i@*c*@` and `g@_h` are code).
- Unquoted attribute values that are an implicit expression with brackets (`data-title=@T["Discard Draft"]`) are read
  whole.
- Attribute values that contain a Razor comment or code block (`title="x @*...*@ y"`) are kept as written instead of
  reformatting an expression inside them.
- Interpolated strings no longer fail verification: holes are compared token by token (also in `@code` blocks).
- Switch labels are found with Roslyn, so nullable type arguments (`case List<int?> l:`) and comments no longer confuse
  them; markup glued to a switch's closing brace no longer fails verification.
- **`.cshtml`: spacing around `=` after an `@`-name attribute is kept.** `<div @(x) = "y">` and `<div @name = "z">` were
  printed as `@(x)="y"`, which changed the rendered output: in views Razor writes the expression and the ` = "y"` as
  markup. Such attributes are now kept exactly as written (`RZP0001` if they span lines). Directive attributes in
  `.razor` files (`@bind = "x"`) are normalized as before.
- **`.cshtml`: leading spaces of a view are kept.** In `@{ ... }` followed by `    <span>a</span>`, Razor renders the
  indentation of the `<span>` line; it was dropped. One space is now kept before the first rendered inline content.
- Switch labels no longer scan into the section body: multi-line attribute values (written that way or broken by
  CSharpier) inside a `case` block failed with `RZP0006` or a wrong `RZP0001`.
- **Idempotency:** a long element inside an `@if` body could be printed flat on the first run and broken on the second.
  The printer now treats a hard line as not fitting when content must be flat and re-measures groups after a hard line
  printed in flat mode (prettier's `shouldRemeasure`). Text next to a multi-line code block may now break around it.
- CSharpier's modifier reordering (`required public` → `public required`) no longer fails verification (`RZP0006`).
- A comment between a control-flow header and its brace (`@for (...) // note` with `{` on the next line, or `/* */`) is
  accepted and kept in the header instead of `RZP0001`.
- **`.cshtml`: control flow at an attribute position** (`<button @if (x) { <text> disabled </text> }>`) is kept exactly
  as written instead of `RZP0001`. In `.razor` files it is still `RZP0001`.
- **A `/>` glued to a verbatim `@` attribute or attribute-position control flow stays glued.** `<input @x = y/>` and
  `<a @if (x) { <text>href=/a</text> }/>` were printed with ` />`, which takes the `/` out of the rendered value. The
  verifier now tells a glued `/>` from ` />` after such attributes.
- **`.cshtml`: control flow at an attribute position that leaves a quote open is `RZP0001`**
  (`<div @if (x) { <text>a="b</text> }>`): the rest of the file could render inside the attribute value. A failed
  speculative parse of such control flow no longer leaks parser nesting state.
- **`.cshtml`: control flow at an attribute position that writes `>` or is glued to the next line is formatted**
  (`<div @if (x) { <text>><b>hi</b></text> }>  t </div>`, or `}` then `class="b"` on the next line, which Razor glues
  by swallowing the line ending). The whole start tag and the element's whole content are kept as written; the
  verifier compares both exactly (it used to keep only the whitespace at the content's edges, which missed code in the
  content and changed the first child's indentation). It stays `RZP0001` when what is written after the `>`
  is more than text and simple phrasing tags (a comment, a block or raw-text tag), when another attribute follows the
  control flow, and in void, self-closing or unclosed elements.
- **`.cshtml`: the leading space of a view is kept in more places:** before a first HTML comment
  (`    <!-- c -->text`), on the element after `@* razorpier-ignore *@` (it failed with `RZP0006`), and after blank
  lines between lines that render nothing (nopCommerce `Product/_CreateOrUpdate.Info.cshtml`, where the indentation
  before `<script src="~/...">` was dropped).
- **Content glued after a swallowed line ending stays glued.** Razor swallows the line ending after control flow,
  `@{ }`, `@code`/`@functions`, `@section`, a line directive and a Razor comment on its own line, also in the middle
  of a line: `<p>a@{ var y = 1; }` then `t</p>` on the next line renders `at`, but the formatter indented `t`, which
  rendered `a    t`. When the output before such code does not end in whitespace, the next content is now printed
  right after the code's closing `}` (or the `;` of `do { } while (x);`), and after other code (a directive line, a
  Razor comment) at column 0 of the next line (`</span>` too, at the end of an inline element), whitespace that remains after the
  swallowed newline is kept (as a blank line at the top level of a file), and the verifier tells the two apart. A line
  directive with arguments in the middle of a line (`<i>a</i>@using X`), which Razor also parses as a directive, is
  `RZP0001`.
- **`.cshtml`: quotes in markup written by attribute-position control flow follow the HTML tokenizer.** A quote opens
  a value only right after `=`; a quote, `<`, `=` or backtick in an attribute name or unquoted value
  (`<text>a=x"y b="</text>`, `@:><b a=x"y z="w>`), no whitespace after a quoted value, and a tag written into the start
  tag (`<text><b>hi</b></text>`, `<text><!-- c --></text>`) are `RZP0001`.
- **`<listing>`, `<xmp>` and `<plaintext>` keep their content exactly,** like `<pre>`: they render whitespace as
  written (`<plaintext>` to the end of the file).
- **A whitespace-only file is left unchanged.** It was emptied, but a whitespace-only partial renders that whitespace.
- **`.cshtml`: `<option>` content is kept exactly.** `<option class="a">  A  </option>` became `A`, but MVC's
  `OptionTagHelper` compares the content of an option without a `value` with the selected values.

### Tested on real applications

Running on eShopOnWeb, eShop, OrchardCore, MudBlazor and nopCommerce (5,127 `.razor` and `.cshtml` files, 19 of
them UTF-16): every file parses and formats idempotently, and the Razor-compiler check reports no differences.
OrchardCore `RegistrationPending.cshtml` and eShopOnWeb `Views/Manage/_Layout.cshtml` no longer differ now that the
leading newline and the trailing blank line of a file are kept.

## [0.1.0-preview.2] - 2026-12-23

### Added

- **`razorpier-ignore-file`**: a `@* razorpier-ignore-file *@` or `<!-- razorpier-ignore-file -->` comment anywhere in
  a file keeps the whole file as written, even when it does not parse.
- **C# blocks use CSharpier's `printWidth`.** The nearest `.csharpierrc` (JSON or YAML) sets the width of `@code`,
  `@functions` and `@{ }` blocks (`RazorFormatterOptions.CSharpWidth`), so C# in Razor files wraps like the
  project's .cs files. CSharpier's `overrides` (matched against a .cs file next to the Razor file; the last match
  wins) are followed, and without a `.csharpierrc` the `.editorconfig` `max_line_length` for .cs files is used, as
  CSharpier 1.3 does.
- **`keepInlineText` setting**: no line break is added inside the content of inline HTML elements (`span`, `a`,
  `strong`, `code`, ...), so tests that compare rendered markup as text keep passing.
- **`preserveClasses` setting**: elements with a matching class (`"whitespace-pre*"`, `*` matches any run of
  characters) keep their content exactly as written, so no line break is added inside text that CSS
  `white-space: pre*` would show.
- **Compile check** (`--verify-compile`, or `"verifyCompile": true` in `.razorpierrc`): each changed file is compiled
  before and after formatting with the Razor compiler of the installed .NET SDK, and is left unchanged (`RZP0007`) if
  the generated code renders differently or the check cannot run. `RazorFormatterOptions.Verifier` lets library users
  add a check of their own.
- **UTF-16 and UTF-32 files** (with a byte order mark, little or big endian) are formatted and written back in the
  same encoding with the same mark. They used to be skipped with `RZP0003`.
- **VS Code extension** (`editors/vscode`): formats `.razor` and `.cshtml` files through the CLI's `--stdin-path` mode
  (Format Document, format on save). The README also describes setting up Rider and Visual Studio.
- **C# expressions in markup are formatted by CSharpier.** Explicit expressions `@(...)` in text and attribute values,
  and the values of C#-only directive attributes (`@onclick` and other `@on...` events, `@bind`, `@bind-Value`,
  `@bind-Value:after`, `@key`, `@ref`, `@attributes`, `@rendermode`) are printed on one line when they fit and with
  CSharpier's line breaks otherwise.
- **Implicit expression arguments are formatted:** `@Foo(a,b)` becomes `@Foo(a, b)`, always on one line and only when
  Razor still reads the expression the same way. Unquoted attribute values are never touched.
- **`@switch` bodies are formatted** like other code blocks: `case`/`default` labels one level in, one per line, the
  code under each label one level further in. Label text is kept as written. Markup containing an apostrophe inside a
  switch (`<p>Don't</p>`) no longer fails to parse, and markup inside bare `{ }` blocks in code now parses too.
- **`do { } while` blocks are formatted** like other control flow (`@do` in markup and `do` in code): the body is
  code content (markup allowed) and `while (...)` stays on the closing brace's line (`} while (x);`). They used to be
  printed as written.
- **`@code` blocks with markup templates are formatted.** `RenderFragment F => @<p>x</p>;` and
  `RenderFragment<T> G => item => @<li>@item</li>;` no longer keep the whole block as written: the C# around them is
  formatted by CSharpier and each template is laid out like markup (and compared as markup by the verifier).
- **Multi-line switch labels are indented:** continuation lines (`case Foo f` / `when f.X > 0:`) are trimmed and
  indented one level deeper than the label instead of keeping their original column.
- **`RZP0006`:** formatted output that fails verification is reported with its own code (a Razorpier bug, please
  report it) instead of `RZP0001`. The file is left unchanged. It is a warning with `--errors-as-warnings` and in local
  MSBuild builds.
- **`RazorpierFormatOnBuild`** MSBuild property. Set it to `false` to make local builds report unformatted files as
  warnings (`RZP0002`) instead of rewriting them. CI builds still fail on unformatted files.
- **`Microsoft.AspNetCore.Components.Web` import detection.** The CLI and MSBuild package format `@on...` values and
  `@bind...` on HTML elements only when `@using Microsoft.AspNetCore.Components.Web` is in the file or in an
  `_Imports.razor` in its folder or a parent folder up to the project. Without the import Razor treats them as plain
  text, so they are kept as written. Library users set `RazorFormatterOptions.ComponentsWebImported` (default `true`).
- **Razor-compiler equivalence tests** (`tests/Razorpier.Oracle.Tests`): every golden sample, and optionally a corpus,
  is compiled by the Razor compiler from the installed SDK before and after formatting, and the generated code must be
  equivalent. Components compile with the Blazor component tag helpers and the usual `_Imports.razor` usings, so
  components and directive attributes (`@onclick`, `@bind-Value`, ...) are checked as C#. Views compile with the
  ASP.NET Core MVC tag helpers and an in-memory `_ViewImports.cshtml` (`@addTagHelper *,
  Microsoft.AspNetCore.Mvc.TagHelpers`), so `asp-for`, `asp-action`, `<environment>`, `<partial>` and friends are
  checked as tag helpers rather than plain markup. Whitespace next to a block tag is also ignored around block tag
  helper elements with known output (`<form>`, `<head>`) and next to start tags split by an attribute with code, and
  whitespace around a literal attribute's `=` is ignored. A component's text content is compared encoded, so
  unchanged text with entities no longer differs when the compiler switches between `AddContent` and
  `AddMarkupContent`; this also makes the check reject `&amp;lt;` changed to `&lt;`, which it used to accept there.
  The whitespace-boundary rule for views also admits code inside a written expression: a receiver-less call whose
  value is written directly (`@await DisplayAsync(x)`, a base-class method) and a lambda whose body only reads members,
  literals and operators (`@Html.HiddenFor(o => o.Name)`). Lambdas that call, assign, create, await or return a bare
  name, and receiver-less calls outside a written expression stay excluded. Views with tag helper elements are
  admitted too: each element is one unit of unknown output whose generated statements must match the shapes Razor
  emits, and whitespace inside it stays exact (this removes the false positive on OrchardCore
  `NotificationsAdminList.cshtml`). The rule also admits views with `asp-for="@Model.X"`, `model="Model"`, tag helper
  elements whose content is compared exactly (an inline `<script>`, a `<textarea>`, an `<option>` without `value`)
  when that content holds no markup with a `<`, and tag helper elements inside `<pre>` under the same condition;
  Raw text tag helper content (`<script>`, `<style>`, `<xmp>`, `<textarea>`) may also hold a `<` as long as no chunk
  contains `</` or `<!` or ends with `<`, and `asp-items="Html.GetEnumSelectList<T>()"` (or `(typeof(T))`) is
  admitted as a whole property value; other uses of `Html` and `Url` as non-string tag helper property values stay
  excluded.
- **`preserveContent` setting.** `.razorpierrc` (JSON or YAML) takes an array of element names whose content is kept
  exactly as written, in `.razor` and `.cshtml` files, for tag helpers and components that read their child content
  (`{ "preserveContent": ["admin-list"] }`); the verifier compares that content exactly. Names are case-insensitive;
  a value that is not an array of names is `RZP0004`. `<option>` in views stays built in. Library users set
  `RazorFormatterOptions.PreserveContentElements` (default empty).

### Changed

- **A file without a final newline keeps it that way.** Razor renders a trailing newline, so adding one could add
  whitespace where a partial view is rendered inline. Files that end with whitespace still end with exactly one
  newline. This also applies to stdin output.
- **Blank lines at the start and end of a file** around directives and `}` are kept where Razor renders them. Normal
  files (directives, a blank line, then content) format as before. A file that starts with whitespace containing a
  newline always starts with exactly one newline (it used to be dropped before a first block element, as after the
  `@{ }` in OrchardCore `RegistrationPending.cshtml`), and a file whose last line swallows its newline and is followed
  by more whitespace always ends with one blank line (it used to be dropped when rendered markup and a newline came
  before that line, as before the final `@section` in eShopOnWeb `Views/Manage/_Layout.cshtml`).
- **Start tags Razorpier cannot parse are reported as `RZP0001`** and the file is left unchanged, instead of being
  treated as text. Example: stray quotes such as `<p class="x""y">`. A `<` that is never closed by `>` is still plain
  text.
- **`<img a=b/>` keeps no space before `/>`** when the last attribute value is unquoted, because in HTML the `/`
  belongs to the value. Other self-closing tags still get ` />`.
- **`<option>` content is kept exactly in `.razor` files too,** as it already was in `.cshtml` files. The Razor
  compiler emits the text as written, and an option without a `value` takes its text as the value.
- **Directive attribute values are formatted in `.razor` files only;** in `.cshtml` files directive attributes do not
  exist and their values are kept as written.
- **Faster on files with many C# expressions.** A plain member chain such as `@Model.Customer.Name` no longer goes
  through Roslyn and CSharpier, a repeated expression is formatted once per file, and the parse that checks an
  expression is the one CSharpier formats. A generated 2,000-row table formats in about half the time with a third
  less memory, and the five real applications format about a third faster. Output is unchanged.

### Fixed

- **A template in `@code` with a line break inside an attribute value parses.** `@<button class="a
  b">` (or an apostrophe in the template's text) was read as an unterminated C# string, so the file failed with
  "Missing closing brace for @code block" (`RZP0001`), or with `RZP0006` when formatting produced such a template.
  The same template in an `@{ }` block or a `@switch` section failed with "Unterminated string literal" and now
  parses too.
- **Templates in `@code` follow the markup rules.** `@<Tag ...>` used to be put back verbatim, so its content kept
  its old column and, after a move, its attributes ended up in a third layout. A template is now printed like markup:
  attributes on one line or one per line one level in, children one level in, indented from the line the template
  starts on, so renaming a field no longer re-indents it. The verifier compares templates as markup.
- **`dotnet build -f <tfm>` on a multi-target project runs Razorpier** (once). The outer build marks the inner builds it
  dispatches so they skip it; a `-f` build has no outer build and runs it itself.
- **`@using Microsoft.AspNetCore.Components.Web` is detected anywhere in a component** (after its use, inside an element,
  `@if` or `@{ }`), as the Razor compiler honours it. C# `using` statements still do not count.
- Razor implicit expressions at an attribute position (`<td @Html.Attr(a, b)>`, `<option @Model.Sel(x, "y")>`,
  `<p @await Foo(a, b)>`) are read whole, over balanced brackets, like Razor reads them, and kept as written. They no
  longer fail with `RZP0001`. Such an expression followed by ` = "x"` is still `RZP0001`: Razor writes that as markup.
- `@` transitions follow Razor's rules everywhere: `@@` is an escape first; `@(` is always code, also right after a
  letter (`class="collapse@(Model.X ? " show" : "")"`, `mail@(b)`); an `@` after a letter or digit is email text only
  when a letter or digit also follows (`k@{ ... }`, `i@*c*@` and `g@_h` are code).
- Unquoted attribute values that are an implicit expression with brackets (`data-title=@T["Discard Draft"]`) are read
  whole.
- Attribute values that contain a Razor comment or code block (`title="x @*...*@ y"`) are kept as written instead of
  reformatting an expression inside them.
- Interpolated strings no longer fail verification: holes are compared token by token (also in `@code` blocks).
- Switch labels are found with Roslyn, so nullable type arguments (`case List<int?> l:`) and comments no longer confuse
  them; markup glued to a switch's closing brace no longer fails verification.
- **`.cshtml`: spacing around `=` after an `@`-name attribute is kept.** `<div @(x) = "y">` and `<div @name = "z">` were
  printed as `@(x)="y"`, which changed the rendered output: in views Razor writes the expression and the ` = "y"` as
  markup. Such attributes are now kept exactly as written (`RZP0001` if they span lines). Directive attributes in
  `.razor` files (`@bind = "x"`) are normalized as before.
- **`.cshtml`: leading spaces of a view are kept.** In `@{ ... }` followed by `    <span>a</span>`, Razor renders the
  indentation of the `<span>` line; it was dropped. One space is now kept before the first rendered inline content.
- Switch labels no longer scan into the section body: multi-line attribute values (written that way or broken by
  CSharpier) inside a `case` block failed with `RZP0006` or a wrong `RZP0001`.
- **Idempotency:** a long element inside an `@if` body could be printed flat on the first run and broken on the second.
  The printer now treats a hard line as not fitting when content must be flat and re-measures groups after a hard line
  printed in flat mode (prettier's `shouldRemeasure`). Text next to a multi-line code block may now break around it.
- CSharpier's modifier reordering (`required public` → `public required`) no longer fails verification (`RZP0006`).
- A comment between a control-flow header and its brace (`@for (...) // note` with `{` on the next line, or `/* */`) is
  accepted and kept in the header instead of `RZP0001`.
- **`.cshtml`: control flow at an attribute position** (`<button @if (x) { <text> disabled </text> }>`) is kept exactly
  as written instead of `RZP0001`. In `.razor` files it is still `RZP0001`.
- **A `/>` glued to a verbatim `@` attribute or attribute-position control flow stays glued.** `<input @x = y/>` and
  `<a @if (x) { <text>href=/a</text> }/>` were printed with ` />`, which takes the `/` out of the rendered value. The
  verifier now tells a glued `/>` from ` />` after such attributes.
- **`.cshtml`: control flow at an attribute position that leaves a quote open is `RZP0001`**
  (`<div @if (x) { <text>a="b</text> }>`): the rest of the file could render inside the attribute value. A failed
  speculative parse of such control flow no longer leaks parser nesting state.
- **`.cshtml`: control flow at an attribute position that writes `>` or is glued to the next line is formatted**
  (`<div @if (x) { <text>><b>hi</b></text> }>  t </div>`, or `}` then `class="b"` on the next line, which Razor glues
  by swallowing the line ending). The whole start tag and the element's whole content are kept as written; the
  verifier compares both exactly (it used to keep only the whitespace at the content's edges, which missed code in the
  content and changed the first child's indentation). It stays `RZP0001` when what is written after the `>`
  is more than text and simple phrasing tags (a comment, a block or raw-text tag), when another attribute follows the
  control flow, and in void, self-closing or unclosed elements.
- **`.cshtml`: the leading space of a view is kept in more places:** before a first HTML comment
  (`    <!-- c -->text`), on the element after `@* razorpier-ignore *@` (it failed with `RZP0006`), and after blank
  lines between lines that render nothing (nopCommerce `Product/_CreateOrUpdate.Info.cshtml`, where the indentation
  before `<script src="~/...">` was dropped).
- **Content glued after a swallowed line ending stays glued.** Razor swallows the line ending after control flow,
  `@{ }`, `@code`/`@functions`, `@section`, a line directive and a Razor comment on its own line, also in the middle
  of a line: `<p>a@{ var y = 1; }` then `t</p>` on the next line renders `at`, but the formatter indented `t`, which
  rendered `a    t`. When the output before such code does not end in whitespace, the next content is now printed
  right after the code's closing `}` (or the `;` of `do { } while (x);`), and after other code (a directive line, a
  Razor comment) at column 0 of the next line (`</span>` too, at the end of an inline element), whitespace that remains after the
  swallowed newline is kept (as a blank line at the top level of a file), and the verifier tells the two apart. A line
  directive with arguments in the middle of a line (`<i>a</i>@using X`), which Razor also parses as a directive, is
  `RZP0001`.
- **`.cshtml`: quotes in markup written by attribute-position control flow follow the HTML tokenizer.** A quote opens
  a value only right after `=`; a quote, `<`, `=` or backtick in an attribute name or unquoted value
  (`<text>a=x"y b="</text>`, `@:><b a=x"y z="w>`), no whitespace after a quoted value, and a tag written into the start
  tag (`<text><b>hi</b></text>`, `<text><!-- c --></text>`) are `RZP0001`.
- **`<listing>`, `<xmp>` and `<plaintext>` keep their content exactly,** like `<pre>`: they render whitespace as
  written (`<plaintext>` to the end of the file).
- **A whitespace-only file is left unchanged.** It was emptied, but a whitespace-only partial renders that whitespace.
- **`.cshtml`: `<option>` content is kept exactly.** `<option class="a">  A  </option>` became `A`, but MVC's
  `OptionTagHelper` compares the content of an option without a `value` with the selected values.

### Tested on real applications

Running on eShopOnWeb, eShop, OrchardCore, MudBlazor and nopCommerce (5,127 `.razor` and `.cshtml` files, 19 of
them UTF-16): every file parses and formats idempotently, and the Razor-compiler check reports no differences.
OrchardCore `RegistrationPending.cshtml` and eShopOnWeb `Views/Manage/_Layout.cshtml` no longer differ now that the
leading newline and the trailing blank line of a file are kept.

## [0.1.0-preview.1] - 2026-12-23

### Added

- **`razorpier-ignore-file`**: a `@* razorpier-ignore-file *@` or `<!-- razorpier-ignore-file -->` comment anywhere in
  a file keeps the whole file as written, even when it does not parse.
- **C# blocks use CSharpier's `printWidth`.** The nearest `.csharpierrc` (JSON or YAML) sets the width of `@code`,
  `@functions` and `@{ }` blocks (`RazorFormatterOptions.CSharpWidth`), so C# in Razor files wraps like the
  project's .cs files. CSharpier's `overrides` (matched against a .cs file next to the Razor file; the last match
  wins) are followed, and without a `.csharpierrc` the `.editorconfig` `max_line_length` for .cs files is used, as
  CSharpier 1.3 does.
- **`keepInlineText` setting**: no line break is added inside the content of inline HTML elements (`span`, `a`,
  `strong`, `code`, ...), so tests that compare rendered markup as text keep passing.
- **`preserveClasses` setting**: elements with a matching class (`"whitespace-pre*"`, `*` matches any run of
  characters) keep their content exactly as written, so no line break is added inside text that CSS
  `white-space: pre*` would show.
- **Compile check** (`--verify-compile`, or `"verifyCompile": true` in `.razorpierrc`): each changed file is compiled
  before and after formatting with the Razor compiler of the installed .NET SDK, and is left unchanged (`RZP0007`) if
  the generated code renders differently or the check cannot run. `RazorFormatterOptions.Verifier` lets library users
  add a check of their own.
- **UTF-16 and UTF-32 files** (with a byte order mark, little or big endian) are formatted and written back in the
  same encoding with the same mark. They used to be skipped with `RZP0003`.
- **VS Code extension** (`editors/vscode`): formats `.razor` and `.cshtml` files through the CLI's `--stdin-path` mode
  (Format Document, format on save). The README also describes setting up Rider and Visual Studio.
- **C# expressions in markup are formatted by CSharpier.** Explicit expressions `@(...)` in text and attribute values,
  and the values of C#-only directive attributes (`@onclick` and other `@on...` events, `@bind`, `@bind-Value`,
  `@bind-Value:after`, `@key`, `@ref`, `@attributes`, `@rendermode`) are printed on one line when they fit and with
  CSharpier's line breaks otherwise.
- **Implicit expression arguments are formatted:** `@Foo(a,b)` becomes `@Foo(a, b)`, always on one line and only when
  Razor still reads the expression the same way. Unquoted attribute values are never touched.
- **`@switch` bodies are formatted** like other code blocks: `case`/`default` labels one level in, one per line, the
  code under each label one level further in. Label text is kept as written. Markup containing an apostrophe inside a
  switch (`<p>Don't</p>`) no longer fails to parse, and markup inside bare `{ }` blocks in code now parses too.
- **`do { } while` blocks are formatted** like other control flow (`@do` in markup and `do` in code): the body is
  code content (markup allowed) and `while (...)` stays on the closing brace's line (`} while (x);`). They used to be
  printed as written.
- **`@code` blocks with markup templates are formatted.** `RenderFragment F => @<p>x</p>;` and
  `RenderFragment<T> G => item => @<li>@item</li>;` no longer keep the whole block as written: the C# around them is
  formatted by CSharpier and each template is laid out like markup (and compared as markup by the verifier).
- **Multi-line switch labels are indented:** continuation lines (`case Foo f` / `when f.X > 0:`) are trimmed and
  indented one level deeper than the label instead of keeping their original column.
- **`RZP0006`:** formatted output that fails verification is reported with its own code (a Razorpier bug, please
  report it) instead of `RZP0001`. The file is left unchanged. It is a warning with `--errors-as-warnings` and in local
  MSBuild builds.
- **`RazorpierFormatOnBuild`** MSBuild property. Set it to `false` to make local builds report unformatted files as
  warnings (`RZP0002`) instead of rewriting them. CI builds still fail on unformatted files.
- **`Microsoft.AspNetCore.Components.Web` import detection.** The CLI and MSBuild package format `@on...` values and
  `@bind...` on HTML elements only when `@using Microsoft.AspNetCore.Components.Web` is in the file or in an
  `_Imports.razor` in its folder or a parent folder up to the project. Without the import Razor treats them as plain
  text, so they are kept as written. Library users set `RazorFormatterOptions.ComponentsWebImported` (default `true`).
- **Razor-compiler equivalence tests** (`tests/Razorpier.Oracle.Tests`): every golden sample, and optionally a corpus,
  is compiled by the Razor compiler from the installed SDK before and after formatting, and the generated code must be
  equivalent. Components compile with the Blazor component tag helpers and the usual `_Imports.razor` usings, so
  components and directive attributes (`@onclick`, `@bind-Value`, ...) are checked as C#. Views compile with the
  ASP.NET Core MVC tag helpers and an in-memory `_ViewImports.cshtml` (`@addTagHelper *,
  Microsoft.AspNetCore.Mvc.TagHelpers`), so `asp-for`, `asp-action`, `<environment>`, `<partial>` and friends are
  checked as tag helpers rather than plain markup. Whitespace next to a block tag is also ignored around block tag
  helper elements with known output (`<form>`, `<head>`) and next to start tags split by an attribute with code, and
  whitespace around a literal attribute's `=` is ignored. A component's text content is compared encoded, so
  unchanged text with entities no longer differs when the compiler switches between `AddContent` and
  `AddMarkupContent`; this also makes the check reject `&amp;lt;` changed to `&lt;`, which it used to accept there.
  The whitespace-boundary rule for views also admits code inside a written expression: a receiver-less call whose
  value is written directly (`@await DisplayAsync(x)`, a base-class method) and a lambda whose body only reads members,
  literals and operators (`@Html.HiddenFor(o => o.Name)`). Lambdas that call, assign, create, await or return a bare
  name, and receiver-less calls outside a written expression stay excluded. Views with tag helper elements are
  admitted too: each element is one unit of unknown output whose generated statements must match the shapes Razor
  emits, and whitespace inside it stays exact (this removes the false positive on OrchardCore
  `NotificationsAdminList.cshtml`). The rule also admits views with `asp-for="@Model.X"`, `model="Model"`, tag helper
  elements whose content is compared exactly (an inline `<script>`, a `<textarea>`, an `<option>` without `value`)
  when that content holds no markup with a `<`, and tag helper elements inside `<pre>` under the same condition;
  Raw text tag helper content (`<script>`, `<style>`, `<xmp>`, `<textarea>`) may also hold a `<` as long as no chunk
  contains `</` or `<!` or ends with `<`, and `asp-items="Html.GetEnumSelectList<T>()"` (or `(typeof(T))`) is
  admitted as a whole property value; other uses of `Html` and `Url` as non-string tag helper property values stay
  excluded.
- **`preserveContent` setting.** `.razorpierrc` (JSON or YAML) takes an array of element names whose content is kept
  exactly as written, in `.razor` and `.cshtml` files, for tag helpers and components that read their child content
  (`{ "preserveContent": ["admin-list"] }`); the verifier compares that content exactly. Names are case-insensitive;
  a value that is not an array of names is `RZP0004`. `<option>` in views stays built in. Library users set
  `RazorFormatterOptions.PreserveContentElements` (default empty).

### Changed

- **A file without a final newline keeps it that way.** Razor renders a trailing newline, so adding one could add
  whitespace where a partial view is rendered inline. Files that end with whitespace still end with exactly one
  newline. This also applies to stdin output.
- **Blank lines at the start and end of a file** around directives and `}` are kept where Razor renders them. Normal
  files (directives, a blank line, then content) format as before. A file that starts with whitespace containing a
  newline always starts with exactly one newline (it used to be dropped before a first block element, as after the
  `@{ }` in OrchardCore `RegistrationPending.cshtml`), and a file whose last line swallows its newline and is followed
  by more whitespace always ends with one blank line (it used to be dropped when rendered markup and a newline came
  before that line, as before the final `@section` in eShopOnWeb `Views/Manage/_Layout.cshtml`).
- **Start tags Razorpier cannot parse are reported as `RZP0001`** and the file is left unchanged, instead of being
  treated as text. Example: stray quotes such as `<p class="x""y">`. A `<` that is never closed by `>` is still plain
  text.
- **`<img a=b/>` keeps no space before `/>`** when the last attribute value is unquoted, because in HTML the `/`
  belongs to the value. Other self-closing tags still get ` />`.
- **`<option>` content is kept exactly in `.razor` files too,** as it already was in `.cshtml` files. The Razor
  compiler emits the text as written, and an option without a `value` takes its text as the value.
- **Directive attribute values are formatted in `.razor` files only;** in `.cshtml` files directive attributes do not
  exist and their values are kept as written.
- **Faster on files with many C# expressions.** A plain member chain such as `@Model.Customer.Name` no longer goes
  through Roslyn and CSharpier, a repeated expression is formatted once per file, and the parse that checks an
  expression is the one CSharpier formats. A generated 2,000-row table formats in about half the time with a third
  less memory, and the five real applications format about a third faster. Output is unchanged.

### Fixed

- **A template in `@code` with a line break inside an attribute value parses.** `@<button class="a
  b">` (or an apostrophe in the template's text) was read as an unterminated C# string, so the file failed with
  "Missing closing brace for @code block" (`RZP0001`), or with `RZP0006` when formatting produced such a template.
  The same template in an `@{ }` block or a `@switch` section failed with "Unterminated string literal" and now
  parses too.
- **Templates in `@code` follow the markup rules.** `@<Tag ...>` used to be put back verbatim, so its content kept
  its old column and, after a move, its attributes ended up in a third layout. A template is now printed like markup:
  attributes on one line or one per line one level in, children one level in, indented from the line the template
  starts on, so renaming a field no longer re-indents it. The verifier compares templates as markup.
- **`dotnet build -f <tfm>` on a multi-target project runs Razorpier** (once). The outer build marks the inner builds it
  dispatches so they skip it; a `-f` build has no outer build and runs it itself.
- **`@using Microsoft.AspNetCore.Components.Web` is detected anywhere in a component** (after its use, inside an element,
  `@if` or `@{ }`), as the Razor compiler honours it. C# `using` statements still do not count.
- Razor implicit expressions at an attribute position (`<td @Html.Attr(a, b)>`, `<option @Model.Sel(x, "y")>`,
  `<p @await Foo(a, b)>`) are read whole, over balanced brackets, like Razor reads them, and kept as written. They no
  longer fail with `RZP0001`. Such an expression followed by ` = "x"` is still `RZP0001`: Razor writes that as markup.
- `@` transitions follow Razor's rules everywhere: `@@` is an escape first; `@(` is always code, also right after a
  letter (`class="collapse@(Model.X ? " show" : "")"`, `mail@(b)`); an `@` after a letter or digit is email text only
  when a letter or digit also follows (`k@{ ... }`, `i@*c*@` and `g@_h` are code).
- Unquoted attribute values that are an implicit expression with brackets (`data-title=@T["Discard Draft"]`) are read
  whole.
- Attribute values that contain a Razor comment or code block (`title="x @*...*@ y"`) are kept as written instead of
  reformatting an expression inside them.
- Interpolated strings no longer fail verification: holes are compared token by token (also in `@code` blocks).
- Switch labels are found with Roslyn, so nullable type arguments (`case List<int?> l:`) and comments no longer confuse
  them; markup glued to a switch's closing brace no longer fails verification.
- **`.cshtml`: spacing around `=` after an `@`-name attribute is kept.** `<div @(x) = "y">` and `<div @name = "z">` were
  printed as `@(x)="y"`, which changed the rendered output: in views Razor writes the expression and the ` = "y"` as
  markup. Such attributes are now kept exactly as written (`RZP0001` if they span lines). Directive attributes in
  `.razor` files (`@bind = "x"`) are normalized as before.
- **`.cshtml`: leading spaces of a view are kept.** In `@{ ... }` followed by `    <span>a</span>`, Razor renders the
  indentation of the `<span>` line; it was dropped. One space is now kept before the first rendered inline content.
- Switch labels no longer scan into the section body: multi-line attribute values (written that way or broken by
  CSharpier) inside a `case` block failed with `RZP0006` or a wrong `RZP0001`.
- **Idempotency:** a long element inside an `@if` body could be printed flat on the first run and broken on the second.
  The printer now treats a hard line as not fitting when content must be flat and re-measures groups after a hard line
  printed in flat mode (prettier's `shouldRemeasure`). Text next to a multi-line code block may now break around it.
- CSharpier's modifier reordering (`required public` → `public required`) no longer fails verification (`RZP0006`).
- A comment between a control-flow header and its brace (`@for (...) // note` with `{` on the next line, or `/* */`) is
  accepted and kept in the header instead of `RZP0001`.
- **`.cshtml`: control flow at an attribute position** (`<button @if (x) { <text> disabled </text> }>`) is kept exactly
  as written instead of `RZP0001`. In `.razor` files it is still `RZP0001`.
- **A `/>` glued to a verbatim `@` attribute or attribute-position control flow stays glued.** `<input @x = y/>` and
  `<a @if (x) { <text>href=/a</text> }/>` were printed with ` />`, which takes the `/` out of the rendered value. The
  verifier now tells a glued `/>` from ` />` after such attributes.
- **`.cshtml`: control flow at an attribute position that leaves a quote open is `RZP0001`**
  (`<div @if (x) { <text>a="b</text> }>`): the rest of the file could render inside the attribute value. A failed
  speculative parse of such control flow no longer leaks parser nesting state.
- **`.cshtml`: control flow at an attribute position that writes `>` or is glued to the next line is formatted**
  (`<div @if (x) { <text>><b>hi</b></text> }>  t </div>`, or `}` then `class="b"` on the next line, which Razor glues
  by swallowing the line ending). The whole start tag and the element's whole content are kept as written; the
  verifier compares both exactly (it used to keep only the whitespace at the content's edges, which missed code in the
  content and changed the first child's indentation). It stays `RZP0001` when what is written after the `>`
  is more than text and simple phrasing tags (a comment, a block or raw-text tag), when another attribute follows the
  control flow, and in void, self-closing or unclosed elements.
- **`.cshtml`: the leading space of a view is kept in more places:** before a first HTML comment
  (`    <!-- c -->text`), on the element after `@* razorpier-ignore *@` (it failed with `RZP0006`), and after blank
  lines between lines that render nothing (nopCommerce `Product/_CreateOrUpdate.Info.cshtml`, where the indentation
  before `<script src="~/...">` was dropped).
- **Content glued after a swallowed line ending stays glued.** Razor swallows the line ending after control flow,
  `@{ }`, `@code`/`@functions`, `@section`, a line directive and a Razor comment on its own line, also in the middle
  of a line: `<p>a@{ var y = 1; }` then `t</p>` on the next line renders `at`, but the formatter indented `t`, which
  rendered `a    t`. When the output before such code does not end in whitespace, the next content is now printed
  right after the code's closing `}` (or the `;` of `do { } while (x);`), and after other code (a directive line, a
  Razor comment) at column 0 of the next line (`</span>` too, at the end of an inline element), whitespace that remains after the
  swallowed newline is kept (as a blank line at the top level of a file), and the verifier tells the two apart. A line
  directive with arguments in the middle of a line (`<i>a</i>@using X`), which Razor also parses as a directive, is
  `RZP0001`.
- **`.cshtml`: quotes in markup written by attribute-position control flow follow the HTML tokenizer.** A quote opens
  a value only right after `=`; a quote, `<`, `=` or backtick in an attribute name or unquoted value
  (`<text>a=x"y b="</text>`, `@:><b a=x"y z="w>`), no whitespace after a quoted value, and a tag written into the start
  tag (`<text><b>hi</b></text>`, `<text><!-- c --></text>`) are `RZP0001`.
- **`<listing>`, `<xmp>` and `<plaintext>` keep their content exactly,** like `<pre>`: they render whitespace as
  written (`<plaintext>` to the end of the file).
- **A whitespace-only file is left unchanged.** It was emptied, but a whitespace-only partial renders that whitespace.
- **`.cshtml`: `<option>` content is kept exactly.** `<option class="a">  A  </option>` became `A`, but MVC's
  `OptionTagHelper` compares the content of an option without a `value` with the selected values.

### Tested on real applications

Running on eShopOnWeb, eShop, OrchardCore, MudBlazor and nopCommerce (5,127 `.razor` and `.cshtml` files, 19 of
them UTF-16): every file parses and formats idempotently, and the Razor-compiler check reports no differences.
OrchardCore `RegistrationPending.cshtml` and eShopOnWeb `Views/Manage/_Layout.cshtml` no longer differ now that the
leading newline and the trailing blank line of a file are kept.
