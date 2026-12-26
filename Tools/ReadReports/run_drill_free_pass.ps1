# Free script pass over the new drilling reports (Graham 2026-12-22: "do what you recommend"). No AI, no meter.
# Waits for the drilling download + word search update (fetch-drill.log ends in DONE), then:
#  1. pick_drill_pages.py over all of list 04, skipping the 3,216 reports the first pass already picked  -> picks\drill-pages-2.csv
#  2. drill_table.py (App_Data\belt-read) on year >= 2005 text pages, skipping reports already read and area 3 -> App_Data\reads\drill-script-2\sonnet
#  3. load_reads.py as run drill-script-2 (IsTest), same convention as run drill-script
# Log: D:\OreBrain-reports\ontario\free-pass-2.log. Start detached:
#   Start-Process powershell -WindowStyle Hidden -ArgumentList '-ExecutionPolicy Bypass -File "<this file>"'
$ErrorActionPreference = 'Continue'
$here  = Split-Path -Parent $MyInvocation.MyCommand.Path
$site  = (Resolve-Path (Join-Path $here '..\..')).Path
$kb    = Join-Path $site '..\Knowledge Base\data'
$ont   = 'D:\OreBrain-reports\ontario'
$log   = "$ont\free-pass-2.log"
$py    = 'C:\Users\robinsong\AppData\Local\Programs\Python\Python313\python.exe'
function Say($s) { Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm} {1}" -f (Get-Date), $s) }

Say 'waiting for the drilling download and word search (fetch-drill.log DONE)'
while ($true) {
    $t = Get-Content "$ont\fetch-drill.log" -Tail 3 -ErrorAction SilentlyContinue | Out-String
    $running = Get-CimInstance Win32_Process -Filter "name='powershell.exe' or name='python.exe'" |
        Where-Object { $_.CommandLine -match 'run_drill_download|ontario-list-05|index_text\.py' }   # list 05 only: the list 06 download may still run
    if (($t -match 'DONE') -and -not $running) { break }
    Start-Sleep -Seconds 900
}
Add-Type -Namespace Win -Name Power -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);'
[Win.Power]::SetThreadExecutionState(0x80000001) | Out-Null

Say 'START page picks'
& $py -I "$here\pick_drill_pages.py" "$ont\text.db" "$ont\picks\drill-pages-2.csv" --list "$kb\ontario-list-04-drill.csv" --skip "$ont\picks\drill-pages-reports.csv" *>> $log
Say "picks ended (exit $LASTEXITCODE)"

# skip: every tech id that already has a read (any run) + area 3 (AI-read separately)
$skip = "$ont\picks\free-pass-2-skip.txt"
$ids = @(Get-ChildItem "$site\App_Data\reads" -Recurse -Filter *.json | ForEach-Object { ($_.BaseName -split '__')[0] -replace '-\d+$','' })
$ids += @(Import-Csv "$kb\area3-drill-list.csv" | ForEach-Object { $_.tech_id })
$ids | Sort-Object -Unique | Set-Content -Path $skip -Encoding ascii
Say ("skip list: {0} ids" -f (Get-Content $skip).Count)

Say 'START table script'
Push-Location "$site\App_Data\belt-read"
& $py -I drill_table.py "$ont\picks\drill-pages-2.csv" "$ont\pdf" "$site\App_Data\reads\drill-script-2\sonnet" --min-year 2005 --reports "$ont\picks\drill-pages-2-reports.csv" --skip $skip *>> $log
Say "table script ended (exit $LASTEXITCODE)"
Pop-Location

Say 'START load (IsTest)'
Push-Location $site
& $py -I "$here\load_reads.py" "App_Data\reads\drill-script-2\sonnet" --run drill-script-2 --model sonnet *>> $log
Say "load ended (exit $LASTEXITCODE)"
Pop-Location
Say 'DONE'
[Win.Power]::SetThreadExecutionState(0x80000000) | Out-Null
