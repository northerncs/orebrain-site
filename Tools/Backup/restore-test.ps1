# Proves the off-PC backup can be brought back: downloads the newest encrypted zip from the IIS server by FTP,
# checks it opens with the saved passphrase, restores its database as orebrain_restoretest (never touches orebrain_dev),
# compares row counts table by table with orebrain_dev, then drops the test database and deletes the downloaded files.
# Uses the same saved secrets as backup-nightly.ps1 (D:\SQLBackups\orebrain\secrets, DPAPI); prints no secret.
# Log: D:\SQLBackups\orebrain\backup.log ("restore test ..." lines).
$ErrorActionPreference = 'Stop'
$dest = 'D:\SQLBackups\orebrain'; $log = Join-Path $dest 'backup.log'
$ftpHost = '216.223.91.118'; $ftpDir = '/_backups/orebrain'
$work = Join-Path $dest 'restore-test'
function Log($m) { $line = "{0}  restore test: {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m; Add-Content -Path $log -Value $line -Encoding utf8; Write-Output $line }
Add-Type -AssemblyName System.Security
function Secret($n) { $f = Join-Path $dest "secrets\$n.bin"; if (Test-Path $f) { [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($f), $null, 'LocalMachine')) } }
$ftpPass = Secret 'ftp'; $zipPass = Secret 'zip'
if (-not $ftpPass -or -not $zipPass) { Log 'FAILED: secrets missing, run backup-setup.ps1'; exit 1 }
$cfg = Join-Path $env:TEMP "ob-ftp-$PID.cfg"
$db = 'orebrain_restoretest'
try {
    Set-Content $cfg -Encoding ascii -Value ('user = "northerncs:{0}"' -f $ftpPass)
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    New-Item -ItemType Directory -Force $work | Out-Null
    $name = (& curl.exe -sS --config $cfg --list-only "ftp://$ftpHost$ftpDir/") | Where-Object { $_ -like 'orebrain-backup-*.7z' } | Sort-Object -Descending | Select-Object -First 1
    if (-not $name) { throw 'no backup zip on the server' }
    $zip = Join-Path $work $name
    & curl.exe -sS --config $cfg -o $zip "ftp://$ftpHost$ftpDir/$name"
    if ($LASTEXITCODE -ne 0) { throw "download exit $LASTEXITCODE" }
    Log ("downloaded {0} ({1:N0} MB)" -f $name, ((Get-Item $zip).Length / 1MB))
    & 'C:\Program Files\7-Zip\7z.exe' t "-p$zipPass" $zip | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "zip test failed (7-Zip exit $LASTEXITCODE): wrong passphrase or damaged" }
    & 'C:\Program Files\7-Zip\7z.exe' e "-p$zipPass" "-o$work" $zip 'orebrain_dev_*.bak' -r -y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "extract failed (7-Zip exit $LASTEXITCODE)" }
    $bak = Get-ChildItem $work -Filter 'orebrain_dev_*.bak' | Select-Object -First 1
    if (-not $bak) { throw 'no database backup inside the zip' }
    Log "zip opens with the saved passphrase; database file $($bak.Name)"
    $sql = @"
SET NOCOUNT ON;
IF DB_ID('$db') IS NOT NULL BEGIN ALTER DATABASE [$db] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$db]; END
RESTORE DATABASE [$db] FROM DISK=N'$($bak.FullName)' WITH CHECKSUM,
  MOVE 'orebrain_dev' TO N'$work\$db.mdf', MOVE 'orebrain_dev_log' TO N'$work\$db.ldf', RECOVERY;
"@
    $o = & sqlcmd -S . -E -b -Q $sql 2>&1
    if ($LASTEXITCODE -ne 0) { throw "restore failed: $($o -join ' ')" }
    Log 'database restored as orebrain_restoretest'
    $cmp = @"
SET NOCOUNT ON;
WITH a AS (SELECT t.name, SUM(p.rows) n FROM orebrain_dev.sys.tables t JOIN orebrain_dev.sys.partitions p ON p.object_id=t.object_id AND p.index_id IN (0,1) GROUP BY t.name),
     b AS (SELECT t.name, SUM(p.rows) n FROM [$db].sys.tables t JOIN [$db].sys.partitions p ON p.object_id=t.object_id AND p.index_id IN (0,1) GROUP BY t.name)
SELECT COUNT(*), SUM(CASE WHEN a.n=b.n THEN 1 ELSE 0 END), SUM(ISNULL(b.n,0)), SUM(ISNULL(a.n,0)),
       ISNULL(STRING_AGG(CASE WHEN ISNULL(a.n,-1)<>ISNULL(b.n,-1) THEN CONCAT(COALESCE(a.name,b.name),' ',ISNULL(b.n,0),'->',ISNULL(a.n,0)) END, '; '), '')
FROM a FULL JOIN b ON a.name=b.name;
DBCC CHECKDB([$db]) WITH NO_INFOMSGS;
"@
    $r = (& sqlcmd -S . -E -b -h -1 -W -s '|' -Q $cmp 2>&1) -join ' '
    if ($LASTEXITCODE -ne 0) { throw "compare / CHECKDB failed: $r" }
    $f = $r.Trim() -split '\|'
    Log ("tables {0}, same row count {1}; rows backup {2:N0} vs live {3:N0}; CHECKDB clean. Differences (backup->live, expected for work since the backup): {4}" -f $f[0], $f[1], [long]$f[2], [long]$f[3], $(if ($f[4]) { $f[4] } else { 'none' }))
    Log 'OK'
} catch { Log "FAILED: $_"; $failed = $true }
finally {
    Remove-Item $cfg -Force -ErrorAction SilentlyContinue
    & sqlcmd -S . -E -Q "IF DB_ID('$db') IS NOT NULL BEGIN ALTER DATABASE [$db] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$db]; END" | Out-Null
    if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
    $ftpPass = $null; $zipPass = $null
}
if ($failed) { exit 1 }
