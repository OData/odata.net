# OData.NET cleanup and .NET 11 improvements

## Review first

| Proposal | Change and value | Main review question |
| --- | --- | --- |
| [OD01. UTF-8 batch writing](#od01) | Remove the character-writing stage using the existing writer. | Are escaping, numbers, stream ownership, and small-body costs acceptable? |
| [OD04. Cancellation](#od04) | Carry tokens through binary writer adapters and destination I/O. | Does cancellation stop a blocked write without reporting success? |
| [OD05. Buffer cleanup](#od05) | Return pooled buffers even when flushing/disposal fails. | Are ownership, clearing, and the original exception preserved? |
| [OD07. Numeric compatibility](#od07) | Verify .NET 11 decimal conversions and exact test inputs. | Do intended OData values survive compiler/runtime changes? |
| [OD17. Client cancellation](#od17) | Test registration lifetime after the async begin callback returns. | Is cancellation lost before completion? |
| [OD25. .NET 11 matrix](#od25) | Separate SDK, runtime, package-asset, and portable CI checks. | Did the intended asset and real tests execute? |

## Next decisions

| Proposal | Change and value | Main review question |
| --- | --- | --- |
| [OD02. Binary storage](#od02) | Avoid copying decoded bytes into a second payload buffer. | Can composition preserve the current stream/listener contract? |
| [OD03. Base64Url](#od03) | Reduce normalization scratch allocations. | Are both alphabets and invalid-input behavior retained? |
| [OD06. Raw writing](#od06) | Simplify only after preserving passthrough and separator state. | Can null/empty/arbitrary text remain compatible? |
| [OD31. Peak batch memory](#od31) | Release cached text; evaluate bounded storage for large bodies. | What is peak memory, and who controls new thresholds? |
| [OD32. Async text bodies](#od32) | Use async string reading consistently in the async branch. | Are textual bytes, reader behavior, and errors unchanged? |
| [OD09. Date/time](#od09) | Characterize canonical and existing accepted values across cultures. | Would stricter parsing reject valid existing input? |
| [OD10. URI behavior](#od10) | Check .NET 11 normalization through parser and link round-trips. | Are emitted escaped keys and continuation links correct? |
| [OD11. LINQ discovery](#od11) | Resolve methods by full signature, not enumeration order. | Do supported operators still translate identically? |
| [OD12. Lexer formatting](#od12) | Measure replacing temporary numeric strings with bounded formatting. | Are precision, inferred types, and extreme values unchanged? |
| [OD13. Local evaluation](#od13) | Compare typed invocation with `DynamicInvoke`. | Are closures, side effects, and exception wrapping retained? |
| [OD14. Generated accessors](#od14) | Explore opt-in accessors for known client models. | Is startup improved without losing dynamic-model support? |
| [OD15. Paging](#od15) | Promote existing lazy async paging; remove legacy code only if unused. | Are request timing, early break, and eager API behavior preserved? |
| [OD20. CSDL preparation](#od20) | Share equivalent validation/version setup. | Are error order and writer ownership unchanged? |
| [OD21. Spatial formatting](#od21) | Avoid per-coordinate strings for large WKT shapes. | Is exact round-trip output preserved? |
| [OD22. Dependencies](#od22) | Review necessary APIs and package closure before alignment. | Are DI/pooling and existing consumers compatible? |
| [OD27. Benchmarks](#od27) | Reuse valid fixtures and add missing batch/paging measurements. | Are comparisons measuring real work on equivalent inputs? |
| [OD28. Tracing](#od28) | Add optional host-independent reader/writer phase activities. | Are disabled cost and privacy acceptable? |
| [OD29. Runtime Async](#od29) | Evaluate explicit compilation in an isolated supported configuration. | Are real hosts/platforms supported, including limitations? |

## Evidence and examples

Most cleanup works on .NET 10. Examples are proposed, not executed; performance benefits require measurement.

## JSON and batch streaming

<a name="od01"></a>
<details>
<summary><strong>OD01. Reconstruct batch JSON directly as UTF-8</strong></summary>


The [batch body writer][batch-json] uses `JsonWriter` over `StreamWriter`; [ODataUtf8JsonWriter][utf8-writer] already implements `IJsonWriter`.

Use that writer to remove the character-writing stage. Preserve escaping, numeric values/IEEE754 mode, body position, delayed headers, and leave-open behavior. Compare small and large payload allocations: the UTF-8 writer's pooled buffer can offset savings on small bodies.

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

These replacement methods belong in the existing class. Its token-copy helpers already flush; finish disposal before rewinding. Verify both paths against the [existing async reconstruction][batch-json-async].

</details>

<a name="od02"></a>
<details>
<summary><strong>OD02. Avoid the second decoded-body buffer</strong></summary>


[Binary reconstruction][batch-binary] decodes an array, then copies it into the body `MemoryStream`. Retain the decoded storage through a composed stream instead.

The class currently inherits `MemoryStream`, so this requires a stream/lifetime design, not a constructor substitution. Preserve seek/read/write requirements, delayed content-type handling, listener notifications, and ownership.

.NET 11 introduces [`ReadOnlyMemoryStream`](https://learn.microsoft.com/en-us/dotnet/api/system.io.readonlymemorystream.-ctor?view=net-11.0). Array wrapping already avoids this copy on .NET 10:

```csharp
byte[] decodedBody = JsonSharedUtils.ConvertFromBase64String(encodedContent);
using MemoryStream body = new MemoryStream(decodedBody, writable: false);
```

This is a storage illustration, not a replacement for the current batch type.

</details>

<a name="od03"></a>
<details>
<summary><strong>OD03. Reduce Base64Url normalization allocations</strong></summary>


[JsonSharedUtils][base64] copies text into a character array before decoding. Compare span-based decoding or bounded scratch storage to remove that intermediate allocation.

Retain both accepted alphabets, padding/whitespace rules, and invalid-input exceptions. Measure decoding together with OD02, but keep their correctness changes independently reviewable.

</details>

<a name="od04"></a>
<details>
<summary><strong>OD04. Propagate cancellation through binary writer adapters</strong></summary>


The adapter's [flush][adapter-flush] and [write][adapter-write] accept tokens but call tokenless writer operations. Carry cancellation through chunk processing and destination I/O.

Deeper writer APIs may need overloads. Test blocked-write cancellation, partial JSON, cleanup, and leave-open behavior; a preflight token check alone does not stop in-flight I/O.

</details>

<a name="od05"></a>
<details>
<summary><strong>OD05. Make pooled-buffer growth and failed cleanup reliable</strong></summary>


[PooledByteBufferWriter][pool] copies runtime buffer-size assumptions and implements its own growth/return logic. Compare `Array.MaxLength` and current runtime guidance; measure retained capacity under mixed payload sizes.

Preserve clearing and pool ownership. Cover zero hints, arithmetic overflow, maximum sizes, failed writes, and buffer return. Multipart growth is already geometric in [ODataBatchUtils][batch-growth]; do not propose fixing quadratic growth there.

[Sync disposal][dispose-sync] and [async disposal][dispose-async] flush before returning the pooled buffer. Ensure owned cleanup still runs if flushing/disposal fails, preserving the primary exception and caller stream ownership. Use throwing streams to verify buffer return and repeated disposal.

</details>

<a name="od06"></a>
<details>
<summary><strong>OD06. Keep raw-writing compatibility explicit</strong></summary>


The [manual raw path][raw] accepts [null/arbitrary text][raw-tests] and [empty input][raw-empty-tests]. BCL `WriteRawValue` is not a drop-in replacement: it rejects empty input even with validation disabled.

Only simplify this path if null/empty passthrough and mixed raw/binary/ordinary separator state remain intact. Defer replacement until that design exists.

</details>

<a name="od31"></a>
<details>
<summary><strong>OD31. Reduce peak batch-body memory and release cached text</strong></summary>


[Body reconstruction][batch-content] can retain cached string content, encoded bytes, and a growing stream. The [message-size quota][quota] bounds bytes read, not the reconstructed body's peak managed memory.

Measure peak memory for large JSON, text, and binary bodies, including headers after body. Release cached text once successful reconstruction no longer needs it, then consider bounded or spillable storage for unusually large bodies. Preserve listener/seek semantics and existing quotas; any new threshold must be explicit, not a silently reduced default.

</details>

<a name="od32"></a>
<details>
<summary><strong>OD32. Keep textual-body reading asynchronous</strong></summary>


The [async textual branch][batch-content-async] calls synchronous `ReadStringValue`, while neighboring cached/binary branches use `ReadStringValueAsync`.

Use the async reader consistently without changing current textual quoting or byte output. Verify slow-reader behavior, exception parity, and headers-before/after-body cases; the helper's async behavior must be traced before claiming nonblocking I/O.

</details>

## Parsing and runtime compatibility

<a name="od07"></a>
<details>
<summary><strong>OD07. Preserve numeric promotion and exact decimal test inputs</strong></summary>


[Numeric conversion][numeric] mixes invariant round-trip parsing with direct decimal conversion. .NET 11 [changes floating-point/decimal conversion and SDK constant folding][numeric-change].

Compare real Single/Double inputs, exponent/fallback paths, overflow, and cultures on controlled SDK/runtime combinations. Keep intended OData values independent of runtime conversion.

For decimal-only test data, use decimal `TheoryData` rather than `[InlineData(0.1)]` converted from `double`:

```csharp
public static TheoryData<decimal> ExactValues => new()
{
    0.1m,
    1234.56m
};
```

Keep genuine floating-point inputs in tests whose purpose is floating-point conversion.

</details>

<a name="od09"></a>
<details>
<summary><strong>OD09. Define date/time wire parsing across cultures</strong></summary>


[EdmValueParser][date-parser] delegates date parsing and uses current-culture `TimeOnly.TryParse`. Characterize canonical and currently accepted forms before considering invariant parsing.

Preserve valid-input and error contracts. The [.NET 11 change][date-change] concerns invalid format/style arguments; this overload alone does not demonstrate a runtime regression.

</details>

<a name="od10"></a>
<details>
<summary><strong>OD10. Verify URI normalization end to end</strong></summary>


[ODataUriParser][uri-parser] constructs relative and absolute URIs. Test .NET 11 [normalization/validation changes][uri-change] through parser round-trips, escaped keys, `$id`, and continuation links.

Assert emitted URIs as well as semantic results. Do not decode twice, disable validation, or equate original text with normalized text.

</details>

<a name="od11"></a>
<details>
<summary><strong>OD11. Resolve LINQ methods by complete signature</strong></summary>


The client already uses [canonical signatures][linq-signatures], but [Contains discovery][contains] selects by name and parameter count. Strengthen weak selectors with complete signatures or compiler-bound expressions:

```csharp
Expression<Func<IEnumerable<int>, int, bool>> call = (values, value) => Enumerable.Contains(values, value);
MethodCallExpression methodCall = (MethodCallExpression)call.Body;
MethodInfo contains = methodCall.Method.GetGenericMethodDefinition();
```

This requires `System`, collections, LINQ, expressions, and reflection imports. Exercise supported translation against new overload sets; no Join ambiguity has been demonstrated, and recognition does not add new OData operators.

</details>

<a name="od12"></a>
<details>
<summary><strong>OD12. Remove temporary numeric formatting where it pays</strong></summary>


[Lexer inference][lexer] already parses spans but creates `R`/`N29` strings. Compare bounded `TryFormat` buffers without changing precision/type selection.

Prove buffer sizing for extreme exponents; retain suffix, grouping, overflow, and error behavior. Measure representative filters before replacing the existing algorithm.

</details>

## Client execution and model handling

<a name="od13"></a>
<details>
<summary><strong>OD13. Reduce dynamic invocation during local evaluation</strong></summary>


[Evaluator][evaluator] compiles a lambda and calls `DynamicInvoke`. Compare typed delegates or a narrowly supported direct evaluator for common expression shapes.

Retain evaluation count, side effects, closure state, runtime types, and exception wrapping. Never cache captured query values.

</details>

<a name="od14"></a>
<details>
<summary><strong>OD14. Generate accessors for known client models</strong></summary>


[Client annotations][accessors] already cache compiled getters/setters. Evaluate opt-in generated accessors for known proxy types to reduce startup reflection/dynamic-code work, retaining a dynamic-model path.

Match aliases, inheritance, visibility, collections, and materialization/update behavior. Measure startup; generation alone does not establish trimming or NativeAOT support.

</details>

<a name="od15"></a>
<details>
<summary><strong>OD15. Consolidate paging around existing lazy async enumeration</strong></summary>


[EnumerateAllPagesAsync][paging-api] already exists and [accepts enumerator cancellation][paging-iterator]. Use it in large-result examples; verify on-demand requests, early break, disposal, ordering, and cancellation.

Keep `GetAllPagesAsync` intentionally eager. Confirm the private [blocking ContinuePage helper][legacy-paging] is unreachable before removing it; its existence does not make the modern iterator blocking.

</details>

<a name="od17"></a>
<details>
<summary><strong>OD17. Fix cancellation-registration lifetime after proving the race</strong></summary>


[FromAsync][from-async] disposes its cancellation registration when the begin callback returns, before the operation necessarily completes.

Use a controlled delayed request to establish cancellation behavior after that return; if cancellation is lost, retain the registration until completion. Cover synchronous completion, begin failure, cancel/completion races, and long-lived tokens without leaks. Do not infer a reproduced defect solely from the source pattern.

</details>

<a name="od20"></a>
<details>
<summary><strong>OD20. Share equivalent CSDL preparation</strong></summary>


[CsdlWriter][csdl] repeats validation/version preparation across JSON sync/async overloads. Extract only equivalent preparation, keeping emission and writer ownership explicit.

Preserve parameter names, validation order, errors, and XML/JSON distinctions. Avoid an abstraction larger than the duplication it removes.

</details>

<a name="od21"></a>
<details>
<summary><strong>OD21. Format spatial coordinates without per-value strings</strong></summary>


[Round-trip formatting][spatial-format] allocates an invariant `R` string for each [WKT coordinate][spatial-call]. Compare `TryFormat` and span-based `TextWriter.Write` for large shapes.

Keep exact output, negative zero, special values, and custom writer behavior. Measure actual writer implementations, not formatting alone.

</details>

## Build, dependencies, and diagnostics

<a name="od22"></a>
<details>
<summary><strong>OD22. Review dependency closure for the supported target</strong></summary>


[Core references][dependencies] include DI 8.0.0 and ObjectPool 6.0.3 on `net10.0`. Evaluate necessary APIs and package closure before aligning/removing references.

Verify DI overrides, pooling behavior, transitive requirements, and packed-package consumers. Older versions alone do not establish defects or vulnerabilities.

</details>

<a name="od25"></a>
<details>
<summary><strong>OD25. Separate SDK, runtime, asset, and portable CI checks</strong></summary>


Add controlled .NET 11 consumer/runtime lanes to [existing CI][ci], retaining .NET 10 coverage. SDK 11 compiling `net10.0` does not mean tests ran on runtime 11.

Verify per-TFM [API baselines][api-baselines], packed assets, introduced diagnostics, and real test discovery/results. Remove stale preview labels separately. Isolate Windows/GAC setup only after mapping its consuming tests; retain legacy coverage.

</details>

<a name="od27"></a>
<details>
<summary><strong>OD27. Extend the existing performance baselines</strong></summary>


Reuse [UTF-8 benchmarks][bench-json] and [CSDL benchmarks][bench-csdl]; add batch peak-memory, binary-copy, and paging workloads where absent.

Validate fixture success first: CSDL benchmark methods currently ignore returned success status. Compare identical inputs/hardware, cold and warm execution, allocation/peak memory, and variance across .NET 10/11.

</details>

<a name="od28"></a>
<details>
<summary><strong>OD28. Add host-independent OData phase tracing</strong></summary>


Prototype optional activities around [reader][reader] and [writer][writer] phases, nesting under host tracing without a required ASP.NET dependency.

Use bounded operation/outcome tags, never raw queries, bodies, or identity values. Check disabled-listener cost, parentage, errors, and cancellation; avoid per-entity default events.

</details>

<a name="od29"></a>
<details>
<summary><strong>OD29. Evaluate Runtime Async in an isolated supported configuration</strong></summary>


Take runtime/BCL gains first; evaluate explicit [Runtime Async][runtime-async] compilation separately.

Validate actual host/platform support, cancellation, exception/context flow, and performance. [Wasm-related unit tests][wasm] are not browser execution; ASP.NET documents WebAssembly limitations for this mode. Do not enable the flag across all NuGet assets.

</details>

## Source references

[batch-json]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L339-L349
[batch-json-async]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L462-L475
[utf8-writer]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L110-L155
[batch-binary]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L357-L369
[base64]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/JsonSharedUtils.cs#L74-L107
[adapter-flush]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L145-L152
[adapter-write]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L265-L278
[pool]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/PooledByteBufferWriter.cs#L145-L221
[dispose-sync]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L889-L920
[dispose-async]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L1277-L1305
[batch-growth]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Batch/ODataBatchUtils.cs#L125-L155
[raw]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L719-L751
[raw-tests]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Core.Tests/Json/ODataUtf8JsonWriterTests.cs#L284-L295
[raw-empty-tests]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Core.Tests/Json/ODataUtf8JsonWriterTests.cs#L1235-L1263
[batch-content]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L25-L149
[batch-content-async]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L164-L202
[quota]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/ODataMessageQuotas.cs#L97-L110
[numeric]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Uri/ODataUriConversionUtils.cs#L445-L473
[numeric-change]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions
[date-parser]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Edm/Csdl/EdmValueParser.cs#L326-L352
[date-change]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/dateonly-timeonly-tryparse-argumentexception
[uri-parser]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/UriParser/ODataUriParser.cs#L364-L376
[uri-change]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/networking/11/uri-parsing-validation
[linq-signatures]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ReflectionUtil.cs#L341-L349
[contains]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ExpressionNormalizer.cs#L52-L56
[lexer]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/UriParser/ExpressionLexer.cs#L1173-L1213
[evaluator]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/Evaluator.cs#L105-L130
[accessors]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/Metadata/ClientPropertyAnnotation.cs#L105-L140
[paging-api]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L274-L298
[paging-iterator]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L479-L510
[legacy-paging]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceQueryOfT.cs#L545-L580
[from-async]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceContext.cs#L3038-L3058
[csdl]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Edm/Csdl/CsdlWriter.cs#L75-L119
[spatial-format]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.Spatial/ExtensionMethods.cs#L17-L26
[spatial-call]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.Spatial/WellKnown/WellKnownTextSqlWriter.cs#L388-L403
[dependencies]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Microsoft.OData.Core.csproj#L48-L51
[ci]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/buildandtest.yml#L8-L43
[api-baselines]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Microsoft.OData.Core.csproj#L58-L61
[bench-json]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/PerformanceTests/ComponentTests/Microbenchmarks/Utf8JsonWriterMicrobenchmarks.cs#L17-L89
[bench-csdl]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/PerformanceTests/ComponentTests/Microbenchmarks/CsdlMicrobenchmarks.cs#L20-L54
[reader]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/ODataMessageReader.cs#L483-L524
[writer]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/ODataMessageWriter.cs#L321-L363
[runtime-async]: https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/runtime-async
[wasm]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/test/UnitTests/Microsoft.OData.Client.Tests/Serialization/AsyncWasmCompatibilityTests.cs#L94-L112
