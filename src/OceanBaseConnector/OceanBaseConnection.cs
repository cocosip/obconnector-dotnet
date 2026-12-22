using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Logging;
using OceanBaseConnector.Internal;
using OceanBaseConnector.Internal.Session;
using OceanBaseConnector.Internal.Transport;

namespace OceanBaseConnector
{
    public sealed partial class OceanBaseConnection : DbConnection
    {
        private readonly object _gate = new object();
        private readonly ConnectionLog _log;
        private string _connectionString = string.Empty;
        private OceanBaseConnectionStringBuilder _builder = new OceanBaseConnectionStringBuilder();
        private OceanBaseConnectionOptions? _options;
        private PhysicalSession? _session;
        private bool _hidePassword;
        private bool _disposed;
        private bool _opening;
        private long _openGeneration;
        private CancellationTokenSource? _openingCancellation;
        private IOceanBaseAddressResolver? _addressResolver;
        private IOceanBaseCredentialProvider? _credentialProvider;
        private EndpointSelector _endpointSelector = new EndpointSelector();
        private PhysicalSessionPool? _pool;
        private Func<string, Stream?>? _localInfileStreamFactory;
        private X509Certificate2? _clientCertificate;
        private RemoteCertificateValidationCallback? _remoteCertificateValidationCallback;
        private Transaction? _ambientTransaction;
#if NET8_0_OR_GREATER
        private readonly OceanBaseDataSource? _source;
#endif

        public OceanBaseConnection() : this(string.Empty, null) { }
        public OceanBaseConnection(string connectionString) : this(connectionString, null) { }
        public OceanBaseConnection(string connectionString, ILoggerFactory? loggerFactory)
        {
            _log = new ConnectionLog(loggerFactory);
            ConnectionString = connectionString;
        }

#if NET8_0_OR_GREATER
        internal OceanBaseConnection(OceanBaseDataSource source, OceanBaseConnectionOptions options, string connectionString, ConnectionLog log)
        {
            _source = source;
            _options = options;
            _connectionString = connectionString;
            _builder = new OceanBaseConnectionStringBuilder(connectionString);
            _hidePassword = true;
            _log = log;
            _addressResolver = source.AddressResolver;
            _credentialProvider = source.CredentialProvider;
            _remoteCertificateValidationCallback = source.RemoteCertificateValidationCallback;
            _clientCertificate = source.ClientCertificate;
            _endpointSelector = source.EndpointSelector;
            _pool = source.Pool;
        }
#endif

        public override string ConnectionString
        {
            get
            {
                lock (_gate) return _hidePassword && !_builder.PersistSecurityInfo
                ? _builder.ToSanitizedConnectionString(false) : _connectionString;
            }
            set
            {
                lock (_gate)
                {
                    ThrowIfDisposed();
#if NET8_0_OR_GREATER
                    if (_source != null) throw new InvalidOperationException("A data-source connection has fixed configuration.");
#endif
                    if (_session != null || _opening) throw new InvalidOperationException("Close the connection before changing its configuration.");
                    var builder = new OceanBaseConnectionStringBuilder(value ?? string.Empty);
                    _connectionString = builder.ConnectionString;
                    _builder = builder;
                    _options = null;
                    _pool = null;
                    _hidePassword = false;
                    _endpointSelector = new EndpointSelector();
                }
            }
        }

        /// <summary>Optional caller-owned address source, frozen while open or opening.
        /// Data-source connections inherit a fixed resolver from their builder.</summary>
        public IOceanBaseAddressResolver? AddressResolver
        {
            get { lock (_gate) return _addressResolver; }
            set
            {
                lock (_gate)
                {
                    ThrowIfDisposed();
#if NET8_0_OR_GREATER
                    if (_source != null) throw new InvalidOperationException("A data-source connection has fixed configuration.");
#endif
                    if (_session != null || _opening) throw new InvalidOperationException("Close the connection before changing its address resolver.");
                    _pool = null;
                    _addressResolver = value;
                    _endpointSelector = new EndpointSelector();
                }
            }
        }

        /// <summary>
        /// Supplies a readable stream for a server-requested LOCAL INFILE filename.
        /// The filename is an opaque server value; the driver never opens it as a local path.
        /// The driver disposes every returned non-null stream, including one rejected as unreadable.
        /// Set this before opening the connection when <c>Allow Local Infile=true</c>.
        /// </summary>
        public Func<string, Stream?>? LocalInfileStreamFactory
        {
            get { lock (_gate) return _localInfileStreamFactory; }
            set
            {
                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (_session != null || _opening) throw new InvalidOperationException("Close the connection before changing the LOCAL INFILE stream factory.");
                    _localInfileStreamFactory = value;
                }
            }
        }

