# Compatibility and Known Limitations

Updated: 2026-12-29. This page records the limits of the current support claims; it does not repeat the development log.
Scope follows the [capability matrix](obconnector-dotnet-progress.md); verdicts follow the [acceptance criteria](acceptance-criteria.md).
Accepted combinations, the environment in which they were observed, and the failures that remain open are listed in the tables below.
The environment matrix summarizes historical evidence. The Oracle JSON and metadata probes and the MySQL sequence default probes below were run on 4.4.2.2.

The November 19 review records the database regression results, the Oracle directory issue still under investigation, and the commands to resume on another machine in [Oracle JSON and metadata verification](oracle-json-metadata-verification.md).

## Oracle JSON and metadata on 4.4.2.2

OceanBaseConnector 0.3.1 can write a JSON column with a `DbType.String` input, and rejects an explicit `OceanBaseDbType.Json` parameter and a native JSON result. The current source accepts both input declarations with CLR `string` or `DBNull.Value`. It uses the server's ordinary string-to-JSON conversion. Text and prepared result rows expose JSON as CLR `string` through `GetString` and `GetFieldValue<string>`. `GetValue` returns a string or `DBNull.Value`. Connector/J 2.4.19 also uses `setString` and reads the native column with `getString` and `getObject`. The C# example uses `CREATE TABLE T_JSON (ID INT PRIMARY KEY, DOC JSON)`.

```csharp
using var insert = connection.CreateCommand();
insert.CommandText = "INSERT INTO T_JSON (ID, DOC) VALUES (1, :p)";
insert.Parameters.Add(new OceanBaseParameter
{
    ParameterName = "p",
    OceanBaseDbType = OceanBaseDbType.Json,
    Value = "{\"count\":1}"
});
insert.ExecuteNonQuery();

using var select = connection.CreateCommand();
select.CommandText = "SELECT DOC FROM T_JSON WHERE ID = 1";
using var reader = select.ExecuteReader();
if (reader.Read())
{
    string? json = reader.IsDBNull(0) ? null : reader.GetString(0);
}
```

With 0.3.1, `CAST(DOC AS VARCHAR2(4000))` returns text for small documents. For JSON `null` it returns the string `null`, and for SQL NULL it returns `DBNull.Value`. The tested larger document exceeded the VARCHAR2 bound. The native read path in current source avoids that SQL projection. See [schema APIs](schema.md) for Oracle identity, expression index and sequence DDL calls.

## MySQL sequence defaults on 4.4.2.2

MariaDB Connector/C 3.4.9 reproduced the MySQL-tenant server errors below.

| Column default | Server error |
| --- | --- |
| `DEFAULT T_SEQ.NEXTVAL` | 1064 |
| `DEFAULT (T_SEQ.NEXTVAL)` | 1235 |
| `DEFAULT (NEXTVAL(T_SEQ))` | 1235 |
| `DEFAULT (NEXT VALUE FOR T_SEQ)` | 1064 |

The corresponding `ALTER TABLE ... ALTER COLUMN ID SET DEFAULT` probes returned 1064 for `T_SEQ.NEXTVAL` and 1235 for `(T_SEQ.NEXTVAL)`.

The same tenant accepts a sequence expression in the INSERT and supports a trigger to assign the key when the INSERT omits it. A second table with its own corresponding trigger can use the same sequence.

```sql
CREATE SEQUENCE T_SEQ START WITH 17 INCREMENT BY 5 NOCACHE;
CREATE TABLE T_EXPLICIT (ID BIGINT PRIMARY KEY, AMOUNT INT NOT NULL);
INSERT INTO T_EXPLICIT (ID, AMOUNT) VALUES (T_SEQ.NEXTVAL, 10);

CREATE TABLE T_DEFAULT (ID BIGINT DEFAULT 0 PRIMARY KEY, AMOUNT INT NOT NULL);
CREATE TRIGGER T_DEFAULT_BI BEFORE INSERT ON T_DEFAULT FOR EACH ROW
BEGIN
    DECLARE k BIGINT;
    SELECT T_SEQ.NEXTVAL INTO k;
    SET NEW.ID = k;
END;

INSERT INTO T_DEFAULT (AMOUNT) VALUES (10);
SELECT T_SEQ.CURRVAL;
```

