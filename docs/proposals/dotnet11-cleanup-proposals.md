# OData.NET cleanup and .NET 11 proposal catalog

> **DO NOT MERGE. Draft discussion document only.**
> This PR is a review surface, not an implementation or release vehicle. Do not enable auto-merge, mark it ready to merge, or implement proposals from this branch. Record decisions and close the discussion PR when its purpose is complete.

**Date:** 2026-12-29. **Repository/base:** `OData/odata.net`, `dev-9.x`.
**Inspected revision:** `1a0e94564d8972fbaf10b25759df85d844b0e7ea`.
**Current product target:** `net10.0`.

This catalog expands the initial batch/JSON proposals into 30 source-grounded cleanup, runtime-adoption, compatibility, developer-tooling, and investigation candidates across Core, EDM, Client, Spatial, and CI. It prioritizes useful questions, not a quota of code changes. Some entries are deliberately low priority or gated investigations.

No product changes, dependency upgrades, SDK installations, builds, tests, or benchmarks accompany this document. Examples are proposed repository-local replacements or standalone demonstrations, not applied patches; they have not been compiled or run for this PR. No speedup, defect, leak, or new framework support is claimed without the corresponding evidence.

## 1. Review rules and classification

| Class | Meaning |
| --- | --- |
| Cleanup | Possible on the existing .NET 10 target; not a new .NET 11 feature. |
| Adoption | Uses a documented .NET 11 capability, subject to a target-framework and compatibility decision. |
| Compatibility | Characterizes behavior under the new SDK/runtime; does not by itself establish a product bug. |
| Investigation | Needs measurement, contract analysis, or reproduction before implementation is justified. |

Priorities: **P0** migration prerequisite, **P1** first prototype, **P2** follow-up, **P3** optional/low priority. Effort: **S** narrow, **M** several related paths, **L** API/lifetime/platform work.

Preserve supported assets, public defaults, wire formats, ordering, numeric typing, errors, extension points, and caller-owned resources. Application caching/validation policy stays application-owned. A source generator, cache, span, pool, or `ValueTask` is not automatically an improvement.

Every source link is pinned to the inspected revision. Risks below are hypotheses unless explicitly described as source observations. No vulnerability assessment is being claimed.

## 2. JSON, binary bodies, and streaming

### OD01. Reconstruct batch JSON directly with the existing UTF-8 writer

- **Class / priority / effort:** Cleanup + investigation / P1 / M.
- **Evidence:** The [sync and async batch reconstruction methods](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L339-L349) use `JsonWriter` over `StreamWriter`; the existing [UTF-8 writer](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L110-L155) already implements `IJsonWriter`.
- **Proposal / expected benefit:** Reuse the UTF-8 implementation for batch operation JSON, avoiding the character-writer stage. Example A gives concrete methods.
- **Compatibility risk:** Escaping, numeric lexical forms, IEEE754 mode, small-payload buffer costs, and premature stream/listener disposal can differ.
- **Acceptance:** Preserve sync/async output contracts and body position; cover delayed headers, nested structures and numeric boundaries; compare allocations and throughput for small and large batches before accepting the change.

### OD02. Retain decoded binary storage instead of copying it again

- **Class / priority / effort:** Cleanup, optional adoption + investigation / P2 / M-L.
- **Evidence:** [Binary decoding and `WriteBytes`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L357-L369) materialize an array and copy it into a `MemoryStream`.
- **Proposal / expected benefit:** Evaluate composed body storage that retains that array or memory block. .NET 11 adds `ReadOnlyMemoryStream`; an array-backed `MemoryStream` wrapper already works on .NET 10.
- **Compatibility risk:** The current type inherits `MemoryStream` and is populated incrementally. Read/write/seek behavior, delayed content-type handling, owner lifetime and listener notifications constrain replacement.
- **Acceptance:** Demonstrate removal of a second payload-sized allocation and preserve the required stream contract. Compare the existing array-wrapper API before introducing a .NET 11-specific asset. Example B is a standalone storage demonstration.

### OD03. Reduce base64url normalization allocations