        /// <summary>
        /// Supplies a caller-owned client certificate with a private key for TLS. Set before
        /// opening; data-source connections inherit a fixed certificate from their builder.
        /// Pools own a copy, and ordinary pools isolate certificate instances and fingerprints.
        /// Do not mutate or dispose the supplied certificate during Open or Build.
        /// </summary>
        public X509Certificate2? ClientCertificate
        {
            get { lock (_gate) return _clientCertificate; }
            set
            {
                lock (_gate)
                {
                    ThrowIfDisposed();
#if NET8_0_OR_GREATER
                    if (_source != null) throw new InvalidOperationException("A data-source connection has fixed configuration.");
#endif
                    if (_session != null || _opening) throw new InvalidOperationException("Close the connection before changing the client certificate.");
                    _pool = null;
                    _clientCertificate = value;
                }
            }
        }

        /// <summary>Optional TLS server validation policy, used only with VerifyFull.
        /// Null uses platform trust, name and revocation validation. A callback replaces that
        /// decision and must validate the supplied certificate, chain and policy errors.
        /// Set before opening; data-source connections inherit a fixed policy. The callback
        /// must be concurrency-safe, return promptly and not reenter the connection.
        /// Pooled sessions are validated at physical TLS establishment, not at each borrow.</summary>
        public RemoteCertificateValidationCallback? RemoteCertificateValidationCallback
        {
            get { lock (_gate) return _remoteCertificateValidationCallback; }
            set
            {
                lock (_gate)
                {
                    ThrowIfDisposed();
#if NET8_0_OR_GREATER
                    if (_source != null) throw new InvalidOperationException("A data-source connection has fixed configuration.");
#endif
                    if (_session != null || _opening) throw new InvalidOperationException("Close the connection before changing its TLS validation policy.");
                    _pool = null;
                    _remoteCertificateValidationCallback = value;
                }
            }
        }

        public override string Database { get { lock (_gate) return _session?.Database ?? _builder.Database; } }
        public override string DataSource { get { lock (_gate) return _builder.Server; } }
        public override int ConnectionTimeout { get { lock (_gate) return _builder.ConnectionTimeout; } }
        public OceanBaseCompatibilityMode? CompatibilityMode { get { lock (_gate) return _session?.Info?.Mode; } }
        public override string ServerVersion
        {
            get { lock (_gate) return _session?.Info?.ServerVersion ?? throw new InvalidOperationException("Connection is not open."); }
        }
        public override ConnectionState State
        {
            get
            {
                lock (_gate)
                {
                    switch (_session?.State ?? SessionState.Closed)
                    {
                        case SessionState.Connecting: return ConnectionState.Connecting;
                        case SessionState.Open:
                        case SessionState.Busy: return ConnectionState.Open;
                        case SessionState.Broken: return ConnectionState.Broken;
                        default: return _opening || _session != null ? ConnectionState.Connecting : ConnectionState.Closed;
                    }
                }
            }
        }

        public override void Open()
        {
            var context = PrepareOpen(CancellationToken.None);
            PhysicalSession? session = null;
            var timer = Stopwatch.StartNew();
            var diagnostics = DriverDiagnostics.Start("open");
            try
            {
                session = RentSession(context);
                _log.Opening(context.Options.Endpoint);
                EnsureOpening(session);
                if (session.State == SessionState.Closed) session.Open(context.Token);
                else if (session.State != SessionState.Open) throw new InvalidOperationException("The pooled physical session is not available.");
                context.Token.ThrowIfCancellationRequested();
                PublishOpen(session, context);
                if (context.AmbientTransaction != null) EnlistTransactionCore(context.AmbientTransaction, context.Token);
            }
            catch (Exception error)
            {
                var failure = NormalizeOpenError(context, error, session);
                if (session != null) FailedOpen(context, session, timer.ElapsedMilliseconds, failure);
                else ClearOpening(context);
                diagnostics?.Finish(null, failure);
                throw failure;
            }
            finally { context.Dispose(); }
            diagnostics?.Finish(session.Info!.Mode, null);
            OnStateChange(new StateChangeEventArgs(ConnectionState.Closed, ConnectionState.Open));
            _log.Opened(session.Endpoint, session.Info!.Mode, timer.ElapsedMilliseconds);
        }

