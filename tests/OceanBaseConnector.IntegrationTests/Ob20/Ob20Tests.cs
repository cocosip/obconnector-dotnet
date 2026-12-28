using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OceanBaseConnector.IntegrationTests.Infrastructure;
using Xunit;

namespace OceanBaseConnector.IntegrationTests.Ob20;

/// <summary>
/// Runs only against profiles whose options enable OB 2.0 protocol framing
/// (optionally with full-link trace): ordinary SQL, prepared statements and
/// cursor fetches must behave identically under the negotiated framing.
/// </summary>
public sealed class Ob20Tests
{
    [IntegrationTheory("ob20")]
    [MemberData(nameof(ProfileTheoryData.WithTag), new object[] { "ob20" }, MemberType = typeof(ProfileTheoryData))]
    public async Task TextAndPreparedSqlSucceedUnderOb20(string profileName)
    {
        await using var db = new DatabaseContext(IntegrationEnvironment.GetProfile(profileName));
        Assert.True(db.Profile.CreateBuilder().UseOb20, "The ob20 tag requires the useOb20 option.");
        await using var connection = await db.OpenAsync();
        Assert.Equal(db.Profile.Mode, connection.CompatibilityMode);
        Assert.True(IsOb20Negotiated(connection), "The server must negotiate actual OB20 framing.");
        DatabaseContext.EqualNumber(await db.ScalarAsync(connection, db.SelectOne, CancellationToken.None), 1,
            "Text SQL must succeed under OB20 framing.");
        await using var command = db.Command(connection,
            "SELECT " + db.ParameterSql(":value") + (db.Oracle ? " FROM DUAL" : ""));
        DatabaseContext.Parameter(command, "value", 42, DbType.Int32);
        await command.PrepareAsync();
        DatabaseContext.EqualNumber(await command.ExecuteScalarAsync(), 42,
            "Prepared SQL must succeed under OB20 framing.");
    }

    [IntegrationTheory("trace")]
    [MemberData(nameof(ProfileTheoryData.WithOb20Trace), MemberType = typeof(ProfileTheoryData))]
    public async Task FullLinkTraceKeepsSqlWorking(string profileName)
    {
        await using var db = new DatabaseContext(IntegrationEnvironment.GetProfile(profileName));
        Assert.True(db.Profile.CreateBuilder().EnableFullLinkTrace, "This suite requires the full-link trace option.");
        var builder = db.Profile.CreateBuilder();
        builder.Pooling = false;
        using var trace = new TraceObserver();
        await using var connection = new OceanBaseConnection(builder.ConnectionString);
        await connection.OpenAsync();
        try
        {
            Assert.True(trace.Negotiated, "The trace profile must complete protocol negotiation.");
            Assert.Equal("ob20", trace.RequestedLayer);
            Assert.Equal("ob20", trace.Layer);
            Assert.True(trace.TraceRequested);
            Assert.True(trace.TraceEnabled, "The server must negotiate the OB20 full-link trace capability.");
            await db.ExecuteAsync(connection, "SET ob_enable_show_trace=on", CancellationToken.None);
            for (var i = 0; i < 3; i++)
                DatabaseContext.EqualNumber(await db.ScalarAsync(connection, db.SelectOne, CancellationToken.None), 1,
                    "SQL must succeed while full-link trace context is attached.");
            Assert.True(trace.ExtraInfoWrites > 0,
                "The server must provide trace policy so the driver emits trace extra-info frames.");
        }
        finally
        {
            if (connection.State == ConnectionState.Open)
                await db.ExecuteAsync(connection, "SET ob_enable_show_trace=off", CancellationToken.None);
        }
    }

    private static bool IsOb20Negotiated(OceanBaseConnection connection)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = typeof(OceanBaseConnection).GetField("_session", flags)?.GetValue(connection);
        var channel = session?.GetType().GetField("_channel", flags)?.GetValue(session);
        return channel?.GetType().GetField("_ob20", flags)?.GetValue(channel) != null;
    }

    private sealed class TraceObserver : IObserver<DiagnosticListener>, IDisposable
    {
        private readonly object _gate = new();
        private readonly List<IDisposable> _subscriptions = new();
        private readonly IDisposable _all;
        private long _channel = -1;

        public TraceObserver() => _all = DiagnosticListener.AllListeners.Subscribe(this);
        public bool Negotiated { get; private set; }
        public string? RequestedLayer { get; private set; }
        public string? Layer { get; private set; }
        public bool TraceRequested { get; private set; }
        public bool TraceEnabled { get; private set; }
        public int ExtraInfoWrites { get; private set; }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name != "OceanBaseConnector.Protocol") return;
            lock (_gate)
            {
                _subscriptions.Add(listener.Subscribe(new Events(this)));
            }
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }

        public void Dispose()
        {
            IDisposable[] subscriptions;
            lock (_gate)
            {
                subscriptions = _subscriptions.ToArray();
                _subscriptions.Clear();
            }
            _all.Dispose();
            foreach (var subscription in subscriptions) subscription.Dispose();
        }

        private void Record(KeyValuePair<string, object?> item)
        {
            if (item.Value is not IReadOnlyDictionary<string, object?> fields) return;
            lock (_gate)
            {
                if (item.Key == "OceanBaseConnector.Protocol.Negotiated")
                {
                    if (fields.TryGetValue("ChannelId", out var id) && id is long channel) _channel = channel;
                    Negotiated = true;
                    RequestedLayer = fields.GetValueOrDefault("RequestedLayer") as string;
                    Layer = fields.GetValueOrDefault("Layer") as string;
                    TraceRequested = fields.GetValueOrDefault("FullLinkTraceRequested") is true;
                    TraceEnabled = fields.GetValueOrDefault("FullLinkTraceEnabled") is true;
                    return;
                }
                if (item.Key != "OceanBaseConnector.Protocol.Frame" ||
                    !Equals(fields.GetValueOrDefault("Layer"), "ob20") ||
                    !Equals(fields.GetValueOrDefault("Direction"), "write") ||
                    fields.GetValueOrDefault("ChannelId") is not long writeChannel ||
                    writeChannel != _channel ||
                    fields.GetValueOrDefault("Flags") is not uint flags ||
                    (flags & 1) == 0)
                {
                    return;
                }
                ExtraInfoWrites++;
            }
        }

        private sealed class Events(TraceObserver owner) : IObserver<KeyValuePair<string, object?>>
        {
            public void OnNext(KeyValuePair<string, object?> item) => owner.Record(item);
            public void OnError(Exception error) { }
            public void OnCompleted() { }
        }
    }
}
