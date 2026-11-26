param(
    [ValidateRange(0, 65535)]
    [int] $GrpcPort = 0,
    [ValidateRange(0, 65535)]
    [int] $DashboardPort = 0,
    [string] $StateDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$workspace = Join-Path $root 'labs\typescript'
$runKey = [guid]::NewGuid().ToString('N').Substring(0, 10)
$container = "durable-ts-validation-$runKey"
$hub = "ts-validation-$runKey"
$state = if ($StateDirectory)
{
    [System.IO.Path]::GetFullPath($StateDirectory, $root)
}
else
{
    Join-Path $root ".workshop\$hub"
}
if (Test-Path $state)
{
    throw "Choose a fresh validation state directory; '$state' already exists."
}
$image = 'mcr.microsoft.com/dts/dts-emulator@sha256:82ceb7df2fdfc2e22b0013c7b87b7a8e443bcd220d4fb37c32ced8ee23438719'
$ownedContainer = $false
$worker = $null
$workerNumber = 0
$entry = $null
$oldEnvironment = @{}
foreach ($name in @('DTS_CONNECTION', 'WORKSHOP_STATE_DIR', 'WORKSHOP_DB', 'WORKSHOP_TS_FAIL_AFTER_RESERVE', 'PORT'))
{
    $oldEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
}

function Assert-TS([bool] $Condition, [string] $Message)
{
    if (!$Condition)
    {
        throw "ASSERTION FAILED: $Message"
    }
    Write-Host "PASS $Message"
}

function Invoke-TS
{
    $info = [System.Diagnostics.ProcessStartInfo]::new('node')
    $info.WorkingDirectory = $root
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.ArgumentList.Add($script:entry)
    foreach ($argument in $args)
    {
        $info.ArgumentList.Add([string] $argument)
    }
    $process = [System.Diagnostics.Process]::Start($info)
    try
    {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(15000))
        {
            $process.Kill($true)
            throw "Node command timed out: $args"
        }
        $output = $stdout.GetAwaiter().GetResult()
        $errors = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0)
        {
            throw "Node command failed: $args`n$errors`n$output"
        }
        return $output.Trim()
    }
    finally
    {
        $process.Dispose()
    }
}