        public override async Task OpenAsync(CancellationToken cancellationToken)
        {
            var context = PrepareOpen(cancellationToken);
            PhysicalSession? session = null;
            var timer = Stopwatch.StartNew();
            var diagnostics = DriverDiagnostics.Start("open");
            try
            {
                session = await RentSessionAsync(context, context.Token).ConfigureAwait(false);
                _log.Opening(context.Options.Endpoint);
                EnsureOpening(session);
                if (session.State == SessionState.Closed) await session.OpenAsync(context.Token).ConfigureAwait(false);
                else if (session.State != SessionState.Open) throw new InvalidOperationException("The pooled physical session is not available.");
                context.Token.ThrowIfCancellationRequested();
                PublishOpen(session, context);
                if (context.AmbientTransaction != null) EnlistTransactionCore(context.AmbientTransaction, context.Token);
            }
            catch (Exception error)
            {
                var failure = NormalizeOpenError(context, error, session);
                if (session != null) FailedOpen(context, session, timer.ElapsedMilliseconds, failure);
                else ClearOpening(context);
                diagnostics?.Finish(null, failure);
                throw failure;
            }
            finally { context.Dispose(); }
            diagnostics?.Finish(session.Info!.Mode, null);
            OnStateChange(new StateChangeEventArgs(ConnectionState.Closed, ConnectionState.Open));
            _log.Opened(session.Endpoint, session.Info!.Mode, timer.ElapsedMilliseconds);
        }

        private OpenContext PrepareOpen(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
#if NET8_0_OR_GREATER
            _source?.EnsureAvailable();
#endif
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_session != null || _opening) throw new InvalidOperationException("The connection is already open or opening; close it first.");
                _options ??= _builder.Build();
                var clientCertificate = _clientCertificate;
#if NET8_0_OR_GREATER
                if (_source != null) clientCertificate = _source.Pool.TlsClientCertificate;
#endif
                if (clientCertificate != null && _options.TlsMode == OceanBaseTlsMode.Disabled)
                    throw new NotSupportedException("A client certificate cannot be used with TLS Mode=Disabled.");
                _ = TlsUpgrade.ClientCertificateFingerprint(clientCertificate);
                if (_remoteCertificateValidationCallback != null && _options.TlsMode != OceanBaseTlsMode.VerifyFull)
                    throw new NotSupportedException("A custom TLS server validation policy requires TLS Mode=VerifyFull.");
                _hidePassword = true;
                var registryPool = _options.Pooling;
#if NET8_0_OR_GREATER
                registryPool &= _source == null;
#endif
                // Public serialization can erase a quoted empty PAM factor; snapshot the parsed identity.
                var poolKey = registryPool ? _builder.ToPoolConfiguration() : _connectionString;
                var pool = registryPool ? _pool = PhysicalSessionPoolRegistry.GetForRent(poolKey, _addressResolver, _remoteCertificateValidationCallback, clientCertificate, _credentialProvider)
                    : _options.Pooling ? _pool : null;
                _opening = true;
#if NET8_0_OR_GREATER
                var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, _source?.ClosingToken ?? CancellationToken.None);
#else
                var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
