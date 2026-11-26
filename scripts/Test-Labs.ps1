param(
    [string] $EmulatorContainer = $env:WORKSHOP_EMULATOR_CONTAINER,
    [ValidateRange(1, 65535)]
    [int] $GrpcPort = $(if ($env:WORKSHOP_GRPC_PORT) { $env:WORKSHOP_GRPC_PORT } else { 18090 }),
    [ValidateRange(1, 65535)]
    [int] $DashboardPort = $(if ($env:WORKSHOP_DASHBOARD_PORT) { $env:WORKSHOP_DASHBOARD_PORT } else { 18092 }),
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]*$')]
    [string] $TaskHub = $env:WORKSHOP_TASK_HUB,
    [string] $StateDirectory = $env:WORKSHOP_STATE_DIR,
    [string] $DatabasePath = $env:WORKSHOP_DB
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$app = Join-Path $root 'labs\lab-05-agent-workflows\solution\bin\Debug\net10.0\Workshop.dll'
$image = 'mcr.microsoft.com/dts/dts-emulator@sha256:82ceb7df2fdfc2e22b0013c7b87b7a8e443bcd220d4fb37c32ced8ee23438719'
$runKey = [guid]::NewGuid().ToString('N').Substring(0, 10)
$container = if ($EmulatorContainer) { $EmulatorContainer } else { "durable-workshop-validation-$runKey" }
if (!$TaskHub)
{
    $TaskHub = "validation-$runKey"
}
$basicsHub = "$TaskHub-basics"
if (!$StateDirectory)
{
    $StateDirectory = Join-Path $root ".workshop\validation-$runKey"
}
$stateDirectory = [System.IO.Path]::GetFullPath($StateDirectory, $root)
if (!$DatabasePath)
{
    $DatabasePath = Join-Path $stateDirectory 'inventory.db'
}
$DatabasePath = [System.IO.Path]::GetFullPath($DatabasePath, $root)
$oldConnection = $env:DTS_CONNECTION
$oldState = $env:WORKSHOP_STATE_DIR
$oldDatabase = $env:WORKSHOP_DB
$oldInjection = $env:WORKSHOP_FAIL_AFTER_COMMIT
$worker = $null
$workerNumber = 0
$containerCreated = $false

function Assert-Lab([bool] $Condition, [string] $Message)
{
    if (!$Condition)
    {
        throw "ASSERTION FAILED: $Message"
    }
    Write-Host "PASS $Message"
}

function Invoke-Workshop
{
    $arguments = @($args)
    # Suffixes distinguish this run's IDs; a private validation hub is still required.
    if ($arguments.Count -gt 1)
    {
        $arguments[1] = "$($arguments[1])-$runKey"
        if ($arguments[0] -eq 'decide' -and $arguments[2] -like 'basic-*')
        {
            $arguments[2] = "$($arguments[2])-$runKey"
        }
    }
    $result = & dotnet $app @arguments
    if ($LASTEXITCODE -ne 0)
    {
        throw "Workshop command failed: $args"
    }
    return ($result -join "`n")
}

function Get-State([string] $Id)
{
    return (Invoke-Workshop status $Id | ConvertFrom-Json)
}

