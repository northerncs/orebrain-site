# 2026-12-25 gap check (Graham: "Start the check"): retry the 557 missing reports at the newer <id>/<id>_01.pdf address, then update the word search.
# Keeps the PC awake while it runs; start it detached so it outlives the Claude session.
$py = 'python'; $kb = (Resolve-Path "$PSScriptRoot\..\..\..\Knowledge Base\data").Path; $pdf = 'C:\OreBrain-reports\ontario\pdf'   # Graham 2026-12-25: "Put them on C:" (D: under its 50 GB floor)
$log = 'D:\OreBrain-reports\ontario\fetch-gap.log'
Set-Location $PSScriptRoot
Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null
"$(Get-Date -f 'yyyy-MM-dd HH:mm') START gap retry" | Out-File $log -Append -Encoding utf8
& $py -u fetch_ontario.py "$kb\ontario-list-09-gap-retry.csv" $pdf "$kb\ontario-manifest-09.csv" 999999 --max-gb 2000 --min-free-gb 50 --new-address *>> $log
"$(Get-Date -f 'yyyy-MM-dd HH:mm') START word search update" | Out-File $log -Append -Encoding utf8
& $py -u index_text.py 'C:/OreBrain-reports/ontario/pdf' 'D:/OreBrain-reports/ontario/text.db' *>> $log
"$(Get-Date -f 'yyyy-MM-dd HH:mm') DONE" | Out-File $log -Append -Encoding utf8
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