#endif
                _openingCancellation = cancellation;
                return new OpenContext(_options, pool, poolKey, _addressResolver, _endpointSelector, clientCertificate, _remoteCertificateValidationCallback, ++_openGeneration, cancellation, token, Transaction.Current, registryPool, _credentialProvider);
            }
        }

        private PhysicalSession RentSession(OpenContext context)
        {
            PhysicalSession? session = null;
            try
            {
                if (context.Pool == null)
                {
                    var options = CredentialAcquisition.Resolve(context.Options, context.CredentialProvider, context.Token);
                    context.Credential = options.Credential;
                    session = new PhysicalSession(options, context.Resolver, context.Selector, context.ClientCertificate, remoteCertificateValidationCallback: context.RemoteCertificateValidationCallback);
                }
                else session = context.Pool.Rent(context.Options, context.Resolver, context.Selector, out _, context.Token, context.PoolRentReserved, credential => context.Credential = credential);
                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (!_opening || _session != null || context.Generation != _openGeneration) throw new OperationCanceledException("Connection opening was canceled.");
                    _session = session;
                    _opening = false;
                }
                return session;
            }
            catch
            {
                ClearOpening(context);
                if (session != null)
                {
                    if (context.Pool != null) context.Pool.Discard(session); else session.Dispose();
                }
                ReleasePoolIfEmpty(context.Pool, context.PoolKey);
                throw;
            }
        }

        private async Task<PhysicalSession> RentSessionAsync(OpenContext context, CancellationToken token)
        {
            PhysicalSession? session = null;
            try
            {
                if (context.Pool == null)
                {
                    var options = await CredentialAcquisition.ResolveAsync(context.Options, context.CredentialProvider, token).ConfigureAwait(false);
                    context.Credential = options.Credential;
                    session = new PhysicalSession(options, context.Resolver, context.Selector, context.ClientCertificate, remoteCertificateValidationCallback: context.RemoteCertificateValidationCallback);
                }
                else session = await context.Pool.RentAsync(context.Options, context.Resolver, context.Selector, token, context.PoolRentReserved, credential => context.Credential = credential).ConfigureAwait(false);
                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (!_opening || _session != null || context.Generation != _openGeneration) throw new OperationCanceledException("Connection opening was canceled.");
                    _session = session;
                    _opening = false;
                }
                return session;
            }
            catch
            {
                ClearOpening(context);
                if (session != null)
                {
                    if (context.Pool != null) context.Pool.Discard(session); else session.Dispose();
                }
                ReleasePoolIfEmpty(context.Pool, context.PoolKey);
                throw;
            }
        }

        private sealed class OpenContext
        {
            internal OpenContext(OceanBaseConnectionOptions options, PhysicalSessionPool? pool, string poolKey,
                IOceanBaseAddressResolver? resolver, EndpointSelector selector, X509Certificate2? clientCertificate, RemoteCertificateValidationCallback? remoteCertificateValidationCallback, long generation,
                CancellationTokenSource cancellation, CancellationToken callerToken, Transaction? ambientTransaction, bool poolRentReserved, IOceanBaseCredentialProvider? credentialProvider)
            {
                Options = options; Pool = pool; PoolKey = poolKey; Resolver = resolver; Selector = selector; ClientCertificate = clientCertificate; Generation = generation; Cancellation = cancellation; CallerToken = callerToken; AmbientTransaction = ambientTransaction;
                PoolRentReserved = poolRentReserved;
                CredentialProvider = credentialProvider;
                RemoteCertificateValidationCallback = remoteCertificateValidationCallback;
                if (options.ConnectRetryCount > 0 || credentialProvider != null || pool != null && resolver != null)
                {
                    RouteBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                    if (options.ConnectionTimeoutSeconds > 0) RouteBudget.CancelAfter(TestHooks.ScaleTimeout(TimeSpan.FromSeconds(options.ConnectionTimeoutSeconds)));
                }
            }
            internal OceanBaseConnectionOptions Options { get; }
            internal PhysicalSessionPool? Pool { get; }
            internal bool PoolRentReserved { get; }
            internal string PoolKey { get; }
            internal IOceanBaseAddressResolver? Resolver { get; }
            internal IOceanBaseCredentialProvider? CredentialProvider { get; }
            internal OceanBaseCredential? Credential { get; set; }
            internal EndpointSelector Selector { get; }
            internal X509Certificate2? ClientCertificate { get; }
            internal RemoteCertificateValidationCallback? RemoteCertificateValidationCallback { get; }
            internal long Generation { get; }
            internal CancellationTokenSource Cancellation { get; }
            internal CancellationToken CallerToken { get; }
            internal Transaction? AmbientTransaction { get; }
            internal CancellationTokenSource? RouteBudget { get; }
            internal CancellationToken Token => RouteBudget?.Token ?? Cancellation.Token;
            internal void Dispose() { RouteBudget?.Dispose(); Cancellation.Dispose(); }
        }

        private void EnsureOpening(PhysicalSession session)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_session, session)) throw new OperationCanceledException("Connection was closed during opening.");
            }
        }

        private void PublishOpen(PhysicalSession session, OpenContext context)
        {
#if NET8_0_OR_GREATER
            if (_source != null) { _source.PublishOpen(() => FinishOpen(session, context)); return; }
#endif
            FinishOpen(session, context);
        }

        private void FinishOpen(PhysicalSession session, OpenContext context)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                context.Credential?.EnsureValid();
                if (session.IsCredentialExpired) throw new OceanBaseException("The supplied credential has expired.");
                if (!ReferenceEquals(_session, session) || session.State != SessionState.Open)
                    throw new OperationCanceledException("Connection was closed during opening.");
            }
        }

        private void FailedOpen(OpenContext context, PhysicalSession session, long elapsed, Exception error)
        {
            if (context.Pool != null) context.Pool.Discard(session); else session.Dispose();
            ReleasePoolIfEmpty(context.Pool, context.PoolKey);
            lock (_gate) { if (ReferenceEquals(_session, session)) _session = null; }
            ClearOpening(context);
            _log.Failed(session.Endpoint, elapsed, error);
        }

        private void ClearOpening(OpenContext context)
        {
            lock (_gate)
            {
                if (context.Generation == _openGeneration && ReferenceEquals(_openingCancellation, context.Cancellation))
                {
                    _opening = false;
                    _openingCancellation = null;
                }
            }
        }

        private Exception NormalizeOpenError(OpenContext context, Exception error, PhysicalSession? session)
        {
            if (context.CallerToken.IsCancellationRequested)
                return new OperationCanceledException("Connection opening canceled.", error, context.CallerToken);
#if NET8_0_OR_GREATER
            if (_source?.IsDisposed == true)
                return new ObjectDisposedException(nameof(OceanBaseDataSource));
#endif
            if (context.RouteBudget?.IsCancellationRequested == true && !context.Cancellation.IsCancellationRequested)
                return new TimeoutException("Connection opening timed out.", error);
            if (session == null && context.Resolver != null && !(error is OceanBaseException || error is OperationCanceledException || error is TimeoutException || error is ObjectDisposedException))
                return new OceanBaseException("Address resolution or connection opening failed.", innerException: error);
            return error;
        }

        public override void Close() => CloseCore(null);
        internal void CloseSession(PhysicalSession session, long openGeneration) => CloseCore(session, openGeneration);
        private void CloseCore(PhysicalSession? requiredSession, long? requiredOpenGeneration = null)
        {
            var closing = DetachForClose(requiredSession, requiredOpenGeneration);
            try { closing.OpenCancellation?.Cancel(); } catch (ObjectDisposedException) { }
            if (closing.Cleanup == null) return;
            try
            {
                using (closing.Cleanup.Enter())
                    if (closing.Previous == ConnectionState.Open) OnStateChange(new StateChangeEventArgs(closing.Previous, ConnectionState.Closed));
            }
            finally { closing.Cleanup.Complete(); }
        }

