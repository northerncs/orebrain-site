# Ontario-wide drilling reports (Graham OK'd 2026-12-22, "Start tonight"; "area by area", then "keep going" past 160 GB, the same day): download list 05
# (list 04 put in area order by make_drill_areas.py), keep the PC awake while it runs,
# then wait for any running ocr_notext.py (it writes text.db) and add the new PDFs to the word search.
# Start detached:  Start-Process powershell -WindowStyle Hidden -ArgumentList '-ExecutionPolicy Bypass -File "<this file>"'
# Safe to start again after a stop: the fetcher and the indexer both resume.
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$kb   = Join-Path $here '..\..\..\Knowledge Base\data'
$pdf  = 'D:/OreBrain-reports/ontario/pdf'
$log  = 'D:\OreBrain-reports\ontario\fetch-drill.log'
$py   = 'C:\Users\robinsong\AppData\Local\Programs\Python\Python313\python.exe'

Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null   # ES_CONTINUOUS | ES_SYSTEM_REQUIRED: no sleep while this runs

function Say($s) { Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm} {1}" -f (Get-Date), $s) }

Say 'START drilling download (list 05 area order, target 30000 reports, until D: has 50 GB free)'
Push-Location $here
& $py -u fetch_ontario.py "$kb\ontario-list-05-drill-areas.csv" $pdf "$kb\ontario-manifest.csv" 30000 --max-gb 2000 --min-free-gb 50 *>> $log
Say "fetch ended (exit $LASTEXITCODE)"

while (Get-CimInstance Win32_Process -Filter "name='python.exe'" | Where-Object { $_.CommandLine -match 'ocr_notext\.py|index_text\.py' }) {
    Say 'waiting for ocr_notext / index_text to finish'; Start-Sleep -Seconds 600
}
Say 'START word search update'
& $py -u index_text.py $pdf 'D:/OreBrain-reports/ontario/text.db' *>> $log
Say "word search ended (exit $LASTEXITCODE)"
Pop-Location
Say 'DONE'
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