- **Class / priority / effort:** Cleanup + investigation / P2 / M.
- **Evidence:** [`ConvertFromBase64String`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/JsonSharedUtils.cs#L74-L107) copies URL-alphabet input to a `char[]`, rewrites characters, then decodes it.
- **Proposal / expected benefit:** Compare a compatible span-based decoder or bounded normalization buffer with the current path. Avoid an intermediate array for large binary bodies where measurements justify it.
- **Compatibility risk:** Existing code accepts Base64 and Base64Url forms; padding, whitespace, invalid-input rejection and `FormatException` behavior are part of the comparison. Do not substitute a stricter decoder blindly.
- **Acceptance:** Run equivalence cases for both alphabets, padding, empty/invalid inputs and chunk boundaries; measure the entire decode/body-storage path rather than just the decoder.

### OD04. Propagate cancellation inside binary writer stream adapters

- **Class / priority / effort:** Cleanup + contract investigation / P1 / M-L.
- **Evidence:** The adapter's [`FlushAsync`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L145-L152) and [`WriteAsync`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L265-L278) accept tokens but call tokenless writer operations.
- **Proposal / expected benefit:** Establish token propagation through chunk processing and destination I/O so cancelled consumers can stop unnecessary work.
- **Compatibility risk:** Deeper `IJsonWriter` operations may need API evolution. Cancellation can leave partial JSON; it must not become success or a second error payload.
- **Acceptance:** Test pre-cancellation, cancellation during a blocked write, flush, cleanup, partial output and leave-open behavior. Do not present an initial token check as full in-flight cancellation.

### OD05. Reconcile pooled-buffer growth rules with the current runtime

- **Class / priority / effort:** Cleanup + investigation / P2 / S-M.
- **Evidence:** [`PooledByteBufferWriter`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/PooledByteBufferWriter.cs#L14-L42) is adapted from runtime code, copies an array-size constant, and owns its [growth/return logic](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/PooledByteBufferWriter.cs#L145-L221).
- **Proposal / expected benefit:** Compare current runtime guidance and `Array.MaxLength`, eliminate obsolete assumptions where equivalent, and measure retained/rented capacities under mixed payload sizes.
- **Compatibility risk:** A constant-to-property change can affect constant consumers; changing growth/clearing behavior changes allocation patterns and ownership assumptions. Existing clearing must not simply disappear.
- **Acceptance:** Cover zero hints, growth, maximum/overflow paths and buffer return on failure. Preserve bounds and data-clearing contracts; require evidence for any threshold change.

### OD06. Simplify raw-writer state only after designing compatibility

- **Class / priority / effort:** Deferred cleanup + investigation / P3 / L.
- **Evidence:** [Manual raw writing](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L719-L751) explains old framework limitations. Existing tests require [arbitrary text/null passthrough](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Core.Tests/Json/ODataUtf8JsonWriterTests.cs#L284-L295) and [empty input](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Core.Tests/Json/ODataUtf8JsonWriterTests.cs#L1235-L1263).
- **Proposal / expected benefit:** Design a narrower raw-writing state machine or compatible BCL-backed path to reduce maintenance complexity, not a blanket replacement.
- **Compatibility risk:** BCL `WriteRawValue` rejects empty input even when validation is skipped. Manual binary writes also share separator state; BCL validation defaults differ.
- **Acceptance:** First document null, empty, arbitrary-text and mixed manual/raw/normal behavior. Keep the existing implementation unless a compatible design and complete transition cases are demonstrated.

## 3. Parsing and .NET 11 numeric/URI compatibility

### OD07. Pin intended numeric promotion across .NET 11 conversion changes

- **Class / priority / effort:** Compatibility / P0 / M.
- **Evidence:** [`ODataUriConversionUtils`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Uri/ODataUriConversionUtils.cs#L445-L473) combines invariant round-trip formatting with direct `Convert.ToDecimal` branches/fallbacks.
- **Proposal / expected benefit:** Characterize Single/Double-to-Decimal promotion, including exponent and fallback cases, against the new runtime's correctly rounded conversions.
- **Compatibility risk:** Replacing the existing parse/format path with a direct cast can change OData results. Rebuilding with SDK 11 can also change constant-folded values without retargeting.
- **Acceptance:** Compare controlled SDK/runtime combinations; assert intended values, overflow and culture behavior. Keep real floating-point inputs where conversion is the behavior under test. Do not merely bless changed expectations.

### OD08. Make decimal theory data genuinely decimal

- **Class / priority / effort:** Compatibility + test cleanup / P0 / S.
- **Evidence:** The conversion paths in [OD07](#od07-pin-intended-numeric-promotion-across-net-11-conversion-changes) need decimal assertions; the framework's [breaking-change guidance](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions) explicitly covers xUnit attribute conversion.
- **Proposal / expected benefit:** Use typed `TheoryData`/`MemberData` or invariant-parsed strings for exact decimal test data, avoiding accidental `double` attribute conversion.
- **Compatibility risk:** A mechanical replacement must not turn a deliberate Double-conversion regression test into a decimal-only test.
- **Acceptance:** Inspect affected test signatures/data before changing them; keep input and expected types explicit, preserve culture coverage, and ensure expected values are independent of the conversion under test. Example D illustrates the distinction.

### OD09. Characterize DateOnly/TimeOnly parsing and culture boundaries

- **Class / priority / effort:** Compatibility + investigation / P0 / M.
- **Evidence:** [`EdmValueParser`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Edm/Csdl/EdmValueParser.cs#L326-L352) delegates date parsing and uses `TimeOnly.TryParse` with the current culture.
- **Proposal / expected benefit:** Establish canonical wire-value behavior across cultures/runtimes; evaluate invariant parsing where protocol semantics require it.
- **Compatibility risk:** Narrower parsing can reject previously accepted forms. .NET 11's argument-exception change concerns invalid formats/styles; the observed overload alone is not evidence that change breaks this code.
- **Acceptance:** Cover canonical and previously accepted inputs, malformed values, boundaries, cultures and exception contracts before changing parsing policy.

### OD10. Verify relative URI normalization and round-trips

- **Class / priority / effort:** Compatibility / P0 / M.
- **Evidence:** [`ODataUriParser`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/UriParser/ODataUriParser.cs#L364-L376) constructs and resolves relative/absolute URIs.
- **Proposal / expected benefit:** Extend migration cases around escaping, `$id`, keys, continuation links and URI construction under .NET 11's consistent relative normalization.
- **Compatibility risk:** Original text, normalized text and semantic equivalence are different contracts. Do not decode twice or disable runtime validation as a shortcut.
- **Acceptance:** Compare relevant constructor/TryCreate paths, relative roots and escaped data using public parser/round-trip APIs; verify emitted URIs, not only successful parsing.

### OD11. Make LINQ method discovery independent of overload enumeration

- **Class / priority / effort:** Compatibility + cleanup / P0-P1 / M.
- **Evidence:** The client already uses [canonical full signatures](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ReflectionUtil.cs#L341-L349), including older Join forms, while [`Contains` discovery](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ExpressionNormalizer.cs#L52-L56) selects by name/count.
- **Proposal / expected benefit:** Keep canonical matching and strengthen isolated weak selectors with compiler-bound expressions or complete signatures. Exercise new runtime overload sets.
- **Compatibility risk:** Method recognition does not mean an operator can be translated to OData. Do not introduce tuple Join/FullJoin query semantics or claim a demonstrated Join ambiguity.
- **Acceptance:** Existing supported operators translate identically and unsupported operators fail explicitly. Verify generic arity/parameter shapes and avoid order-dependent selection. Example C demonstrates a selector.

### OD12. Measure temporary numeric formatting in lexer type inference

- **Class / priority / effort:** Cleanup + investigation / P2 / M.
- **Evidence:** [`MakeBestGuessOnNoSuffixStr`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/UriParser/ExpressionLexer.cs#L1173-L1213) tries several numeric types and formats `R`/`N29` temporary strings.
- **Proposal / expected benefit:** Profile whether bounded span formatting can remove meaningful temporary allocations without changing the existing inference algorithm.
- **Compatibility risk:** Extreme exponents and `N29` expansion require proven buffer bounds; numeric suffixes, precision selection, grouping and overflow behavior must remain identical.
- **Acceptance:** Benchmark representative filter literals and edge magnitudes, retain exact type/value/error behavior, and avoid changing promotion rules in a performance PR.

## 4. Client execution, paging, and generated code

### OD13. Reduce dynamic invocation in local expression evaluation

- **Class / priority / effort:** Cleanup + investigation / P2 / M.
- **Evidence:** [`Evaluator.Evaluate`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/Evaluator.cs#L105-L130) compiles a lambda and uses `DynamicInvoke`.
- **Proposal / expected benefit:** Evaluate a typed delegate path or a limited direct evaluator for common safe expression shapes, reducing cold compilation/invocation overhead.
- **Compatibility risk:** Closure state, side effects, exception wrapping and array/runtime types matter. Caching captured query values would be incorrect.
- **Acceptance:** Preserve evaluation count, values and contractual errors; benchmark real translation workloads and leave unsupported shapes on an explicitly supported path.

### OD14. Prototype generated accessors for known client models

- **Class / priority / effort:** Cleanup + platform investigation / P2 / L.
- **Evidence:** [`ClientPropertyAnnotation`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/Metadata/ClientPropertyAnnotation.cs#L105-L140) builds compiled property getter/setter delegates.
- **Proposal / expected benefit:** Compare generated accessors for known proxy types with the existing reflection/dynamic-code path, preserving a deliberate dynamic-model option.
- **Compatibility risk:** Accessor visibility, aliases, collections, inheritance, nullable values and materializer behavior differ. Existing annotations already retain delegates; another cache is not automatically useful.
- **Acceptance:** Match materialization/update behavior and measure startup; validate trimming/AOT separately. Do not claim universal AOT support by replacing `Compile` with interpretation.

### OD15. Promote and characterize the existing lazy async paging path

- **Class / priority / effort:** Documentation + compatibility / P1 / S-M.
- **Evidence:** [`EnumerateAllPagesAsync`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L274-L298) already exists; its [iterator](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L479-L510) accepts enumerator cancellation.
- **Proposal / expected benefit:** Prefer this existing API in large-result examples, and characterize early-break/cancellation/request counts across supported hosts.
- **Compatibility risk:** `GetAllPagesAsync` intentionally materializes all results; do not silently make it lazy or change request timing.
- **Acceptance:** Verify on-demand page requests, ordering, disposal and no extra page fetch after early termination, using existing coverage where it already proves those behaviors.

### OD16. Retire the isolated legacy blocking paging helper if confirmed unused

- **Class / priority / effort:** Cleanup investigation / P2 / S-M.
- **Evidence:** Private [`ContinuePage`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L545-L580) uses `ContinueWith`, `Wait` and `Result`; the inspected file references it only from itself.
- **Proposal / expected benefit:** Confirm absence of actual callers/test reflection/conditional consumers, then remove dead legacy machinery instead of maintaining two conceptual paging implementations.
- **Compatibility risk:** A source search alone is not a complete reachability proof. Do not describe the modern iterator as blocking based on this helper.
- **Acceptance:** Establish reachability first, retain relevant regression coverage, and show no public API or generated-code dependency changes.

### OD17. Make APM-to-Task cancellation registration lifetimes explicit

- **Class / priority / effort:** Contract investigation + cleanup / P1 / M.
- **Evidence:** [`DataServiceContext.FromAsync`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceContext.cs#L3038-L3058) scopes registration inside a begin callback; related overloads repeat this pattern.
- **Proposal / expected benefit:** Characterize cancellation after the begin callback returns and ownership through completion; unify patterns only if distinct overload contracts permit it.
- **Compatibility risk:** Registration must neither be disposed too early for cancellation nor retained longer than the request. Completion/cancellation races and exception timing are observable.
- **Acceptance:** Use a controlled asynchronous request to cover cancel-before/during/after completion and long-lived token sources. This document does not claim a reproduced defect or leak.

### OD18. Make generated namespace assembly linear and reproducible

- **Class / priority / effort:** Cleanup / P3 / S.
- **Evidence:** [`CustomizeNamespace`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/CodeGen/ODataT4CodeGenerator.tt#L59-L79) repeatedly concatenates segments.
- **Proposal / expected benefit:** Use a builder/join strategy if justified while adding generated-output equivalence cases for representative namespaces.
- **Compatibility risk:** Empty segments, casing, Unicode identifiers and naming aliases must not change. Update the owning template, not only generated artifacts.
- **Acceptance:** Compare generated source text/compilation for existing supported languages and naming configurations. Treat this as maintainability work, not a meaningful throughput claim for ordinary short namespaces.

## 5. EDM and Spatial maintenance

### OD19. Clarify `EdmModel.AddElement` null/error ordering and redundant set probing

- **Class / priority / effort:** Contract review + cleanup / P2 / S.
- **Evidence:** [`AddElement`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Edm/Schema/EdmModel.cs#L80-L103) accesses `element.Namespace` before its explicit null guard, and performs `Contains` before `HashSet.Add`.
- **Proposal / expected benefit:** Characterize the intended null contract before moving the guard; consider one set insertion instead of redundant probing for immutable namespace values.
- **Compatibility risk:** Moving a guard changes the current exception type/timing for null. A custom schema element can have unusual getters; do not imply every cleanup is behavior-free.
- **Acceptance:** Decide and test the public exception contract and preserve model registration/enumeration behavior. Do not market the set cleanup as a material speedup.

### OD20. Consolidate CSDL sync/async preparation without losing parity

- **Class / priority / effort:** Cleanup / P2 / M.
- **Evidence:** [`CsdlWriter` JSON overloads](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Edm/Csdl/CsdlWriter.cs#L75-L119) repeat model/writer/settings checks and version preparation; both execution modes already exist.
- **Proposal / expected benefit:** Share only genuinely equivalent preparation/validation, keeping emission and resource ownership explicit.
- **Compatibility risk:** Argument names, validation order, deferred errors, caller-owned writer settings and XML/JSON distinctions must remain contractual.
- **Acceptance:** Compare valid and invalid models, XML/JSON output, sync/async errors and flush/disposal behavior; do not add another abstraction unless it reduces meaningful duplication.

### OD21. Benchmark allocation-free coordinate formatting

- **Class / priority / effort:** Cleanup + investigation / P2 / M.
- **Evidence:** [`WriteRoundtrippable`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.Spatial/ExtensionMethods.cs#L17-L26) allocates an invariant `R` string for each value; the [WKT point writer](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.Spatial/WellKnown/WellKnownTextSqlWriter.cs#L388-L403) invokes it per coordinate.
- **Proposal / expected benefit:** Compare bounded `TryFormat` plus span-capable `TextWriter.Write` against the string path for large shapes.
- **Compatibility risk:** Exact round-trip text, negative zero, special values and custom `TextWriter` fallback behavior matter. Do not change geometric calculations or coordinate policy.
- **Acceptance:** Verify identical supported WKT output and values across cultures/runtimes; measure end-to-end formatting allocations with actual writer implementations.

## 6. Build, package, SDK and observability proposals

### OD22. Align dependency versions deliberately with the supported framework matrix

- **Class / priority / effort:** Cleanup + compatibility / P2 / M.
- **Evidence:** [Core package references](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Microsoft.OData.Core.csproj#L48-L51) currently include DI 8.0.0 and ObjectPool 6.0.3 while targeting .NET 10.
- **Proposal / expected benefit:** Evaluate required package APIs and dependency closure; align or remove references only where supported and beneficial.
- **Compatibility risk:** An older package version is not evidence of a vulnerability or defect. An upgrade can raise transitive requirements or alter service behavior.
- **Acceptance:** Compare package graphs, DI overrides and pooling behavior for existing consumers; do not combine this discussion with an unapproved target-framework or major-version change.

### OD23. Plan public API baselines before adding a new target asset

- **Class / priority / effort:** Compatibility + release tooling / P0 / M.
- **Evidence:** [Core selects API files by TFM](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Microsoft.OData.Core.csproj#L58-L61); shipped/unshipped baselines exist for all four product libraries.
- **Proposal / expected benefit:** Establish package/API comparison gates for a possible .NET 11 asset, preserving supported .NET 10 assets unless a separate policy change is approved.
- **Compatibility risk:** New APIs require the repository's API-shipping/versioning process; this document authorizes neither a release nor a baseline move.
- **Acceptance:** Verify the public surface per asset, consumer compatibility, reference assemblies and package contents before approving retargeting.

### OD24. Tighten analyzer policy incrementally rather than suppressing more warnings

- **Class / priority / effort:** Cleanup / P2 / M.
- **Evidence:** [Core warning configuration](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Microsoft.OData.Core.csproj#L16-L19) explicitly promotes selected diagnostics rather than every warning.
- **Proposal / expected benefit:** Inventory the SDK 11 diagnostic delta and gate agreed categories, fixing new issues in narrow changes rather than globally disabling analyzers.
- **Compatibility risk:** A blanket warnings-as-errors flip can block supported configurations without improving product behavior.
- **Acceptance:** Separate baseline warnings from introduced diagnostics and prove supported build configurations remain usable. Do not reformat the whole repository.

### OD25. Add a controlled SDK/runtime compatibility leg with real test counts

- **Class / priority / effort:** Compatibility + CI / P0 / M.
- **Evidence:** [`buildandtest.yml`](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/buildandtest.yml#L8-L43) installs SDKs and invokes a pipeline solution; .NET 10 retains a stale preview display label.
- **Proposal / expected benefit:** Keep current coverage and add deliberate .NET 11 SDK/runtime combinations. Clean stale labels/preview selection independently.
- **Compatibility risk:** SDK selection, target framework, installed runtime and actual test execution are different. Do not infer success from a command that discovered zero tests.
- **Acceptance:** Record SDK/runtime/TFM, pass/fail/skip and discovery counts per test leg; preserve useful TRX artifacts. Do not switch all projects to Microsoft.Testing.Platform without runner/coverage compatibility evaluation.

### OD26. Separate portable product validation from legacy Windows setup

- **Class / priority / effort:** Cleanup + CI / P2 / M.
- **Evidence:** [`buildandtest.yml`:18-25](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/buildandtest.yml#L18-L25) loads `System.EnterpriseServices` and installs into the GAC.
- **Proposal / expected benefit:** Isolate legacy Windows-only prerequisites from portable modern-product jobs so migration diagnostics and execution requirements are clearer.
- **Compatibility risk:** Do not delete a legacy test's prerequisites or reduce coverage under the guise of portability. Machine-wide setup must remain confined to appropriate owned CI agents.
- **Acceptance:** Map each setup step to its consuming tests, then prove the intended legacy and modern suites still execute. Do not run that setup on the shared development machine.

### OD27. Reuse existing benchmarks for reproducible runtime comparisons

- **Class / priority / effort:** Measurement + cleanup / P1 / M.
- **Evidence:** Existing [UTF-8 writer microbenchmarks](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/PerformanceTests/ComponentTests/Microbenchmarks/Utf8JsonWriterMicrobenchmarks.cs#L17-L89) and [CSDL benchmarks](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/PerformanceTests/ComponentTests/Microbenchmarks/CsdlMicrobenchmarks.cs#L20-L54) already exist.
- **Proposal / expected benefit:** Add only missing batch/binary/paging shapes and compare controlled .NET 10/11 jobs on identical hardware and inputs.
- **Compatibility risk:** Warm pooling, buffered output and setup costs can distort results. Existing CSDL benchmarks ignore the returned parse/write status, so validate fixture success rather than measuring an error path.
- **Acceptance:** Publish revisions, commands, environment, variance, allocations and representative input sizes; separate cold-start, steady state and transport I/O.

### OD28. Add opt-in OData-level tracing without payload logging

- **Class / priority / effort:** Observability + integration / P2 / M.
- **Evidence:** Public [reader](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/ODataMessageReader.cs#L483-L524) and [writer entry points](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/ODataMessageWriter.cs#L321-L363) provide concrete boundaries for phase diagnostics.
- **Proposal / expected benefit:** Prototype opt-in activities/metrics for parse/read/write/batch phases that can nest under the host's .NET 11 native ASP.NET tracing.
- **Compatibility risk:** Core is host-independent; do not add a mandatory ASP.NET dependency. Raw queries, URI literals, bodies and high-cardinality identities must not become telemetry labels.
- **Acceptance:** Verify disabled-listener overhead, activity parentage, cancellation/error outcomes and bounded tags; do not emit one event per entity by default.

### OD29. Evaluate Runtime Async only within an explicitly supported host matrix

- **Class / priority / effort:** .NET 11 adoption investigation / P2 / L.
- **Evidence:** The client has [Wasm-related async coverage](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Client.Tests/Serialization/AsyncWasmCompatibilityTests.cs#L94-L112); [property accessors](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/Metadata/ClientPropertyAnnotation.cs#L105-L140) and paging are platform-sensitive consumers.
- **Proposal / expected benefit:** Take runtime/BCL improvements first; benchmark explicit Runtime Async compilation only in a compatible, deliberately limited build/support configuration.
- **Compatibility risk:** ASP.NET documentation notes WebAssembly incompatibility for this compilation mode. Unit tests named for Wasm are not proof of actual browser compatibility.
- **Acceptance:** Validate real supported hosts, cancellation, `ExecutionContext`/activity flow and exceptions. No blanket compiler-flag change across NuGet libraries.

### OD30. Evaluate precise Unicode diagnostics without changing fallback defaults

- **Class / priority / effort:** .NET 11 adoption investigation / P3 / M.
- **Evidence:** [Raw-value transcoding](https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L737-L749) works directly with UTF-16 text/UTF-8 bytes; .NET 11 adds `Utf16.IsValid` and invalid-subsequence location APIs.
- **Proposal / expected benefit:** Explore more precise optional encoding diagnostics where a caller already requests validation, rather than a second unconditional scan of every value.
- **Compatibility risk:** Existing replacement/exception fallback behavior must not silently become stricter; offsets and partial buffers have distinct semantics.
- **Acceptance:** Characterize existing malformed-input behavior, preserve default results, and measure any enabled validation overhead before deciding on API exposure.

## 7. Concrete examples for review

### Example A: proposed batch reconstruction methods for OD01

These are complete proposed methods inside the existing batch body stream class, using its current imports/helpers. They are not standalone classes and have not been applied.

```csharp
private void WriteJsonContent(IJsonReader reader)
{
    using (ODataUtf8JsonWriter jsonWriter = new ODataUtf8JsonWriter(this, reader.IsIeee754Compatible, Encoding.UTF8, leaveStreamOpen: true))
    {
        WriteCurrentJsonObject(reader, jsonWriter);
    }

    this.Position = 0;
}

private async Task WriteJsonContentAsync(IJsonReader reader)
{
    ODataUtf8JsonWriter jsonWriter = new ODataUtf8JsonWriter(this, reader.IsIeee754Compatible, Encoding.UTF8, leaveStreamOpen: true);

    await using (jsonWriter.ConfigureAwait(false))
    {
        await WriteCurrentJsonObjectAsync(reader, jsonWriter).ConfigureAwait(false);
    }

    this.Position = 0;
}
```

The existing token-copy helpers flush the writer. Finish disposal before rewinding and leave the body stream open. Numeric output to preserve includes `9007199254740993L` as a JSON number when IEEE754 mode is false and as a quoted string when true.

### Example B: existing-array storage versus copying for OD02

This complete console program requires .NET 11 because it demonstrates the new adapter:

```csharp
using System;
using System.IO;

byte[] decodedBody = { 10, 20, 30 };

using MemoryStream copiedBody = new MemoryStream();
copiedBody.Write(decodedBody);
copiedBody.Position = 0;

using ReadOnlyMemoryStream wrappedBody = new ReadOnlyMemoryStream(decodedBody);

Console.WriteLine($"{copiedBody.Length}:{copiedBody.ReadByte()}");
Console.WriteLine($"{wrappedBody.Length}:{wrappedBody.ReadByte()}");
```

Expected output:

```text
3:10
3:10
```

For the same array input, `new MemoryStream(decodedBody, writable: false)` already avoids the copy on .NET 10. The new adapter is not by itself a reason to retarget. Neither adapter transfers memory ownership; pooled memory cannot be returned while a stream still reads it.

### Example C: compiler-bound LINQ method selection for OD11

This complete helper illustrates resolving the two-argument generic `Enumerable.Contains` without depending on reflection enumeration order. Integration must preserve the normalizer's expected generic method definition.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

internal static class LinqMethodDefinitions
{
    internal static readonly MethodInfo Contains = ResolveContains();

    private static MethodInfo ResolveContains()
    {
        Expression<Func<IEnumerable<int>, int, bool>> call = (values, value) => Enumerable.Contains(values, value);
        MethodCallExpression methodCall = (MethodCallExpression)call.Body;
        return methodCall.Method.GetGenericMethodDefinition();
    }
}
```

Expected result: `Contains` refers to `Contains<TSource>(IEnumerable<TSource>, TSource)`, not the comparer overload. This does not add support for any new query operator or establish trimming safety for all generic instantiations.

### Example D: exact decimal theory data for OD08

This complete xUnit class demonstrates decimal data construction, not a proposed production test of decimal arithmetic:

```csharp
using Xunit;

public sealed class DecimalDataExample
{
    public static TheoryData<decimal, decimal> ExactValues => new()
    {
        { 0.1m, 0.2m },
        { 1234.56m, 2469.12m }
    };

    [Theory]
    [MemberData(nameof(ExactValues))]
    public void UsesExactDecimalData(decimal input, decimal expected)
    {
        Assert.Equal(expected, input * 2m);
    }
}
```

Expected: both cases pass with the intended decimal values. Do not feed `[InlineData(0.1)]` into a decimal parameter and rely on framework conversion. Conversely, an OData test intended to exercise conversion from `double` must keep its genuine `double` input and assert the independent intended decimal result.

## 8. Review decisions, measurements and sequencing

Suggested first decisions are OD07-OD11/OD23/OD25 for migration compatibility, OD01/OD04/OD17 for focused behavior prototypes, and OD27 to make performance decisions reproducible. Everything else can be accepted, rejected, combined or deferred individually.

For each accepted implementation candidate record: owner, exact supported behavior, affected entry points, public API impact, required test/benchmark evidence, release constraints, and rollback criteria. Implementation requires a new scoped branch/PR; do not turn this discussion branch into a product change.

Performance comparisons must identify source revisions, SDK/runtime/TFM, OS/architecture, Release configuration, hardware, inputs, benchmark filters, variability, allocated bytes and cold/warm conditions. Preserve validation and ownership in both versions. Existing correctness suites remain necessary even when a benchmark improves.

Do not treat JSON Lines as an OData feed replacement, map new language unions automatically into EDM types, drop older assets, change application validation/cache policy, raise supported limits, or promise universal NativeAOT support as migration shortcuts.

## 9. Official platform references

- [.NET 11 libraries: memory streams, JSON and Unicode APIs](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries).
- [`ReadOnlyMemoryStream(ReadOnlyMemory<byte>)`](https://learn.microsoft.com/en-us/dotnet/api/system.io.readonlymemorystream.-ctor?view=net-11.0).
- [Decimal conversion and parameterized-test breaking changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions).
- [DateOnly/TimeOnly invalid-argument changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/dateonly-timeonly-tryparse-argumentexception).
- [URI normalization/validation changes](https://learn.microsoft.com/en-us/dotnet/core/compatibility/networking/11/uri-parsing-validation).
- [.NET 11 runtime improvements](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime).
- [ASP.NET Core 11 tracing and Runtime Async constraints](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11).
- [`Utf8JsonWriter.WriteRawValue` contract](https://learn.microsoft.com/en-us/dotnet/api/system.text.json.utf8jsonwriter.writerawvalue?view=net-11.0).
