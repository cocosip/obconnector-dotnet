# Integration test suite

xUnit suites that exercise the driver's public ADO.NET surface against **real, externally provided OceanBase databases**. They are deliberately kept out of everyday workflows:

- CI never runs them (the workflow only compiles the project).
- A plain `dotnet test` or an IDE "run all tests" skips every database case with a visible reason and opens no socket. Configuration regression tests run without a database.
- Database cases run only after an explicit opt-in plus a configured database environment.

Real environment access supplied for development belongs only in these opt-in integration tests
or the acceptance console. Unit tests and CI must remain independent of those endpoints. Use
local .NET User Secrets or process-scoped environment variables; keep actual hosts, tenant/user
names, passwords and connection strings out of source, examples, documentation, commits and
shared logs/reports. Review diagnostic output before sharing it; never print resolved secrets.

This suite is the engineering counterpart of the [acceptance console](../OceanBaseConnector.Acceptance/README.md): the console produces curated release reports; these suites are what you filter, debug and re-run from an IDE or `dotnet test`.

The console now has separate same-client-channel reset/reuse and time-zone retirement cases.
Its ChannelId observation complements this suite's internal physical-session/generation assertions;
it does not prove proxy backend identity or replace the remaining resource/fault profiles. See the
[delivery record](../../docs/compatibility.md).

The 2026-12-17 single-node recheck confirmed which failures belong to the profile. When reusing
that deployment, use `capabilities.serverLimitations` for the reproduced Oracle cursor-column and
character-set limitations. Run Oracle view and private synonym creation with an account that has
the corresponding grants. MySQL `GetSchema("Users")` and `GetSchema("Sequences")` require catalog
access beyond the tested business account's database grants. See the [recheck results](../../docs/compatibility.md#oceanbase-4422-single-node-recheck).

## Ordinary Oracle cursor columns

A positive parent command FetchSize is accepted as a hint, but prepared cursor-valued columns
use cursorFlag=0 and stream the parent response without parent FETCH. Child cursor page sizes remain
independent. UseCursorOffset rejects this shape after final prepare metadata, before parameter upload
or target execution; this also applies to KeyInfo rewriting. SchemaOnly ignores these hints as before.
This follows the fixed Java source policy and does not prove real-server support for SELECT CURSOR.

Filter `FullyQualifiedName~PreparedCursorColumnSurvivesParentCommandDisposal` with an Oracle
prepare-execute profile. This new case explicitly prepares SELECT CURSOR, consumes the parent
SequentialAccess response, disposes the parent command, then fetches the returned cursor. `PrepareAsync`
succeeds, but the current Oracle tenant rejects execution of `SELECT CURSOR(SELECT 7 AS value FROM DUAL) AS c FROM DUAL`
with server error `902/HY000`; no parent row or child cursor is returned. The clean report records
15 passed and 1 failed case, while temporary diagnostics captured the server code before the test
diagnostic output was restored. Binary fixtures/consumers are separate evidence. Text cursor columns
have a local implementation; Input/InputOutput REF CURSOR remains unsupported. Real cursor-column
interoperability remains open until the server accepts this result shape.

## REF CURSOR result limits

Filter `FullyQualifiedName~ResultLimitsDrainCursorPagesAfterCommandDisposal` with an Oracle
prepare-execute profile. Twelve read-only cases per profile cover sync/async, SingleRow/SingleResult/
combined flags, empty/multiple rows, fetchSize1, parent disposal, drain then connection reuse, and
CloseConnection for empty cursors. No database objects or global configuration are changed.
The clean Oracle direct run has 15 passed and 1 failed. The 15 passing cases cover cursor output,
fetch-size paging, command disposal, connection reuse, and sync/async behavior; the one failure is
the `SELECT CURSOR(...)` result-column shape described above. Local fixture/consumer passes remain
separate from real interoperability. See [full evidence](../../docs/compatibility.md).

## D-04f2 incident quarantine

