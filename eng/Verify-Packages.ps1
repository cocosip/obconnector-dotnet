#Requires -Version 7.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [switch]$VerifyNetFramework,
    [switch]$VerifyLive
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($VerifyNetFramework -and !$IsWindows) { throw '-VerifyNetFramework requires Windows and the .NET Framework 4.8 targeting pack.' }
$liveProfiles = @()
if ($VerifyLive) {
    if ($env:OB_REQUIRE_INTEGRATION -ne '1') { throw '-VerifyLive requires OB_REQUIRE_INTEGRATION=1.' }
    foreach ($variable in @('OB_MYSQL_CONNECTION_STRING', 'OB_ORACLE_CONNECTION_STRING')) {
        $value = [Environment]::GetEnvironmentVariable($variable)
        if ([string]::IsNullOrWhiteSpace($value)) { throw "-VerifyLive requires $variable." }
        $liveProfiles += $value
    }
}
$repository = Split-Path $PSScriptRoot -Parent
$feed = (Resolve-Path -LiteralPath $PackageDirectory).Path
[xml]$rootProperties = Get-Content -LiteralPath (Join-Path $repository 'Directory.Build.props') -Raw
$version = [string]$rootProperties.Project.PropertyGroup.Version
[xml]$packageVersions = Get-Content -LiteralPath (Join-Path $repository 'Directory.Packages.props') -Raw
$cryptoMinimum = ([string]($packageVersions.SelectSingleNode('//PackageVersion[@Include="BouncyCastle.Cryptography"]')).Version) -replace '^\[|,\)$', ''
$compressionMinimum = ([string]($packageVersions.SelectSingleNode('//PackageVersion[@Include="SharpZipLib"]')).Version) -replace '^\[|,\)$', ''
$encodingMinimum = ([string]($packageVersions.SelectSingleNode('//PackageVersion[@Include="System.Text.Encoding.CodePages"]')).Version) -replace '^\[|,\)$', ''
$targets = @('netstandard2.0', 'netstandard2.1', 'net8.0', 'net9.0', 'net10.0')
$packages = @('OceanBaseConnector', 'OceanBaseConnector.DependencyInjection')
$hashes = @{}

function Assert-Package($condition, [string]$message) {
    if (!$condition) { throw $message }
}

# NuGet may normalize [minimum,) to its equivalent bare minimum in nuspec metadata.
function Test-MinimumVersion([string]$range, [string]$minimum) {
    return $range -eq $minimum -or $range -match ('^\[' + [regex]::Escape($minimum) + ',\s*\)$')
}

function Invoke-Dotnet([string[]]$arguments) {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE): $($arguments -join ' ')" }
}

function Invoke-LiveConsumer([string]$executable, [string[]]$arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($executable)
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $deadline = [Diagnostics.Stopwatch]::StartNew()
        $output = $process.StandardOutput.ReadToEndAsync(); $errors = $process.StandardError.ReadToEndAsync()
        $encoded = foreach ($profile in $liveProfiles) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($profile)) }
        $delivery = $process.StandardInput.WriteLineAsync([string]::Join([Environment]::NewLine, $encoded))
        $deliveryClosed = $false
        while (!$deliveryClosed -or !$process.HasExited) {
            if ($deadline.Elapsed.TotalSeconds -gt 180) { $process.Kill($true); throw 'Live package consumer exceeded its deadline; cleanup is unconfirmed.' }
            if (!$deliveryClosed -and $delivery.IsCompleted) {
                try { [void]$delivery.GetAwaiter().GetResult(); $process.StandardInput.Close(); $deliveryClosed = $true }
                catch { throw 'Live package consumer input failed; cleanup is unconfirmed.' }
            }
            if ($process.WaitForExit(250) -and !$deliveryClosed) { [Threading.Thread]::Sleep(10) }
        }
        $lines = @($output.GetAwaiter().GetResult() -split '\r?\n' | Where-Object { $_ -ne '' })
        $expected = foreach ($mode in @('MySql', 'Oracle')) {
            foreach ($execution in @('sync', 'async')) {
                foreach ($reading in @('buffered', 'sequential')) { "PASS live $mode $execution $reading cleanup" }
            }
        }
        $expected += 'PASS live package scenarios=8'
        $valid = $lines.Count -eq $expected.Count
        if ($valid) { for ($i = 0; $i -lt $expected.Count; $i++) { if ($lines[$i] -cne $expected[$i]) { $valid = $false; break } } }
        if ($process.ExitCode -ne 0 -or !$valid -or $errors.GetAwaiter().GetResult().Length -ne 0) {
            throw 'Live package consumer failed; raw child output suppressed to protect connection details. Cleanup is not certified.'
        }
        $lines | ForEach-Object { Write-Host $_ }
    } finally { if (!$process.HasExited) { $process.Kill($true) }; $process.Dispose() }
}

