# Copilot instructions for OData .NET

These instructions guide GitHub Copilot (code review and code generation) when working in the
`OData/odata.net` repository. They complement, and do not replace, `.github/CONTRIBUTING.md`,
applicable `.editorconfig` files, `src/Common.StyleCop`, and the analyzer rules enforced by the build.

## Repository overview

OData .NET provides the core libraries for building and consuming OData v4/v4.01 services and
clients. The main shipping libraries live under `src/`:

- `Microsoft.OData.Core` – ODataLib: readers/writers, URI parser, serialization.
- `Microsoft.OData.Edm` – EDM object model, CSDL parsing/serialization, vocabularies.
- `Microsoft.OData.Client` – OData client (LINQ, materialization, request pipeline).
- `Microsoft.Spatial` – spatial types.

The `main` branch is the 8.x line; its shipping libraries target `net8.0`. The `dev-9.x` branch is
the 9.x line (`net10.0`). When reviewing, confirm a change is targeting the right branch and framework.

## What to focus on in code review

Before reviewing individual lines, confirm the problem, root cause, previous behavior, intended
behavior, scope, and user-visible impact against the implementation and tests, not just the PR
description. Compare the base and proposed implementations; inspect intermediate revisions when
they explain a changed assumption or side effect.

Trace the affected public entry point through parsing/binding, validation, execution,
materialization, serialization, and observable output, as applicable. Inspect callers, callees,
overrides, interfaces, shared helpers, and equivalent implementations. Check where restrictions,
configuration, and state are propagated; do not assume one working entry point protects all others.
Ask which previously valid scenario could now fail, and which invalid scenario could now succeed.

Prioritize high-confidence, high-impact findings. Report:

- **Correctness bugs**: incorrect logic, off-by-one, wrong operator, null/empty handling, incorrect
  async/await usage, incorrect exception handling or swallowed exceptions.