`AnonymousIntervalOutputTests.LocalCollectionsKeepExactIntervalsNullsAndEmptyOutputs` is explicitly
skipped while repeated endpoint loss during its execution is investigated. This is an unresolved
incident, not a confirmed unsupported server feature or a passing acceptance result. Earlier failures
remain recorded in the [roadmap](../../docs/obconnector-dotnet-missing-features-roadmap.md).
Do not remove the quarantine based only on a successful connection check; first investigate the
server logs and arrange an isolated reproduction. Its phase/attempt output contains only synthetic
test values. Other integration tests retain their existing opt-in behavior.

The unit regression `AnonymousOutputReexecutionClearsPreviousValueBeforeRootNull` covers the
client-side contract independently: a prior anonymous collection value is not sent on the next
execution, and a completed root-NULL response publishes `DBNull.Value`. A disconnect while the
server produces that response remains a server/protocol acceptance failure and must not be hidden
by changing the integration skip.

## Running

1. Opt in: set `OB_REQUIRE_INTEGRATION=1`. Without it, `dotnet test` skips the integration project entirely instead of reporting skipped cases.
2. Provide profiles — the recommended configuration file references .NET User Secrets; the four legacy gate variables remain supported (see below).
3. Run:

```powershell
$env:OB_REQUIRE_INTEGRATION = '1'
dotnet test --project tests/OceanBaseConnector.IntegrationTests -c Release
```

Select a subset with `OB_INTEGRATION_PROFILES` (comma-separated names) or ordinary xunit filters, e.g. `--filter "Category=Integration"`, `--filter FullyQualifiedName~Transactions`. Every database case carries the trait `Category=Integration`; parser regressions carry `Category=Configuration`.

Misconfiguration fails loudly: with the opt-in set, a missing file, an unresolvable environment reference or an unknown profile name fails the run instead of silently passing.

### Sustained pool/resource acceptance

`PoolSoakTests` additionally requires `OB_POOL_SOAK_SECONDS` (integer 1–86400). Without it,
the sustained test skips even when ordinary integration is enabled. Use at least `3600`
seconds per selected profile for the A-01 duration gate; smaller values are fixture smoke tests.
Profiles must permit object creation; Oracle additionally requires PrepareExecute and LOB locators.
The cancellation scenario requires the profile's existing `slowQuery` capability.

```powershell
$env:OB_REQUIRE_INTEGRATION = '1'
$env:OB_INTEGRATION_PROFILES = 'mysql-direct,oracle-direct'
$env:OB_POOL_SOAK_SECONDS = '3600'
dotnet test --project tests/OceanBaseConnector.IntegrationTests -c Release --filter FullyQualifiedName~PoolSoakTests --report-xunit-trx
```

Each profile runs 16 workers against a private MaxPoolSize=4 pool with an eight-entry prepared
cache. Workers mix sync/async, half-read readers, server errors, pre-send and in-flight cancellation,
transactions, streamed values, Oracle external BLOB/CLOB and REF CURSOR, and independent XA
branches. Clear runs every two seconds; pool-wait cancellation is verified before worker execution.
Each worker holds its lease for an additional 250 ms before returning it to bound connection churn
and retain pool-wait contention while leaving TCP TIME_WAIT headroom. This is a correctness soak,
not a throughput benchmark. Run it separately from other socket-heavy suites.
One-hour runs also require at least 10000 completed rounds. The test joins workers, disposes the
source, checks pool session/lease/waiter counts and observed session closure, then independently
reconciles owned XA branches, rolled-back rows and unchanged LOB contents. Cleanup failures fail
the test, and each cleanup stage is attempted even if another stage fails. Independent observer and
XA recovery connections are reserved before the workload, so cleanup does not need new TCP ports.

CSV samples appear every ten seconds under the test binary's `TestResults/pool-soak-*.csv`;
the TRX output records the exact path, server version, OS/runtime and operation totals. Samples
include pool counters, process handles/threads/private bytes and managed bytes. Interpret memory
and thread curves after warmup; the fixture does not impose a hardware-independent memory SLO.
Run this filter in its own test host so untagged pool metrics belong to this fixture. Closing all
observed sessions proves transport retirement, not a separate server-side inventory of every
prepared ID or locator, and does not establish TLS/proxy/HA or other runtime support.

## MySQL procedure and function FetchSize hints

