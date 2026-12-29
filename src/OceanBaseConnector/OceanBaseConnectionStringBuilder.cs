using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Text;
using OceanBaseConnector.Internal;
using OceanBaseConnector.Internal.Protocol;

namespace OceanBaseConnector
{
    /// <summary>
    /// Parses and serializes OceanBase connection strings. Canonical keys are
    /// <c>Server</c>, <c>Port</c>, <c>User ID</c>, <c>Password</c>,
    /// <c>Database</c>, <c>Connection Timeout</c>, <c>Connect Retry Count</c>, <c>Connect Retry Interval</c>, <c>Host Recheck Seconds</c>, <c>Command Timeout</c>, <c>Slow Query Threshold</c>,
    /// <c>TLS Mode</c> (or the common <c>SslMode</c> spelling), <c>TLS Server Name</c>, <c>Persist Security Info</c>,
    /// <c>CompatibilityMode</c>, <c>Pooling</c>, pool sizing/lifetime options,
    /// <c>Server RSA Public Key</c> and
    /// <c>Allow Public Key Retrieval</c>, <c>Use Compression</c>, <c>Use OB20</c>, <c>Enable Full Link Trace</c> and
    /// <c>Use Oracle Prepare Execute</c>, <c>Use Lob Locators</c>, <c>Allow Multi Statements</c>, <c>Allow Local Infile</c>, <c>Check Certificate Revocation</c>, <c>Load Balance</c>, <c>Service Principal Name</c>,
    /// <c>Treat Tiny As Boolean</c>, <c>Character Set</c>, <c>Use Affected Rows</c>,
    /// <c>Use Batch Multi Send</c> and <c>Batch Multi Send Number</c>; synonyms are
    /// <c>Host</c>, <c>Uid</c>, <c>Pwd</c> and <c>CharacterSet</c>. PAM accepts secret <c>PasswordN</c> keys for N >= 2.
    /// Unknown keys, synonym conflicts
    /// and malformed values are rejected instead of being silently accepted.
    /// </summary>
    public sealed class OceanBaseConnectionStringBuilder : DbConnectionStringBuilder
    {
        public const string ServerKey = "Server";
        public const string PortKey = "Port";
        public const string UserIdKey = "User ID";
        public const string PasswordKey = "Password";
        public const string DatabaseKey = "Database";
        public const string ConnectionTimeoutKey = "Connection Timeout";
        public const string ConnectRetryCountKey = "Connect Retry Count";
        public const string ConnectRetryIntervalKey = "Connect Retry Interval";
        public const string HostRecheckSecondsKey = "Host Recheck Seconds";
        public const string CommandTimeoutKey = "Command Timeout";
        public const string SlowQueryThresholdKey = "Slow Query Threshold";
        public const string TlsModeKey = "TLS Mode";
        public const string TlsServerNameKey = "TLS Server Name";
        public const string CheckCertificateRevocationKey = "Check Certificate Revocation";
        public const string PersistSecurityInfoKey = "Persist Security Info";
        public const string CompatibilityModeKey = "CompatibilityMode";
        public const string PoolingKey = "Pooling";
        public const string MinPoolSizeKey = "Min Pool Size";
        public const string MaxPoolSizeKey = "Max Pool Size";
        public const string PoolWaitTimeoutKey = "Pool Wait Timeout";
        public const string ConnectionIdleLifetimeKey = "Connection Idle Lifetime";
        public const string ConnectionLifetimeKey = "Connection Lifetime";
        public const string StatementCacheSizeKey = "Statement Cache Size";
        public const string ServerRsaPublicKeyKey = "Server RSA Public Key";
        public const string AllowPublicKeyRetrievalKey = "Allow Public Key Retrieval";
        public const string UseOb20Key = "Use OB20";
        public const string UseCompressionKey = "Use Compression";
        public const string CharacterSetKey = "Character Set";
        public const string EnableFullLinkTraceKey = "Enable Full Link Trace";
        public const string UseOraclePrepareExecuteKey = "Use Oracle Prepare Execute";
        public const string UseLobLocatorsKey = "Use Lob Locators";
        public const string AllowMultiStatementsKey = "Allow Multi Statements";
        public const string AllowLocalInfileKey = "Allow Local Infile";
        public const string LoadBalanceKey = "Load Balance";
        public const string ServicePrincipalNameKey = "Service Principal Name";
        public const string TreatTinyAsBooleanKey = "Treat Tiny As Boolean";
        public const string UseAffectedRowsKey = "Use Affected Rows";
        public const string UseBatchMultiSendKey = "Use Batch Multi Send";
        public const string BatchMultiSendNumberKey = "Batch Multi Send Number";

