# Schema catalog API

`OceanBaseConnection.GetSchema()` returns `MetaDataCollections`. Collections are available on all five assets; net8.0/net9.0/net10.0 also override `GetSchemaAsync`. An open, idle connection is required even for static metadata. Calls use the current local transaction and the connection command timeout; asynchronous calls honor cancellation. An active reader/XA/ambient restriction is enforced by the ordinary connection and command lifecycle.

## Collections and restrictions

Oracle mode advertises 20 collections; MySQL mode advertises 18, excluding Types and Synonyms. Collection names are case-insensitive. Query `Restrictions` for `CollectionName`, `RestrictionName`, `RestrictionDefault` (DBNull, meaning unrestricted) and the one-based `RestrictionNumber`. `MetaDataCollections` reports each collection's restriction count and identifier parts.

| Collection | Ordered restrictions | Result and mode boundary |
| --- | --- | --- |
| MetaDataCollections | None | CollectionName, NumberOfRestrictions and NumberOfIdentifierParts; no query |
| DataSourceInformation | None | Product/version and existing provider information; no query |
| DataTypes | None | Mode-aware CLR/provider mappings, precision/scale, creation templates and conditional codec support; no query |
| Restrictions | None | Restriction descriptions; no query |
| Tables | Catalog, Schema, Table, TableType | TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE; includes tables and views |
| Columns | Catalog, Schema, Table, Column | Column identity, original type/default/precision fields and additional declaration/generation metadata described below |
| Procedures | Catalog, Schema, Routine, RoutineType, Package | Existing routine/package/overload/subprogram identity |
| ProcedureParameters | Catalog, Schema, Routine, Parameter, Package | Existing top-level parameter direction, position, type identity and precision metadata |
| Views | Catalog, Schema, View | Same four identity/type columns as Tables, with TABLE_TYPE=VIEW; does not retrieve view definition SQL |
| Indexes | Catalog, Schema, Table, Index | TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, INDEX_SCHEMA, INDEX_NAME, INDEX_TYPE, IS_UNIQUE |
| IndexColumns | Catalog, Schema, Table, Index, Column | First five Indexes identity columns, COLUMN_NAME, ORDINAL_POSITION, SORT_ORDER, PREFIX_LENGTH, COLUMN_EXPRESSION |
| Keys | Catalog, Schema, Table, Constraint, ConstraintType | TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, CONSTRAINT_SCHEMA, CONSTRAINT_NAME, CONSTRAINT_TYPE; PRIMARY KEY and UNIQUE constraints |
| Constraints | Catalog, Schema, Table, Constraint, ConstraintType | Same columns as Keys, including FOREIGN KEY and CHECK when reported by the dictionary |
| ConstraintColumns | Catalog, Schema, Table, Constraint, Column | Table and constraint identity, COLUMN_NAME and ORDINAL_POSITION; column availability follows server dictionary |
| ForeignKeys | Catalog, Schema, Table, Constraint | Table/constraint identity, REFERENCED_TABLE_CATALOG, REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME, REFERENCED_CONSTRAINT_SCHEMA, REFERENCED_CONSTRAINT_NAME, UPDATE_RULE, DELETE_RULE |
| ForeignKeyColumns | Catalog, Schema, Table, Constraint, Column | Table/constraint identity, COLUMN_NAME, ORDINAL_POSITION, REFERENCED_TABLE_CATALOG, REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME |
| Types | Catalog, Schema, Type, TypeCode | Oracle only: TYPE_CATALOG, TYPE_SCHEMA, TYPE_NAME, TYPE_CODE, ATTRIBUTE_COUNT, METHOD_COUNT, SUPER_TYPE_SCHEMA, SUPER_TYPE_NAME |
| Sequences | Catalog, Schema, Sequence | SEQUENCE_CATALOG, SEQUENCE_SCHEMA, SEQUENCE_NAME, MINIMUM_VALUE, MAXIMUM_VALUE, INCREMENT, CACHE_SIZE, LAST_NUMBER, CYCLE_FLAG, ORDER_FLAG |
| Users | User, Host | USER_NAME, HOST; Host identifies MySQL accounts and is DBNull for Oracle |
| Synonyms | Catalog, Schema, Synonym | Oracle only: SYNONYM_CATALOG, SYNONYM_SCHEMA, SYNONYM_NAME, OBJECT_CATALOG, OBJECT_SCHEMA, OBJECT_NAME, DB_LINK |