Filter `FullyQualifiedName~MySqlProcedureTests` with a MySQL `createObjects` profile.
Twenty-four hint cases cover sync/async, implicit/explicit preparation and FetchSize 1 or
Int32.MaxValue: procedures expose both results or drain on early close, publish OUT/INOUT
after completion, and can execute twice; functions publish their return value. The hint stays
unchanged and the connection remains usable. These are opt-in database tests outside CI;
the current profiles disable TLS. They do not prove server cursor paging for routine results.

## Oracle array execution FetchSize hints

Filter `FullyQualifiedName~ArrayBindingTests` with an Oracle `createObjects`/PrepareExecute
profile. Eight hint cases cover sync/async, implicit/explicit preparation and FetchSize 1 or
Int32.MaxValue. They check preparation has no write side effect, three actual inserted rows,
complete batch results, an unchanged hint, rollback and subsequent connection reuse.
Array DML does not page internal batch results. These cases require the integration opt-in;
they do not run in CI or require TLS/DBA permissions.

## Ambient timeout during an active command

Filter `FullyQualifiedName~AmbientActiveCommandTimeoutTests` with `createObjects` and the existing
`slowQuery` capability (SQL running longer than two seconds). The local transaction manager times
out after one second while that command is pending. Cases cover synchronous/asynchronous execution,
discarding the broken physical session, replacement in a capacity-one pool, and late disposal of the
old transaction/command while the new transaction remains uncommitted. The observer must see only
the new transaction's two committed rows. A command's own timeout or caller cancellation cannot
stand in for the manager interruption.

These tests require the explicit integration opt-in and are not run by CI. They need neither DBA
permissions nor TLS certificates; they use the selected profile's ordinary table-creation permission.

## Closed callback pool reuse

Filter `FullyQualifiedName~CloseCallbackPoolTests`. Each configured profile covers synchronous/asynchronous Close, committed implicit writes or an active local transaction, and reopening the same logical connection or a second borrower from one private capacity-one pool. The callback queries the real table after cleanup: implicit writes remain, while uncommitted writes have rolled back. The test also verifies physical-session identity and an increased reset generation. This does not replace topology, long-running load, fault injection or platform acceptance.

## Complex national member scope

Filter `FullyQualifiedName~ComplexNationalTests` on the configured Oracle profile. The suite contains 48 positive cases for NCHAR/NVARCHAR2, UTF8/UTF16 session national settings, sync/async, named objects/collections, nested members, ordinary object binary results and anonymous DML arrays. Eight additional cases assert the current rejection of complex whole-column RETURNING when response type identity cannot be resolved; these are boundary tests, not RETURNING compatibility passes. Random test objects are cleaned in dependency order; only session settings change.

The related `ComplexTypeTests.ObjectAndCollectionRoundTrip` loads its descriptor after table DDL because observed DDL invalidates earlier descriptions. Its NUMBER nested-table column case retains the recorded server rejection; do not remove that failure or infer table-column support from successful collection procedure parameters. [Full current evidence and retained failures](../../docs/compatibility.md).

## Configuration file

Point `OB_INTEGRATION_CONFIG` at a JSON file, or place `integration-tests.json` (gitignored) next to this project; copy [integration-tests.example.json](integration-tests.example.json) as a starting point. Keep credentials in .NET User Secrets and reference their key names:

| Field | Meaning |
| --- | --- |
| `name` | Unique profile name used in test-case display and `OB_INTEGRATION_PROFILES` selection. |
| `mode` | Required: `MySql` or `Oracle`. Forced into `CompatibilityMode`; conflicting strings are rejected. |
| `connectionString` / `connectionStringEnvironment` / `connectionStringSecret` | Exactly one: literal text, an environment variable name, or a .NET User Secrets key. User Secrets is recommended for credentials. |
| `tags` | Free-form labels. Suites keyed on `ob20` require that tag; `tls` tightens TLS-name assertions. |
| `options` | Optional connection-string overrides: `useOb20`, `enableFullLinkTrace`, `useOraclePrepareExecute`, `useLobLocators`, `treatTinyAsBoolean`, `useAffectedRows`, `loadBalance`, `tlsMode`. Cross-option rules (trace requires OB20, LOB locators require prepare execute) are validated at load. |
| `capabilities` | `createObjects` (allow DDL), `slowQuery` (SQL running > 2 s for cancel/timeout), `alternateDatabase` (MySQL ChangeDatabase), `serverLimitations` (explicit, evidence-backed server limitations that should be skipped), `unsupportedAuthEnvironment` / `autocommitDisabledEnvironment` (names of variables holding whole connection strings to special endpoints). Declared-but-empty environment capabilities are load errors. |