- **Resource and lifetime issues**: undisposed `IDisposable` (streams, readers/writers,
  `CancellationTokenRegistration`, `CancellationTokenSource`). Every `CancellationToken.Register(...)`
  must have its returned registration disposed; watch for leaks when a long-lived token is reused
  across many calls (see issue #3583).
- **Public API changes**: any change to public/protected surface must be reflected in the
  `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` files under each project's `PublicAPI/` folder
  (RS0016/RS0017 analyzers). Flag missing or breaking public API changes; breaking changes on a
  shipped surface need explicit justification.
- **Backward/forward compatibility**: OData is a widely consumed library. Flag behavioral changes to
  reader/writer output, URI parsing semantics, or serialization format that could break existing
  consumers or wire compatibility. Check binary/source compatibility, defaults, ordering,
  nullability, inheritance, extensibility, and exception contracts. An unchanged public signature
  does not prove compatibility. Preserve compatible defaults and leave application-specific policy
  with consuming applications.
- **Spec conformance**: parsing/serialization changes should conform to the OData v4.01 protocol and
  URL conventions. Check interacting query options (`$select`, `$expand`, `$filter`, `$orderby`,
  `$apply`, `$compute`, `$count`, `$search`), nested option scoping, EDM types, base/derived and
  open/complex types, collections, navigation, path segments, and batch dependencies where affected.
- **Security**: treat queries and payloads as untrusted. Check validation/restriction bypasses,
  recursion and stack limits, algorithmic complexity, memory amplification, large collections,
  and sensitive details exposed in errors. Verify existing depth/size limits across relevant entry
  points. Distinguish library-owned protections from application/host-owned limits and policy.

## Performance and allocations

- Classify affected work as hot path (per request/item/node), cold path (startup/model building),
  or both. Readers/writers and URI parsing often run repeatedly; identify work moved into loops.
- Check allocation size, frequency, and lifetime: strings/substrings, temporary collections,
  LINQ/enumerators, captured closures, boxing, cloning/copies, and retained large buffers or objects.
  Distinguish one-time initialization from per-operation costs.
- Check repeated parsing/model traversal, reflection, collection scans, locks/contention, recursion,
  and quadratic or worse growth. Estimate complexity where meaningful.
- Prefer existing span/memory and pooling patterns when they remove meaningful work safely. Check
  buffer ownership and return on failure. Caching is not automatically better: check cache bounds,
  retained memory, mutable values, concurrency, and invalidation.
- Support performance concerns with a concrete repeated path, complexity argument, or measurement.
  For performance-sensitive changes, check relevant benchmarks or allocation tests; do not invent
  measurements, demand noisy timing assertions, or suggest micro-optimizations without impact.
- For a PR presented as a performance improvement, require reproducible before/after benchmark
  evidence, not just a claim that the code looks faster. Reuse relevant benchmarks under
  `test/PerformanceTests/`, or add a focused benchmark when none covers the changed operation.
- Compare the base and proposed implementations using the same Release configuration, runtime,
  hardware, inputs, and benchmark settings. Record revisions, command/filter, environment, timings,
  variability, and allocated bytes per operation where relevant. Include representative input sizes
  and the affected sync/async paths; keep correctness and input validation equivalent.
- Benchmark the changed operation, not unrelated setup or I/O, unless those costs are the target.
  Separate cold-start from steady-state results. Explain throughput/allocation tradeoffs and any
  regressions. If results are unavailable or inconclusive, report missing evidence and leave the
  performance claim unverified; do not require benchmarks for unrelated formatting or routine fixes.

## Async, state, and failure behavior

- When both sync and async APIs exist, trace both for equivalent results, validation, exceptions,
  cancellation, and disposal. Check token propagation and avoid blocking with `.Result`, `.Wait()`,
  or synchronous I/O in async paths. Do not invent async/cancellation requirements for sync-only APIs.
- Analyze null, empty, malformed, partially valid, duplicate, unsupported, boundary, very large,
  and deeply nested inputs. Check exceptions from downstream streams, callbacks, and components;
  determine whether failure type, timing, or observable output changes.
- On success, failure, and cancellation, verify owned resources are released, cancellation
  registrations are disposed, pooled buffers are returned, and caller-owned resources follow the
  existing ownership contract.
- Check partial mutations/output, cleanup, and retry/re-execution using the same instance where
  supported. A successful request with a fresh instance does not prove failure recovery on reuse.
- Inspect shared/static state, lazy initialization, mutable caches, collection mutation, and
  cross-request leakage. Assess concurrency against the object's supported usage contract; do not
  demand thread safety from types that do not promise it.
- Test assumptions against contracts and reachable code: can null reach this branch, can validation
  be bypassed, can a loop repeat, and can a collection or recursion depth grow without a bound?

## Coding conventions to enforce

Apply these rules to new or changed code, not as a reason to rewrite unrelated files. Follow
applicable configuration first (`src/.editorconfig`, `src/Common.StyleCop`, and project settings);
where it leaves a choice, use these conventions and the surrounding file's established style.

### C# types, naming, and layout

- **Explicit types in `src/`**: do not introduce `var`, including in `foreach`, `using`, and `out`
  declarations. Use the actual type, even when the initializer makes it obvious. Avoid introducing
  anonymous types that force `var`; use an appropriate existing type or a named type when needed.
  This rule does not ban `var` in tests or require changing existing untouched declarations.
- **Formatting**: preserve the file's line endings and encoding. Use consistent four-space C#
  indentation, braces on their own lines, and braces around new control-flow bodies, following
  applicable project rules. Remove trailing whitespace and unused imports; do not reformat the
  entire file or reorder unrelated members.
- **Namespaces and imports**: match the project's namespace structure, import placement, and
  qualification style. Do not mix file-scoped and block-scoped namespaces in an existing file or
  introduce global imports as part of an unrelated fix.
- **Naming**: use descriptive names, PascalCase for types/methods/properties, and camelCase for
  parameters/locals. Preserve existing field naming and `this.` qualification conventions. Use
  `Async` for new task-returning asynchronous methods, consistent with existing API contracts.
- **Readable expressions**: avoid nested conditional expressions, side effects hidden in arguments,
  and unrelated operations combined into one statement. Use named constants for meaningful repeated
  limits or flags; do not add constants or helpers that merely hide an obvious literal or expression.
- **Scope and mutability**: use the narrowest necessary accessibility and variable scope. Prefer
  `readonly` fields for references that do not change; remember that `readonly` does not make the
  referenced object immutable. Do not add setters, virtual members, or public types without need.

### Async and framework APIs

- **`ConfigureAwait(false)`**: inspect each added or changed `await` of a `Task`/`ValueTask` in
  product (`src/`) library code, including failure/cleanup paths. Require
  `await operation.ConfigureAwait(false)` (CA2007 is a warning; product build must be warning-free).
  Do **not** require it in test code. This check is not waived because CA2007 is only a warning;
  avoid duplicate comments when an existing analyzer/CI comment already identifies the same line.
- **Async implementation**: return `Task`/`Task<T>` rather than `async void` except where an existing
  event contract requires it. Do not use fire-and-forget work or `Task.Run` to disguise synchronous
  library I/O. Observe failures and preserve cancellation. Do not await a `ValueTask` more than once
  or add an unnecessary `AsTask()` allocation.
- **Culture-aware string APIs**: pass an explicit `StringComparison`/`IFormatProvider`. Use
  ordinal comparisons for protocol identifiers, choosing case sensitivity according to the OData
  contract rather than changing semantics. Use invariant formatting/parsing for wire values, not the
  current UI culture. CA1305 is an **error**, CA1307 a warning in `src/`.
- **Framework support**: use APIs available on all target frameworks of the changed project.
  Do not assume the locally installed SDK defines the supported runtime. Avoid new dependencies,
  conditional compilation, or language-version changes unless the feature needs them.
- **8.x date/time compatibility**: preserve `Microsoft.OData.Edm.Date`/`TimeOfDay` mappings and the
  existing `EdmValueParser.TryParseDate`/`TryParseTimeOfDay` paths. Do not copy the 9.x migration to
  `System.DateOnly`/`System.TimeOnly` into this branch or replace its public date/time contracts
  merely because those framework types are available on .NET 8.

### Validation, errors, and data handling

- **Argument checks**: use existing argument-validation helpers and preserve contractual exception
  types and parameter names. Use `nameof` where appropriate. `Debug.Assert` documents internal
  invariants; it must not replace validation of public or untrusted input.
- **Exception handling**: do not swallow failures, return success-shaped defaults, or use exceptions
  for ordinary parsing control flow. Catch only failures the code can handle or translate correctly.
  Use `throw;` when rethrowing the current exception so its stack is preserved. Do not translate
  cancellation into success or an unrelated error.
- **Error resources**: use the project's existing `SRResources.resx` and exception helpers for new
  user-visible messages. Preserve contractual messages and resource placeholders; do not leak
  sensitive input or introduce ad hoc logging/output in reusable library code.
- **Nulls and casts**: follow the project's nullability settings and input contracts. Do not hide
  possible nulls with `!`, replace required validation with `?.`, or add unchecked casts just to
  silence the compiler. Guard type assumptions at the correct boundary.
- **Collections and equality**: choose comparers explicitly where protocol semantics require them.
  Preserve ordering and duplicate handling. Avoid repeated enumeration of deferred sequences and
  accidental eager materialization of streaming data; do not expose mutable internal collections.
- **Encoding and bounds**: use established URI/JSON escaping and parsing helpers; do not decode input
  twice or build protocol text by concatenating unescaped values. Check range calculations, offsets,
  and length arithmetic before slicing, copying, allocating, or indexing.
- **Resource ownership**: use `using`/`await using` or `finally` for owned resources as appropriate.
  Follow the API's ownership contract and disposal settings; preserve `EnableMessageStreamDisposal`
  and leave-open behavior. Dispose caller-provided streams only when that contract and the settings
  require it. Keep buffer spans within their valid lifetime and do not read buffers after returning
  them to a pool.

### Maintainability and change hygiene

- **Reuse and complexity**: look for existing helpers and matching sync/async implementations before
  adding logic. Avoid duplicated fixes, unnecessary abstractions, hidden side effects, and unrelated
  refactoring. Explain non-obvious invariants with a short comment, not a restatement of the code.
- **Doc comments**: public and internal members should have XML doc comments; ensure `<see cref=...>`
  references are unambiguous (CS0419) and accurate. Keep parameter/return/exception documentation
  consistent with the implementation and update examples when observable behavior changes.
- **Generated files**: change the owning template or generator when applicable; do not hand-edit
  generated output without updating its source. Preserve existing copyright/license headers.
- **New-file copyright**: every new C# file, including tests, must start with the following header,
  before any `using` directives or namespace declaration. Replace `CsdlConstants.cs` with the actual
  file name; update it when renaming a file. For other source-file formats, use the equivalent
  existing repository header with the appropriate comment syntax. For generated files, ensure the
  owning template or generator emits the header.

  ```csharp
  //---------------------------------------------------------------------
  // <copyright file="CsdlConstants.cs" company="Microsoft">
  //      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
  // </copyright>
  //---------------------------------------------------------------------
  ```

- **Diagnostics**: fix newly introduced build/analyzer warnings. Do not disable analyzers, add broad
  suppressions, weaken tests, or change global build settings merely to make a local change pass.
  Any necessary suppression must be narrow and explain why the diagnostic does not apply.
- **Performance claims**: follow the benchmark-evidence requirements above. A span, cache, pool,
  `ValueTask`, or shorter implementation is not by itself proof of a performance improvement.

## Tests

Every behavioral change must be covered by existing or added tests. Assess coverage even when the
PR changes no test files. Follow `.github/CONTRIBUTING.md` test conventions:

- **Project/path/namespace correspondence**: test for `X/Y/Z/A.cs` goes in `X.Tests/Y/Z/ATests.cs`
  with namespace `X.Tests.Y.Z`. Product project `X` maps to test project `X.Tests`.
- Use **xUnit** for new tests (`Assert.*`, `[Fact]`/`[Theory]`). Do not add new MSTest cases.
- Utility/helper files in test projects must **not** end in `Tests`.

### Test levels and meaningful assertions

- Use existing or added tests at the levels needed to prove each changed behavior: component unit
  tests, public-library integration (for example `ODataUriParser.ParseUri`, a reader/writer, or the
  client pipeline), or full-request tests. Require additional levels when they protect a distinct
  failure or regression risk; do not request duplicate coverage just to satisfy a test-level list.
- A public-parser or URI-round-trip test is library integration coverage, not an HTTP E2E test.
  For affected service/request behavior, look for a real full-request test through the relevant
  routing, binding, validation, execution, serialization, and response. Use an existing suitable
  host; identify downstream host limitations rather than claiming the library fix resolves them.
- Do not count a custom endpoint that only calls a parser as proof of full-stack routing or query
  execution. Check actual status, payload, types, projected/expanded values, or errors as relevant,
  not merely successful completion or status alone.
- For each regression test, ask whether it would fail with the original bug or a wrong fix.
  Do not reimplement the fix in test setup. In tests claiming public-path or HTTP coverage, avoid
  mocks, pre-populated internal state, or unrelated query options that bypass or accidentally enable
  the parsing, binding, or validation being tested. Internal-state setup is valid in focused unit
  tests when it does not bypass the behavior under test. Include the minimal original input/request.

### Applicable coverage checklist

Map each changed behavior to existing or added tests. For each relevant scenario, determine whether
it is covered, missing, or not applicable, with a reason; report concrete gaps, not a blanket demand
for every combination.

- Primary success path and original regression.
- Sync and async success/failure, cancellation, and disposal when both paths exist. Shared test
  infrastructure that demonstrably exercises both is sufficient; do not request duplicate tests.
- Null/empty, malformed/partially valid, duplicate, and unsupported input or combinations.
- Boundary values (below/at/above relevant limits), very large input, nesting, deep nesting, and
  stable rejection at configured depth/size limits.
- Base/derived and complex/open types, collections, navigation, and combined/nested query options
  where the changed behavior applies.
- Exception type and contractual details, downstream failures, partial state/output, cleanup, and
  supported retry/re-execution on the same instance; follow invalid requests with valid ones where
  cross-request state matters.
- Compatibility with previously valid inputs, unchanged defaults, wire output, and alternate public
  entry points. Include relevant denial-of-service and performance/allocation regression coverage.

## Library version bumps and API baselines

- For a PR that bumps this repository's own library version, inspect every released project's
  `PublicAPI/` baselines for all target frameworks, not only API files changed in the PR.
  `PublicAPI.Unshipped.txt` must be empty of pending API entries after every version bump,
  including preview/RC bumps and the final release.
- If an Unshipped file contains pending entries, move them into the matching
  `PublicAPI.Shipped.txt` as the shipped baseline for the new release version. Preserve the existing
  analyzer-compatible format, required directives, and previously shipped APIs. Do not delete
  pending entries merely to empty the file or move entries between projects/frameworks.
- **Same-major releases**: when shipping pending APIs, the target minor version must be higher
  than the last stable release on that release line, with build/patch `0`; for example,
  `8.5.3` becomes `8.6.0`. A patch-only release must not ship new APIs.
- **Major releases**: an explicitly approved major-version increase satisfies the new-API version
  requirement; the minor version may reset to `0` (for example, `8.5.3` becomes `9.0.0`).
  Do not demand an additional minor increase or suggest a major release without approval.
- **Preview/RC releases**: for a release introducing APIs, compare the selected numeric version
  with the previous stable release, not merely the previous commit or preview. Once a valid
  minor/major target is selected,
  `8.6.0-preview.1` can become `8.6.0-preview.2`, `8.6.0-rc.1`, then `8.6.0` without another
  minor increase. Move any newly pending API entries to Shipped on each bump; keep build/patch `0`.
  If the release baseline or target cannot be established, ask for clarification rather than guess.
- In `tools/CustomMSBuild/Versioning.props`, check `VersionMajor`, `VersionMinor`,
  `VersionBuildNumber`, and `VersionRelease` against the approved target. The build/patch reset
  concerns `VersionBuildNumber`, not the date-based `VersionRevision` or preview sequence.
  Check that the resulting package version and shipped API baseline describe the same release.
- If there are no pending APIs, this rule does not require a minor bump. Dependency-only updates
  do not trigger this repository's API-shipping step. Moving entries to Shipped does not authorize
  breaking changes; follow the compatibility requirements and approved release plan.

## Pull request expectations

- The PR should reference the issue it fixes (`Fixes #xxx`) and check the boxes in
  `.github/PULL_REQUEST_TEMPLATE.md` (tests added; build+test passed).
- Keep changes focused on the linked issue; flag unrelated or scope-creeping edits.

## Review style

- Only raise **high-confidence** issues (bugs, correctness, security, compatibility, missing tests,
  public-API entries, or violations of the explicit coding conventions above). Enforce those
  conventions on changed code, including explicit types and C# formatting, but do not add subjective
  style preferences or duplicate an existing analyzer/CI comment for the same issue.
- Ground findings in reachable code, contracts, or tests. Distinguish verified facts from inferred
  risks and unknowns; do not present a possible issue as a confirmed defect or manufacture findings.
  Scope actionable findings to issues introduced or worsened by the PR, not unrelated baseline bugs.
- Be concise and use simple wording: point to the relevant changed line, explain the affected
  scenario and impact, and suggest a concrete fix or test. Identify severity and distinguish a
  demonstrated defect from missing coverage; avoid speculative or repetitive checklist comments.
- Never claim tests, builds, reverse-fix checks, or benchmarks ran unless execution evidence is
  available. Separate code inspection from observed results, new failures from baseline failures,
  and verified library behavior from unverified downstream behavior.