foreach ($id in $packages) {
    $packagePath = Join-Path $feed "$id.$version.nupkg"
    $hashes[$id] = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($packagePath)))
    $archive = [IO.Compression.ZipFile]::OpenRead($packagePath)
    try {
        $manifest = @($archive.Entries | Where-Object FullName -Like '*.nuspec')
        Assert-Package ($manifest.Count -eq 1) "$id must have exactly one nuspec."
        $reader = [IO.StreamReader]::new($manifest[0].Open())
        try { [xml]$nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $metadata = $nuspec.package.metadata
        Assert-Package ($metadata.id -eq $id -and $metadata.version -eq $version) "$id identity/version mismatch."
        Assert-Package ($metadata.license.type -eq 'expression' -and $metadata.license.InnerText -eq 'MIT') "$id must declare the MIT license expression."
        $readme = $metadata.SelectSingleNode('*[local-name()="readme"]')
        Assert-Package ($null -ne $readme -and $readme.InnerText -eq 'README.md') "$id must declare README.md."
        $icon = $metadata.SelectSingleNode('*[local-name()="icon"]')
        Assert-Package ($null -ne $icon -and $icon.InnerText -eq 'oceanbase.png') "$id must declare oceanbase.png."
        foreach ($document in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
            $entry = $archive.GetEntry($document)
            Assert-Package ($null -ne $entry -and $entry.Length -gt 0) "$id is missing $document."
        }
        $iconEntry = $archive.GetEntry('oceanbase.png')
        Assert-Package ($null -ne $iconEntry -and $iconEntry.Length -gt 0) "$id is missing oceanbase.png."
        Assert-Package ($metadata.repository.type -eq 'git' -and $metadata.repository.url -eq 'https://github.com/cocosip/obconnector-dotnet') "$id repository metadata mismatch."
        $packageTargets = $targets
        $actualAssets = @($archive.Entries.FullName | Where-Object { $_ -like 'lib/*/*.dll' })
        $expectedAssets = @($packageTargets | ForEach-Object { "lib/$_/$id.dll" })
        Assert-Package (@(Compare-Object $actualAssets $expectedAssets).Count -eq 0) "$id has unexpected lib assets."
        $groups = @($metadata.dependencies.group)
        Assert-Package ($groups.Count -eq $packageTargets.Count) "$id dependency group count mismatch."
        foreach ($target in $packageTargets) {
            $nuspecTarget = $target.Replace('netstandard', '.NETStandard')
            $group = @($groups | Where-Object targetFramework -eq $nuspecTarget)
            Assert-Package ($group.Count -eq 1) "$id is missing dependency group $target."
            $dependencies = @($group[0].dependency)
            Assert-Package (@($dependencies | Where-Object { $_.id -eq 'Microsoft.NET.Test.Sdk' -or $_.id -like 'xunit*' }).Count -eq 0) "$id/$target must not publish test-tool dependencies."
            # netstandard assets floor on the same extensions line as net10.0.
            $major = if ($target -like 'netstandard*') { 10 } else { [int]$target.Substring(3).Split('.')[0] }
            $extensions = @($dependencies | Where-Object id -Like 'Microsoft.Extensions.*')
            Assert-Package ($extensions.Count -gt 0) "$id/$target is missing Microsoft.Extensions dependencies."
            foreach ($dependency in $extensions) {
                $minimum = switch ($major) { 8 { '8.0.0' } 9 { '9.0.0' } 10 { '10.0.0' } }
                Assert-Package (Test-MinimumVersion $dependency.version $minimum) "$id/$target must allow $($dependency.id) $minimum or newer without an upper bound."
            }
            if ($id -eq $packages[1]) {
                $core = @($dependencies | Where-Object id -eq $packages[0])
                Assert-Package ($core.Count -eq 1 -and (Test-MinimumVersion $core[0].version $version)) 'DI must allow the current core version or newer without an upper bound.'
            } else {
                $compression = @($dependencies | Where-Object id -eq 'SharpZipLib')
                Assert-Package ($compression.Count -eq 1 -and (Test-MinimumVersion $compression[0].version $compressionMinimum)) "$target must declare the centrally managed compression dependency."
                $cryptography = @($dependencies | Where-Object id -eq 'BouncyCastle.Cryptography')
                Assert-Package ($cryptography.Count -eq 1 -and (Test-MinimumVersion $cryptography[0].version $cryptoMinimum)) "$target must declare the centrally managed cryptography dependency."
                $encoding = @($dependencies | Where-Object id -eq 'System.Text.Encoding.CodePages')
                if ($target -like 'netstandard*') {
                    Assert-Package ($encoding.Count -eq 1 -and (Test-MinimumVersion $encoding[0].version $encodingMinimum)) "$target must declare the centrally managed encoding dependency."
                } else {
                    Assert-Package ($encoding.Count -eq 0) "$target must use runtime code-page support."
                }
                $diagnostics = @($dependencies | Where-Object id -eq 'System.Diagnostics.DiagnosticSource')
                if ($target -like 'netstandard*') {
                    Assert-Package ($diagnostics.Count -eq 1 -and (Test-MinimumVersion $diagnostics[0].version $minimum)) "$target must allow DiagnosticSource $minimum or newer without an upper bound."
                } else {
                    Assert-Package ($diagnostics.Count -eq 0) "$target must use runtime DiagnosticSource."
                }
            }
        }
        Write-Host "Verified $id $version package contents and dependency groups."
    } finally { $archive.Dispose() }
}