### Declared server limitations

`capabilities.serverLimitations` is profile metadata, not a general skip switch. It is used only
for a named limitation that has been reproduced against the target server and independently
matched by the Java SDK. Tests for that exact limitation are skipped during xUnit discovery for
profiles that declare it. A profile that does not declare the limitation still runs the test and
surfaces a real server or client failure. When multiple profiles are selected, a limitation-aware
test runs on every profile that does not declare the limitation; it is skipped only when all
selected profiles declare it.

Evidence-backed Oracle direct-profile limitation names include `oracle-euckr`, `oracle-sjis-big5`, `oracle-cp932`, `oracle-ujis`, `oracle-eucjpms`,
`oracle-nested-table-column`, and `oracle-select-cursor-column`. These entries preserve the
negative evidence and do not claim that the corresponding client capability is implemented.

The integration test project has a `UserSecretsId`. Store connection strings outside the repository and reference them from the profile:

```powershell
dotnet user-secrets --project tests/OceanBaseConnector.IntegrationTests set "ConnectionStrings:MySql" "Server=...;User ID=...;Password=...;TLS Mode=Disabled"
dotnet user-secrets --project tests/OceanBaseConnector.IntegrationTests set "ConnectionStrings:Oracle" "Server=...;User ID=...;Password=...;TLS Mode=Disabled"
```

```json
{
  "name": "mysql-direct",
  "mode": "MySql",
  "connectionStringSecret": "ConnectionStrings:MySql"
}
```

Suites use profiles that satisfy their mode/capability requirements — e.g. LOB suites need Oracle mode plus prepare execute and LOB locator options; fault suites need `slowQuery`. Optional endpoint, slow-query, alternate-database and OB20/trace cases report a skip when no selected profile provides that capability.

### Legacy gate variables

Without a configuration file, `OB_REQUIRE_INTEGRATION=1` plus the four documented variables `OB_MYSQL_CONNECTION_STRING`, `OB_ORACLE_CONNECTION_STRING`, `OB_MYSQL_PROXY_CONNECTION_STRING`, `OB_ORACLE_PROXY_CONNECTION_STRING` synthesize the profiles `mysql-direct`, `oracle-direct`, `mysql-proxy`, `oracle-proxy` (all four must be present). These profiles run connection/identity suites only; object-creating suites need a configuration file with `createObjects`.

## Coverage

