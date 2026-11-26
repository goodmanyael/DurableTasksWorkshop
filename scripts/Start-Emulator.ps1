param(
    [string] $ContainerName = $(if ($env:WORKSHOP_EMULATOR_CONTAINER) { $env:WORKSHOP_EMULATOR_CONTAINER } else { 'durable-workshop' }),
    [ValidateRange(1, 65535)]
    [int] $GrpcPort = $(if ($env:WORKSHOP_GRPC_PORT) { $env:WORKSHOP_GRPC_PORT } else { 18080 }),
    [ValidateRange(1, 65535)]
    [int] $DashboardPort = $(if ($env:WORKSHOP_DASHBOARD_PORT) { $env:WORKSHOP_DASHBOARD_PORT } else { 18082 }),
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]*$')]
    [string] $TaskHub = $(if ($env:WORKSHOP_TASK_HUB) { $env:WORKSHOP_TASK_HUB } else { 'default' })
)

$ErrorActionPreference = 'Stop'
$image = 'mcr.microsoft.com/dts/dts-emulator@sha256:82ceb7df2fdfc2e22b0013c7b87b7a8e443bcd220d4fb37c32ced8ee23438719'

docker info --format '{{.ServerVersion}}'
if ($LASTEXITCODE -ne 0)
{
    throw 'Docker daemon is unavailable. Start Docker Desktop, wait for docker info to succeed, then retry. There is no supported native DTS emulator fallback.'
}
if ($GrpcPort -eq $DashboardPort)
{
    throw 'gRPC and dashboard must use distinct host ports.'
}
docker run --name $ContainerName -d -p "127.0.0.1:${GrpcPort}:8080" -p "127.0.0.1:${DashboardPort}:8082" `
    -e "DTS_TASK_HUB_NAMES=$TaskHub" $image
if ($LASTEXITCODE -ne 0)
{
    throw 'Emulator start failed. Do not remove unrelated containers; inspect docker ps -a and the workshop port bindings.'
}
$ready = $false
for ($attempt = 0; $attempt -lt 60; $attempt++)
{
    try
    {
        $response = Invoke-WebRequest "http://127.0.0.1:$DashboardPort" -NoProxy -TimeoutSec 5
        if ($response.StatusCode -eq 200)
        {
            $ready = $true
            break
        }
    }
    catch
    {
        Start-Sleep -Seconds 1
    }
}
if (!$ready)
{
    throw "Emulator dashboard did not become ready. Inspect docker logs $ContainerName. Only remove this container if you created it."
}
Write-Output "DTS emulator $ContainerName ready. gRPC localhost:$GrpcPort; dashboard http://localhost:$DashboardPort; task hub $TaskHub."
Write-Output "Set in BOTH terminals: `$env:DTS_CONNECTION = 'Endpoint=http://localhost:$GrpcPort;TaskHub=$TaskHub;Authentication=None'"
Write-Output 'Keep this container alive during worker restart. The script does not change your terminal environment.'