Types describes server named object/collection types; DataTypes separately describes built-in CLR/provider mappings and supported complex shapes. Use the separate command parameter-derivation API below to build command parameters from routine metadata.

## Column metadata and completeness

Starting with OceanBaseConnector 0.3.0, `Columns` has 23 fields. The first twelve
retain their names, ordinals, CLR types and meanings: TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME,
ORDINAL_POSITION, COLUMN_DEFAULT, IS_NULLABLE, DATA_TYPE,
CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, DATETIME_PRECISION.
ORDINAL_POSITION and the three precision/scale fields are System.Int32;
CHARACTER_MAXIMUM_LENGTH is System.Int64; the other original fields are
System.String. COLUMN_DEFAULT remains raw directory data, **not** a promise
of DDL-ready SQL. Existing exact, parameterized restrictions are unchanged.

The following fields are appended. All allow DBNull. Boolean fields use
true/false/DBNull; there is no default false value.

| Field | CLR type | Meaning |
| --- | --- | --- |
| TYPE_DECLARATION | System.String | Complete type declaration when public directory components suffice; otherwise DBNull. Does not include default/generation clauses, column collation or comments. |
| IS_IDENTITY | System.Boolean | Established auto-increment/identity status, or DBNull when unknown. Does not describe identity mode or options. |
| IS_COMPUTED | System.Boolean | Established generated-column status, or DBNull when unknown. |
| COMPUTED_EXPRESSION | System.String | Generated expression without an AS clause, or DBNull for absent/unavailable information; inspect IS_COMPUTED. |
| IS_STORED | System.Boolean | True for stored generation, false for virtual generation, DBNull for ordinary columns or unknown storage. |
| HAS_DEFAULT | System.Boolean | Established presence/absence of a default clause, or DBNull when unknown. |
| DEFAULT_VALUE_SQL | System.String | Reliable default SQL without DEFAULT, or DBNull for absent/unavailable SQL; inspect HAS_DEFAULT. |
| HAS_ON_UPDATE | System.Boolean | Established presence/absence of ON UPDATE behavior, or DBNull when unknown. |
| ON_UPDATE_SQL | System.String | Update expression without ON UPDATE, or DBNull for absent/unavailable SQL; inspect HAS_ON_UPDATE. |
| COLLATION_NAME | System.String | Column collation when supplied by the directory; otherwise DBNull. |
| COLUMN_COMMENT | System.String | Directory comment. A known empty string stays empty; SQL NULL/unavailable information stays DBNull. |

The presence flag and its corresponding expression have four valid states:

| Flag | SQL/expression | Interpretation |
| --- | --- | --- |
| false | DBNull | Confirmed absent |
| true | Nonempty SQL text | Present; expression recovered |
| true | DBNull | Present; expression unavailable/incomplete |
| DBNull | DBNull | Presence unknown/incomplete |

A consumer must not treat the last two states as absence. A quoted empty-string
SQL literal is nonempty metadata text; an empty directory placeholder is not a
recovered expression. When an authoritative expression establishes generation,
IS_COMPUTED is true even if the storage flag is unavailable. Consumers must
also check required storage/identity details separately.

### Mode-specific sources and limits

MySQL reads public INFORMATION_SCHEMA.COLUMNS. TYPE_DECLARATION preserves
COLUMN_TYPE, including dimensions, unsigned/zerofill, fractional precision and
enum/set members. Recognized EXTRA tokens establish auto increment, virtual or
stored generation and ON UPDATE CURRENT_TIMESTAMP, including precision. The
implementation handles combined tokens such as INVISIBLE; unrecognized tokens
leave unestablished flags unknown. GENERATION_EXPRESSION supplies computed SQL.

For an established ordinary MySQL column, a non-NULL COLUMN_DEFAULT establishes
HAS_DEFAULT=true. DEFAULT_VALUE_SQL is currently reconstructed only for numeric
literal text on numeric types and the catalog's CURRENT_TIMESTAMP marker on
TIMESTAMP/DATETIME with known fractional precision. String, binary and other
ambiguous defaults remain present but incomplete. The implementation does not
depend on EXTRA containing DEFAULT_GENERATED and does not guess whether text
such as uuid() is a string literal or an expression. A NULL COLUMN_DEFAULT does
not distinguish no default from explicit DEFAULT NULL, so HAS_DEFAULT stays
DBNull. A generated column has HAS_DEFAULT=false: its generated expression is
not published as a default clause.

