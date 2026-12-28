using System;
using System.Data;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using OceanBaseConnector.IntegrationTests.Infrastructure;
using Xunit;

namespace OceanBaseConnector.IntegrationTests.Connections;

/// <summary>
/// Live VerifyFull checks against a direct TLS endpoint using an explicitly
/// supplied private CA. The CA file must stay outside the repository.
/// </summary>
public sealed class TlsValidationTests
{
    public static TheoryData<string, bool> Cases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var profile in IntegrationEnvironment.Profiles)
            if (profile.HasTag("direct"))
                foreach (var asynchronous in new[] { false, true })
                    data.Add(profile.Name, asynchronous);
        return data;
    }

    [IntegrationTheory("tlsCa")]
    [MemberData(nameof(Cases))]
    public async Task VerifyFullTrustsConfiguredRootAndHostname(string profileName, bool asynchronous)
    {
        await using var db = new DatabaseContext(IntegrationEnvironment.GetProfile(profileName));
        using var root = LoadRoot();
        var builder = db.Profile.CreateBuilder();
        builder.TlsMode = OceanBaseTlsMode.VerifyFull;
        builder.Pooling = true;
        await using var connection = new OceanBaseConnection(builder.ConnectionString)
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) => ValidateCertificate(certificate, errors, root),
        };
        await OpenAsync(connection, asynchronous);
        DatabaseContext.EqualNumber(await db.ScalarAsync(connection, db.SelectOne, CancellationToken.None), 1,
            "SQL must succeed over the verified TLS connection.");
        await CloseAsync(connection, asynchronous);
        await OpenAsync(connection, asynchronous);
        DatabaseContext.EqualNumber(await db.ScalarAsync(connection, db.SelectOne, CancellationToken.None), 1,
            "The pooled verified TLS session must remain usable after reopen.");
        await CloseAsync(connection, asynchronous);
    }

    [IntegrationTheory("tlsCa")]
    [MemberData(nameof(Cases))]
    public async Task VerifyFullRejectsWrongHostname(string profileName, bool asynchronous)
    {
        await using var db = new DatabaseContext(IntegrationEnvironment.GetProfile(profileName));
        using var root = LoadRoot();
        var builder = db.Profile.CreateBuilder();
        builder.TlsMode = OceanBaseTlsMode.VerifyFull;
        builder.TlsServerName = "invalid-name.example.invalid";
        builder.Pooling = false;
        await using var connection = new OceanBaseConnection(builder.ConnectionString)
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) => ValidateCertificate(certificate, errors, root),
        };
        var error = await AssertOpenFailsAsync(connection, asynchronous);
        Assert.IsAssignableFrom<AuthenticationException>(error.InnerException);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [IntegrationTheory("tlsCa")]
    [MemberData(nameof(Cases))]
    public async Task VerifyFullRejectsUntrustedRoot(string profileName, bool asynchronous)
    {
        await using var db = new DatabaseContext(IntegrationEnvironment.GetProfile(profileName));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=OceanBase Wrong Test Root", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var wrongRoot = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var builder = db.Profile.CreateBuilder();
        builder.TlsMode = OceanBaseTlsMode.VerifyFull;
        builder.Pooling = false;
        await using var connection = new OceanBaseConnection(builder.ConnectionString)
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) => ValidateCertificate(certificate, errors, wrongRoot),
        };
        var error = await AssertOpenFailsAsync(connection, asynchronous);
        Assert.IsAssignableFrom<AuthenticationException>(error.InnerException);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    private static X509Certificate2 LoadRoot()
    {
        var path = Environment.GetEnvironmentVariable(IntegrationEnvironment.TlsCaFileVariable);
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException($"{IntegrationEnvironment.TlsCaFileVariable} must point to the private CA PEM file.");
        return X509CertificateLoader.LoadCertificateFromFile(path);
    }

    private static bool ValidateCertificate(X509Certificate? certificate, SslPolicyErrors errors, X509Certificate2 root)
    {
        if (certificate is null ||
            (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0)
        {
            return false;
        }
        using var leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(leaf);
    }

    private static async Task OpenAsync(OceanBaseConnection connection, bool asynchronous)
    {
        if (asynchronous) await connection.OpenAsync(); else connection.Open();
    }

    private static async Task CloseAsync(OceanBaseConnection connection, bool asynchronous)
    {
        if (asynchronous) await connection.CloseAsync(); else connection.Close();
    }

    private static async Task<OceanBaseException> AssertOpenFailsAsync(OceanBaseConnection connection, bool asynchronous)
    {
        if (asynchronous) return await Assert.ThrowsAsync<OceanBaseException>(() => connection.OpenAsync());
        return Assert.Throws<OceanBaseException>(() => connection.Open());
    }
}