#if NETSTANDARD2_1 || NET8_0_OR_GREATER
        public override Task CloseAsync() => CloseCoreAsync(null);
        internal Task CloseSessionAsync(PhysicalSession session, long openGeneration) => CloseCoreAsync(session, openGeneration);
        private async Task CloseCoreAsync(PhysicalSession? requiredSession, long? requiredOpenGeneration = null)
        {
            var closing = DetachForClose(requiredSession, requiredOpenGeneration);
            try { closing.OpenCancellation?.Cancel(); } catch (ObjectDisposedException) { }
            if (closing.Cleanup == null) return;
            try
            {
                using (closing.Cleanup.Enter())
                    if (closing.Previous == ConnectionState.Open) OnStateChange(new StateChangeEventArgs(closing.Previous, ConnectionState.Closed));
            }
            finally { await closing.Cleanup.CompleteAsync().ConfigureAwait(false); }
        }
        public override async ValueTask DisposeAsync()
        {
            lock (_gate) _disposed = true;
            await CloseAsync().ConfigureAwait(false);
            base.Dispose(true);
            GC.SuppressFinalize(this);
        }
#endif
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_gate) _disposed = true;
                Close();
            }
            base.Dispose(disposing);
        }

        public override void EnlistTransaction(Transaction? transaction)
            => EnlistTransactionCore(transaction, CancellationToken.None);

        private void EnlistTransactionCore(Transaction? transaction, CancellationToken openingToken)
        {
            if (transaction == null) throw new ArgumentNullException(nameof(transaction));
            if (transaction.TransactionInformation.Status != TransactionStatus.Active)
                throw new InvalidOperationException("The transaction is not active.");
            if (transaction.TransactionInformation.DistributedIdentifier != Guid.Empty)
                throw new NotSupportedException("Distributed transaction promotion is not supported.");
            long openGeneration;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_session == null || _session.State != SessionState.Open)
                    throw new InvalidOperationException("The connection must be open before enlisting a transaction.");
                if (_ambientTransaction != null)
                {
                    if (SameTransaction(_ambientTransaction, transaction))
                    {
                        if (_transaction == null) throw new InvalidOperationException("The connection's ambient transaction has already ended on this connection.");
                        return;
                    }
                    throw new InvalidOperationException("The connection is already enlisted in another transaction.");
                }
                if (_transaction != null) throw new InvalidOperationException("A local transaction is already active.");
                _ambientTransaction = transaction;
                openGeneration = _openGeneration;
            }

            var enlistment = new AmbientEnlistment(this, transaction, openGeneration, openingToken);
            try
            {
                if (!transaction.EnlistPromotableSinglePhase(enlistment))
                    throw new NotSupportedException("An ambient transaction supports only one database resource; distributed promotion is not supported.");
            }
            catch
            {
                enlistment.Deactivate();
                var local = enlistment.LocalTransaction;
                if (local != null)
                {
                    try { DisposeTransaction(local); }
                    catch { local.Session.Break(); }
                }
                lock (_gate)
                {
                    if (SameTransaction(_ambientTransaction, transaction)) _ambientTransaction = null;
                }
                throw;
            }
        }
        protected override DbCommand CreateDbCommand()
        {
            lock (_gate) { ThrowIfDisposed(); return new OceanBaseCommand { Connection = this, CommandTimeout = _builder.CommandTimeout }; }
        }
        protected override DbProviderFactory DbProviderFactory => OceanBaseProviderFactory.Instance;
        internal PhysicalSession GetOpenSession(object? owner = null)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_session == null || _session.State != SessionState.Open || _session.IsReservedForOther(owner))
                    throw new InvalidOperationException("The connection must be open and have no active operation.");
                return _session;
            }
        }
        internal ConnectionLog Log => _log;
        internal void EnsureAmbientTransaction()
        {
            var current = Transaction.Current;
            if (current == null) return;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_ambientTransaction == null) throw new InvalidOperationException("The connection is not enlisted in the current transaction.");
                if (!SameTransaction(_ambientTransaction, current)) throw new InvalidOperationException("The connection is enlisted in a different transaction.");
                if (_transaction == null) throw new InvalidOperationException("The connection's ambient transaction has already ended on this connection.");
            }
        }

        internal void EndAmbientTransaction(Transaction transaction, OceanBaseTransaction local, bool commit)
        {
            try
            {
                lock (_gate)
                {
                    if (!SameTransaction(_ambientTransaction, transaction) || !ReferenceEquals(_transaction, local))
                        throw new InvalidOperationException("The ambient transaction is no longer active on this connection.");
                }
                FinishTransaction(local, StartTransactionEnd(local, CancellationToken.None, allowAmbient: true), commit);
            }
            finally
            {
                lock (_gate)
                {
                    if (SameTransaction(_ambientTransaction, transaction)) _ambientTransaction = null;
                }
            }
        }

        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(OceanBaseConnection)); }

        private static bool SameTransaction(Transaction? left, Transaction? right) =>
            left != null && right != null && left.Equals(right);

        private void FinishClose(PhysicalSession? session, string? endpoint, PhysicalSessionPool? pool, string poolKey, int timeout, List<Action>? deferredLogs)
        {
            if (session == null) return;
            try
            {
                if (pool != null)
                {
                    try { pool.Return(session, _log, timeout); }
                    finally { ReleasePoolIfEmpty(pool, poolKey); }
                }
                else session.Dispose();
            }
            finally { if (deferredLogs != null) foreach (var write in deferredLogs) write(); }
            _log.Closed(endpoint!);
        }

        private async Task FinishCloseAsync(PhysicalSession? session, string? endpoint, PhysicalSessionPool? pool, string poolKey, int timeout, List<Action>? deferredLogs)
        {
            if (session == null) return;
            try
            {
                if (pool != null)
                {
                    try { await pool.ReturnAsync(session, _log, timeout).ConfigureAwait(false); }
                    finally { ReleasePoolIfEmpty(pool, poolKey); }
                }
                else session.Dispose();
            }
            finally { if (deferredLogs != null) foreach (var write in deferredLogs) write(); }
            _log.Closed(endpoint!);
        }

        private void ReleasePoolIfEmpty(PhysicalSessionPool? pool, string poolKey)
        {
            if (pool == null) return;
#if NET8_0_OR_GREATER
            if (_source != null) return;
#endif
            if (PhysicalSessionPoolRegistry.ReleaseIfEmpty(poolKey, pool))
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_pool, pool)) _pool = null;
                }
            }
        }
    }
}