| Area | Suites (folder) |
| --- | --- |
| Open/close/reopen, identity vs `ob_version()`, factory/data source, ChangeDatabase, password hiding, address resolver, unreachable endpoint | `Connections/ConnectionTests` |
| CompatibilityMode mismatch, TLS name, pooling, EnlistTransaction, unsupported auth plugin, autocommit-disabled rejection | `Connections/IdentityGateTests` |
| Fresh implicit writes visible before/after Close, same-session prepared/generation reuse, explicit state discard, transaction rollback then next implicit commit, unread-reader and Oracle active temporary-LOB discard, optional ChangeDatabase reset (sync/async) | `Connections/PoolIsolationTests` |
| Completed CloseConnection reader retained across same-physical-session pool reuse; old reader sync/async disposal preserves the new lease and real SQL | `Connections/PoolReaderLeaseTests` |
| Same-endpoint single-slot persistent BLOB/CLOB handle/stream phases, safe reset/reuse after disposal, actual large external locator full reads, stale resource rejection and independent exact-content observer; Oracle REF CURSOR four phases under opaque-call retirement (sync/async) | `Connections/PoolResourceIsolationTests` |
| Text vs prepared CRUD, MySQL client-side interpolation, command type/behavior gates, idle Cancel | `Commands` |
| Full provider type round-trips (text + prepared) per mode, TINYINT/affected-rows option matrix; Oracle unknown-precision prepared bindings and real negative-scale table/CAST results | `Types` |
| SequentialAccess streaming, cursor fetch paging (incl. Oracle offset), CloseConnection, column schema | `Readers` |
| Commit/rollback/dispose semantics, savepoints + validation, isolation levels per mode, concurrent-tx gate | `Transactions` |
| Multi-result batches, parameterized batch commands + Prepare, per-command RecordsAffected | `Batches` |
| Mode-advertised schema collections sync/async, restriction filtering, composite key/index/FK ordering, views, Oracle types/synonyms and sequence non-advancement | `Schema` |
| Single-slot pool XA dedication after idle/commit/rollback, replacement autocommit/local transaction, prepared branch Close then explicit recovery/commit/rollback (sync/async) | `Connections/PoolXaIsolationTests` |
| XA lifecycle (prepare/recover/commit/rollback), one-phase, invalid phase transitions | `Xa` |
| MySQL XA PREPARE whole successful reply loss (sync/async), unknown/Broken, no replay, independent exact-XID recovery/rollback and old-resource rejection after reopen; plaintext/uncompressed/non-OB20 only | `Faults/XaPrepareResponseLossTests` |
| PL/SQL OUT/InputOutput, RETURNING INTO, stored procedures + schema, REF CURSOR, positive output FetchSize hints with implicit/explicit Prepare and independent cursor page size, temporary LOBs + locator params, complex types (including collection IN/OUT/InputOutput procedure parameters), array binding | `Oracle` |
| Large binary streaming (LONG DATA / LOB locator), Oracle piece-wise upload | `Streams` |
| Known server error reuse, cancellation, CommandTimeout; real COMMIT/ROLLBACK acknowledgement loss through a test-only plaintext relay, independent reconciliation and single-slot pool replacement | `Faults` |
| ActivitySource, meters, ILogger events | `Diagnostics` |
| SQL under OB20 framing, full-link trace (ODP needs `enable_full_link_trace=true`; direct 2881 also negotiates enabled modern trace) | `Ob20` (needs tagged profiles) |
| Sync/async live VerifyFull trusted-chain/hostname and negative wrong-name/untrusted-root checks | `Connections/TlsValidationTests` (needs `OB_TLS_CA_FILE` and tagged direct profiles) |
| Requested standard MySQL compression with fallback to ordinary framing | `Protocol/CompressionTests` |

The resource suite records 28 direct Oracle cases (twenty LOB, eight cursor), plus the related two-mode Connections/XA/REF CURSOR/LOB regression: 115 passed, 4 configuration skips. All twenty stored LOB locators were inline; these runs do not cover external locator network chunks/cancellation or other deployment profiles. No-opt-in results are 9 configuration passes and 98 NotExecuted. See the [exact acceptance evidence and retained fixture failures](../../docs/compatibility.md).

External persistent LOB acceptance adds four direct Oracle cases: actual inline=False BLOB100000/CLOB220000 UTF8-byte locators, exact sync/async content and healthy same-physical-session reuse. Preparation uses an independent unpooled temporary seed, freed before the pooled SELECT; no global threshold change. Final related regression119pass/4configuration skips, noopt9pass/99NotExecuted. Local eighteen in-flight interruption cases and two cleanup regressions are unit evidence; real mid-read cancellation/fault and other deployment profiles remain open. See [full external acceptance evidence](../../docs/compatibility.md).

The standard compression integration case clones each selected non-OB20 profile with `Use Compression=true` and runs sync/async `SELECT 1`. The supplied direct MySQL/Oracle tenants and single-node ODP 4.4.1.0 do not advertise `CLIENT_COMPRESS`; these profiles therefore exercise Java-compatible fallback to ordinary framing and pass. With `Use OB20=true`, the client sends `__mysql_client_type=__ob_libobclient`; both ODP 4.4.1.0 and direct 2881 negotiate `Layer=ob20`, ODP applies zlib:6 toward observer, and `Ob20Tests` assert actual OB20 framing. Client-facing compressed OB20, actual `CLIENT_COMPRESS` frames and TLS/cross-platform combinations remain unverified.

## ODP full-link trace