function Wait-TS([string] $Id, [string] $Expected)
{
    $deadline = [datetime]::UtcNow.AddSeconds(90)
    while ([datetime]::UtcNow -lt $deadline)
    {
        if ($script:worker.HasExited)
        {
            throw "Worker exited: $(Get-Content (Join-Path $state "worker-$workerNumber.err") -Raw)"
        }
        $current = Invoke-TS status $Id | ConvertFrom-Json
        if ($current)
        {
            $custom = if ($current.serializedCustomStatus)
            {
                $current.serializedCustomStatus | ConvertFrom-Json
            }
            else
            {
                $null
            }
            if ($current.runtimeStatus -in @('Completed', 'Failed', 'Terminated'))
            {
                Assert-TS ($current.runtimeStatus -eq $Expected) "$Id terminal status $Expected"
                return $current
            }
            if ($Expected -eq 'AwaitingApproval' -and $custom.phase -eq $Expected)
            {
                return $current
            }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out waiting for $Id / $Expected"
}

function Test-TSNaiveOrder
{
    $script:entry = Join-Path $workspace 'dist\labs\typescript\lab-01-orchestration\start\workflow.js'
    foreach ($decision in @('', 'approve'))
    {
        $info = [System.Diagnostics.ProcessStartInfo]::new('node')
        $info.WorkingDirectory = $root
        $info.UseShellExecute = $false
        $info.RedirectStandardInput = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.Environment.Remove('DTS_CONNECTION')
        $info.ArgumentList.Add($script:entry)
        $info.ArgumentList.Add('naive')
        $info.ArgumentList.Add("naive-$runKey")
        $process = [System.Diagnostics.Process]::Start($info)
        try
        {
            $output = $process.StandardOutput.ReadToEndAsync()
            $errors = $process.StandardError.ReadToEndAsync()
            if ($decision)
            {
                $process.StandardInput.WriteLine($decision)
            }
            $process.StandardInput.Close()
            if (!$process.WaitForExit(15000))
            {
                $process.Kill($true)
                throw 'Naive TypeScript order did not finish after input closed.'
            }
            $text = $output.GetAwaiter().GetResult()
            $text | Set-Content (Join-Path $state "naive-$($decision.Length).log")
            $expected = if ($decision) { 0 } else { 2 }
            Assert-TS ($process.ExitCode -eq $expected) 'naive order requires an in-process decision'
            Assert-TS ($text -match '(?s)step=1 Validate.*step=2 Price.*step=3 Delivery.*AwaitingApproval') 'naive rerun repeats sequential work without a DTS connection'
            if (!$decision)
            {
                Assert-TS ($text -match 'state lost without a decision') 'naive input closure loses pending work'
            }
            $errors.GetAwaiter().GetResult() | Set-Content (Join-Path $state "naive-$($decision.Length).err")
        }
        finally
        {
            $process.Dispose()
        }
    }
}

function Stop-TSWorker
{
    if ($script:worker -and !$script:worker.HasExited)
    {
        Stop-Process -Id $script:worker.Id
        if (!$script:worker.WaitForExit(10000))
        {
            throw 'Owned TypeScript worker did not stop.'
        }
    }
    $script:worker = $null
}

function Start-TSWorker([string] $RelativeEntry)
{
    Stop-TSWorker
    $script:entry = Join-Path $workspace "dist\$RelativeEntry"
    $script:workerNumber++
    $log = Join-Path $state "worker-$workerNumber.log"
    $errors = Join-Path $state "worker-$workerNumber.err"
    $script:worker = Start-Process node -ArgumentList "`"$entry`" worker" -PassThru `
        -WorkingDirectory $root -RedirectStandardOutput $log -RedirectStandardError $errors
    $deadline = [datetime]::UtcNow.AddSeconds(30)
    while ([datetime]::UtcNow -lt $deadline)
    {
        if ($script:worker.HasExited)
        {
            throw "Worker failed: $(Get-Content $errors -Raw)"
        }
        $output = Get-Content $log -Raw
        if ($output -match '(WORKSHOP|CONFERENCE TRIP) TS WORKER READY' -and $output -match 'Successfully connected')
        {
            Write-Host "PASS worker $workerNumber ready"
            return
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Worker readiness timeout; see $log and $errors"
}

function Start-TSHttp([string] $RelativeEntry, [int] $Port)
{
    Stop-TSWorker
    $script:entry = Join-Path $workspace "dist\$RelativeEntry"
    $env:PORT = [string] $Port
    $script:workerNumber++
    $log = Join-Path $state "worker-$workerNumber.log"
    $errors = Join-Path $state "worker-$workerNumber.err"
    $script:worker = Start-Process node -ArgumentList "`"$entry`"" -PassThru `
        -WorkingDirectory $root -RedirectStandardOutput $log -RedirectStandardError $errors
    $deadline = [datetime]::UtcNow.AddSeconds(40)
    while ([datetime]::UtcNow -lt $deadline)
    {
        if ($script:worker.HasExited)
        {
            throw "HTTP worker failed: $(Get-Content $errors -Raw)"
        }
        try
        {
            if ((Invoke-WebRequest "http://127.0.0.1:$Port/health" -NoProxy -TimeoutSec 2).StatusCode -eq 200)
            {
                return
            }
        }
        catch [System.Net.Http.HttpRequestException]
        {
            Start-Sleep -Milliseconds 250
        }
        catch [System.Threading.Tasks.TaskCanceledException]
        {
            Start-Sleep -Milliseconds 250
        }
    }
    throw "HTTP worker readiness timeout; see $log and $errors"
}

function Test-TSHttp([string] $RelativeEntry, [string] $Kind)
{
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $url = "http://127.0.0.1:$port"
    $collection = if ($Kind -eq 'trip')
    {
        'trips'
    }
    else
    {
        'orders'
    }
    $id = "http-$runKey"
    $env:WORKSHOP_DB = Join-Path $state "http-$Kind-$workerNumber.db"
    Start-TSHttp $RelativeEntry $port
    Assert-TS ((Invoke-WebRequest "$url/scalar" -NoProxy).StatusCode -eq 200 -and
        (Invoke-WebRequest "$url/scalar.js" -NoProxy).StatusCode -eq 200) "$RelativeEntry serves local Scalar"
    $null = Invoke-RestMethod "$url/openapi.json" -NoProxy
    $null = Invoke-RestMethod "$url/naive/$collection/$id" -Method Post -NoProxy
    Stop-TSWorker
    Start-TSHttp $RelativeEntry $port
    Assert-TS ((Invoke-WebRequest "$url/naive/$collection/$id" -NoProxy -SkipHttpErrorCheck).StatusCode -eq 404) `
        "$RelativeEntry loses naive state on restart"
    if ($Kind -eq 'starter-one')
    {
        Assert-TS ((Invoke-WebRequest "$url/orders/$id" -Method Post -NoProxy -SkipHttpErrorCheck).StatusCode -eq 501) `
            'TS Lab 1 starter explains the missing durable bootstrap'
        Stop-TSWorker
        return
    }
    $input = if ($Kind -eq 'trip')
    {
        @{ tripId = $id; passes = 1; approvalSeconds = 120 }
    }
    else
    {
        @{ orderId = $id; sku = 'WIDGET'; quantity = 1; approvalSeconds = 120 }
    }
    $null = Invoke-RestMethod "$url/$collection/$id" -Method Post -NoProxy -ContentType 'application/json' `
        -Body ($input | ConvertTo-Json -Compress)
    $deadline = [datetime]::UtcNow.AddSeconds(60)
    do
    {
        Start-Sleep -Milliseconds 250
        $status = Invoke-RestMethod "$url/$collection/$id" -NoProxy
        if ([datetime]::UtcNow -gt $deadline)
        {
            throw "HTTP workflow timed out: $($status | ConvertTo-Json -Compress)"
        }
        if ($Kind -eq 'starter-two' -and $status.runtimeStatus -eq 'Failed')
        {
            Assert-TS (($status.failureDetails | ConvertTo-Json -Depth 10) -match 'TODO TS Lab') 'TS Lab 2 HTTP starter reaches its TODO'
            Stop-TSWorker
            return
        }
        if ($status.runtimeStatus -in @('Failed', 'Terminated', 'Completed'))
        {
            throw "HTTP workflow did not reach approval: $($status | ConvertTo-Json -Compress)"
        }
        $custom = if ($status.serializedCustomStatus)
        {
            $status.serializedCustomStatus | ConvertFrom-Json
        }
        else
        {
            $null
        }
    } while ($custom.phase -ne 'AwaitingApproval')
    Stop-TSWorker
    Start-TSHttp $RelativeEntry $port
    $decision = @{ proposalKey = $custom.proposalKey; approved = $true } | ConvertTo-Json -Compress
    $null = Invoke-RestMethod "$url/$collection/$id/decision" -Method Post -NoProxy -ContentType 'application/json' -Body $decision
    $deadline = [datetime]::UtcNow.AddSeconds(60)
    do
    {
        Start-Sleep -Milliseconds 250
        $status = Invoke-RestMethod "$url/$collection/$id" -NoProxy
        if ($status.runtimeStatus -in @('Failed', 'Terminated') -or [datetime]::UtcNow -gt $deadline)
        {
            throw "HTTP workflow did not complete: $($status | ConvertTo-Json -Compress)"
        }
    } while ($status.runtimeStatus -ne 'Completed')
    $outcome = $status.serializedOutput | ConvertFrom-Json
    $expected = if ($Kind -eq 'trip')
    {
        'confirmed'
    }
    else
    {
        'approved'
    }
    Assert-TS ($outcome.outcome -eq $expected) "$RelativeEntry recovers and completes through HTTP"
    Stop-TSWorker
}

function Start-TSOrder([string] $Id, [int] $Seconds = 120, [int] $Quantity = 1, [string] $BusinessKey = $Id)
{
    $order = @{ orderId = $BusinessKey; sku = 'WIDGET'; quantity = $Quantity; approvalSeconds = $Seconds } |
        ConvertTo-Json -Compress
    Invoke-TS start $Id $order | Out-Null
}

function Outcome([string] $Id)
{
    return ((Wait-TS $Id Completed).serializedOutput | ConvertFrom-Json)
}

try
{
    if ($GrpcPort -ne 0 -and $GrpcPort -eq $DashboardPort)
    {
        throw 'gRPC and dashboard host ports must be distinct.'
    }
    $nodeVersion = & node --version
    if ($LASTEXITCODE -ne 0 -or $nodeVersion -notmatch '^v(\d+)\.(\d+)\.(\d+)')
    {
        throw 'Cannot determine Node.js version.'
    }
    $numericNodeVersion = [version] "$($Matches[1]).$($Matches[2]).$($Matches[3])"
    if ($numericNodeVersion -lt [version] '22.13.0')
    {
        throw 'Node.js 22.13+ is required (built-in SQLite without a flag).'
    }
    $manifest = Get-Content (Join-Path $workspace 'package.json') -Raw | ConvertFrom-Json
    $lock = Get-Content (Join-Path $workspace 'package-lock.json') -Raw | ConvertFrom-Json -AsHashtable
    foreach ($name in @('@microsoft/durabletask-js', '@microsoft/durabletask-js-azuremanaged'))
    {
        Assert-TS ($manifest.dependencies.$name -eq '0.4.0') "$name preview pin 0.4.0"
        $installedPath = Join-Path $workspace "node_modules\$name\package.json"
        if (!(Test-Path $installedPath))
        {
            throw 'Dependencies missing; run npm ci in labs\typescript first.'
        }
        $installed = Get-Content $installedPath -Raw | ConvertFrom-Json
        Assert-TS ($installed.version -eq '0.4.0') "$name installed 0.4.0"
    }
    # The lock pins versions and integrity hashes only, so npm ci uses whichever registry is configured.
    foreach ($package in $lock.packages.Values)
    {
        if ($package.resolved -and $package.resolved -match '^https?:')
        {
            throw "Lock must not pin a registry URL: $($package.resolved)"
        }
    }
    Write-Host 'PASS lock pins versions and integrity without a registry URL'
    foreach ($variant in @('lab-01-orchestration\start', 'lab-01-orchestration\solution',
        'lab-02-recovery\start', 'lab-02-recovery\solution'))
    {
        if (!(Test-Path (Join-Path $workspace "dist\labs\typescript\$variant\workflow.js")))
        {
            throw 'Build missing; run npm run check and npm run build in labs\typescript first.'
        }
    }
    if (!(Test-Path (Join-Path $workspace 'dist\samples\typescript-order-recovery\workflow.js')))
    {
        throw 'Completed sample build missing; run npm run build in labs\typescript.'
    }
    & node --test (Join-Path $workspace 'dist\labs\typescript\shared\inventory.test.js')
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Inventory unit checks failed.'
    }
    if (Test-Path $state)
    {
        throw "Fresh validation allocation required: $state"
    }
    New-Item -ItemType Directory -Path $state | Out-Null
    $env:WORKSHOP_STATE_DIR = $state
    $env:WORKSHOP_DB = Join-Path $state 'inventory.db'
    $env:WORKSHOP_TS_FAIL_AFTER_RESERVE = ''
    $grpcBinding = if ($GrpcPort) { "127.0.0.1:${GrpcPort}:8080" } else { '127.0.0.1::8080' }
    $dashboardBinding = if ($DashboardPort) { "127.0.0.1:${DashboardPort}:8082" } else { '127.0.0.1::8082' }
    & docker create --name $container -p $grpcBinding -p $dashboardBinding -e "DTS_TASK_HUB_NAMES=$hub" $image | Out-Null
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Could not create private Docker emulator; no existing container is reused.'
    }
    $ownedContainer = $true
    & docker start $container | Out-Null
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Private emulator start failed.'
    }
    $grpcMapping = & docker port $container 8080/tcp
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Cannot discover private gRPC binding.'
    }
    $dashboardMapping = & docker port $container 8082/tcp
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Cannot discover private dashboard binding.'
    }
    $env:DTS_CONNECTION = "Endpoint=http://$grpcMapping;TaskHub=$hub;Authentication=None"
    $ready = $false
    $deadline = [datetime]::UtcNow.AddSeconds(60)
    while ([datetime]::UtcNow -lt $deadline)
    {
        try
        {
            $response = Invoke-WebRequest "http://$dashboardMapping" -NoProxy -TimeoutSec 3
            $backendLogs = & docker logs $container 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0)
            {
                throw "Cannot inspect owned emulator $container"
            }
            $ready = $response.StatusCode -eq 200 -and $backendLogs -match 'Now listening on: http://\[::\]:8080'
        }
        catch [System.Net.Http.HttpRequestException]
        {
            Write-Verbose "Private emulator not ready: $_"
        }
        if ($ready)
        {
            break
        }
        Start-Sleep -Milliseconds 500
    }
    Assert-TS $ready 'private emulator ready'
    Write-Host "ALLOCATION $env:DTS_CONNECTION STATE $state"

    Test-TSHttp 'labs\typescript\lab-01-orchestration\start\workflow.js' 'starter-one'
    Test-TSHttp 'labs\typescript\lab-01-orchestration\solution\workflow.js' 'solution-one'
    Test-TSHttp 'labs\typescript\lab-02-recovery\start\workflow.js' 'starter-two'
    Test-TSHttp 'labs\typescript\lab-02-recovery\solution\workflow.js' 'solution-two'
    Test-TSHttp 'samples\typescript-order-recovery\workflow.js' 'trip'
    $env:WORKSHOP_DB = Join-Path $state 'inventory.db'
    Test-TSNaiveOrder
    $script:entry = Join-Path $workspace 'dist\labs\typescript\lab-01-orchestration\start\workflow.js'
    foreach ($command in @('worker', 'start', 'status', 'approve', 'decline', 'history'))
    {
        $message = & node $script:entry $command 2>&1 | Out-String
        Assert-TS ($LASTEXITCODE -eq 1 -and $message.Trim() -eq
            'TS Lab 1: install the Durable Task packages and configure the client and worker in workflow.ts') "TS Lab 1 $command fails locally with package/bootstrap guidance"
    }
    foreach ($lab in @('lab-02-recovery'))
    {
        Start-TSWorker "labs\typescript\$lab\start\workflow.js"
        $id = "starter-$lab-$runKey"
        Start-TSOrder $id
        $failed = Wait-TS $id Failed
        Assert-TS (($failed.failureDetails | ConvertTo-Json -Depth 10) -match 'TODO TS Lab') "$lab physical starter TODO fails"
    }
    foreach ($lab in @('lab-01-orchestration', 'lab-02-recovery'))
    {
        Start-TSWorker "labs\typescript\$lab\solution\workflow.js"
        foreach ($decision in @('approve', 'decline'))
        {
            $id = "$lab-$decision-$runKey"
            Start-TSOrder $id
            Wait-TS $id AwaitingApproval | Out-Null
            Invoke-TS $decision $id | Out-Null
            $expected = if ($decision -eq 'approve') { 'approved' } else { 'declined' }
            Assert-TS ((Outcome $id).outcome -eq $expected) "$lab $decision outcome"
        }
        $history = Invoke-TS history $id | ConvertFrom-Json
        Assert-TS (@($history | Where-Object type -eq 'TaskScheduled').Count -eq 3) "$lab Validate/Price/Delivery recorded once"
    }

    $id = "restart-$runKey"
    Start-TSOrder $id 30
    $before = Wait-TS $id AwaitingApproval
    $beforeDeadline = ($before.serializedCustomStatus | ConvertFrom-Json).deadline
    Stop-TSWorker
    Start-Sleep -Seconds 2
    Start-TSWorker 'labs\typescript\lab-02-recovery\solution\workflow.js'
    Invoke-TS approve $id | Out-Null
    Assert-TS ((Outcome $id).outcome -eq 'approved') 'same instance completes after worker restart'
    $after = Invoke-TS status $id | ConvertFrom-Json
    Assert-TS (($after.serializedCustomStatus | ConvertFrom-Json).deadline -eq $beforeDeadline) 'replay keeps original absolute deadline'
    $history = Invoke-TS history $id | ConvertFrom-Json
    Assert-TS (@($history | Where-Object type -eq 'TaskScheduled').Count -eq 3) 'restart does not reschedule completed activities'

    $id = "timeout-$runKey"
    Start-TSOrder $id 2
    Assert-TS ((Outcome $id).outcome -eq 'timed-out') 'durable deadline times out'

    $id = "inventory-$runKey"
    function Start-Trip([string] $Instance, [int] $Seconds = 120, [string] $TripId = $Instance)
    {
        Invoke-TS start $Instance (@{ tripId = $TripId; passes = 1; approvalSeconds = $Seconds } | ConvertTo-Json -Compress) | Out-Null
    }
    $env:WORKSHOP_DB = Join-Path $state 'conference-passes.db'
    $env:WORKSHOP_TS_FAIL_AFTER_RESERVE = $id
    Start-TSWorker 'samples\typescript-order-recovery\workflow.js'
    Start-Trip $id
    Wait-TS $id AwaitingApproval | Out-Null
    Stop-TSWorker
    Start-TSWorker 'samples\typescript-order-recovery\workflow.js'
    Invoke-TS approve $id | Out-Null
    $result = Outcome $id
    Assert-TS ($result.outcome -eq 'confirmed') 'completed reservation confirms after injected retry and restart'
    Assert-TS ($result.triage.mode -eq 'offline-scripted-activities') 'triage explicitly offline, not MAF sessions'
    Assert-TS ($result.triage.reply -match 'pass is confirmed') 'travel synthesis reflects actual business outcome'
    $snapshot = Invoke-TS stock | ConvertFrom-Json
    Assert-TS ($snapshot.holds.Count -eq 1 -and $snapshot.stock[0].quantity -eq 2) 'one pass reservation and one decrement'
    Assert-TS ($snapshot.turns.Count -eq 3 -and $snapshot.injections.Count -eq 1) 'Compliance and Finance plus concierge synthesis, one injected failure'
    $history = Invoke-TS history $id | ConvertFrom-Json
    Assert-TS (@($history | Where-Object { $_.type -eq 'TaskFailed' }).Count -eq 1) 'post-commit activity retry is visible in DTS history'
    Assert-TS (@($history | Where-Object { $_.type -eq 'TaskScheduled' -and $_.name -eq 'TravelExpert' }).Count -eq 2) 'travel expert fan-out recorded in DTS'
    Start-Trip "retry-$runKey" 120 $id
    Assert-TS ((Outcome "retry-$runKey").outcome -eq 'confirmed') 'new orchestration with same business key is idempotent'
    $snapshot = Invoke-TS stock | ConvertFrom-Json
    Assert-TS ($snapshot.holds.Count -eq 1 -and $snapshot.stock[0].quantity -eq 2 -and $snapshot.turns.Count -eq 3) 'trip-key retry creates no duplicate effects or provider records'

    $id = "release-$runKey"
    Start-Trip $id
    Wait-TS $id AwaitingApproval | Out-Null
    Invoke-TS decline $id | Out-Null
    Assert-TS ((Outcome $id).outcome -eq 'released') 'completed decline releases hold'
    $id = "expiry-$runKey"
    Start-Trip $id 2
    Assert-TS ((Outcome $id).outcome -eq 'expired') 'completed timeout cannot confirm expired hold'
    Write-Host "TYPE SCRIPT LABS PASS; evidence retained in $state"
}
finally
{
    Stop-TSWorker
    if ($ownedContainer)
    {
        & docker rm -f $container | Out-Null
        if ($LASTEXITCODE -ne 0)
        {
            Write-Warning "Could not remove owned emulator $container"
        }
    }
    foreach ($name in $oldEnvironment.Keys)
    {
        [Environment]::SetEnvironmentVariable($name, $oldEnvironment[$name])
    }
}