function Wait-Phase([string] $Id, [string] $Phase)
{
    for ($attempt = 0; $attempt -lt 60; $attempt++)
    {
        $state = Get-State $Id
        $custom = if ($state.SerializedCustomStatus)
        {
            $state.SerializedCustomStatus | ConvertFrom-Json
        }
        else
        {
            $null
        }
        if ($custom.phase -eq $Phase)
        {
            return $custom
        }
        if ($state.RuntimeStatus -in @('Failed', 'Completed', 'Terminated'))
        {
            throw "Unexpected terminal state for $Id : $($state | ConvertTo-Json -Compress)"
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out waiting for $Id phase $Phase"
}

function Wait-Terminal([string] $Id, [string] $Expected = 'Completed')
{
    for ($attempt = 0; $attempt -lt 60; $attempt++)
    {
        $state = Get-State $Id
        if ($state.RuntimeStatus -in @('Failed', 'Completed', 'Terminated'))
        {
            Assert-Lab ($state.RuntimeStatus -eq $Expected) "$Id terminal state is $Expected"
            return $state
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out waiting for $Id completion"
}

function Start-Worker([string] $Injection)
{
    $env:WORKSHOP_FAIL_AFTER_COMMIT = if ($Injection) { "$Injection-$runKey" } else { '' }
    $script:workerNumber++
    $script:worker = Start-Process dotnet -ArgumentList "`"$app`" worker" -PassThru `
        -WorkingDirectory $root `
        -RedirectStandardOutput (Join-Path $stateDirectory "worker-$workerNumber.log") `
        -RedirectStandardError (Join-Path $stateDirectory "worker-$workerNumber.err")
    Start-Sleep -Seconds 1
    $script:worker.Refresh()
    if ($script:worker.HasExited)
    {
        $stdout = Get-Content (Join-Path $stateDirectory "worker-$workerNumber.log") -Raw
        $stderr = Get-Content (Join-Path $stateDirectory "worker-$workerNumber.err") -Raw
        throw "Worker $workerNumber exited with code $($script:worker.ExitCode). stdout: $stdout stderr: $stderr"
    }
    Write-Host "PASS worker $workerNumber process started"
}

function Stop-Worker
{
    if ($script:worker -and !$script:worker.HasExited)
    {
        Stop-Process -Id $script:worker.Id
        $script:worker.WaitForExit(10000) | Out-Null
    }
    $script:worker = $null
}

function Get-History([string] $Id)
{
    return @((Invoke-Workshop history $Id) -split "`n" | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

function Start-HttpApi([int] $Port)
{
    $env:ASPNETCORE_URLS = "http://127.0.0.1:$Port"
    $script:workerNumber++
    $script:worker = Start-Process dotnet -ArgumentList "`"$app`"" -PassThru `
        -WorkingDirectory $root `
        -RedirectStandardOutput (Join-Path $stateDirectory "worker-$workerNumber.log") `
        -RedirectStandardError (Join-Path $stateDirectory "worker-$workerNumber.err")
    for ($attempt = 0; $attempt -lt 100; $attempt++)
    {
        $script:worker.Refresh()
        if ($script:worker.HasExited)
        {
            throw "API exited before listening; inspect worker-$workerNumber.err."
        }
        $socket = [System.Net.Sockets.TcpClient]::new()
        try
        {
            $socket.Connect('127.0.0.1', $Port)
            return
        }
        catch [System.Management.Automation.MethodInvocationException]
        {
            if ($_.Exception.InnerException -isnot [System.Net.Sockets.SocketException])
            {
                throw
            }
            Start-Sleep -Milliseconds 250
        }
        finally
        {
            $socket.Dispose()
        }
    }
    throw 'API did not start listening.'
}

function Test-LabOne([string] $Variant)
{
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $url = "http://127.0.0.1:$port"
    $oldUrls = $env:ASPNETCORE_URLS
    try
    {
        Start-HttpApi $port
        $naiveId = "naive-$runKey"
        $naive = Invoke-RestMethod "$url/naive/orders/$naiveId" -Method Post
        Assert-Lab ($naive.status -eq 'AwaitingApproval' -and $naive.price -eq '125.00 USD') 'naive API waits with a calculated quote'
        Stop-Worker
        Start-HttpApi $port
        $missing = Invoke-WebRequest "$url/naive/orders/$naiveId" -SkipHttpErrorCheck
        Assert-Lab ($missing.StatusCode -eq 404) 'naive order is lost after process restart'
        Assert-Lab (!(Test-Path $env:WORKSHOP_DB)) 'naive path never opens the inventory database'
        if ($Variant -eq 'start')
        {
            $response = Invoke-WebRequest "$url/orders/starter-$runKey" -Method Post -SkipHttpErrorCheck
            $content = if ($response.Content -is [byte[]])
            {
                [System.Text.Encoding]::UTF8.GetString($response.Content)
            }
            else
            {
                $response.Content
            }
            Assert-Lab ($response.StatusCode -eq 501 -and $content -like '*add the Durable Task packages*') 'starter reports missing durable bootstrap'
            return
        }
        $orderId = "physical-1-solution-$runKey"
        $started = Invoke-RestMethod "$url/orders/$orderId" -Method Post
        $instance = $started.instanceId
        $deadline = (Get-Date).AddSeconds(30)
        do
        {
            $status = Invoke-RestMethod "$url/orders/$instance"
            if ($status.runtimeStatus -in @('Failed', 'Terminated') -or (Get-Date) -gt $deadline)
            {
                throw "Lab 1 did not reach approval: $($status | ConvertTo-Json -Compress)"
            }
            if ($status.serializedCustomStatus)
            {
                $custom = $status.serializedCustomStatus | ConvertFrom-Json
            }
            else
            {
                $custom = $null
            }
            if ($custom.phase -ne 'AwaitingApproval')
            {
                Start-Sleep -Milliseconds 250
            }
        } while ($custom.phase -ne 'AwaitingApproval')
        Stop-Worker
        Start-HttpApi $port
        $decision = @{ proposalId = $custom.proposalId; approve = $true } | ConvertTo-Json
        Invoke-RestMethod "$url/orders/$instance/decision" -Method Post -ContentType 'application/json' -Body $decision | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        do
        {
            Start-Sleep -Milliseconds 250
            $status = Invoke-RestMethod "$url/orders/$instance"
            if ($status.runtimeStatus -in @('Failed', 'Terminated') -or (Get-Date) -gt $deadline)
            {
                throw "Lab 1 did not complete: $($status | ConvertTo-Json -Compress)"
            }
        } while ($status.runtimeStatus -ne 'Completed')
        Assert-Lab (($status.serializedOutput | ConvertFrom-Json) -eq 'Approved (no inventory effects in basics)') 'Lab 1 approves after worker restart'
        $history = Invoke-RestMethod "$url/orders/$instance/history"
        Assert-Lab (@($history | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) 'Lab 1 schedules exactly three activities'
    }
    finally
    {
        Stop-Worker
        $env:ASPNETCORE_URLS = $oldUrls
    }
}

function Wait-HttpState([string] $Url, [string] $Id, [string] $Expected)
{
    $deadline = [datetime]::UtcNow.AddSeconds(90)
    do
    {
        $status = Invoke-RestMethod "$Url/orders/$Id"
        $custom = if ($status.serializedCustomStatus)
        {
            $status.serializedCustomStatus | ConvertFrom-Json
        }
        else
        {
            $null
        }
        if ($status.runtimeStatus -eq $Expected -or ($Expected -eq 'AwaitingApproval' -and $custom.phase -eq $Expected))
        {
            return $status
        }
        if ($status.runtimeStatus -in @('Failed', 'Completed', 'Terminated') -or [datetime]::UtcNow -gt $deadline)
        {
            throw "HTTP order $Id did not reach $Expected`: $($status | ConvertTo-Json -Depth 20 -Compress)"
        }
        Start-Sleep -Milliseconds 250
    } while ($true)
}

function Test-LabStagesHttp([int] $Number, [string] $Variant)
{
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $url = "http://127.0.0.1:$port"
    $oldUrls = $env:ASPNETCORE_URLS
    $oldDb = $env:WORKSHOP_DB
    $oldStateDirectory = $env:WORKSHOP_STATE_DIR
    $oldFailure = $env:WORKSHOP_FAIL_AFTER_COMMIT
    $env:WORKSHOP_STATE_DIR = Join-Path $stateDirectory 'http'
    $env:WORKSHOP_DB = Join-Path $env:WORKSHOP_STATE_DIR 'inventory.db'
    $order = "http-$Number-$Variant-$runKey"
    $env:WORKSHOP_FAIL_AFTER_COMMIT = if ($Number -eq 3 -and $Variant -eq 'solution')
    {
        "reserve:$order"
    }
    else
    {
        ''
    }
    try
    {
        Start-HttpApi $port
        Assert-Lab ((Invoke-WebRequest "$url/scalar/v1").StatusCode -eq 200) "Lab $Number $Variant serves Scalar"
        $null = Invoke-RestMethod "$url/openapi/v1.json"
        if ($Number -eq 4 -and $Variant -eq 'solution')
        {
            $first = Invoke-RestMethod "$url/chat/$order" -Method Post -ContentType 'application/json' `
                -Body '{"text":"My name is Ada and my order is 42."}'
            Stop-Worker
            Start-HttpApi $port
            $second = Invoke-RestMethod "$url/chat/$order/continue" -Method Post -ContentType 'application/json' `
                -Body '{"text":"What is my name and order?"}'
            Assert-Lab ($first.text -and $second.text -like '*Ada*' -and $second.text -like '*42*') 'HTTP chat recalls the first turn after worker restart'
        }
        if ($Number -eq 5)
        {
            $started = Invoke-RestMethod "$url/tickets/$order" -Method Post -ContentType 'application/json' `
                -Body '{"text":"My parcel arrived damaged. What should I do?"}'
        }
        else
        {
            $stage = switch ($Number)
            {
                2
                {
                    'basics'
                }
                3
                {
                    'inventory'
                }
                4
                {
                    'ai'
                }
            }
            $started = Invoke-RestMethod "$url/orders/$order/start/$stage" -Method Post
        }
        $id = $started.instanceId
        if ($Variant -eq 'start')
        {
            $failure = Wait-HttpState $url $id 'Failed'
            Assert-Lab (($failure.failureDetails | ConvertTo-Json -Depth 20) -like '*NotImplementedException*') `
                "Lab $Number HTTP starter reaches its TODO"
            Assert-Lab ((Invoke-RestMethod "$url/stock").available -eq 3) "Lab $Number HTTP starter leaves no hold"
            return
        }
        if ($Number -eq 5)
        {
            $result = Wait-HttpState $url $id 'Completed'
            $draft = $result.serializedOutput | ConvertFrom-Json
            $calls = Invoke-RestMethod "$url/evidence"
            Assert-Lab ($draft -like '*no action has been taken*' -and @($calls).Count -eq 3) 'HTTP triage returns a draft with three provider records'
            return
        }
        $waiting = Wait-HttpState $url $id 'AwaitingApproval'
        $custom = $waiting.serializedCustomStatus | ConvertFrom-Json
        if ($Number -eq 3)
        {
            $history = Invoke-RestMethod "$url/orders/$id/history"
            Assert-Lab (@($history | Where-Object {
                $_.EventType -eq 'TaskScheduled' -and $_.Name -eq 'Reserve'
            }).Count -eq 2) `
                'HTTP reserve retries after the injected commit gap'
            Assert-Lab ((Invoke-RestMethod "$url/stock").available -eq 2) 'HTTP reserve retry holds one item'
        }
        $providerCount = if ($Number -eq 4)
        {
            $calls = Invoke-RestMethod "$url/evidence"
            @($calls).Count
        }
        else
        {
            0
        }
        Stop-Worker
        Start-HttpApi $port
        if ($Number -eq 4)
        {
            $null = Invoke-RestMethod "$url/orders/$id/cancel" -Method Post
            $terminal = Wait-HttpState $url $id 'Completed'
            Assert-Lab (($terminal.serializedOutput | ConvertFrom-Json).status -eq 'CancelledOrTimedOut') 'HTTP AI order cancels after restart'
            $calls = Invoke-RestMethod "$url/evidence"
            Assert-Lab (@($calls).Count -eq $providerCount) 'HTTP AI replay does not repeat the recorded provider call'
            Assert-Lab ((Invoke-RestMethod "$url/stock").available -eq 3) 'HTTP AI cancellation releases the hold'
        }
        else
        {
            $proposalId = if ($Number -eq 2)
            {
                $custom.proposalId
            }
            else
            {
                $custom.proposal.proposalId
            }
            $decision = @{ proposalId = $proposalId; approve = $true } | ConvertTo-Json -Compress
            $null = Invoke-RestMethod "$url/orders/$id/decision" -Method Post -ContentType 'application/json' -Body $decision
            $terminal = Wait-HttpState $url $id 'Completed'
            $output = $terminal.serializedOutput | ConvertFrom-Json
            if ($Number -eq 2)
            {
                Assert-Lab ($output -eq 'Approved (no inventory effects in basics)') 'HTTP basics completes after worker restart'
                $history = Invoke-RestMethod "$url/orders/$id/history"
                Assert-Lab (@($history | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) 'HTTP basics keeps three activity schedules'
            }
            else
            {
                Assert-Lab ($output.status -eq 'Confirmed' -and (Invoke-RestMethod "$url/stock").available -eq 2) `
                    'HTTP inventory approves the exact proposal without double consumption'
                foreach ($case in @('mismatch', 'cancel'))
                {
                    $other = "$order-$case"
                    $started = Invoke-RestMethod "$url/orders/$other/start/inventory" -Method Post
                    $otherId = $started.instanceId
                    $null = Wait-HttpState $url $otherId 'AwaitingApproval'
                    if ($case -eq 'mismatch')
                    {
                        $wrong = @{ proposalId = 'different-proposal'; approve = $true } | ConvertTo-Json -Compress
                        $null = Invoke-RestMethod "$url/orders/$otherId/decision" -Method Post `
                            -ContentType 'application/json' -Body $wrong
                        $expected = 'ProposalMismatch'
                    }
                    else
                    {
                        $null = Invoke-RestMethod "$url/orders/$otherId/cancel" -Method Post
                        $expected = 'CancelledOrTimedOut'
                    }
                    $otherResult = Wait-HttpState $url $otherId 'Completed'
                    Assert-Lab (($otherResult.serializedOutput | ConvertFrom-Json).status -eq $expected -and
                        (Invoke-RestMethod "$url/stock").available -eq 2) "HTTP $case releases its hold"
                }
            }
        }
    }
    finally
    {
        Stop-Worker
        $env:ASPNETCORE_URLS = $oldUrls
        $env:WORKSHOP_DB = $oldDb
        $env:WORKSHOP_STATE_DIR = $oldStateDirectory
        $env:WORKSHOP_FAIL_AFTER_COMMIT = $oldFailure
    }
}

try
{
    if ($GrpcPort -eq $DashboardPort)
    {
        throw 'gRPC and dashboard must use distinct host ports.'
    }
    if (Test-Path $stateDirectory)
    {
        throw "Validation requires a fresh state directory: $stateDirectory. Choose another allocation."
    }
    if (Test-Path $DatabasePath)
    {
        throw "Validation requires a fresh database: $DatabasePath. Choose another path; do not delete live learner state."
    }
    New-Item -ItemType Directory -Path $stateDirectory -Force | Out-Null
    dotnet build DurableAgentsWorkshop.slnx --no-restore --verbosity quiet "-bl:$stateDirectory\validation-build.binlog"
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Build failed; run dotnet restore first.'
    }
    $existing = docker ps -a --filter "name=^/$container`$" --format '{{.Names}}'
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Docker is unavailable.'
    }
    if ($existing -eq $container)
    {
        $details = (docker inspect $container | ConvertFrom-Json)[0]
        if ($LASTEXITCODE -ne 0 -or !$details.State.Running)
        {
            throw "Selected container $container is not running. Start only your own container, or choose a fresh name."
        }
        foreach ($mapping in @(@('8080/tcp', $GrpcPort), @('8082/tcp', $DashboardPort)))
        {
            $bindings = @($details.NetworkSettings.Ports.($mapping[0]))
            if (!($bindings | Where-Object { $_.HostIp -eq '127.0.0.1' -and $_.HostPort -eq [string]$mapping[1] }))
            {
                throw "$container does not map $($mapping[0]) to 127.0.0.1:$($mapping[1]). Supply matching ports."
            }
        }
        $hubSetting = @($details.Config.Env | Where-Object { $_ -like 'DTS_TASK_HUB_NAMES=*' })
        $hubs = if ($hubSetting.Count) { ($hubSetting[0] -split '=', 2)[1] -split ',' } else { @('default') }
        if ($TaskHub -cnotin $hubs -or $basicsHub -cnotin $hubs)
        {
            throw "$container must configure both validation hubs: $TaskHub,$basicsHub."
        }
        Write-Host "Reusing $container; it will not be stopped or removed."
    }
    else
    {
        docker run --name $container -d -p "127.0.0.1:${GrpcPort}:8080" -p "127.0.0.1:${DashboardPort}:8082" `
            -e "DTS_TASK_HUB_NAMES=$TaskHub,$basicsHub" $image
        if ($LASTEXITCODE -ne 0)
        {
            throw "Could not start validation emulator. Check Docker and ports $GrpcPort/$DashboardPort."
        }
        $containerCreated = $true
    }
    $env:DTS_CONNECTION = "Endpoint=http://localhost:$GrpcPort;TaskHub=$TaskHub;Authentication=None"
    $sampleConnection = $env:DTS_CONNECTION
    $env:WORKSHOP_STATE_DIR = $stateDirectory
    $env:WORKSHOP_DB = $DatabasePath
    $ready = $false
    $readinessError = 'No HTTP response'
    for ($attempt = 0; $attempt -lt 60; $attempt++)
    {
        try
        {
            if ((Invoke-WebRequest "http://127.0.0.1:$dashboardPort" -NoProxy -TimeoutSec 5).StatusCode -eq 200)
            {
                $ready = $true
                break
            }
        }
        catch
        {
            $readinessError = $_.Exception.Message
            Start-Sleep -Seconds 1
        }
    }
    if (!$ready)
    {
        docker logs --tail 20 $container
        throw "Emulator dashboard readiness failed: $readinessError"
    }
    Assert-Lab $ready 'emulator dashboard responds HTTP 200'
    Start-Worker 'reserve:lab-order'
    Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=3') 'initial stock is three'

    Invoke-Workshop start recovery basics complete
    $null = Wait-Phase basics-recovery AwaitingApproval
    $before = Get-History basics-recovery
    Assert-Lab (@($before | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) 'basics schedules exactly three activities'
    $first = Invoke-Workshop chat recovery 'My name is Ada and my order is 42.'
    Assert-Lab ($first -like '*user turns=1*') 'first durable session turn reaches provider'

    Invoke-Workshop start lab-order inventory complete
    $pending = Wait-Phase inventory-lab-order AwaitingApproval
    Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=2') 'reserve retry takes only one item'
    $retry = Get-History inventory-lab-order
    Assert-Lab (@($retry | Where-Object { $_.EventType -eq 'TaskScheduled' -and $_.Name -eq 'Reserve' }).Count -eq 2) 'history contains two reserve attempts'
    Assert-Lab (@($retry | Where-Object EventType -eq 'TaskFailed').Count -eq 1) 'history records injected write/result-gap failure'

    Stop-Worker
    $stillRunning = docker inspect $container --format '{{.State.Running}}'
    Assert-Lab ($stillRunning -eq 'true') 'emulator remains alive while worker is stopped'
    Start-Worker 'confirm:lab-order'
    Invoke-Workshop decide basics-recovery basic-recovery approve
    $null = Wait-Terminal basics-recovery
    $after = Get-History basics-recovery
    Assert-Lab (@($after | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) 'worker restart does not reschedule completed basics activities'
    $second = Invoke-Workshop chat recovery 'What was my name and order?'
    Assert-Lab ($second -like '*user turns=2; first=My name is Ada and my order is 42.*') 'durable session retains first message across worker restart'
    Invoke-Workshop decide inventory-lab-order $pending.proposal.proposalId approve
    $confirmed = Wait-Terminal inventory-lab-order
    Assert-Lab (($confirmed.SerializedOutput | ConvertFrom-Json).status -eq 'Confirmed') 'exact proposal is confirmed'
    $confirmHistory = Get-History inventory-lab-order
    Assert-Lab (@($confirmHistory | Where-Object { $_.EventType -eq 'TaskScheduled' -and $_.Name -eq 'Confirm' }).Count -eq 2) 'confirmation retry reuses committed business result'
    Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=2') 'confirmation retry does not consume stock twice'

    foreach ($case in @('cancel', 'decline', 'mismatch'))
    {
        Invoke-Workshop start $case inventory complete
        $pending = Wait-Phase "inventory-$case" AwaitingApproval
        if ($case -eq 'cancel')
        {
            Invoke-Workshop cancel "inventory-$case"
        }
        elseif ($case -eq 'decline')
        {
            Invoke-Workshop decide "inventory-$case" $pending.proposal.proposalId decline
        }
        else
        {
            Invoke-Workshop decide "inventory-$case" not-the-approved-proposal approve
        }
        $result = Wait-Terminal "inventory-$case"
        $expected = switch ($case)
        {
            'cancel' { 'CancelledOrTimedOut' }
            'decline' { 'Declined' }
            'mismatch' { 'ProposalMismatch' }
        }
        Assert-Lab (($result.SerializedOutput | ConvertFrom-Json).status -eq $expected) "$case produces $expected"
        Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=2') "$case releases stock"
    }

    Invoke-Workshop triage damaged 'My parcel arrived damaged. What should I do?' complete
    $triage = Wait-Terminal triage-damaged
    $triageDraft = $triage.SerializedOutput | ConvertFrom-Json
    Assert-Lab ($triageDraft -notlike '*inventory confirmation*' -and $triageDraft -like '*no action has been taken*') 'triage draft does not imply inventory approval or a completed action'
    $calls = @(Invoke-Workshop evidence | ConvertFrom-Json)
    Assert-Lab ($calls.Count -eq 5) 'two session calls plus exactly three triage model calls'
    Assert-Lab (@($calls | Where-Object agent -eq 'Policy').Count -eq 1) 'triage invokes Policy once'
    Assert-Lab (@($calls | Where-Object agent -eq 'Tone').Count -eq 1) 'triage invokes Tone once'
    Invoke-Workshop start explained ai complete
    $ai = Wait-Phase ai-explained AwaitingApproval
    Assert-Lab ($ai.draft -like '*synthetic*') 'AI stage drafts through durable agent API'
    $beforeAiRestart = @(Invoke-Workshop evidence | ConvertFrom-Json).Count
    Stop-Worker
    Start-Worker ''
    $recoveredAi = Wait-Phase ai-explained AwaitingApproval
    Assert-Lab ($recoveredAi.proposal.proposalId -eq $ai.proposal.proposalId) 'AI order retains exact proposal across restart'
    Invoke-Workshop cancel ai-explained
    $null = Wait-Terminal ai-explained
    Assert-Lab (@(Invoke-Workshop evidence | ConvertFrom-Json).Count -eq $beforeAiRestart) 'recorded AI explanation is not invoked again on cancellation replay'
    Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=2') 'AI cancellation releases reservation'

    Stop-Worker
    $sampleApp = $app
    $sampleState = $stateDirectory
    $labFolders = @(Get-ChildItem (Join-Path $root 'labs') -Directory -Filter 'lab-*' | Sort-Object Name)
    Assert-Lab ($labFolders.Count -eq 5) 'five physical labs exist'
    foreach ($lab in $labFolders)
    {
        $number = [int]($lab.Name.Split('-')[1])
        foreach ($variant in @('start', 'solution'))
        {
            $app = Join-Path $lab.FullName "$variant\bin\Debug\net10.0\Workshop.dll"
            $stateDirectory = Join-Path $sampleState "$($lab.Name)-$variant"
            New-Item -ItemType Directory -Path $stateDirectory -Force | Out-Null
            $env:WORKSHOP_STATE_DIR = $stateDirectory
            $env:WORKSHOP_DB = Join-Path $stateDirectory 'inventory.db'
            # The small Lab 1 worker cannot consume the sample's long-lived agent entities.
            $env:DTS_CONNECTION = if ($number -eq 1)
            {
                "Endpoint=http://localhost:$GrpcPort;TaskHub=$basicsHub;Authentication=None"
            }
            else { $sampleConnection }
            if ($number -eq 1)
            {
                Test-LabOne $variant
                continue
            }
            Start-Worker ''
            $order = "physical-$number-$variant"
            $stage = switch ($number)
            {
                3 { 'inventory' }
                4 { 'ai' }
                default { 'basics' }
            }
            $id = if ($number -eq 5) { "triage-$order" } else { "$stage-$order" }
            if ($number -eq 5)
            {
                Invoke-Workshop triage $order 'A synthetic damaged parcel'
            }
            else
            {
                Invoke-Workshop start $order $stage
            }
            if ($variant -eq 'start')
            {
                $failure = Wait-Terminal $id Failed
                Assert-Lab (($failure.FailureDetails | ConvertTo-Json -Depth 20) -like '*NotImplementedException*') "$($lab.Name) physical starter reaches its TODO"
                Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=3') "$($lab.Name) starter leaves no hold"
            }
            elseif ($number -eq 5)
            {
                $null = Wait-Terminal $id
                $calls = @(Invoke-Workshop evidence | ConvertFrom-Json)
                Assert-Lab ($calls.Count -eq 3) 'Lab 5 solution makes exactly three provider calls'
                Assert-Lab (@($calls | Where-Object agent -eq 'Policy').Count -eq 1) 'Lab 5 invokes Policy once'
                Assert-Lab (@($calls | Where-Object agent -eq 'Tone').Count -eq 1) 'Lab 5 invokes Tone once'
            }
            else
            {
                $approval = Wait-Phase $id AwaitingApproval
                if ($number -eq 2)
                {
                    $beforeRestart = Get-History $id
                    Stop-Worker
                    Start-Worker ''
                    $null = Wait-Phase $id AwaitingApproval
                    Assert-Lab (@($beforeRestart | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) 'Lab 2 schedules three activities before restart'
                }
                $proposalId = if ($number -le 2) { "basic-$order" } else { $approval.proposal.proposalId }
                Invoke-Workshop decide $id $proposalId approve
                $result = Wait-Terminal $id
                $output = $result.SerializedOutput | ConvertFrom-Json
                if ($number -le 2)
                {
                    Assert-Lab ($output -eq 'Approved (no inventory effects in basics)') "$($lab.Name) solution approves basics"
                    $history = Get-History $id
                    Assert-Lab (@($history | Where-Object EventType -eq 'TaskScheduled').Count -eq 3) "$($lab.Name) schedules exactly three activities"
                }
                else
                {
                    Assert-Lab ($output.status -eq 'Confirmed') "$($lab.Name) solution confirms exact proposal"
                    Assert-Lab ((Invoke-Workshop stock) -eq 'widget available=2') "$($lab.Name) consumes one item"
                }
                if ($number -eq 4)
                {
                    Assert-Lab ($approval.draft -like '*synthetic*') 'Lab 4 solution drafts through durable agent API'
                    Assert-Lab (@(Invoke-Workshop evidence | ConvertFrom-Json).Count -eq 1) 'Lab 4 invokes the scripted provider once'
                }
            }
            Stop-Worker
            Test-LabStagesHttp $number $variant
        }
    }
    $app = $sampleApp
    $stateDirectory = $sampleState
    $env:WORKSHOP_STATE_DIR = $stateDirectory
    $env:WORKSHOP_DB = $DatabasePath
    $env:DTS_CONNECTION = $sampleConnection
    $events = Get-History inventory-lab-order
    $events | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $stateDirectory 'inventory-history.json')
    Invoke-Workshop evidence | Set-Content (Join-Path $stateDirectory 'model-evidence.json')
    Write-Output "ALL LAB CHECKS PASSED. Evidence retained in $stateDirectory"
}
finally
{
    Stop-Worker
    if ($containerCreated)
    {
        docker stop $container | Out-Null
        docker rm $container | Out-Null
    }
    $env:DTS_CONNECTION = $oldConnection
    $env:WORKSHOP_STATE_DIR = $oldState
    $env:WORKSHOP_DB = $oldDatabase
    $env:WORKSHOP_FAIL_AFTER_COMMIT = $oldInjection
}