# A new cache prevents an older, same-version local package from satisfying this run.
$run = Join-Path $repository ('TestResults/package-validation/' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run
$utf8 = [Text.UTF8Encoding]::new($false)
function Write-ConsumerFile([string]$name, [string]$content) {
    [IO.File]::WriteAllText((Join-Path $run $name), $content.Replace("`r`n", "`n").Replace("`n", "`r`n"), $utf8)
}

$sources = [Collections.Generic.List[string]]::new()
$sources.Add($feed)
# Existing dependency caches can serve as offline feeds; the product IDs map only to this run's feed.
foreach ($project in @('src/OceanBaseConnector', 'src/OceanBaseConnector.DependencyInjection')) {
    $assets = Get-Content -LiteralPath (Join-Path $repository "$project/obj/project.assets.json") -Raw | ConvertFrom-Json
    foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
        if ((Test-Path -LiteralPath $folder) -and !$sources.Contains($folder)) { $sources.Add($folder) }
    }
}
$sources.Add('https://api.nuget.org/v3/index.json')
$sourceXml = for ($i = 0; $i -lt $sources.Count; $i++) {
    '<add key="source' + $i + '" value="' + [Security.SecurityElement]::Escape($sources[$i]) + '" />'
}
$mappingXml = for ($i = 1; $i -lt $sources.Count; $i++) {
    '<packageSource key="source' + $i + '"><package pattern="*" /></packageSource>'
}
Write-ConsumerFile 'NuGet.Config' @"
<configuration>
  <packageSources><clear />$($sourceXml -join '')</packageSources>
  <packageSourceMapping><clear />
    <packageSource key="source0"><package pattern="OceanBaseConnector" /><package pattern="OceanBaseConnector.DependencyInjection" /></packageSource>
    $($mappingXml -join '')
  </packageSourceMapping>