`Ob20Tests.FullLinkTraceKeepsSqlWorking` runs on selected profiles with `useOb20=true` and `enableFullLinkTrace=true`. Through ODP, ODP must have `enable_full_link_trace=true` in addition to `server_protocol=OceanBase 2.0` and `enable_ob_protocol_v2_with_client=true`; the startup script on the test deployment persists that value. The test uses an unpooled connection, asserts actual `Layer=ob20` with `FullLinkTraceRequested`/`FullLinkTraceEnabled`, enables the server session switch `SET ob_enable_show_trace=on`, runs three queries, requires at least one outgoing OB20 write frame carrying trace extra-info, and restores the switch. On 2026-12-28 MySQL and Oracle ODP trace profiles passed and `obproxy_trace.log` contained `oceanbase_dotnet` driver spans alongside `ob_proxy` spans with a shared trace_id; on 2026-12-29 direct 2881 also negotiated enabled modern trace in both modes (`Ob20Tests` passed 6/6 on direct OB20/trace profiles). OCP collector deployment and presenting show-trace extra-info as `SHOW TRACE` result rows remain unverified/unimplemented.

## Live VerifyFull with a private CA

`Connections/TlsValidationTests` runs for profiles tagged `direct` when `OB_TLS_CA_FILE` points to the private CA PEM outside the repository. It sets `TLS Mode=VerifyFull` and installs an explicit CA-backed validation callback, so it does not modify the OS trust store. It covers sync/async open plus pooled reopen, and rejects a wrong `TLS Server Name` and an unrelated root. On 2026-12-28 both direct modes passed 12/12. OS trust-store VerifyFull without a callback, mTLS (`REQUIRE X509` account/client certificate), revocation/rotation, `netstandard` runtime TLS and TLS through ODP (ODP 4.4.1.0 does not offer client TLS) remain open.

Transaction acknowledgement-loss acceptance adds sixteen direct cases (both modes/sync-async/commit-rollback/none-partial), restricted to existing TLSdisabled/noncompressed/nonOB20/single-endpoint profiles. The test relay reads a real server reply before withholding it; an unpooled observer verifies actual outcome and a Max1 fresh lease works before Clear. Its four ordinary fixture checks run without database opt-in. Expanded related suite160pass/4configuration skips INCLUDES those4local checks; noopt13pass/100NotExecuted. This does not prove server/coordinator crash or real OBProxy/TLS failure. [Full evidence](../../docs/compatibility.md), [application reconciliation](../../docs/failure-handling.md#unknown-outcome).

Oracle output FetchSize acceptance adds twenty direct Oracle cases: sync/async × implicit/explicit preparation × block/RETURNING/procedure/function/REF CURSOR. Internal outputs do not issue FETCH; returned three-row cursors use page1 with parent hint2 and survive command disposal. Final related suite58pass/0skip includes both-mode ordinary cursor and Oracleoffset regressions; noopt13pass/101NotExecuted. No output-result pagination or new input/column cursor shapes are claimed. See [exact evidence and retained24RED](../../docs/compatibility.md).

## Isolation and cleanup

`Batches/ExecutionBarrierMultiSendTests` covers SET/DDL barriers with multi-send enabled:
owned NonQuery defers new-column preparation until ALTER succeeds; caller Scalar and SequentialAccess
reader preserve results across time-zone changes. The 4.4.2.2 direct MySQL/Oracle sync/async run passed
4/4 with independent storage checks. Barriers execute separately; this does not pipeline session SQL
or DDL within a group. See D-08ab in the [roadmap](../../docs/obconnector-dotnet-missing-features-roadmap.md).

Each test owns a `DatabaseContext` that names created objects `OBI_<random>` and drops them LIFO on dispose (DDL + temporary LOBs + XA branches). A cleanup failure fails the test even if its body passed. Interrupted runs can leave `OBI_` objects or prepared XA branches behind; target those names when cleaning up manually. The assembly runs sequentially (`DisableTestParallelization`) because several suites mutate session state.

## Local database

Any reachable OceanBase works. For a quick MySQL-mode tenant on a developer machine, OceanBase CE's Docker image can be used (`oceanbase/oceanbase-ce`, default port 2881); the suite itself has no Docker dependency — configure a profile pointing at wherever your database lives.
