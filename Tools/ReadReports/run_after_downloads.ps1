# Waits until both downloads (run_drill_download.ps1 and run_rest_download.ps1) and any word-search / OCR job have ended,
# then merges ontario-manifest-06.csv into ontario-manifest.csv and adds the new PDFs to the word search (index_text.py resumes).
# Log: D:\OreBrain-reports\ontario\after-downloads.log. Start detached like the others.
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$kb   = Join-Path $here '..\..\..\Knowledge Base\data'
$log  = 'D:\OreBrain-reports\ontario\after-downloads.log'
$py   = 'C:\Users\robinsong\AppData\Local\Programs\Python\Python313\python.exe'
function Say($s) { Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm} {1}" -f (Get-Date), $s) }
Say 'waiting for both downloads and any word search / OCR to end'
while (Get-CimInstance Win32_Process -Filter "name='powershell.exe' or name='python.exe'" |
       Where-Object { $_.CommandLine -match 'run_drill_download|run_rest_download|fetch_ontario|index_text\.py|ocr_notext\.py' }) { Start-Sleep -Seconds 600 }
Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null
Push-Location $here
Say 'START merge'
& $py -I merge_manifest_06.py $kb *>> $log
Say 'START word search update'
& $py -u index_text.py 'D:/OreBrain-reports/ontario/pdf' 'D:/OreBrain-reports/ontario/text.db' *>> $log
Say "word search ended (exit $LASTEXITCODE)"
Pop-Location
Say 'DONE'
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