</configuration>
"@
Write-ConsumerFile 'Directory.Build.props' @'
<Project />
'@
Write-ConsumerFile 'Directory.Packages.props' @"
<Project>
  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="OceanBaseConnector" Version="[$version]" />
    <PackageVersion Include="OceanBaseConnector.DependencyInjection" Version="[$version]" />
    <PackageVersion Include="Microsoft.Extensions.DependencyInjection" Version="[10.0.0,)" />
  </ItemGroup>
</Project>
"@
Write-ConsumerFile 'PackageConsumer.csproj' @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>netstandard2.0;netstandard2.1;net8.0;net9.0;net10.0</TargetFrameworks>
    <OutputType Condition="'$(TargetFramework)' == 'net8.0' Or '$(TargetFramework)' == 'net9.0' Or '$(TargetFramework)' == 'net10.0'">Exe</OutputType>
    <LangVersion>latest</LangVersion><Nullable>enable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors><CheckEolTargetFramework>false</CheckEolTargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
  </PropertyGroup>
  <ItemGroup>
    <Compile Remove="framework-host/**/*.cs" />
    <PackageReference Include="OceanBaseConnector" />
    <PackageReference Include="OceanBaseConnector.DependencyInjection" />
  </ItemGroup>
  <ItemGroup Condition="'$(TargetFramework)' == 'netstandard2.0' Or '$(TargetFramework)' == 'netstandard2.1'">
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" />
  </ItemGroup>
  <ItemGroup Condition="'$(TargetFramework)' == 'net8.0' Or '$(TargetFramework)' == 'net9.0' Or '$(TargetFramework)' == 'net10.0'">
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>
</Project>
'@
Copy-Item -LiteralPath (Join-Path $repository 'tests/PackageConsumer/Program.cs') -Destination $run
Copy-Item -LiteralPath (Join-Path $repository 'tests/PackageConsumer/ProtocolScenarios.cs') -Destination $run
Copy-Item -LiteralPath (Join-Path $repository 'tests/PackageConsumer/LiveScenarios.cs') -Destination $run
$projectPath = Join-Path $run 'PackageConsumer.csproj'
Invoke-Dotnet @('restore', $projectPath, '--configfile', (Join-Path $run 'NuGet.Config'), '--packages', (Join-Path $run 'packages'), '-p:NuGetAudit=false')
$restored = Get-Content -LiteralPath (Join-Path $run 'obj/project.assets.json') -Raw | ConvertFrom-Json
foreach ($target in $targets) {
    $graph = $restored.targets.$target
    foreach ($id in $packages) {
        $key = "$id/$version"
        $library = $restored.libraries.$key
        Assert-Package ($library.type -eq 'package' -and $library.sha512 -ceq $hashes[$id]) "$target did not restore this run's $id package."
        $selected = @($graph.$key.compile.PSObject.Properties.Name)
        Assert-Package ($selected.Count -eq 1 -and $selected[0] -eq "lib/$target/$id.dll") "$target selected an incorrect $id asset."
    }
    $major = if ($target -like 'netstandard*') { 10 } else { [int]$target.Substring(3).Split('.')[0] }
    foreach ($dependency in $graph.PSObject.Properties.Name | Where-Object { $_ -like 'Microsoft.Extensions.*' }) {
        Assert-Package ($dependency.Split('/')[1].StartsWith("$major.")) "$target resolved an incompatible $dependency."
    }
}
Invoke-Dotnet @('build', $projectPath, '-c', 'Release', '--no-restore', '-m:1')
foreach ($target in $targets[2..4]) {
    Invoke-Dotnet @((Join-Path $run "bin/Release/$target/PackageConsumer.dll"))
    if ($VerifyLive) { Invoke-LiveConsumer 'dotnet' @((Join-Path $run "bin/Release/$target/PackageConsumer.dll"), '--live') }
}
foreach ($target in $targets[0..1]) {
    Invoke-Dotnet @((Join-Path $run 'bin/Release/net10.0/PackageConsumer.dll'), (Join-Path $run "bin/Release/$target/PackageConsumer.dll"))
    if ($VerifyLive) { Invoke-LiveConsumer 'dotnet' @((Join-Path $run 'bin/Release/net10.0/PackageConsumer.dll'), (Join-Path $run "bin/Release/$target/PackageConsumer.dll"), '--live') }
}
if ($VerifyNetFramework) {
    $frameworkDirectory = Join-Path $run 'framework-host'
    $null = New-Item -ItemType Directory -Path $frameworkDirectory
    Write-ConsumerFile 'framework-host/FrameworkHost.csproj' @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net48</TargetFramework><OutputType>Exe</OutputType>
    <LangVersion>latest</LangVersion><Nullable>enable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AutomaticallyUseReferenceAssemblyPackages>false</AutomaticallyUseReferenceAssemblyPackages>
    <AutoGenerateBindingRedirects>true</AutoGenerateBindingRedirects>
    <GenerateBindingRedirectsOutputType>true</GenerateBindingRedirectsOutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="OceanBaseConnector" />
    <PackageReference Include="OceanBaseConnector.DependencyInjection" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" />
    <Reference Include="PackageConsumer"><HintPath>../bin/Release/netstandard2.0/PackageConsumer.dll</HintPath></Reference>
  </ItemGroup>
</Project>
'@
    Write-ConsumerFile 'framework-host/Program.cs' @'
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class Program
{
    private static int Main(string[] arguments)
    {
        try
        {
            if (!RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal))
                throw new InvalidOperationException("The sample must run on the desktop CLR.");
            if (arguments.Length == 1 && arguments[0] == "--live") return PackageConsumer.VerifyLive();
            Console.WriteLine(PackageConsumer.Verify());
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full");
            Console.WriteLine("Host=" + RuntimeInformation.FrameworkDescription + " Release=" + key?.GetValue("Release"));
            return 0;
        }
        catch (Exception error) { Report(error); return 1; }
    }

    private static void Report(Exception error)
    {
        // Desktop CLR can fail to format an unhandled async exception's stack trace.
        Console.Error.WriteLine(error.GetType().FullName + ": " + error.Message);
        if (error is AggregateException aggregate)
            foreach (var inner in aggregate.InnerExceptions) Report(inner);
        else if (error.InnerException != null) Report(error.InnerException);
    }
}
'@
    $frameworkProject = Join-Path $frameworkDirectory 'FrameworkHost.csproj'
    Invoke-Dotnet @('restore', $frameworkProject, '--configfile', (Join-Path $run 'NuGet.Config'), '--packages', (Join-Path $run 'packages'), '-p:NuGetAudit=false')
    $frameworkAssets = Get-Content -LiteralPath (Join-Path $frameworkDirectory 'obj/project.assets.json') -Raw | ConvertFrom-Json
    $frameworkGraph = $frameworkAssets.targets.net48
    foreach ($id in $packages) {
        $key = "$id/$version"
        $library = $frameworkAssets.libraries.$key
        Assert-Package ($library.type -eq 'package' -and $library.sha512 -ceq $hashes[$id]) "Framework host did not restore this run's $id package."
        $selected = @($frameworkGraph.$key.compile.PSObject.Properties.Name)
        Assert-Package ($selected.Count -eq 1 -and $selected[0] -eq "lib/netstandard2.0/$id.dll") "Framework host must select the $id netstandard2.0 asset."
    }
    foreach ($dependency in $frameworkGraph.PSObject.Properties.Name | Where-Object { $_ -like 'Microsoft.Extensions.*' }) {
        Assert-Package ($dependency.Split('/')[1].StartsWith('10.')) "Framework host resolved an incompatible $dependency."
    }
    Invoke-Dotnet @('build', $frameworkProject, '-c', 'Release', '--no-restore', '-m:1')
    & (Join-Path $frameworkDirectory 'bin/Release/net48/FrameworkHost.exe')
    if ($LASTEXITCODE -ne 0) { throw "Framework package consumer failed ($LASTEXITCODE)." }
    if ($VerifyLive) { Invoke-LiveConsumer (Join-Path $frameworkDirectory 'bin/Release/net48/FrameworkHost.exe') @('--live') }
}
Write-Host "Package verification passed. Retained consumers, packages and restore graphs: $run"