        public const int DefaultPort = 2881;
        public const int DefaultConnectionTimeoutSeconds = 15;
        public const int DefaultCommandTimeoutSeconds = 30;
        public const int DefaultMaxPoolSize = 100;

        private static readonly Dictionary<string, string> Synonyms =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Host"] = ServerKey,
                ["Uid"] = UserIdKey,
                ["Pwd"] = PasswordKey,
            };

        private static readonly HashSet<string> SecretKeys =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { PasswordKey, ServerRsaPublicKeyKey };

        // Canonical key -> raw keyword last used to set it; detects conflicts
        // such as "Server=a;Host=b" even when the values are identical.
        private readonly Dictionary<string, string> _rawKeywordByCanonical =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public OceanBaseConnectionStringBuilder()
        {
        }

        public OceanBaseConnectionStringBuilder(string connectionString)
        {
            ConnectionString = connectionString;
        }

        /// <summary>Comma-separated host[:port] or [IPv6][:port] candidates; omitted ports use Port.</summary>
        public string Server
        {
            get => GetString(ServerKey) ?? string.Empty;
            set => this[ServerKey] = value;
        }

        public int Port
        {
            get => GetInt32(PortKey) ?? DefaultPort;
            set => this[PortKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Endpoint order for each Open; defaults to Sequential.</summary>
        public OceanBaseLoadBalance LoadBalance
        {
            get => GetString(LoadBalanceKey) is string value ? ParseEnumValue<OceanBaseLoadBalance>(LoadBalanceKey, value) : OceanBaseLoadBalance.Sequential;
            set => this[LoadBalanceKey] = value.ToString();
        }

        public string UserId
        {
            get => GetString(UserIdKey) ?? string.Empty;
            set => this[UserIdKey] = value;
        }

        public string Password
        {
            get => GetString(PasswordKey) ?? string.Empty;
            set => this[PasswordKey] = value;
        }

        public string Database
        {
            get => GetString(DatabaseKey) ?? string.Empty;
            set => this[DatabaseKey] = value;
        }

        public int ConnectionTimeout
        {
            get => GetInt32(ConnectionTimeoutKey) ?? DefaultConnectionTimeoutSeconds;
            set => this[ConnectionTimeoutKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Additional complete TCP candidate rounds, from 0 to 10; defaults to zero.</summary>
        public int ConnectRetryCount
        {
            get => GetInt32(ConnectRetryCountKey) ?? 0;
            set => this[ConnectRetryCountKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Seconds between failed TCP candidate rounds, from 1 to 60; defaults to one.</summary>
        public int ConnectRetryInterval
        {
            get => GetInt32(ConnectRetryIntervalKey) ?? 1;
            set => this[ConnectRetryIntervalKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Seconds to deprioritize endpoints after TCP failure, 0..3600; zero disables caching.</summary>
        public int HostRecheckSeconds
        {
            get => GetInt32(HostRecheckSecondsKey) ?? 0;
            set => this[HostRecheckSecondsKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Slow execute/cursor lifetime threshold in milliseconds; zero disables reporting.</summary>
        public int SlowQueryThreshold
        {
            get => GetInt32(SlowQueryThresholdKey) ?? 0;
            set => this[SlowQueryThresholdKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public int CommandTimeout
        {
            get => GetInt32(CommandTimeoutKey) ?? DefaultCommandTimeoutSeconds;
            set => this[CommandTimeoutKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public OceanBaseTlsMode TlsMode
        {
            get
            {
                var value = GetString(TlsModeKey);
                return value is null ? OceanBaseTlsMode.VerifyFull : ParseEnumValue<OceanBaseTlsMode>(TlsModeKey, value);
            }
            set => this[TlsModeKey] = value.ToString();
        }

        public string TlsServerName
        {
            get => GetString(TlsServerNameKey) ?? string.Empty;
            set => this[TlsServerNameKey] = value;
        }

        /// <summary>Enable platform certificate revocation checks during verified TLS; disabled by default.</summary>
        public bool CheckCertificateRevocation
        {
            get => GetBoolean(CheckCertificateRevocationKey) ?? false;
            set => this[CheckCertificateRevocationKey] = value ? "true" : "false";
        }

        public bool PersistSecurityInfo
        {
            get => GetBoolean(PersistSecurityInfoKey) ?? false;
            set => this[PersistSecurityInfoKey] = value ? "true" : "false";
        }

        /// <summary>Tenant compatibility mode; Auto detects it during authentication (default).
        /// An explicit MySql or Oracle value rejects a session in the other mode.</summary>
        public OceanBaseCompatibilityMode CompatibilityMode
        {
            get
            {
                var value = GetString(CompatibilityModeKey);
                return value is null ? OceanBaseCompatibilityMode.Auto : ParseEnumValue<OceanBaseCompatibilityMode>(CompatibilityModeKey, value);
            }
            set => this[CompatibilityModeKey] = value.ToString();
        }

        public bool Pooling
        {
            get => GetBoolean(PoolingKey) ?? false;
            set => this[PoolingKey] = value ? "true" : "false";
        }

        public int MinPoolSize
        {
            get => GetInt32(MinPoolSizeKey) ?? 0;
            set => this[MinPoolSizeKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public int MaxPoolSize
        {
            get => GetInt32(MaxPoolSizeKey) ?? DefaultMaxPoolSize;
            set => this[MaxPoolSizeKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public int PoolWaitTimeout
        {
            get => GetInt32(PoolWaitTimeoutKey) ?? ConnectionTimeout;
            set => this[PoolWaitTimeoutKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public int ConnectionIdleLifetime
        {
            get => GetInt32(ConnectionIdleLifetimeKey) ?? 0;
            set => this[ConnectionIdleLifetimeKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public int ConnectionLifetime
        {
            get => GetInt32(ConnectionLifetimeKey) ?? 0;
            set => this[ConnectionLifetimeKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Maximum idle prepared statements retained per physical session; 0 disables caching.</summary>
        public int StatementCacheSize
        {
            get => GetInt32(StatementCacheSizeKey) ?? 0;
            set => this[StatementCacheSizeKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Trusted RSA SubjectPublicKeyInfo PEM for SHA-2 authentication without verified TLS.</summary>
        public string ServerRsaPublicKey
        {
            get => GetString(ServerRsaPublicKeyKey) ?? string.Empty;
            set => this[ServerRsaPublicKeyKey] = value;
        }

        /// <summary>Explicitly allow unauthenticated server RSA key retrieval; disabled by default.</summary>
        public bool AllowPublicKeyRetrieval
        {
            get => GetBoolean(AllowPublicKeyRetrievalKey) ?? false;
            set => this[AllowPublicKeyRetrievalKey] = value ? "true" : "false";
        }

        /// <summary>ASCII-compatible SQL and ordinary parameter encoding; default utf8mb4.
        /// Non-default values enable cached session charset verification. Results decode from each
        /// column's reported supported collation; binary collation 63 remains bytes.</summary>
        public string CharacterSet
        {
            get => GetString(CharacterSetKey) ?? "utf8mb4";
            set => this[CharacterSetKey] = value;
        }

        /// <summary>Require the standard MySQL zlib compression protocol. Default false.</summary>
        public bool UseCompression
        {
            get => GetBoolean(UseCompressionKey) ?? false;
            set => this[UseCompressionKey] = value ? "true" : "false";
        }

        /// <summary>Request OB20 framing when confirmed by server negotiation; disabled by default.</summary>
        public bool UseOb20
        {
            get => GetBoolean(UseOb20Key) ?? false;
            set => this[UseOb20Key] = value ? "true" : "false";
        }

        /// <summary>Request server full-link tracing over OB20; disabled by default.</summary>
        public bool EnableFullLinkTrace
        {
            get => GetBoolean(EnableFullLinkTraceKey) ?? false;
            set => this[EnableFullLinkTraceKey] = value ? "true" : "false";
        }

        /// <summary>Enables Oracle procedures and output bindings using PrepareExecute after version discovery.</summary>
        public bool UseOraclePrepareExecute
        {
            get => GetBoolean(UseOraclePrepareExecuteKey) ?? false;
            set => this[UseOraclePrepareExecuteKey] = value ? "true" : "false";
        }

        /// <summary>Request Oracle LOB locators; requires Oracle PrepareExecute for external reads.</summary>
        public bool UseLobLocators
        {
            get => GetBoolean(UseLobLocatorsKey) ?? false;
            set => this[UseLobLocatorsKey] = value ? "true" : "false";
        }

        /// <summary>Opt in to MySQL multi-statement text execution; disabled by default.</summary>
        public bool AllowMultiStatements
        {
            get => GetBoolean(AllowMultiStatementsKey) ?? false;
            set => this[AllowMultiStatementsKey] = value ? "true" : "false";
        }

        /// <summary>Opt in to server-requested LOCAL INFILE uploads backed by the connection's stream factory.</summary>
        public bool AllowLocalInfile
        {
            get => GetBoolean(AllowLocalInfileKey) ?? false;
            set => this[AllowLocalInfileKey] = value ? "true" : "false";
        }

        /// <summary>Optional trusted Kerberos service principal overriding the server's GSSAPI challenge.</summary>
        public string ServicePrincipalName
        {
            get => GetString(ServicePrincipalNameKey) ?? string.Empty;
            set => this[ServicePrincipalNameKey] = value;
        }

        /// <summary>Map signed MySQL TINYINT(1) columns to Boolean; enabled by default.</summary>
        public bool TreatTinyAsBoolean
        {
            get => GetBoolean(TreatTinyAsBooleanKey) ?? true;
            set => this[TreatTinyAsBooleanKey] = value ? "true" : "false";
        }

        /// <summary>Request changed-row counts instead of matched-row counts; disabled by default.</summary>
        public bool UseAffectedRows
        {
            get => GetBoolean(UseAffectedRowsKey) ?? false;
            set => this[UseAffectedRowsKey] = value ? "true" : "false";
        }

        /// <summary>Opt in to prepared batch multi-send; disabled by default.</summary>
        public bool UseBatchMultiSend
        {
            get => GetBoolean(UseBatchMultiSendKey) ?? false;
            set => this[UseBatchMultiSendKey] = value ? "true" : "false";
        }

        /// <summary>Maximum number of prepared executions written before responses are drained.</summary>
        public int BatchMultiSendNumber
        {
            get => GetInt32(BatchMultiSendNumberKey) ?? 100;
            set => this[BatchMultiSendNumberKey] = value.ToString(CultureInfo.InvariantCulture);
        }

        public override object? this[string keyword]
        {
            get
            {
                var canonical = RequireCanonicalKeyword(keyword);
                // Missing keys read as null; the base getter throws instead.
                return base.TryGetValue(canonical, out var value) ? value : null;
            }

            set
            {
                var canonical = RequireCanonicalKeyword(keyword);

                // Null values remove the key (ADO.NET convention).
                if (value is null)
                {
                    Remove(canonical);
                    return;
                }

                var stringValue = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                var normalizedKeyword = keyword.Trim();

                if (_rawKeywordByCanonical.TryGetValue(canonical, out var rawKeyword) &&
                    !string.Equals(rawKeyword, normalizedKeyword, StringComparison.OrdinalIgnoreCase))
                {
                    throw CreateKeywordError(
                        $"Conflicting connection string keywords '{rawKeyword}' and '{normalizedKeyword}' both map to '{canonical}'.",
                        normalizedKeyword,
                        includeValue: false,
                        value: null);
                }

                var validated = ValidateValue(canonical, stringValue);
                base[canonical] = validated;
                _rawKeywordByCanonical[canonical] = normalizedKeyword;
            }
        }

        public override void Clear()
        {
            base.Clear();
            _rawKeywordByCanonical.Clear();
        }

        public override bool Remove(string keyword)
        {
            if (string.IsNullOrEmpty(keyword) ||
                !TryCanonicalize(keyword, out var canonical))
            {
                return false;
            }

            var removed = base.Remove(canonical);
            _rawKeywordByCanonical.Remove(canonical);
            return removed;
        }

        /// <summary>
        /// Parses the current state once into an immutable options snapshot;
        /// later builder mutations do not affect the returned object.
        /// </summary>
        internal OceanBaseConnectionOptions Build()
        {
            if (Server.Length == 0)
            {
                throw CreateKeywordError($"'{ServerKey}' is required.", ServerKey, includeValue: false, value: null);
            }

            if (UserId.Length == 0)
            {
                throw CreateKeywordError($"'{UserIdKey}' is required.", UserIdKey, includeValue: false, value: null);
            }

            if (UseCompression && UseOb20) throw new ArgumentException("Use Compression and Use OB20 cannot be combined; compressed OB20 is not supported yet.");
            if (EnableFullLinkTrace && !UseOb20) throw new ArgumentException("Full-link tracing requires Use OB20=true.");
            if (UseLobLocators && !UseOraclePrepareExecute) throw new ArgumentException("LOB locators require Use Oracle Prepare Execute=true.");
            if (MaxPoolSize < 1)
                throw new ArgumentException($"'{MaxPoolSizeKey}' must be at least 1.");
            if (MinPoolSize > MaxPoolSize)
                throw new ArgumentException($"'{MinPoolSizeKey}' cannot exceed '{MaxPoolSizeKey}'.");
            var additionalPasswords = new Dictionary<int, string>();
            foreach (string key in Keys)
                if (TryGetPasswordNumber(key, out var number)) additionalPasswords.Add(number, GetString(key)!);

            return new OceanBaseConnectionOptions(
                Server,
                Port,
                UserId,
                Password,
                Database,
                ConnectionTimeout,
                CommandTimeout,
                TlsMode,
                TlsServerName,
                CheckCertificateRevocation,
                PersistSecurityInfo,
                CompatibilityMode,
                Pooling,
                MinPoolSize,
                MaxPoolSize,
                PoolWaitTimeout,
                ConnectionIdleLifetime,
                ConnectionLifetime,
                ServerRsaPublicKey,
                AllowPublicKeyRetrieval,
                UseOb20,
                EnableFullLinkTrace,
                UseOraclePrepareExecute,
                UseLobLocators,
                AllowMultiStatements,
                AllowLocalInfile,
                LoadBalance,
                ToSanitizedConnectionString(includeSecrets: false),
                additionalPasswords,
                ServicePrincipalName,
                TreatTinyAsBoolean,
                UseAffectedRows,
                UseBatchMultiSend,
                BatchMultiSendNumber,
                UseCompression,
                statementCacheSize: StatementCacheSize, slowQueryThresholdMilliseconds: SlowQueryThreshold,
                connectRetryCount: ConnectRetryCount, connectRetryIntervalSeconds: ConnectRetryInterval, hostRecheckSeconds: HostRecheckSeconds, characterSet: CharacterSet);
        }

        // Serialization order for fixed keys; additional PAM passwords are secrets.
        private static readonly string[] AllCanonicalKeys =
        {
            ServerKey,
            PortKey,
            UserIdKey,
            PasswordKey,
            DatabaseKey,
            ConnectionTimeoutKey,
            ConnectRetryCountKey,
            ConnectRetryIntervalKey,
            HostRecheckSecondsKey,
            CommandTimeoutKey,
            SlowQueryThresholdKey,
            TlsModeKey,
            TlsServerNameKey,
            CheckCertificateRevocationKey,
            PersistSecurityInfoKey,
            CompatibilityModeKey,
            PoolingKey,
            MinPoolSizeKey,
            MaxPoolSizeKey,
            PoolWaitTimeoutKey,
            ConnectionIdleLifetimeKey,
            ConnectionLifetimeKey,
            StatementCacheSizeKey,
            ServerRsaPublicKeyKey,
            AllowPublicKeyRetrievalKey,
            UseOb20Key,
            UseCompressionKey,
            CharacterSetKey,
            EnableFullLinkTraceKey,
            UseOraclePrepareExecuteKey,
            UseLobLocatorsKey,
            AllowMultiStatementsKey,
            AllowLocalInfileKey,
            LoadBalanceKey,
            ServicePrincipalNameKey,
            TreatTinyAsBooleanKey,
            UseAffectedRowsKey,
            UseBatchMultiSendKey,
            BatchMultiSendNumberKey,
        };

        /// <summary>
        /// Serializes the current state, optionally including the password.
        /// The builder must be able to serialize secrets so connections can be
        /// created from it; callers must protect that output. Everything the
        /// driver itself reports uses the sanitized form.
        /// </summary>
        public string ToSanitizedConnectionString(bool includeSecrets)
        {
            var serializer = new DbConnectionStringBuilder();
            foreach (var key in AllCanonicalKeys)
            {
                if (!includeSecrets && IsSecretKey(key))
                {
                    continue;
                }

                if (base.TryGetValue(key, out var value) && value is string text)
                {
                    serializer[key] = text;
                }
            }

            if (includeSecrets)
                foreach (string key in Keys)
                    if (TryGetPasswordNumber(key, out _)) serializer[key] = base[key];

            return serializer.ConnectionString;
        }

        // Pool identity includes secrets; never expose it through diagnostics or ConnectionString.
        internal string ToPoolConfiguration()
        {
            var serializer = new DbConnectionStringBuilder
            {
                [PortKey] = Port,
                [PasswordKey] = Password,
                [DatabaseKey] = Database,
                [ConnectionTimeoutKey] = ConnectionTimeout,
                [ConnectRetryCountKey] = ConnectRetryCount,
                [ConnectRetryIntervalKey] = ConnectRetryInterval,
                [HostRecheckSecondsKey] = HostRecheckSeconds,
                [CommandTimeoutKey] = CommandTimeout,
                [SlowQueryThresholdKey] = SlowQueryThreshold,
                [TlsModeKey] = TlsMode.ToString(),
                [CheckCertificateRevocationKey] = CheckCertificateRevocation,
                [PersistSecurityInfoKey] = PersistSecurityInfo,
                [PoolingKey] = Pooling,
                [MinPoolSizeKey] = MinPoolSize,
                [MaxPoolSizeKey] = MaxPoolSize,
                [PoolWaitTimeoutKey] = PoolWaitTimeout,
                [ConnectionIdleLifetimeKey] = ConnectionIdleLifetime,
                [ConnectionLifetimeKey] = ConnectionLifetime,
                [StatementCacheSizeKey] = StatementCacheSize,
                [ServerRsaPublicKeyKey] = ServerRsaPublicKey,
                [AllowPublicKeyRetrievalKey] = AllowPublicKeyRetrieval,
                [UseOb20Key] = UseOb20,
                [UseCompressionKey] = UseCompression,
                [CharacterSetKey] = CharacterSet,
                [EnableFullLinkTraceKey] = EnableFullLinkTrace,
                [UseOraclePrepareExecuteKey] = UseOraclePrepareExecute,
                [UseLobLocatorsKey] = UseLobLocators,
                [AllowMultiStatementsKey] = AllowMultiStatements,
                [AllowLocalInfileKey] = AllowLocalInfile,
                [LoadBalanceKey] = LoadBalance.ToString(),
                [ServicePrincipalNameKey] = ServicePrincipalName,
                [TreatTinyAsBooleanKey] = TreatTinyAsBoolean,
                [UseAffectedRowsKey] = UseAffectedRows,
                [UseBatchMultiSendKey] = UseBatchMultiSend,
                [BatchMultiSendNumberKey] = BatchMultiSendNumber,
            };
            // These optional empty defaults cannot be explicitly set through our parser.
            if (Server.Length != 0) serializer[ServerKey] = Server;
            if (UserId.Length != 0) serializer[UserIdKey] = UserId;
            if (TlsServerName.Length != 0) serializer[TlsServerNameKey] = TlsServerName;
            serializer[CompatibilityModeKey] = CompatibilityMode.ToString();

            var factors = new SortedDictionary<int, string>();
            foreach (string key in Keys)
                if (TryGetPasswordNumber(key, out var number)) factors.Add(number, (string)base[key]);
            var result = new StringBuilder(serializer.ConnectionString);
            foreach (var factor in factors)
            {
                var key = PasswordKey + factor.Key.ToString(CultureInfo.InvariantCulture);
                serializer.Clear();
                serializer[key] = factor.Value;
                result.Append(';').Append(serializer.ConnectionString);
                // Quoted empty keeps a present PAM factor distinct from an absent one on reparse.
                if (factor.Value.Length == 0) result.Append("\"\"");
            }
            return result.ToString();
        }

        private string? GetString(string canonicalKey)
        {
            return base.TryGetValue(canonicalKey, out var value) ? value as string : null;
        }

        private int? GetInt32(string canonicalKey)
        {
            var value = GetString(canonicalKey);
            return value is null ? (int?)null : ParseNonNegativeInt32(canonicalKey, value);
        }

        private bool? GetBoolean(string canonicalKey)
        {
            var value = GetString(canonicalKey);
            return value is null ? (bool?)null : ParseBooleanValue(canonicalKey, value);
        }

        private string ValidateValue(string canonicalKey, string value)
        {
            switch (canonicalKey)
            {
                case CharacterSetKey:
                    return Internal.Protocol.ClientCharacterSet.Parse(value).Name;
                case ServerKey:
                    OceanBaseEndpoint.Parse(value, DefaultPort);
                    return value;

                case UserIdKey:
                    if (value.Trim().Length == 0)
                    {
                        throw CreateKeywordError($"'{canonicalKey}' must not be empty.", canonicalKey, includeValue: false, value: null);
                    }

                    return value;

                case PasswordKey:
                case DatabaseKey:
                    return value;

                case PortKey:
                    var port = ParseNonNegativeInt32(canonicalKey, value);
                    if (port < 1 || port > 65535)
                    {
                        throw CreateKeywordError($"'{canonicalKey}' must be between 1 and 65535.", canonicalKey, includeValue: true, value: value);
                    }

                    return value;

                case HostRecheckSecondsKey:
                    if (ParseNonNegativeInt32(canonicalKey, value) > 3600)
                        throw CreateKeywordError($"'{canonicalKey}' must be between 0 and 3600.", canonicalKey, includeValue: true, value: value);
                    return value;

                case ConnectRetryCountKey:
                    if (ParseNonNegativeInt32(canonicalKey, value) > 10)
                        throw CreateKeywordError($"'{canonicalKey}' must be between 0 and 10.", canonicalKey, includeValue: true, value: value);
                    return value;

                case ConnectRetryIntervalKey:
                    var interval = ParseNonNegativeInt32(canonicalKey, value);
                    if (interval < 1 || interval > 60)
                        throw CreateKeywordError($"'{canonicalKey}' must be between 1 and 60.", canonicalKey, includeValue: true, value: value);
                    return value;

                case StatementCacheSizeKey:
                    if (ParseNonNegativeInt32(canonicalKey, value) > 1024)
                        throw CreateKeywordError($"'{canonicalKey}' cannot exceed 1024.", canonicalKey, includeValue: true, value: value);
                    return value;

                case ConnectionTimeoutKey:
                case CommandTimeoutKey:
                case SlowQueryThresholdKey:
                case MinPoolSizeKey:
                case MaxPoolSizeKey:
                case PoolWaitTimeoutKey:
                case ConnectionIdleLifetimeKey:
                case ConnectionLifetimeKey:
                    var poolValue = ParseNonNegativeInt32(canonicalKey, value);
                    if (canonicalKey == MaxPoolSizeKey && poolValue < 1)
                        throw CreateKeywordError($"'{canonicalKey}' must be at least 1.", canonicalKey, includeValue: true, value: value);
                    return value;

                case BatchMultiSendNumberKey:
                    var multiSendNumber = ParseNonNegativeInt32(canonicalKey, value);
                    if (multiSendNumber < 1)
                        throw CreateKeywordError($"'{canonicalKey}' must be at least 1.", canonicalKey, includeValue: true, value: value);
                    return value;

                case TlsModeKey:
                    ParseEnumValue<OceanBaseTlsMode>(canonicalKey, value);
                    return value;

                case LoadBalanceKey:
                    ParseEnumValue<OceanBaseLoadBalance>(canonicalKey, value);
                    return value;

                case TlsServerNameKey:
                    if (value.Trim().Length == 0)
                    {
                        throw CreateKeywordError(
                            $"'{canonicalKey}' must not be empty; remove the keyword to use the endpoint name.",
                            canonicalKey,
                            includeValue: false,
                            value: null);
                    }

                    return value;

                case CheckCertificateRevocationKey:
                    ParseBooleanValue(canonicalKey, value);
                    return value;

                case PersistSecurityInfoKey:
                case PoolingKey:
                case AllowPublicKeyRetrievalKey:
                case UseCompressionKey:
                case UseOb20Key:
                case EnableFullLinkTraceKey:
                case UseOraclePrepareExecuteKey:
                case UseLobLocatorsKey:
                case AllowMultiStatementsKey:
                case AllowLocalInfileKey:
                case TreatTinyAsBooleanKey:
                case UseAffectedRowsKey:
                case UseBatchMultiSendKey:
                    ParseBooleanValue(canonicalKey, value);
                    return value;

                case ServicePrincipalNameKey:
                    if (value.Length != 0 && !GssapiChallenge.IsValidPrincipal(value))
                        throw CreateKeywordError("Service principal name must be valid Unicode, at most 1024 characters, without control characters.", canonicalKey, includeValue: false, value: null);
                    return value;

                case ServerRsaPublicKeyKey:
                    if (value.Length > 16384)
                        throw CreateKeywordError("RSA public key exceeds 16 KiB.", canonicalKey, includeValue: false, value: null);
                    return value;

                case CompatibilityModeKey:
                    ParseEnumValue<OceanBaseCompatibilityMode>(canonicalKey, value);
                    return value;

                default:
                    if (TryGetPasswordNumber(canonicalKey, out _)) return value;
                    throw CreateKeywordError($"Unknown connection string keyword '{canonicalKey}'.", canonicalKey, includeValue: false, value: null);
            }
        }

        private static int ParseNonNegativeInt32(string canonicalKey, string value)
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                throw CreateKeywordError(
                    $"'{canonicalKey}' must be a non-negative integer.",
                    canonicalKey,
                    includeValue: !IsSecretKey(canonicalKey),
                    value: value);
            }

            return parsed;
        }

        private static bool ParseBooleanValue(string canonicalKey, string value)
        {
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw CreateKeywordError($"'{canonicalKey}' must be 'true' or 'false'.", canonicalKey, includeValue: true, value: value);
        }

        private static T ParseEnumValue<T>(string canonicalKey, string value)
            where T : struct, Enum
        {
            // Match by name only: numeric strings must not be accepted.
            foreach (var name in Enum.GetNames(typeof(T)))
            {
                if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
                {
                    return (T)Enum.Parse(typeof(T), name, ignoreCase: false);
                }
            }

            throw CreateKeywordError(
                $"'{canonicalKey}' must be one of: {string.Join(", ", Enum.GetNames(typeof(T)))}.",
                canonicalKey,
                includeValue: true,
                value: value);
        }

        private string RequireCanonicalKeyword(string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                throw new ArgumentException("The connection string keyword must not be null or empty.", nameof(keyword));
            }

            if (!TryCanonicalize(keyword, out var canonical))
            {
                throw CreateKeywordError($"Unknown connection string keyword '{keyword}'.", keyword, includeValue: false, value: null);
            }

            return canonical;
        }

        private static bool TryCanonicalize(string keyword, out string canonical)
        {
            switch (keyword.Trim().ToUpperInvariant())
            {
                case "CHARACTER SET":
                case "CHARACTERSET":
                    canonical = CharacterSetKey;
                    return true;
                case "TREAT TINY AS BOOLEAN":
                    canonical = TreatTinyAsBooleanKey;
                    return true;
                case "USE AFFECTED ROWS":
                    canonical = UseAffectedRowsKey;
                    return true;
                case "USE BATCH MULTI SEND":
                    canonical = UseBatchMultiSendKey;
                    return true;
                case "BATCH MULTI SEND NUMBER":
                    canonical = BatchMultiSendNumberKey;
                    return true;
                case "ALLOW MULTI STATEMENTS":
                    canonical = AllowMultiStatementsKey;
                    return true;
                case "ALLOW LOCAL INFILE":
                    canonical = AllowLocalInfileKey;
                    return true;
                case "SERVER":
                    canonical = ServerKey;
                    return true;
                case "PORT":
                    canonical = PortKey;
                    return true;
                case "USER ID":
                    canonical = UserIdKey;
                    return true;
                case "PASSWORD":
                    canonical = PasswordKey;
                    return true;
                case "DATABASE":
                    canonical = DatabaseKey;
                    return true;
                case "HOST RECHECK SECONDS":
                    canonical = HostRecheckSecondsKey;
                    return true;
                case "CONNECT RETRY COUNT":
                    canonical = ConnectRetryCountKey;
                    return true;
                case "CONNECT RETRY INTERVAL":
                    canonical = ConnectRetryIntervalKey;
                    return true;
                case "CONNECTION TIMEOUT":
                    canonical = ConnectionTimeoutKey;
                    return true;
                case "SLOW QUERY THRESHOLD":
                    canonical = SlowQueryThresholdKey;
                    return true;
                case "COMMAND TIMEOUT":
                    canonical = CommandTimeoutKey;
                    return true;
                case "TLS MODE":
                case "SSLMODE":
                    canonical = TlsModeKey;
                    return true;
                case "TLS SERVER NAME":
                    canonical = TlsServerNameKey;
                    return true;
                case "CHECK CERTIFICATE REVOCATION":
                    canonical = CheckCertificateRevocationKey;
                    return true;
                case "PERSIST SECURITY INFO":
                    canonical = PersistSecurityInfoKey;
                    return true;
                case "COMPATIBILITYMODE":
                    canonical = CompatibilityModeKey;
                    return true;
                case "POOLING":
                    canonical = PoolingKey;
                    return true;
                case "MIN POOL SIZE":
                    canonical = MinPoolSizeKey;
                    return true;
                case "MAX POOL SIZE":
                    canonical = MaxPoolSizeKey;
                    return true;
                case "POOL WAIT TIMEOUT":
                    canonical = PoolWaitTimeoutKey;
                    return true;
                case "CONNECTION IDLE LIFETIME":
                    canonical = ConnectionIdleLifetimeKey;
                    return true;
                case "CONNECTION LIFETIME":
                    canonical = ConnectionLifetimeKey;
                    return true;
                case "STATEMENT CACHE SIZE":
                    canonical = StatementCacheSizeKey;
                    return true;
                case "SERVER RSA PUBLIC KEY":
                    canonical = ServerRsaPublicKeyKey;
                    return true;
                case "ALLOW PUBLIC KEY RETRIEVAL":
                    canonical = AllowPublicKeyRetrievalKey;
                    return true;
                case "USE COMPRESSION":
                    canonical = UseCompressionKey;
                    return true;
                case "USE OB20":
                    canonical = UseOb20Key;
                    return true;
                case "ENABLE FULL LINK TRACE":
                    canonical = EnableFullLinkTraceKey;
                    return true;
                case "USE ORACLE PREPARE EXECUTE":
                    canonical = UseOraclePrepareExecuteKey;
                    return true;
                case "USE LOB LOCATORS":
                    canonical = UseLobLocatorsKey;
                    return true;
                case "SERVICE PRINCIPAL NAME":
                    canonical = ServicePrincipalNameKey;
                    return true;
                case "LOAD BALANCE":
                    canonical = LoadBalanceKey;
                    return true;
                default:
                    if (TryGetPasswordNumber(keyword.Trim(), out var number))
                    {
                        canonical = PasswordKey + number.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                    if (Synonyms.TryGetValue(keyword.Trim(), out var synonymCanonical))
                    {
                        canonical = synonymCanonical;
                        return true;
                    }

                    canonical = keyword;
                    return false;
            }
        }

        private static bool TryGetPasswordNumber(string keyword, out int number)
        {
            number = 0;
            if (!keyword.StartsWith(PasswordKey, StringComparison.OrdinalIgnoreCase) || keyword.Length <= PasswordKey.Length)
                return false;
            var suffix = keyword.Substring(PasswordKey.Length);
            return suffix[0] != '0' && int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 2;
        }

        private static bool IsSecretKey(string keyword) => SecretKeys.Contains(keyword) || TryGetPasswordNumber(keyword, out _);

        private static ArgumentException CreateKeywordError(string message, string keyword, bool includeValue, string? value)
        {
            if (includeValue && value is not null && !IsSecretKey(keyword))
            {
                message = $"{message} (value: '{value}')";
            }

            return new ArgumentException(message, nameof(keyword));
        }
    }
}