Oracle keeps ALL_TAB_COLUMNS as the row source and joins public ALL_TAB_COLS
and ALL_COL_COMMENTS by owner/table/column. It combines actual DATA_LENGTH,
CHAR_LENGTH, CHAR_USED, DATA_PRECISION and DATA_SCALE for CHAR/VARCHAR/VARCHAR2
BYTE/CHAR, national characters, RAW/UROWID, NUMBER and FLOAT declarations.
NUMBER(*,s) and negative scales are retained. Already dimensioned TIMESTAMP
zone/precision and INTERVAL strings are preserved; incomplete or unsupported
declarations remain DBNull. Numeric precision is never reused as a RAW length.

In the inspected OceanBase v4.4.2_CE dictionary, VIRTUAL_COLUMN='YES' establishes
virtual generation and DATA_DEFAULT supplies its expression. **NO does not
establish an ordinary column**: the view tests only the virtual-generation flag,
not the stored-generation flag. Such columns retain IS_COMPUTED=DBNull and
unknown default metadata, even when DATA_DEFAULT is non-NULL. IDENTITY_COLUMN
is a constant NULL in that source baseline, so identity is unknown; a supplied
YES/NO value is respected without copying Java's hard-coded NO. Oracle ON UPDATE
status remains unknown. COLLATION is also constant NULL in this source baseline.
Consequently, this release does not promise complete Oracle reverse engineering.

If the extended query fails with a known unknown-column/invalid-identifier
response (MySQL 1054 or Oracle 904), Columns makes one attempt with the original
directory projection and NULL supplemental fields. Existing identifiers and
filters, transaction/session ownership and command timeout are retained.
The old twelve fields remain available; supplemental facts that can no longer
be established stay DBNull. A failure of the original projection propagates.
Permission/missing-object errors, connection failures, cancellation, malformed
responses and other errors do not trigger this fallback. Error messages remain
redacted under the existing exception contract.

These are Connector API field conventions, not new OceanBase server fields.
No EF dependency, server/Java/protocol change, internal __ALL_* access, per-table
DDL query, SHOW CREATE/DBMS_METADATA parser or identity-option discovery is
included. Appending fields preserves named access and original ordinals;
consumers requiring exactly twelve fields must update their shape checks.

### Public consumer example

```csharp
using System;
using System.Data;
using OceanBaseConnector;

// connection is already open; owner is an exact directory identifier.
string?[] restrictions = connection.CompatibilityMode == OceanBaseCompatibilityMode.MySql
    ? new string?[] { owner, null, tableName, null }
    : new string?[] { null, owner, tableName, null };
using var columns = await connection.GetSchemaAsync("Columns", restrictions, cancellationToken);
foreach (DataRow column in columns.Rows)
{
    var declaration = column.Field<string>("TYPE_DECLARATION")
        ?? throw new NotSupportedException("Column type metadata is incomplete.");
    foreach (var pair in new[] {
        (Flag: "IS_COMPUTED", Sql: "COMPUTED_EXPRESSION"),
        (Flag: "HAS_DEFAULT", Sql: "DEFAULT_VALUE_SQL"),
        (Flag: "HAS_ON_UPDATE", Sql: "ON_UPDATE_SQL") })
    {
        bool? present = column.Field<bool?>(pair.Flag);
        if (present == null || present == true && column.IsNull(pair.Sql))
            throw new NotSupportedException("Column behavior metadata is incomplete.");
    }
    if (column.IsNull("IS_IDENTITY") ||
        column.Field<bool?>("IS_COMPUTED") == true && column.IsNull("IS_STORED"))
        throw new NotSupportedException("Column generation metadata is incomplete.");
    // Map declaration and established behavior, or explicitly reject unsupported SQL/options.
}
```

The same result contract applies to synchronous GetSchema. This example rejects
unknown metadata intentionally; it does not imply that every complete behavior
is supported by a particular EF provider. Identity options require a separate
policy because this API does not recover them.

The [investigation](column-metadata-investigation.md) pins Java/server source
evidence. Loopback/consumer tests are local evidence. The opt-in integration
test ExtendedColumnMetadataPreservesDeclarationsAndGeneration creates only its
registered temporary table and uses existing cleanup. No new server version is
accepted by these source changes; the current safe-profile connection attempts
failed before directory SQL with a protocol error.

## Parameter derivation

