param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [int]$IntervalHours = 2,
    [int]$Boot = 1,
    [int]$Logon = 1,
    [int]$Network = 1
)

# 由 RemoteHostsManager.exe 以管理员身份调用。
# 注册计划任务 RemoteHostsManager，动作固定为 "<exe> --task"。

$ErrorActionPreference = 'Stop'

$TaskName = 'RemoteHostsManager'
$Identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name

if (-not (Test-Path -LiteralPath $ExePath)) {
    Write-Output "EXE_NOT_FOUND=$ExePath"
    exit 1
}

$triggers = @()

if ($Boot -eq 1) {
    $t = New-ScheduledTaskTrigger -AtStartup
    $t.Delay = 'PT30S'
    $triggers += $t
}

if ($Logon -eq 1) {
    $t = New-ScheduledTaskTrigger -AtLogon -User $Identity
    $t.Delay = 'PT30S'
    $triggers += $t
}

if ($IntervalHours -gt 0) {
    $t = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) `
         -RepetitionInterval (New-TimeSpan -Hours $IntervalHours) `
         -RepetitionDuration (New-TimeSpan -Days 3650)
    $triggers += $t
}

if ($Network -eq 1) {
    $eventClass = Get-CimClass -Namespace 'Root/Microsoft/Windows/TaskScheduler' -ClassName 'MSFT_TaskEventTrigger'
    $t = New-CimInstance -CimClass $eventClass -ClientOnly
    $t.Enabled = $true
    $t.Delay   = 'PT20S'
    $t.Subscription = '<QueryList><Query Id="0" Path="Microsoft-Windows-NetworkProfile/Operational"><Select Path="Microsoft-Windows-NetworkProfile/Operational">*[System[EventID=10000]]</Select></Query></QueryList>'
    $triggers += $t
}

if ($triggers.Count -eq 0) {
    Write-Output 'NO_TRIGGERS'
    exit 2
}

Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue

$action = New-ScheduledTaskAction -Execute $ExePath -Argument '--task'
$principal = New-ScheduledTaskPrincipal -UserId $Identity -LogonType Interactive -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet `
              -Compatibility Win8 -Hidden `
              -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
              -StartWhenAvailable `
              -ExecutionTimeLimit (New-TimeSpan -Hours 1) `
              -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $TaskName `
    -Action $action `
    -Trigger $triggers `
    -Principal $principal `
    -Settings $settings `
    -Description 'Remote Hosts Manager：自动解析局域网远程设备并更新 hosts' | Out-Null

$t = Get-ScheduledTask -TaskName $TaskName
Write-Output ("TASK_STATE=" + $t.State)
Write-Output ("TASK_TRIGGERS=" + $t.Triggers.Count)
