# The 14,904 AFRI reports never tried (Graham 2026-12-24: "start the never tried now"), newest first, list 07.
# Nothing else downloads now, so it writes the main ontario-manifest.csv, then updates the word search.
# Then retries the 914 that failed before (list 08, own manifest ontario-manifest-08.csv), using the newer <id>/<id>_01.pdf address
# (Graham 2026-12-24: "we need to get all 62,599"). Stops if D: has under 50 GB free (Graham 2026-12-23). Keeps the PC awake. Safe to start again: it resumes.
# Start detached:  Start-Process powershell -WindowStyle Hidden -ArgumentList '-ExecutionPolicy Bypass -File "<this file>"'
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$kb   = Join-Path $here '..\..\..\Knowledge Base\data'
$pdf  = 'D:/OreBrain-reports/ontario/pdf'
$log  = 'D:\OreBrain-reports\ontario\fetch-untried.log'
$py   = 'C:\Users\robinsong\AppData\Local\Programs\Python\Python313\python.exe'

Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null
function Say($s) { Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm} {1}" -f (Get-Date), $s) }

Say 'START untried download (list 07, newest first, until D: has 50 GB free)'
Push-Location $here
& $py -u fetch_ontario.py "$kb\ontario-list-07-untried.csv" $pdf "$kb\ontario-manifest.csv" 999999 --max-gb 2000 --min-free-gb 50 --new-address *>> $log
Say "fetch ended (exit $LASTEXITCODE)"
Say 'START retry of earlier failures (list 08)'
& $py -u fetch_ontario.py "$kb\ontario-list-08-retry.csv" $pdf "$kb\ontario-manifest-08.csv" 999999 --max-gb 2000 --min-free-gb 50 --new-address *>> $log
Say "retry ended (exit $LASTEXITCODE)"
Pop-Location
Say 'START word search update'
& $py -u index_text.py 'D:/OreBrain-reports/ontario/pdf' 'D:/OreBrain-reports/ontario/text.db' *>> $log
Say "word search ended (exit $LASTEXITCODE)"
Say 'DONE'
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
