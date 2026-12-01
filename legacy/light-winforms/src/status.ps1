# 输出计划任务状态 key=value，供管理器界面解析
$name = 'RemoteHostsManager'
$t = Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
if (-not $t) {
    'EXISTS=0'
    exit 0
}

'EXISTS=1'
"STATE=$($t.State)"
"TRIGGERS=$($t.Triggers.Count)"
"EXEC=$($t.Actions[0].Execute)"
"ARGS=$($t.Actions[0].Arguments)"

$classes = ($t.Triggers | ForEach-Object { $_.CimClass.CimClassName }) -join ','
"CLASSES=$classes"

$tt = $t.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskTimeTrigger' } | Select-Object -First 1
if ($tt -and $tt.Repetition -and $tt.Repetition.Interval) {
    "INTERVAL=$($tt.Repetition.Interval)"
} else {
    'INTERVAL='
}

$info = Get-ScheduledTaskInfo -TaskName $name
try { "LAST_RUN=$($info.LastRunTime.ToString('yyyy-MM-dd HH:mm:ss'))" } catch { 'LAST_RUN=' }
"LAST_RESULT=$($info.LastTaskResult)"
try { "NEXT_RUN=$($info.NextRunTime.ToString('yyyy-MM-dd HH:mm:ss'))" } catch { 'NEXT_RUN=' }