OceanBaseCommand.DeriveParameters(string? overload = null), DeriveParametersAsync(CancellationToken cancellationToken = default), and DeriveParametersAsync(string? overload, CancellationToken cancellationToken = default) are available on all five assets. See the [API contract](obconnector-dotnet-architecture-design.md#routine-parameter-derivation) for qualified names, Oracle overload selection, cancellation and publication rules.

Derivation requires CommandType.StoredProcedure and an open idle connection, resolves a unique visible routine signature and reads its arguments without executing the target. It uses the current transaction, one reserved session and the parent command's per-query timeout and cancellation. Success replaces existing parameters with fresh DBNull-valued parameters; failure does not publish a partial signature. Collection membership changes are checked atomically; arbitrary concurrent edits of parameter properties are not covered. Public GetSchema result shapes are unchanged. Derivation itself does not add procedure execution or remove existing Oracle PrepareExecute/type restrictions. MySQL execution has a separate [procedure contract](obconnector-dotnet-architecture-design.md#mysql-stored-procedures).

Oracle routine names may use quoted one-, two-, or three-part identifiers; quoted case is preserved while directory restrictions remain exact. The current real-profile coverage includes a quoted package and procedure name in both synchronous and asynchronous derivation.

| Metadata | Derived representation and limits |
| --- | --- |
| Direction/order/names | IN/OUT/INOUT and function RETURN map to ParameterDirection; contiguous ordinals are required. The synthetic return name is RETURN_VALUE unless a real formal label collides under OrdinalIgnoreCase; it then uses the first available RETURN_VALUE_1, RETURN_VALUE_2, etc. Real formal labels are never renamed. Identify the return by ParameterDirection.ReturnValue or its first ordinal. Oracle argument labels retain exact catalog spelling, including quoted formal names, and bind positionally through StoredProcedure. Labels must be nonempty, strict UTF-8 within 512 bytes and free of control characters. Oracle duplicates use Ordinal comparison; MySQL duplicates remain OrdinalIgnoreCase. Real duplicate labels fail under the mode-specific comparison; synthetic return-name collisions are resolved before atomic publication. Text bind syntax retains its separate unquoted-name rules. |
| MySQL integers | Signed/unsigned provider types follow DTD_IDENTIFIER; ZEROFILL implies unsigned. TINYINT(1) follows the session TreatTinyAsBoolean policy. Fractional dimensions, inconsistent or unknown declarations fail. |
| MySQL DECIMAL/NUMERIC | Precision <=65 and scale 0..30, consistent with DTD and precision. Unsigned decimal has no supported declaration representation and fails. |
| MySQL FLOAT/DOUBLE/REAL, YEAR, BIT | Plain floating types map to Single/Double; unsigned and dimensioned floating declarations fail because the current API/codec cannot preserve their constraints. YEAR accepts the ordinary declaration or (4); other dimensions/attributes fail. BIT(1..64) retains its width in Size. |
| MySQL strings/binary/temporal | Character lengths use character count; binary lengths use octets and must fit Size. JSON, DATE, DATETIME/TIMESTAMP and TIME use existing provider types; fractional seconds are limited to 6. |
| Oracle numeric/temporal | NUMBER/DECIMAL/NUMERIC/INTEGER use Decimal and nullable precision/DecimalScale; an unconstrained NUMBER directory row with precision NULL and scale -85 is normalized to unknown DecimalScale while raw schema metadata remains -85; declared NUMBER scales remain -84..127. BINARY_FLOAT/DOUBLE, PLS_INTEGER/BINARY_INTEGER, DATE, TIMESTAMP/TZ/LTZ and intervals use existing mappings and precision limits. Unsupported variants fail. |
| Oracle FLOAT/NUMBER_FLOAT | Plain directory names accept binary precision1..126 or NULL/-1, and variable scale NULL/-85/-1. Derived Decimal parameters retain Precision0 and undeclared scale, binding through NUMBER246; server FLOAT declarations apply coercion/rounding. Dimensioned DATA_TYPE strings and other precision/fixed-scale shapes fail. |
| Oracle text/binary/LOB/cursor | VARCHAR2/VARCHAR/CHAR, NCHAR/NVARCHAR2, RAW, BLOB/CLOB and output/return REF CURSOR map to existing provider types. Character length and binary octet length remain distinct. Input/InputOutput cursor remains unsupported. |
| Oracle named types | OBJECT/TABLE/VARRAY load the existing descriptor on the same reserved session/transaction. Incomplete TYPE_OWNER/TYPE_NAME pairs, package-local PL/SQL RECORD types and existing unsupported complex members fail. Package-local rows remain visible through `ProcedureParameters`; they have no schema descriptor that can be safely reused as a named OBJECT. |

NULL DATA_TYPE rows are retained for validation; they cannot silently become an empty signature. Missing or duplicate argument positions, inconsistent identity and unsupported attributes fail with original parameters retained. Permission errors propagate with their server code/SQL state. This uses INFORMATION_SCHEMA.ROUTINES/PARAMETERS or ALL_PROCEDURES/ALL_ARGUMENTS plus existing named-type queries. Local protocol and consumer evidence does not establish actual directory privileges, server parsing, version differences or OBProxy compatibility.

Package-local RECORD field derivation accepts the shared scalar complex layouts; `TIMESTAMP WITH TIME ZONE` and `TIMESTAMP WITH LOCAL TIME ZONE` RECORD fields are explicitly rejected because the complex member layout has no time-zone representation.

Oracle IN/OUT and INOUT normalize to INOUT. Public ProcedureParameters retains raw
FLOAT/NUMBER_FLOAT names and numeric metadata. Derivation first omits CHAR_LENGTH;
only the five Oracle character families query it separately, requiring an otherwise
identical signature. Character Size never falls back to DATA_LENGTH bytes. Servers
without CHAR_LENGTH can therefore derive numeric signatures, while character
signatures still fail with the original server error and preserve existing parameters.

## DataTypes and CLR mappings

`GetSchema("DataTypes")` is static provider metadata for the authenticated compatibility mode. It uses no directory query, takes no restrictions, and returns a fresh invariant-culture table. It retains the normal open/idle, ambient/XA and cancellation guards. It advertises codec-supported canonical declarations and representation variants, not every SQL alias, character set or server-version feature. DBNull represents a database NULL value; it is not a separate SQL column declaration in this collection.

The standard columns are TypeName, ProviderDbType, ColumnSize, CreateFormat, CreateParameters, DataType, IsAutoIncrementable, IsBestMatch, IsCaseSensitive, IsFixedLength, IsFixedPrecisionScale, IsLong, IsNullable, IsSearchable, IsSearchableWithLike, IsUnsigned, MaximumScale, MinimumScale, IsConcurrencyType, IsLiteralSupported, LiteralPrefix, LiteralSuffix and NativeDataType. Additional columns make conditional and provider-specific support explicit:

| Columns | CLR column type and meaning |
| --- | --- |
| TypeName, CreateFormat, CreateParameters, DataType, LiteralPrefix, LiteralSuffix, NativeDataType | String. DataType is the CLR full name, not a Type object. CreateFormat is an invariant composite-format declaration template; CreateParameters names its ordered arguments. Missing templates/literals are DBNull. |
| ProviderDbType | Int32 corresponding to the existing OceanBaseDbType enum; it can be assigned to OceanBaseParameter.OceanBaseDbType. This is not a wire type code or System.Data.DbType value. |
| ColumnSize | Int64: maximum decimal digit precision for numeric rows, bit width for BIT, four digits for YEAR and one Boolean digit for TINYINT(1). Unestablished server string/binary/LOB/temporal lengths stay DBNull. |
| MinimumScale, MaximumScale | Int16. Decimal scale or temporal/interval fractional precision; integer/YEAR scale is zero. Bounds do not remove the precision/scale relationship in ResultTypeCondition. |
| MinimumPrecision, MaximumPrecision | Int32. Decimal precision bounds, fixed numeric digit capacity, or Oracle interval leading precision. They are not integer display-width arguments or varchar lengths. |
| ProviderSpecificDataType | String CLR full name for provider-specific reader values. This remains OceanBaseDecimal for both decimal representations, OceanBaseTimestamp for both Oracle TIMESTAMP representations, and OceanBaseDate/OceanBaseDateTime for MySQL date families. |
| IsSupportedForParameters, IsSupportedForResults, RequiresTypeName | Boolean. Parameter support remains subject to ordinary value, direction, mode and session validation; a true flag does not promise every execution shape. |
| RequiredFeatures, ParameterDirections, ResultTypeCondition | String. Session/negotiation/encoding/layout requirements, a restricted parameter-direction set when applicable, and conditions selecting the normal reader CLR representation. Unneeded conditions are DBNull. |
| All Is* columns | Boolean or DBNull when unknown. IsNullable describes the type, not a particular column constraint. Searchability, collation case rules, fixed precision/scale, native identifiers and most auto-increment policy are deliberately not inferred. IsBestMatch is a CLR mapping preference, not a server capability guarantee. |

Canonical MySQL declarations include signed/unsigned TINYINT, SMALLINT, MEDIUMINT, INT and BIGINT; DECIMAL and DECIMAL UNSIGNED; FLOAT/DOUBLE; CHAR/VARCHAR/TEXT; BINARY/VARBINARY/BLOB; TINYTEXT/MEDIUMTEXT/LONGTEXT and TINYBLOB/MEDIUMBLOB/LONGBLOB; DATE/DATETIME/TIMESTAMP/TIME; YEAR, BIT and JSON. TINYINT(1) has a Boolean mapping row only when TreatTinyAsBoolean is enabled. Unsigned/narrow/alias variants do not replace the preferred signed/general CLR mapping. MySQL BLOB uses byte[]/OceanBaseDbType.Binary, while Oracle BLOB uses a session-bound OceanBaseLob/OceanBaseDbType.Blob.

Both compatibility modes expose a `JSON` row with `OceanBaseDbType.Json` and CLR `string`. Input parameters carry JSON text through ordinary string binding. The server validates and converts the text at the target column. Use `IsDBNull` to distinguish SQL NULL from the text `null`.

Oracle declarations include NUMBER, BINARY_FLOAT/BINARY_DOUBLE, DATE, TIMESTAMP and its timezone variants, CHAR/VARCHAR2/NCHAR/NVARCHAR2, RAW, BLOB/CLOB, both interval families, OBJECT, ARRAY and REF CURSOR. OBJECT/ARRAY rows describe supported complex codecs: obtain an OceanBaseComplexType descriptor before binding, and use the supported binary protocol/member layouts. OBJECT needs a named type; ARRAY can use a named collection or the existing supported anonymous scalar-array descriptor. Binary named and anonymous complex results may expose BLOB/CLOB members as session-bound OceanBaseLob handles when Use Lob Locators is negotiated. Named object/collection LOB inputs accept content payloads (`byte[]` for BLOB, `string` for CLOB), locator handles, and mixed values where locator members expand through constructors; anonymous scalar arrays accept matching OceanBaseLob handles. Complex locator INOUT, cursor members and multi-statement locator expansion remain unsupported. They do not provide generic CREATE TYPE DDL.

MySQL also lists ENUM/SET using the existing String provider identity and label-list creation
templates `ENUM({0})`/`SET({0})`; the argument is SQL-quoted labels, not a length. Reported result
codes247/248 retain binary-collation bytes or strict text without parsing label lists. Accepting these
wire codes in either mode does not add Oracle SQL declarations. MySQL GEOMETRY result code255 returns
opaque bytes regardless of collation. `DataTypes.GEOMETRY` retains the Binary provider identity and
now reports parameter support: `DbType.Binary` / `OceanBaseDbType.Binary` carries the complete result
bytes back to a spatial column (four-byte little-endian SRID followed by WKB), using the existing
length-encoded BLOB parameter wire. Plain WKB from `ST_AsBinary` excludes the SRID prefix and cannot
be used as this raw value without a server constructor such as `ST_GeomFromWKB`. Geometry validity
and SRS availability are checked by the server. No client GIS model, coordinate conversion or SRID
rewriting is added. Routine geometry/spatial subtype arguments derive Binary with Size=0; outputs
retain raw bytes. Creation/literal hints for GEOMETRY itself remain unspecified/false; existing Binary
hex fallback is tested when assigned to a GEOMETRY column. The target profile currently has only
SRID=0 in its SRS catalogue; nonzero SRIDs remain unverified. See D-06 in the
[single development roadmap](obconnector-dotnet-missing-features-roadmap.md) for evidence and limits.

Oracle ROWID/UROWID result code209 uses String and strict session UTF-8, independent of its reported
collation. Existing result metadata remains `ROWID` / ProviderType.String, preserving identifier text
and wire length. The result-only `DataTypes.ROWID` row retains that identity. `DataTypes.UROWID` adds
the explicit `OceanBaseDbType.Urowid` parameter identity (`DbType.String`): non-NULL string inputs
use type209 with length-encoded base64 text; null/DBNull uses type6. The server validates the ID.
Precision/Scale must be zero; Size is a hint and never truncates. MySQL mode, non-string inputs and
client literal/fallback are rejected. Oracle ROWID/UROWID routine arguments derive this explicit
parameter type; OUT/INOUT/ReturnValue and RETURNING require PrepareExecute. Result metadata does not
change to the new parameter enum. Acceptance and remaining limits are tracked in the
[single development roadmap](obconnector-dotnet-missing-features-roadmap.md).

NUMBER/DECIMAL each have two rows with the same SQL name and provider identity. The System.Decimal row covers precision 1..28 with 0 <= scale <= precision; otherwise an unknown/nonpositive precision, precision above 28, negative scale or scale above precision selects OceanBaseDecimal. The wide rows retain mode declaration and parameter limits: Oracle precision <=38, metadata scale -84..127; MySQL precision <=65, scale 0..30 and scale <= precision. MySQL result readers additionally accept server expression descriptors up to precision 81 (scale 0..30, and scale <= precision when precision is nonzero), preserve the original metadata and return the wide `OceanBaseDecimal` representation. Overlapping bounds are intentional; ResultTypeCondition selects the normal reader representation, while ProviderSpecificDataType always reports the exact provider representation. Oracle TIMESTAMP similarly has DateTime for scale 0..7 and OceanBaseTimestamp for scale 8..9. MySQL zero-date shapes require provider-specific date access; ordinary DateTime conversion retains its existing checks.

REF CURSOR as a declared parameter is Output/ReturnValue only with Use Oracle Prepare Execute and IsSupportedForResults=false; input/inputOutput cursor parameters remain unsupported. Separately, the binary protocol can decode cursor-valued result columns (wire type 163), while the current 4.4.2.2 `SELECT CURSOR` column shape remains server-limited. Oracle LOBs require negotiated Use Lob Locators, session-bound handles and a supported UTF-8 character set for CLOB; the same locator/session contract applies to materialized complex BLOB/CLOB members. National strings require trusted national-character-set state; ordinary text and JSON still enforce their supported collations. YEAR values remain zero or 1901..2155, BIT widths 1..64 and interval precision/scale retain existing codec validation.

Creation and literal columns are hints for SQL declarations, not an identifier/value escaping API. Use parameters for values, validate precision/length arguments, and apply server-specific restrictions; unknown length limits are not unlimited sizes. This static table does not certify successful DDL, server versions, collation policy or direct/OBProxy interoperability. Named Types, routine parameter derivation and CommandBehavior.KeyInfo remain separate capabilities.

The negative Oracle metadata scale range above describes result metadata. To explicitly declare signed decimal parameter scale, use OceanBaseParameter.DecimalScale; standard DbParameter.Scale remains a byte. See the [parameter contract](obconnector-dotnet-architecture-design.md#decimal-parameter-scale) for mode limits, exact constraints and assignment precedence, and the [compatibility and known limitations](compatibility.md) for local validation. Parameter derivation reuses this signed representation. Procedures/ProcedureParameters expose directory data; they do not establish procedure execution support. Oracle execution requires Use Oracle Prepare Execute=true. MySQL execution uses the separate ordered-parameter and output-decoding contract above; directory signatures do not override its ReturnValue, capability, type or behavior restrictions.

## Value and identity rules

All directory columns are strings unless listed here: ORDINAL_POSITION, ATTRIBUTE_COUNT and METHOD_COUNT are Int32; PREFIX_LENGTH is Int64; the five numeric Sequences columns (MINIMUM_VALUE through LAST_NUMBER) are `OceanBaseDecimal`. DBNull is preserved. Fractional/overflowing integer metadata, unexpected result shapes and unread failures are rejected; no integer rounding or partial table is returned. IS_UNIQUE uses YES/NO strings; SORT_ORDER uses ASC/DESC or DBNull. Sequence flags retain server Y/N values. LAST_NUMBER is a server allocation/cache value, not a promise about the last value consumed by an application. Metadata calls never invoke NEXTVAL or CURRVAL.

MySQL databases occupy the Catalog part, with Schema=DBNull. Oracle owners occupy Schema, with Catalog=DBNull. Index and constraint schema values follow that convention, including referenced objects. Parent and child foreign-key columns are paired by dictionary ordinal, including composite keys. Oracle foreign keys report UPDATE_RULE=NO ACTION. Server identifier spelling is preserved; matching follows server dictionary comparison rules and collation. The driver does not uppercase or lowercase restrictions or results.

Null restrictions mean unrestricted; empty strings, percent signs and underscores remain literal values in bound equality predicates, with server empty-string semantics applying. Values are never SQL fragments or LIKE patterns. Too many restrictions fail before I/O. A non-null restriction for an absent identity part returns an empty table without a directory query (including Oracle Host or a MySQL Package). Unsupported collections, including Types/Synonyms on MySQL, throw NotSupportedException and are not advertised. A valid empty result retains the complete DataTable shape.

## Dictionaries, permissions and verification

MySQL uses INFORMATION_SCHEMA.VIEWS, STATISTICS, TABLE_CONSTRAINTS, KEY_COLUMN_USAGE and REFERENTIAL_CONSTRAINTS, plus `mysql.user` and `oceanbase.DBA_SEQUENCES`. Users and Sequences may require additional grants. Oracle uses ALL_VIEWS, ALL_INDEXES, ALL_IND_COLUMNS, ALL_IND_EXPRESSIONS, ALL_CONSTRAINTS, ALL_CONS_COLUMNS, ALL_TYPES, ALL_SEQUENCES, ALL_USERS and ALL_SYNONYMS.

Read Oracle index members in `ORDINAL_POSITION` order. When `COLUMN_EXPRESSION` is populated, use its SQL as the index member. For example, `(UPPER(LABEL), ID)` yields `UPPER("LABEL")` in the first row and `DBNull` in the second row. Use `COLUMN_NAME` for the ordinary `ID` member. MySQL returns `DBNull` in the appended `COLUMN_EXPRESSION` field. Oracle expression metadata requires access to `ALL_IND_EXPRESSIONS`.

On Oracle-mode OceanBase 4.4.2.2, the catalog can return error 600 when an index expression exceeds its `VARCHAR2(1000)` projection. The connector then reads expression positions from the catalog and recovers their SQL from `DBMS_METADATA.GET_DDL('INDEX', ...)`. This path also requires permission to read the affected index DDL.

```csharp
using var members = connection.GetSchema("IndexColumns", new[] { null, schema, "T_INDEX", "IX_LABEL_UPPER" });
```

### Oracle identity definitions and sequence start values

`Columns.IS_IDENTITY` reflects `ALL_TAB_COLUMNS.IDENTITY_COLUMN` when the catalog supplies a value. `DBNull` means unknown. On Oracle-mode 4.4.2.2, it was `DBNull` for a working identity column, and the owner and management connections received error 942 from the identity catalog views. The per-object APIs query `DBMS_METADATA.GET_DDL` with bound object and schema names. Names match the catalog's case, and omitting the schema uses `USER`.

In the same environment, Connector/J 2.4.19 returned `IS_AUTOINCREMENT=NO` for the identity column from `getColumns` and exposed the generated column name for the expression member from `getIndexInfo`.

```csharp
var identity = await connection.GetOracleIdentityColumnsAsync("T_ID", cancellationToken: token);
foreach (var column in identity)
    Console.WriteLine($"{column.ColumnName}: {column.GenerationType} {column.SequenceOptions}");

OceanBaseDecimal start = await connection.GetOracleSequenceStartValueAsync("T_SEQ", cancellationToken: token);
```

The synchronous equivalents are `GetOracleIdentityColumns` and `GetOracleSequenceStartValue`. The identity API returns `ALWAYS`, `BY DEFAULT`, or `BY DEFAULT ON NULL` and the sequence option clauses emitted by the server, including server-expanded defaults. For example, `SELECT DBMS_METADATA.GET_DDL('TABLE', 'T_ID', USER) FROM DUAL` reports `START WITH 17`, `INCREMENT BY 5` and `NOCACHE` for a column declared with those options. A table without identity columns yields an empty list. Server errors such as missing objects or insufficient privileges propagate. Unsupported DDL shapes throw `NotSupportedException`.

On 4.4.2.2, `SELECT DBMS_METADATA.GET_DDL('SEQUENCE', 'T_SEQ', USER) FROM DUAL` returns `START WITH 17` after consuming 17 and 22 for a sequence with increment 5. The `Sequences.LAST_NUMBER` snapshot was 27 with `NOCACHE` and 37 with `CACHE 4`. The latter represents the allocation boundary for the cache. The start-value API reads the value currently emitted in the DDL and does not advance the sequence.

Dictionary visibility and permissions are server policy. Permission denial and missing views propagate as server errors, with no fallback to privileged internal tables, fabricated empty results or hidden retry. A known server rejection leaves the connection usable; interrupted requests follow the ordinary unknown-outcome and session-discard rules. Queries enumerate server-visible metadata and may be expensive without restrictions.

The SQL sources were checked against OceanBase [pinned dictionary definitions](https://github.com/oceanbase/oceanbase/blob/5e8a63d29dae9fde5e962b8fcc7b167d438fc343/src/share/inner_table/ob_inner_table_schema_def.py) and existing Connector/J queries. Local protocol fixtures and five-asset consumers establish local behavior, not real SQL parsing, privileges, cross-version or OBProxy compatibility. The added integration cases exercise discovery, composite key/index/FK ordering, views, Oracle types/synonyms and sequence non-advancement when a real profile is configured. See [compatibility](compatibility.md) and [verification records](obconnector-dotnet-progress.md).
