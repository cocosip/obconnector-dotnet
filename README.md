# OceanBaseConnector

[![CI/CD](https://github.com/cocosip/obconnector-dotnet/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/cocosip/obconnector-dotnet/actions/workflows/ci-cd.yml)
[![NuGet](https://img.shields.io/nuget/v/OceanBaseConnector.svg)](https://www.nuget.org/packages/OceanBaseConnector/)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A managed ADO.NET provider for OceanBase MySQL and Oracle tenant compatibility modes.
One provider shares protocol infrastructure and keeps mode-specific SQL, binding, types and metadata.
It does not promise complete native MySQL or Oracle driver compatibility.

The driver is experimental. Live evidence covers selected OceanBase 4.4.2.2 cases on Windows,
including direct MySQL/Oracle tenants with VerifyFull chain/hostname validation through an explicit
CA, and OB20 framing plus enabled modern full-link trace on both direct 2881 and ODP 4.4.1.0
(backend zlib:6). Oracle server/permission/shape failures remain recorded; OS trust-store
VerifyFull/mTLS, collector/Show Trace result rows, client-facing compressed OB20, standard
CLIENT_COMPRESS frames, multi-node ODP/HA, other versions and full platform/load matrices remain open.

Start with the [documentation index](docs/README.md):

- [Feature and capability matrix](docs/obconnector-dotnet-progress.md): MySQL/Oracle scope and implemented subsets.
- [Compatibility and known limitations](docs/compatibility.md): evidence, retained TLS/environment limits and open server boundaries.
- [Connection strings](docs/connection-strings.md): every keyword, default, validation rule and example.
- [API reference and architecture](docs/obconnector-dotnet-architecture-design.md): configuration, type, pooling, TLS, transaction and metadata contracts.

Core connections, commands, parameters, readers and transactions use ADO.NET APIs. Pooling, caching,
batch optimizations, Oracle LOB/complex types/XA, discovery and protocol extensions have explicit
options and boundaries. Sent operations with unknown outcomes are never replayed automatically.
TLS defaults to VerifyFull; the local plain-transport test environments require an explicit Disabled setting.

## Packages

| Package | Version | Purpose |
| --- | --- | --- |
| `OceanBaseConnector` | [![NuGet](https://img.shields.io/nuget/v/OceanBaseConnector.svg)](https://www.nuget.org/packages/OceanBaseConnector/) | Connections, commands, parameters, readers and transactions. |
| `OceanBaseConnector.DependencyInjection` | [![NuGet](https://img.shields.io/nuget/v/OceanBaseConnector.DependencyInjection.svg)](https://www.nuget.org/packages/OceanBaseConnector.DependencyInjection/) | Optional dependency injection integration. |

Both packages target `netstandard2.0`, `netstandard2.1`, `net8.0`, `net9.0` and `net10.0`. Data sources and batches are available on the .NET 8/9/10 assets.

## Usage

This example uses Oracle mode and a server certificate trusted by the client:

```csharp
using System.Data;
using OceanBaseConnector;

using var connection = new OceanBaseConnection(
    "Server=db.example;Port=2881;User ID=test_user@tenant;Password=replace-me;CompatibilityMode=Oracle");
await connection.OpenAsync();

using var command = connection.CreateCommand();
command.CommandText = "select :value from dual";
var parameter = command.CreateParameter();
parameter.ParameterName = "value";
parameter.DbType = DbType.Int32;
parameter.Value = 42;
command.Parameters.Add(parameter);

var result = await command.ExecuteScalarAsync();
```

For the complete keyword list, defaults and validation rules see the [connection string reference](docs/connection-strings.md).

`CompatibilityMode` defaults to `Auto`: omit it or set `CompatibilityMode=Auto` to detect the tenant mode. Set `CompatibilityMode=MySql` or `CompatibilityMode=Oracle` to require that mode; a mismatch fails Open. This setting does not change the server mode.

TLS defaults to `VerifyFull`, validating certificate trust and hostnames. Set `Check Certificate Revocation=true` to enable platform revocation checks. See the [connection string reference](docs/connection-strings.md) for TLS, pooling, credentials and other keywords, and the [TLS contracts](docs/obconnector-dotnet-architecture-design.md#tls-server-validation) for client certificates, validation callbacks and pooling lifetimes. See the [feature matrix](docs/obconnector-dotnet-progress.md) and [compatibility guide](docs/compatibility.md) for supported modes, types, options and limits.

## Build and test

Requires the .NET 10 SDK (including the .NET 10 runtime). Tests target and run on .NET 10. The repository's
`global.json` opts `dotnet test` into Microsoft.Testing.Platform, which xUnit.net v3 uses.

```powershell
dotnet restore OceanBaseConnector.slnx
dotnet build OceanBaseConnector.slnx -c Release --no-restore
dotnet test --solution OceanBaseConnector.slnx -c Release --no-build --no-restore -p:RunSlowTests=true
dotnet pack OceanBaseConnector.slnx -c Release --no-build --no-restore -o artifacts/packages
```

Plain `dotnet test` runs the fast smoke suite (real-time protocol and multi-asset acceptance tests are tagged `Slow`). Pass `-p:RunSlowTests=true` to run the complete suite as shown above. CI runs the full unit, dependency-injection and consumer suites on every push and pull request; only suites that require a live database stay opt-in.

Real-database tests require explicit opt-in and configured profiles; see the [integration guide](tests/OceanBaseConnector.IntegrationTests/README.md) and [acceptance guide](tests/OceanBaseConnector.Acceptance/README.md). Without `OB_REQUIRE_INTEGRATION=1`, `dotnet test` skips the integration project entirely. TLS/mTLS acceptance belongs to the separate [security suite](tests/OceanBaseConnector.SecurityTests/README.md). To verify locally built packages, run `pwsh -File eng/Verify-Packages.ps1 -PackageDirectory artifacts/packages`. See [CI/CD and releases](docs/ci-cd.md) for the workflow, shared release scripts and release steps.

## License

[MIT](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md).
