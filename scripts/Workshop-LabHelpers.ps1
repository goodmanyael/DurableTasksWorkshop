function Get-WorkshopState([string] $InstanceId)
{
    $json = dotnet $app status $InstanceId
    if ($LASTEXITCODE -ne 0)
    {
        throw "Could not query $InstanceId. Check the emulator, connection and instance ID."
    }
    return ($json -join "`n") | ConvertFrom-Json
}

function Wait-WorkshopApproval([string] $InstanceId)
{
    for ($attempt = 0; $attempt -lt 60; $attempt++)
    {
        $state = Get-WorkshopState $InstanceId
        if ($state.RuntimeStatus -in @('Completed', 'Failed', 'Terminated'))
        {
            throw "$InstanceId ended before approval: $($state | ConvertTo-Json -Depth 10 -Compress)"
        }
        $custom = if ($state.SerializedCustomStatus)
        {
            $state.SerializedCustomStatus | ConvertFrom-Json
        }
        else
        {
            $null
        }
        if ($custom.phase -eq 'AwaitingApproval')
        {
            return $custom
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out waiting for $InstanceId to reach AwaitingApproval. Query status and inspect your worker."
}

function Wait-WorkshopTerminal([string] $InstanceId, [string] $Expected = 'Completed')
{
    for ($attempt = 0; $attempt -lt 60; $attempt++)
    {
        $state = Get-WorkshopState $InstanceId
        if ($state.RuntimeStatus -in @('Completed', 'Failed', 'Terminated'))
        {
            if ($state.RuntimeStatus -ne $Expected)
            {
                throw "$InstanceId expected $Expected : $($state | ConvertTo-Json -Depth 10 -Compress)"
            }
            return $state
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out waiting for $InstanceId to finish. Query status and inspect your worker."
}