Submit the entire trigger definition in a single command. This trigger allocates a key on every insert. For single-row inserts, read `CURRVAL` immediately on the same open connection before another use of that sequence. The probe returned 0 from `LAST_INSERT_ID()` and 1064 from `INSERT ... RETURNING ID`. In Oracle mode on the same server version, `ID NUMBER(19) DEFAULT T_SEQ.NEXTVAL PRIMARY KEY` and `INSERT ... RETURNING ID INTO :id` both succeeded.

```csharp
using var command = connection.CreateCommand();
command.CommandText = "INSERT INTO T_DEFAULT (AMOUNT) VALUES (20)";
command.ExecuteNonQuery();
command.CommandText = "SELECT T_SEQ.CURRVAL";
var id = (OceanBaseDecimal)command.ExecuteScalar()!;
```

## Connector binding and mode updates

The [connector dependency audit](efcore-10-connector-dependency-audit.md#connector-fixes-after-the-audit) recorded these direct 4.4.2.2 contracts:

- Oracle `DbType.Double` / `OceanBaseDbType.Double` binds keep wire type 5 and advertise binary Double capability bit 4. The tested extremes, subnormals, ±1E-131 and 1E-120 matched their D-literal controls; the server stores negative zero as positive zero for both paths.
- MySQL text and prepared readers, buffered or `SequentialAccess`, accept wide expression DECIMAL descriptors up to precision 81 and scale 30, preserving the original metadata and exact `OceanBaseDecimal` values. MySQL parameter declarations retain the 65-digit limit.
- `OceanBaseParameter.Clone()` copies parameter metadata for repeated positional inputs. Stream-backed inputs need `Clone(replacementValue)` with an independent caller-owned stream per position; sharing one stream instance is rejected before consumption.

The `CompatibilityMode` migration and its direct validation matrix for automatic mode detection and explicit mismatches are recorded in the release notes linked from the [documentation index](README.md). These results do not expand the deployment, TLS, OBProxy or platform boundaries recorded below.

## OceanBase 4.4.2.2 single-node recheck

On 2026-12-17 the Release integration suite ran 237 selected cases against the new MySQL and Oracle direct tenants.
It recorded 218 passes, 14 failures, and 5 skips. Ten failures were Oracle client character-set initialization,
one was the prepared `SELECT CURSOR` column, two were Oracle VIEW/SYNONYM permissions, and one was MySQL catalog
permissions. The five skips were limitation markers. Separate probes used business accounts and tenant administrators
where needed, and confirmed cleanup of the test objects.

| Capability | Verified result and boundary |
| --- | --- |
| Oracle cursor columns and `RECORD` | Prepared `SELECT CURSOR(...)` returned `902/HY000` in .NET and Connector/J 2.4.14. PL `REF CURSOR` output passed separately. Package-local scalar `RECORD` exposes the top-level parameter but no field layout for binding. A cursor member makes the package `INVALID`. `ALL_ARGUMENTS.CHAR_LENGTH` is rejected with `904/42S22` in both clients. |
| Oracle types and character sets | The nested-table type can be created. The tested persistent-column DDL with a storage clause returned `900/42000` under DBA, and NCLOB column DDL returned `902/HY000`. XMLTYPE string reads and writes passed, and PL OUT and INOUT remain rejected with `600/0A000` and `600/42000` respectively. Ordinary Oracle client initialization returned `900/42000` for SJIS, Big5, EUCKR, CP932, UJIS and EUCJPMS. The existing MySQL and Oracle national character-set results remain scoped to their tested paths. |
| Oracle `SYS.ANYDATA` | Both account types could extract `SYS.NUMBER` from `CONVERTNUMBER(1).GETTYPENAME()` as a scalar. Connector/J received server error `600` when selecting the object itself, including both text and Prepare. Direct object binding and decoding have no accepted contract. |
| MySQL `SPARSEVECTOR` and zero DATE | Sparse column DDL, SQL literal and prepared String writes, and independent text and prepared reads passed. Sparse results use `CHAR` metadata and `String` values. With the deployment's existing SQL_MODE, `0000-00-00` was stored and read on both paths as `GetFieldValue<OceanBaseDate>()`. `DateTime` conversion rejects zero components. |
| MySQL SRS | Among IDs 0, 4326 and 3857, the catalog returned only 0. Geometry construction with 4326 returned `3548/SR001` in both clients. The SRID 0 contract is covered separately. |
| Account privileges | The Oracle business account received `1031/HY000` creating a view or a private synonym over an owned table. The tenant DBA created both. The MySQL business account received `1142/42000` for `GetSchema("Users")` and `GetSchema("Sequences")`. Both calls succeeded as tenant administrator. |
| Direct protocol and TLS | On 2026-12-17 both modes negotiated `Layer=mysql` when requesting OB20 with trace or standard compression; after the 2026-12-29 client-type identification change, direct 2881 negotiated `Layer=ob20` (see the OB20/trace row below). The endpoint advertised `CLIENT_SSL`, negotiated TLS 1.3, and Connector/J logged in and ran SQL in both modes without server-identity verification. On a 2026-12-23 direct deployment, the first .NET handshake succeeded, but a same-process reconnect was rejected by the server OpenSSL with `ssl_get_prev_session: session id context uninitialized` (TLS `InternalError`). After 0.5.1 disables client TLS session resumption on `net8.0+`, live TLS Mode=Required open/close/reopen, connection/pooling and repeated complex-LOB cases passed. On 2026-12-28, VerifyFull with an explicit CA callback passed both modes sync/async and pooled reopen; wrong-hostname and unrelated-root negatives failed. OS trust-store VerifyFull, mTLS, revocation and rotation remain unverified. |

The verified server and negotiation limits are the compatibility boundary for this deployment. Client development for
these cases resumes only if a supported server path yields new evidence. The isolated anonymous INTERVAL incident,
tenant-native `1295`, ODP or multi-node recovery, and the one-hour soak remained outside this recheck.

## Environment Matrix

The 2026-11-04 recheck logged in to both modes on 4.4.2.2 and completed ordinary/Prepare queries; the
subsequent D-04f2 extension retest was 0/4 and both endpoints stopped answering, so the extension cases stay
quarantined as Skip at P3 and are not rerun automatically. Later basic checks logged in again, returned 1 for
ordinary and explicit Prepare queries, and confirmed the owned tables were absent. That closes connectivity
and object cleanup only, not the extension acceptance or the incident root cause.

| Combination | Historical evidence | Still not accepted |
| --- | --- | --- |
| OceanBase4.4.2.2 MySQL direct, Windows, TLS Disabled | Subsets of CRUD/types/transactions/pool/LOCAL INFILE/batching etc.; each added special has its own record | All versions, all API/load/failure combinations; no promise of native MySQL compatibility |
| OceanBase4.4.2.2 Oracle direct, Windows, TLS Disabled | Subsets of PL output/LOB/complex values/arrays/XA/character sets etc.; real failures are also retained | Server-side/permission and shape failures in the table below, all versions/all combinations; no promise of native Oracle compatibility |
| GB2312/EUCKR client/result mapping | Real 4.4.2.2 roundtrip of MySQL direct client/result and Oracle NCHAR/NVARCHAR2 national; strict CP20936/51949, collation 24/86/19/85 | On the current target, ordinary Oracle client EUCKR is rejected by the server with 900/42000, and Connector/J fails the same sequence, so client changes are skipped as a server limitation; other versions/proxies remain unaccepted |
| CP932/UJIS/EUCJPMS client/result/national mapping | The full official table matches MySQL4.4.2.2 conversion; for each family, MySQL client 2, canonical/alias results 2, and Oracle national 2 succeeded, see D-07f/g/h | Every ordinary Oracle client returns 900/42000 at the third SET results=utf8mb4, and Connector/J matches the same interaction; this does not close other deployments, runtimes, or storage combinations |
| multi-send session/DDL barrier | 4.4.2.2 MySQL/Oracle direct sync/async **4/4**: DDL on an owned connection's NonQuery/follow-up new-column updates, timezone switching through the caller's Scalar and reader, independent storage checks; the safe segment stays pipelined | SET/DDL etc. execute separately, not pipelined in the same group; script success/error/cancel/old types and cache invalidation have separate local evidence; other deployments and cross-platform are unaccepted, see D-08ab |
| XA prepared worker process termination/recovery | 4.4.2.2 MySQL/Oracle direct, Windows/.NET10.0.14, TLS Disabled; rollback before the decision is persisted and commit/rollback after it is persisted × sync/async, **6/6** per mode, plus 1 connection control each; all 12 owned tables/branches/journal directories were cleaned up, see A-02b | The acceptance tool's surviving supervisor retains the owned identity; it did not write a rollback journal when the decision was unrecorded and then start a recovery process; this does not prove total supervisor loss, power failure, a generic coordinator, node/proxy failure, or the complete unknown-outcome matrix |
| MySQL XA PREPARE success receipt lost | 4.4.2.2 MySQL direct, Windows/.NET10, TLS Disabled/no compression/OB20, sync/async **2/2**; the relay held the real complete OK packet and then disconnected, unknown/Broken, one PREPARE, independent Recover with precise rollback, the branch disappeared and uncommitted rows remained invisible; old resources are rejected after disconnect and reopen, owned-table cleanup passed, see A-02c | The connection does not use the pool; this does not prove Oracle DBMS_XA responses, partial receipts, cancel/timeout ordering, node/proxy crashes, other versions/deployments, or the complete XA failure matrix |
| multi-send pending response cancel ledger check | 4.4.2.2 MySQL/Oracle direct, Windows/.NET 10, TLS Disabled/no compression/OB20, sync cancel/timeout and async token/cancel/timeout **10/10**; the relay released the first real OK and held the second, and independent ledger checks confirmed ids 1/2 committed and id 3's next group not sent, see D-08f1 | The second item is unknown-outcome, the connection is Broken, with no automatic replay; cancel does not mean rollback, and it cannot be inferred that the rest of the same group did not execute; a single-upstream relay is not evidence of ODP/HA/node failure, and other break points/deployments remain unaccepted |
| multi-send named OBJECT/collection BLOB/CLOB locator input | 4.4.2.2 Oracle direct sync/async × OBJECT, scalar collection, nested collection × BLOB/CLOB **12/12**: batch constructor + hidden root LOB input, three INSERTs across two groups, a function reading members and an independent connection checking storage | Closes only the batch input-only locator subset; LOB output, OUT/INOUT, cursor, proxy/OB20, and other versions are unaccepted, see D-08ac |
| MySQL INT ARRAY of one to six dimensions | 4.4.2.2 direct sync/async × implicit/explicit Prepare **4/4**; String parameters, independent text/binary per-value read-back, NULL/empty leaf arrays/unequal-length subarrays, see D-12c1 | A two-dimensional top-level `[]` parameter and SQL literal both return `7602/22000`; seven-dimension DDL returns `1235/0A000`; single-level acceptance for the other six element types is in D-12c2, and other nesting/versions and dedicated metadata are unaccepted |
| MySQL remaining single-level ARRAY elements | 4.4.2.2 direct sync/async × implicit/explicit Prepare **4/4**; TINYINT/SMALLINT/BIGINT/FLOAT/DOUBLE/VARCHAR(256), NULL elements/empty/SQL NULL, integer boundaries, Unicode/escapes/control characters, bad input, and independent text/binary storage read-back, see D-12c2; existing INT/VECTOR short regression totals 12/12 | Array metadata is still CHAR/String and output uses the server representation; a FLOAT array formats 16777216 as 16777200 while independent binary ELEMENT_AT still yields 16777216, so lossless text re-binding of arrays cannot be promised; VARCHAR array output preserves raw newlines/NULs and does not fully escape backslashes, so it must not be parsed as JSON. Other nesting/versions and dedicated metadata are unaccepted |
| REF CURSOR reader forward offset FETCH | Oracle4.4.2.2 direct sync/async **12/12**, empty/three rows, Default/SequentialAccess/SingleRow, parent command release and connection reuse; D-03b1 | Explicit reader overload and the parent REF CURSOR offset default are both supported; when the parent option is not enabled, the existing signature still uses ordinary FETCH; real legacy EOF, DEPRECATE_EOF verified locally only; no scroll positioning, the parent command's declared REF CURSOR output can now save an offset default that the reader's explicit bool can override, with page size independent (D-03b2); output plans and array binding for undeclared REF CURSOR are still rejected, other deployments unaccepted |
| MySQL script scalar OUT/INOUT | 4.4.2.2 direct sync/async **2/2**, ordinary/NULL INOUT, OUT, independent binary storage checks, early-read close of the reader, failure prefix/unexecuted suffix, batch script barrier and follow-up updates, see D-02c1 | Client-side variable orchestration; unified publication after success does not mean commit, and later errors retain the executed SQL; Oracle script output, Prepare/cursor, and resource/complex output are still rejected; ReturnValue is accepted per D-02c2, other deployments/versions unaccepted |
| Oracle named complex value INTERVAL members | 4.4.2.2 direct sync/async **10/10**: binary input/PL OUT/INOUT of OBJECT, OBJECT collections and scalar INTERVAL collections, NULL elements/empty and typed NULL collections, precision, and independent storage checks after script text input, see D-04f | Reuses the existing exact provider values and codec; named client constructor input is supported; named OBJECT/nested OBJECT INTERVAL text results have also passed three precisions and sync/async × buffered/sequential **24/24** on the current direct connection, including an independent binary comparison (D-04f3), and other complex text boundaries remain; the anonymous INTERVAL factory and ExecuteArray DML subset are in D-04f1, procedure outputs with scale=-1 and payload containing precision 255 are still safely rejected; no extrapolation to cross-version/deployment or dedicated pipelining acceptance |
| Oracle named BLOB member locator bytes | 4.4.2.2 direct sync/async **2/2** comparison confirms: the root locator is valid and a named member treats the locator bytes as content; an explicit SQL constructor with the root locator works, see D-04g. On `oracle-direct`, client a4 passed BLOB/CLOB × OBJECT/collection/nested-collection × sync/async **12/12** with constructor + hidden root LOB automatic binding; explicit Prepare/PrepareAsync and repeated execution passed **12/12** reusing the same statement; D-04i added explicit Prepare/PrepareAsync sync/async **2/2** for a single, all-Input, no-output StoredProcedure | On the target 4.4.2.2 direct connection sync/async **2/2** recheck, StoredProcedure complex OBJECT locator InputOutput returns `900/42000` for the local OBJECT write-back OUT bind and is not developed per the server/protocol boundary; independent scalar output is in D-04k, independent complex/root LOB/REF CURSOR output in D-04l, the same class of input with independent scalar/resource output in the mixed batch routine barrier in D-04m (36/36), and batch input-only in D-08ac; complex cursor members and multi-statement locators remain out of scope; StoredProcedure is still a session barrier and cross-call caching is not promised; the named writer cannot be opened up alone, nor can this be used to conclude that all other alternative protocols or more complex collection shapes are supported |
| Real TLS/enterprise CA/mTLS/revocation/rotation | TLS 1.3 and JDBC SQL verified on a direct endpoint. After 0.5.1 disables TLS resumption on `net8.0+`, .NET TLS Mode=Required fresh connections, reconnects and pooling passed on the 2026-12-23 deployment. On 2026-12-28, VerifyFull with an explicit CA-backed validation callback passed both modes and sync/async including pooled reopen; a wrong `TLS Server Name` and an unrelated root were rejected | OS trust-store VerifyFull without a callback, mTLS (`REQUIRE X509` account/client certificate), revocation, rotation and `netstandard` asset TLS behavior remain pending |
| Authentication plugin/KDC/credential service | native account direct connection and local client branches | Positive/negative non-native authentication, platform negotiation, actual rotation; Java plugin registration is not proof of an OB deployment |
| OBProxy/ODP, real multi-node, OCP/TNS service | Single-node ODP 4.4.1.0 at `172.16.2.101:2883` negotiated OB20 in both modes with backend zlib:6; local routing checks cover client-side behavior | Real discovery service, multi-node/node/proxy failure, backend reset/migration; a single ODP node or relay is not HA |
| Standard compression | Falls back per Java when CLIENT_COMPRESS is not declared, and succeeds; both direct and ODP endpoints do not advertise it | Actual compressed frames, corruption/cancel/proxy/TLS combinations |
| OB20/trace | Through ODP 4.4.1.0, both modes negotiated Layer=ob20 after sending the client-type attribute; text, prepared and large results passed. With ODP `enable_full_link_trace=true` and `SET ob_enable_show_trace=on`, trace profiles negotiated enabled modern trace, sent trace extra-info write frames, and ODP `obproxy_trace.log` recorded `oceanbase_dotnet` and `ob_proxy` spans sharing a trace_id. On 2026-12-29 direct 2881 also negotiated Layer=ob20 and enabled modern trace in both modes with the same attribute (`Ob20Tests` 6/6 on direct OB20/trace profiles) | OCP collector, Show Trace result-row presentation (the driver path returned zero rows while obclient displayed the tree), and client-facing compressed OB20 remain unverified or unsupported |
| .NET assets/platform | Historical 48/48 live-database record for the five assets and the public package selected by the actual Windows host | Non-Windows live database, full API/ORM; netstandard loaded through a host is not an independent runtime |

## Current server assumptions and development freeze

The real-database profiles cover direct MySQL and Oracle tenants on OceanBase 4.4.2.2 and a single-node ODP 4.4.1.0
listener (`172.16.2.101:2883`) configured with `server_protocol=OceanBase 2.0`, `compression_algorithm=zlib:6`,
`enable_ob_protocol_v2_with_client=true` and `enable_full_link_trace=true`. The integration baseline uses TLS Disabled.
The deployment also supports a separate TLS handshake and JDBC SQL probe. Multi-node/OCP/TNS,
client-facing compressed OB20, actual `CLIENT_COMPRESS` frames, OCP/collector, Show Trace result-row presentation and
non-native authentication/KDC profiles remain unavailable or unverified.

On 2026-12-28, the driver's `Use OB20=true` path sent `__mysql_client_type=__ob_libobclient` with the OB2.0
`__proxy_capability_flag`. Diagnostic probes in both modes negotiated `Layer=ob20`; ODP logs showed
`server_support_ob_v2=true`, `server_support_ob_v2_compress=true` and `server_support_compressed_mysql=false`.
Integration runs through ODP passed `Ob20Tests` 6/6 across four selected profiles (text/prepared OB20 for two plain
OB20 and two trace profiles, plus the two trace cases), `CompressionTests` fallback 4/4, and large-result probes
returned 300000 MySQL characters and 20000 Oracle characters intact. ODP applies zlib:6 toward observer; the driver's
client-facing OB20 frames are uncompressed.

After enabling ODP `enable_full_link_trace=true` (persisted in `/opt/obproxy-start.sh` and verified after restarting
ODP), both trace profiles negotiated `Layer=ob20` with `FullLinkTraceEnabled=true` and `ModernTraceFormat=true`. With
`SET ob_enable_show_trace=on`, the integration test required outgoing OB20 frames carrying trace extra-info and
observed them; ODP `obproxy_trace.log` contained `oceanbase_dotnet` driver spans and `ob_proxy` spans sharing a
trace_id. On 2026-12-29 the direct listener at 2881 also negotiated `Layer=ob20` with enabled modern trace in both
modes, and `Ob20Tests` passed 6/6 on direct OB20/trace profiles. OCP/collector deployment and presenting
show-trace extra-info as `SHOW TRACE` result rows remain untested or unimplemented.

On 2026-12-28, direct TLS `VerifyFull` with an explicit private-CA callback passed both modes and sync/async, including
pooled close/reopen (`TlsValidationTests` 12/12 with negative wrong-name and untrusted-root cases). The CA was not
installed in the Windows trust store, and no `REQUIRE X509` account or client certificate was configured; OS trust
store, mTLS, revocation/rotation and `netstandard` runtime TLS remain open.

On 2026-12-29, re-validation against the same deployment found and fixed three ODP interoperability gaps:
ODP answers `COM_PING` with a bare zero-status OK and marks some OB20 responses with the informational
`TXN_FREE_ROUTE` flag (`0x20`). The driver no longer treats either as a broken session, so idle pooled sessions
reuse the same physical session through ODP (`IdentityGateTests`, `PoolConfigurationTests`, `PoolReaderLeaseTests`,
`PoolIsolationTests` and `PoolStressTests` passed 32/32 on the four ODP profiles; an open/close probe ran 200
cycles per profile with zero new sessions and zero discards). ODP also sets the OB20 `LAST` flag on each frame
flushed for an Oracle PrepareExecute multi-result response; the driver now lets the MySQL response terminator
bound the exchange, so an early LAST within the same response no longer breaks the connection.
`RefCursorTests` and the related pool resource-isolation cursor case passed 21/21 in three consecutive runs, and
a 100-iteration REF CURSOR loop probe passed. Standard `CLIENT_COMPRESS` remains fallback, OCP collector
and Show Trace result rows remain open.

Therefore development and fixes for the following items are frozen until the corresponding real server endpoints, versions, and positive/negative acceptance data are provided:

| Item | Current evidence | Development decision |
| --- | --- | --- |
| TLS/mTLS/enterprise CA/revocation/rotation | Direct endpoint supports TLS. On 2026-12-23, `.NET` TLS Mode=Required passed; on 2026-12-28, VerifyFull with an explicit CA callback passed both modes sync/async and pooled reopen, with wrong-name and untrusted-root negatives rejected | Keep OS trust-store VerifyFull, mTLS, revocation and rotation as opt-in deployment acceptance; do not treat Required or a callback pass as OS trust-store identity verification |
| OB20/trace/standard compression | ODP 4.4.1.0 with OceanBase 4.4.2.2: both modes negotiated `Layer=ob20` with backend zlib:6 and passed OB20 text/prepared/large-result checks; full-link trace negotiated enabled modern trace, emitted trace extra-info frames and reached ODP trace logs. On 2026-12-29 direct 2881 also negotiated `Layer=ob20` and modern trace in both modes (`Ob20Tests` 6/6 on direct profiles); standard compression remains fallback because neither endpoint advertises `CLIENT_COMPRESS` | Keep fallback as the deployed standard-compression behavior; OCP collector, Show Trace result rows and client-facing compressed OB20 remain deployment-gated |
| OBProxy/ODP/multi-node/OCP/TNS/backend migration | Single-node ODP 4.4.1.0 verifies OB20 with backend zlib:6; no discovery, multi-node or failover profile; the local relay verifies client routing only | Keep HA, discovery, backend reset/migration and OCP/TNS deployment-gated; a single ODP node is not upgraded to HA conclusions |
| Non-native authentication, KDC, credential rotation | Currently only native account direct connections; no plugin/KDC endpoint is provided | Not developed for now; the existence of the Java SPI does not count as an OceanBase deployment capability |
| Additional character sets | D-07e added CP850/HP8/MacRoman and SWE7 results; D-07f/g/h added strict CP932/UJIS/EUCJPMS mappings and the specified success subsets | Only per-item evidenced success subsets are closed; the Java-matched failures of ordinary Oracle SJIS/Big5/EUCKR/CP932/UJIS/EUCJPMS are retained, and other deployments stay frozen |

## Unclosed failures and assumptions

| Mode/item | Historical conclusion | Handling boundary |
| --- | --- | --- |
| Oracle SJIS/Big5 initialization | Independently reproduced with Java as 900 | The failure is retained and not written up as all character sets being usable |
| Oracle nested-table column | Historical Java probe returned `600/0A000`. The new persistent-column DDL with a storage clause returned `900/42000` as DBA | Type creation is verified. The tested persistent-column forms remain limited by the server |
| Oracle SELECT CURSOR column | prepared902/HY000 also reproduced with Java; the text value shape does not match four-byte parsing | Column metadata or PL OUT success is not treated as passing value decoding |
| Oracle VIEW/SYNONYM | CREATE returns `1031/HY000` as the business account and succeeds as tenant DBA | DDL discovery coverage depends on the account's actual grants |
| Oracle binary named TZ | Non-empty region name returns 1882, and Java server-prepare also fails | A numeric offset/text pass cannot substitute for a binary region name |
| Oracle long NUL script | A 12003-character multi-statement passes; a larger double SELECT times out in .NET/Java | Length and path limits are retained; a timeout may occur after sending |
| MySQL TIME extreme fractional seconds | Storage of ±838:59:59.999999 truncates to whole seconds; strict text returns 1292 while binary still truncates and succeeds | No promise that both paths convert identically, and no silent client-side truncation |
| Native prepare1295 | Verified against actual storage after injecting a rejection through the relay | Proves only the client fallback branch; the tenant's native 1295 was not reproduced |
| ChangeDatabase/special endpoints | Missing configurations such as alternateDatabase, a dedicated unsupported auth/disabled-autocommit endpoint, and real OB20/trace | The configuration skips stay open and cannot be counted as passed |

The 2026-10-28 all-direct recheck snapshot is **625 passed, 12 failed, 6 configuration skips, 643 items in total**;
this is the result for that run's selection and code, not the current project test total or a current overall pass claim.
Later single-module successes cannot automatically close all 12 failures, and the 6 items from before the UTF8MB3 fix are no longer listed as current defects.
The historical SecurityTests suite of 671 items was not fully executed in that run, only the special 11/11; this is not a current security-suite pass count.

## Evidence index

The current entry points are only this page, the [feature matrix](obconnector-dotnet-progress.md), the [gap matrix](obconnector-dotnet-completeness.md),
and the [acceptance criteria](acceptance-criteria.md). Process logs and stage snapshots have been removed from the
repository, so they cannot become a separate feature or completion-rate entry point; the [security test entry](../tests/OceanBaseConnector.SecurityTests/README.md) is retained.

Full resource interleaving/long-running stress, every send/execute/cancel point of unknown outcomes, ambient in-doubt/manager crashes,
other XA crash points/server/proxy recovery, and cross-version/cross-platform/release review remain open. See the [gap matrix](obconnector-dotnet-completeness.md).
