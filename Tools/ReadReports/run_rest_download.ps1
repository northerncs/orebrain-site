# The best 15,000 non-drilling Ontario reports, area by area (Graham 2026-12-22: "Queue the 15,000, can you do now").
# Runs BESIDE the drilling download (run_drill_download.ps1), so it keeps its own manifest (ontario-manifest-06.csv) and log;
# merge_manifest_06.py adds that manifest to ontario-manifest.csv once both have ended. Same PDF folder, same 260 GB cap for the
# folder, and the fetcher stops by itself when D: has under 150 GB free. Keeps the PC awake. Safe to start again: it resumes.
# Start detached:  Start-Process powershell -WindowStyle Hidden -ArgumentList '-ExecutionPolicy Bypass -File "<this file>"'
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$kb   = Join-Path $here '..\..\..\Knowledge Base\data'
$pdf  = 'D:/OreBrain-reports/ontario/pdf'
$log  = 'D:\OreBrain-reports\ontario\fetch-rest.log'
$py   = 'C:\Users\robinsong\AppData\Local\Programs\Python\Python313\python.exe'

Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null
function Say($s) { Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm} {1}" -f (Get-Date), $s) }

Say 'START rest download (list 06, best 15,000 non-drilling, area order, max 260 GB folder)'
Push-Location $here
& $py -u fetch_ontario.py "$kb\ontario-list-06-rest-areas.csv" $pdf "$kb\ontario-manifest-06.csv" 999999 --max-gb 260 *>> $log
Say "fetch ended (exit $LASTEXITCODE)"
Pop-Location
Say 'DONE (word search: the drilling job indexes the folder when it ends; if this one ends later, run index_text.py again)'
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
