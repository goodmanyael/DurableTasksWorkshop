$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try
{
    # Use the first enabled remote NuGet source configured for this checkout.
    $sourceLine = dotnet nuget list source --format short |
        Where-Object { $_ -match '^E\s+https://' } |
        Select-Object -First 1
}
finally
{
    Pop-Location
}
if (!$sourceLine)
{
    throw 'No enabled HTTPS NuGet source is configured.'
}
$nugetIndex = ($sourceLine -replace '^E\s+', '').Trim()
$npmRegistry = (npm config get registry).Trim().TrimEnd('/') + '/'
$index = Invoke-RestMethod $nugetIndex
$base = ($index.resources |
    Where-Object { $_.'@type' -like 'PackageBaseAddress*' } |
    Select-Object -First 1).'@id'
if (!$base)
{
    throw "NuGet service index $nugetIndex did not advertise PackageBaseAddress."
}
$projects = Get-ChildItem (Join-Path $root 'shared'), (Join-Path $root 'labs'), (Join-Path $root 'samples'), (Join-Path $root 'tests') -Filter *.csproj -Recurse
$manifests = @($projects) + @(Get-ChildItem (Join-Path $root 'shared') -Filter *.props)
$packages = $manifests |
    ForEach-Object {
        [xml] $manifestXml = Get-Content $_.FullName
        $manifestXml.Project.ItemGroup.PackageReference
    } | Where-Object { $_.Include } | Sort-Object Include, Version -Unique
$sdkPackages = $projects | ForEach-Object {
    [xml] $sdkXml = Get-Content $_.FullName
    if ($sdkXml.Project.Sdk -match '^Aspire\.AppHost\.Sdk/(.+)$')
    {
        [pscustomobject]@{ Include = 'Aspire.AppHost.Sdk'; Version = $Matches[1] }
    }
} | Sort-Object Include, Version -Unique
$packages = @($packages) + @($sdkPackages)
$copilotPins = @{
    'Microsoft.Agents.AI.GitHub.Copilot' = '1.23.0'
    'GitHub.Copilot.SDK' = '1.0.14'
}
foreach ($id in $copilotPins.Keys)
{
    $version = $copilotPins[$id]
    foreach ($lockFile in Get-ChildItem (Join-Path $root 'shared'), (Join-Path $root 'labs'), (Join-Path $root 'samples'), (Join-Path $root 'tests') -Recurse -Filter packages.lock.json)
    {
        $lock = Get-Content $lockFile.FullName -Raw | ConvertFrom-Json
        foreach ($framework in $lock.dependencies.PSObject.Properties)
        {
            $dependency = $framework.Value.$id
            if ($dependency -and $dependency.resolved -ne $version)
            {
                throw "$id must resolve to $version in $($lockFile.FullName)."
            }
        }
    }
    if ($id -notin $packages.Include)
    {
        $packages += [pscustomobject]@{ Include = $id; Version = $version }
    }
}
foreach ($projectFile in $projects)
{
    $lockPath = Join-Path $projectFile.DirectoryName 'packages.lock.json'
    if (!(Test-Path $lockPath))
    {
        throw "Missing dependency lock: $($projectFile.FullName)"
    }
    [xml] $lockProjectXml = Get-Content $projectFile.FullName
    if ($lockProjectXml.Project.Sdk -match '^Aspire\.AppHost\.Sdk/(.+)$')
    {
        $sdkVersion = $Matches[1]
        $lock = Get-Content $lockPath -Raw | ConvertFrom-Json
        $hosting = $lock.dependencies.'net10.0'.'Aspire.Hosting.AppHost'
        if ($sdkVersion -ne '13.6.5' -or $hosting.resolved -ne $sdkVersion)
        {
            throw "Aspire SDK/Hosting pin mismatch in $($projectFile.FullName)."
        }
    }
}
Write-Output "VERIFIED $($projects.Count) projects have locks; every local AppHost SDK/Hosting pin matches 13.6.5."
$starterPath = Join-Path $root 'labs\lab-01-orchestration\start\Lab01.Start.csproj'
[xml] $starter = Get-Content $starterPath
$starterLock = Get-Content (Join-Path (Split-Path $starterPath) 'packages.lock.json') -Raw | ConvertFrom-Json
$durableReferences = @($starter.Project.ItemGroup.PackageReference | Where-Object { $_.Include -like 'Microsoft.DurableTask*' })
$durableDependencies = @($starterLock.dependencies.'net10.0'.PSObject.Properties | Where-Object { $_.Name -like 'Microsoft.DurableTask*' })
$starterReferences = @($starter.Project.ItemGroup.ProjectReference | Where-Object {
    $_.Include -notlike '*Workshop.ServiceDefaults.csproj'
})
if ($starter.Project.Import -or $starterReferences.Count -ne 0 -or
    $durableReferences.Count -ne 0 -or $durableDependencies.Count -ne 0)
{
    throw 'Untouched .NET Lab 1 must not include Durable Task dependencies or shared bootstrap.'
}
Write-Output 'VERIFIED untouched .NET Lab 1 has no Durable Task dependencies; learners install/bootstrap locally.'
foreach ($package in $packages)
{
    $id = $package.Include.ToLowerInvariant()
    $versions = Invoke-RestMethod "$base$id/index.json"
    if ($package.Version -notin $versions.versions)
    {
        throw "$nugetIndex does not list $($package.Include) $($package.Version)."
    }
    Write-Output "VERIFIED $($package.Include) $($package.Version)"
}

$typescript = Join-Path $root 'labs\typescript\package.json'
if (Test-Path $typescript)
{
    $manifest = Get-Content $typescript -Raw | ConvertFrom-Json
    foreach ($name in @('@microsoft/durabletask-js', '@microsoft/durabletask-js-azuremanaged'))
    {
        $version = $manifest.dependencies.$name
        if ($version -ne '0.4.0')
        {
            throw "$name must remain pinned to preview 0.4.0."
        }
        $encoded = [uri]::EscapeDataString($name)
        $metadata = Invoke-RestMethod "$npmRegistry$encoded"
        if (!$metadata.versions.PSObject.Properties[$version])
        {
            throw "$npmRegistry does not list $name $version."
        }
        Write-Output "VERIFIED $name $version (preview, Node 22+)"
    }
}
