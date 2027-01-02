# OData.NET: focused improvements

| Proposal | Value | Main check |
| --- | --- | --- |
| 1. UTF-8 batch reconstruction | Remove the character-writing stage using the existing writer. | Preserve escaping/numbers and measure small/large payloads. |
| 2. Batch-body memory | Avoid duplicate decoded storage and release cached text sooner. | Preserve stream/listener ownership and delayed headers. |
| 3. Writer cancellation | Carry tokens through adapters and destination I/O. | Stop blocked operations without success-shaped output. |
| 4. Failed writer cleanup | Return pooled buffers even when flushing/disposal fails. | Preserve the primary exception and caller-owned streams. |
| 5. Async textual bodies | Use async reading consistently in the async batch branch. | Preserve textual bytes and exception behavior. |
| 6. Client cancellation lifetime | Test cancellation after the begin callback returns. | Keep registrations until completion if cancellation is otherwise lost. |
| 7. LINQ method discovery | Replace weak selectors with complete signatures. | Preserve supported translation and explicit unsupported-operator errors. |
| 8. .NET 11 compatibility | Verify numeric/URI behavior and actual package/runtime execution. | Retain intended values, emitted links, and supported assets. |

## Evidence and checks

<details>
<summary>1. UTF-8 batch reconstruction</summary>

[Batch reconstruction][batch-json] writes through `JsonWriter`/`StreamWriter`; [ODataUtf8JsonWriter][utf8] already implements `IJsonWriter`. Reuse it with UTF-8 and leave-open ownership, dispose before rewinding, and preserve sync/async output. Compare allocations and throughput: pooled-buffer costs can outweigh savings on small bodies.

Proposed writer construction inside the existing method:

```csharp
ODataUtf8JsonWriter jsonWriter = new ODataUtf8JsonWriter(this, reader.IsIeee754Compatible, Encoding.UTF8, leaveStreamOpen: true);
```

The implementation still needs failure-safe disposal and existing token-copy/flush sequencing.

</details>

<details>
<summary>2. Batch-body memory</summary>

[Binary reconstruction][binary] copies a decoded array into a second stream buffer; [body handling][body] can retain cached text after reconstruction. Measure peak memory and retain decoded storage through composition where the stream contract permits it. Release cached text after successful processing.

This type inherits `MemoryStream`; replacement must preserve seek/read/write behavior, delayed content type, listener notifications, and ownership. Array-backed wrapping already works on .NET 10; a new .NET 11 stream API alone does not justify retargeting.

</details>

<details>
<summary>3. Writer cancellation</summary>

Binary adapters accept tokens in [FlushAsync][adapter-flush] and [WriteAsync][adapter-write] but call tokenless writer methods. Propagate tokens through chunk processing and destination I/O; deeper APIs may need overloads. Test pre-cancellation, blocked writes, partial JSON, and cleanup.

</details>

<details>
<summary>4. Failed writer cleanup</summary>

[Sync disposal][dispose-sync] and [async disposal][dispose-async] flush before returning pooled buffers. Ensure owned cleanup still runs when flushing/disposal throws. Use throwing streams to verify buffer return, repeated disposal, leave-open behavior, and preservation of the original failure.

</details>

<details>
<summary>5. Async textual bodies</summary>

The [async textual branch][async-text] calls synchronous `ReadStringValue`, unlike nearby async branches. Use async reader operations consistently. Trace the helper's behavior and test slow readers, errors, textual quoting/bytes, and headers-before/after-body cases.

</details>

<details>
<summary>6. Client cancellation lifetime</summary>

[FromAsync][client-cancel] disposes its registration when the begin callback returns, before completion is guaranteed. Establish the effect with a controlled delayed request; retain registration through completion if cancellation is lost. Cover begin failure, synchronous completion, cancel/completion races, and long-lived tokens without leaks.

</details>

<details>
<summary>7. LINQ method discovery</summary>

[Contains selection][contains] uses method name and parameter count. Use a full signature or compiler-bound expression, retaining [existing canonical matching][signatures]. Exercise supported queries against new overload sets; no Join ambiguity has been demonstrated and recognition does not add new OData operators.

</details>

<details>
<summary>8. .NET 11 compatibility</summary>

Keep .NET 10 coverage and run a .NET 11 consumer of existing assets. Record SDK, executing runtime, resolved package assets, and real test discovery/results.

Verify [numeric promotion][numeric] against [.NET 11 conversion/constant-folding changes][numeric-change], using genuine floating-point inputs where conversion is under test and exact decimal theory data elsewhere. Test [URI construction][uri] and [normalization changes][uri-change] through escaped keys and continuation-link round-trips. Preserve intended values/errors rather than accepting changed expectations automatically.

</details>

Examples are proposals, not executed implementations; performance benefits require measurement.

[batch-json]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L339-L349
[utf8]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L110-L155
[binary]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L357-L369
[body]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L25-L149
[adapter-flush]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L145-L152
[adapter-write]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.Stream.cs#L265-L278
[dispose-sync]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L889-L920
[dispose-async]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataUtf8JsonWriter.cs#L1277-L1305
[async-text]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Json/ODataJsonBatchBodyContentReaderStream.cs#L164-L202
[client-cancel]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/DataServiceContext.cs#L3038-L3058
[contains]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ExpressionNormalizer.cs#L52-L56
[signatures]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Client/ALinq/ReflectionUtil.cs#L341-L349
[numeric]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/Uri/ODataUriConversionUtils.cs#L445-L473
[numeric-change]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions
[uri]: https://github.com/OData/odata.net/blob/1a0e94564d8972fbaf10b25759df85d844b0e7ea/src/Microsoft.OData.Core/UriParser/ODataUriParser.cs#L364-L376
[uri-change]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/networking/11/uri-parsing-validation
