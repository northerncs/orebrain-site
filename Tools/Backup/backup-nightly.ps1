# Ore Brain nightly backup (Graham, 2026-12-22: "GitHub + IIS server").
# 1. Database orebrain_dev -> D:\SQLBackups\orebrain\orebrain_dev_<date>.bak (compressed, checked). Keeps 14 locally.
# 2. Git: snapshot of all uncommitted work to branch backup/wip-<date> (working files, index and main untouched),
#    a bundle file of the whole repo, and a push of every branch to the "origin" remote (private GitHub repo) if one is set.
# 3. Notes and hard-to-rebuild files (Knowledge Base, PROJECT-MEMORY, CLAUDE.md, Keys, App_Data lists, AI reads) -> D:\...\files.
# 4. Off-PC: one encrypted 7-Zip of 1-3 (AES-256, names hidden) uploaded by FTP to the IIS server, folder /_backups/orebrain.
#    Keeps 7 there. Needs two Windows saved credentials that Graham makes himself (never written in this file):
#      cmdkey /generic:orebrain-backup-ftp /user:northerncs /pass      (asks for the FTP password)
#      cmdkey /generic:orebrain-backup-zip /user:zip /pass             (asks for the zip passphrase: keep a copy in your password manager)
#    Without them the off-PC step is skipped and the log says so.
# Log: D:\SQLBackups\orebrain\backup.log. Run by the scheduled task "orebrain-nightly-backup" (4:00 am). Prove a restore: restore-test.ps1.
# Secrets now come from backup-setup.ps1 (DPAPI files on D:); the cmdkey route above is only a fallback (the Claude app cannot see cmdkey logins).
param([switch]$SkipUpload)
$ErrorActionPreference = 'Stop'
$root  = 'C:\Users\robinsong\Documents\Visual Studio Claude\orebrain.ca'
$site  = Join-Path $root 'Site'
$dest  = 'D:\SQLBackups\orebrain'
$day   = Get-Date -Format 'yyyyMMdd'
$log   = Join-Path $dest 'backup.log'
$ftpHost = '216.223.91.118'; $ftpDir = '/_backups/orebrain'
New-Item -ItemType Directory -Force $dest | Out-Null
try { Start-Transcript -Path (Join-Path $dest 'last-run.txt') -Force | Out-Null } catch {}
function Log($m) { $line = "{0}  {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m; Add-Content -Path $log -Value $line -Encoding utf8; Write-Output $line }
$bad = 0

# Windows saved credential (Credential Manager, generic) -> user + secret, or $null.
Add-Type -Namespace OB -Name Cred -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public struct CREDENTIAL { public int Flags; public int Type; public string TargetName; public string Comment; public long LastWritten;
  public int CredentialBlobSize; public System.IntPtr CredentialBlob; public int Persist; public int AttributeCount; public System.IntPtr Attributes;
  public string TargetAlias; public string UserName; }
[System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
public static extern bool CredRead(string target, int type, int flags, out System.IntPtr cred);
[System.Runtime.InteropServices.DllImport("advapi32.dll")] public static extern void CredFree(System.IntPtr cred);
public static string[] Get(string target) {
  System.IntPtr p; if (!CredRead(target, 1, 0, out p)) return null;
  try { var c = (CREDENTIAL)System.Runtime.InteropServices.Marshal.PtrToStructure(p, typeof(CREDENTIAL));
        var s = System.Runtime.InteropServices.Marshal.PtrToStringUni(c.CredentialBlob, c.CredentialBlobSize / 2);
        return new string[] { c.UserName, s }; } finally { CredFree(p); } }
'@ -ErrorAction SilentlyContinue

Log "---- start"
# 1. Database
$bak = Join-Path $dest "orebrain_dev_$day.bak"
try {
    $out = & sqlcmd -S . -E -b -Q "BACKUP DATABASE orebrain_dev TO DISK=N'$bak' WITH COMPRESSION, CHECKSUM, INIT; RESTORE VERIFYONLY FROM DISK=N'$bak' WITH CHECKSUM" 2>&1
    if ($LASTEXITCODE -ne 0) { throw ($out -join ' ') }
    Log ("database ok: {0:N0} MB" -f ((Get-Item $bak).Length / 1MB))
    Get-ChildItem $dest -Filter 'orebrain_dev_*.bak' | Sort-Object Name -Descending | Select-Object -Skip 14 | Remove-Item -Force
} catch { $bad++; Log "DATABASE FAILED: $_" }

# 2. Git
try {
    Push-Location $site
    $ErrorActionPreference = 'Continue'   # git writes harmless warnings (line endings) to stderr; check exit codes instead
    $env:GIT_PAGER = 'cat'
    $tmp = [IO.Path]::GetTempFileName(); Copy-Item .git\index $tmp -Force
    $env:GIT_INDEX_FILE = $tmp
    git -c core.safecrlf=false add -A 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "git add (temporary index) exit $LASTEXITCODE" }
    $tree = git write-tree
    Remove-Item Env:GIT_INDEX_FILE; Remove-Item $tmp -Force
    if (-not $tree) { throw "git write-tree gave nothing" }
    $headTree = git rev-parse 'HEAD^{tree}'
    if ($tree -ne $headTree) {
        $c = "Nightly safety snapshot of uncommitted work, $day. Not for merging." | git commit-tree $tree -p HEAD
        git update-ref "refs/heads/backup/wip-$day" $c
        Log "git snapshot: backup/wip-$day"
    } else { Log "git snapshot: nothing uncommitted" }
    git bundle create (Join-Path $dest "orebrain-site-$day.bundle") --all 2>$null | Out-Null
    Get-ChildItem $dest -Filter 'orebrain-site-*.bundle' | Sort-Object Name -Descending | Select-Object -Skip 7 | Remove-Item -Force
    if (git remote) {
        # Real branches push normally (never forced); the day's backup/wip-* snapshot is remade each run, so it alone is forced (+).
        $real = @(git for-each-ref --format='%(refname)' refs/heads | Where-Object { $_ -notlike 'refs/heads/backup/*' })
        $p = git push origin @($real | ForEach-Object { "${_}:${_}" }) '+refs/heads/backup/*:refs/heads/backup/*' 2>&1
        if ($LASTEXITCODE -ne 0) { $bad++; Log "GITHUB PUSH FAILED: $($p -join ' ')" } else { Log "github push ok" }
    } else { Log "github: no remote set yet, skipped" }
} catch { $bad++; Log "GIT FAILED: $_" } finally { Pop-Location; if ($env:GIT_INDEX_FILE) { Remove-Item Env:GIT_INDEX_FILE }; $ErrorActionPreference = 'Stop' }

# 3. Files
$files = Join-Path $dest 'files'
$rc = 0
robocopy "$root\Knowledge Base" "$files\Knowledge Base" /MIR /MT:16 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null; $rc = [Math]::Max($rc, $LASTEXITCODE)
robocopy "$root\Keys" "$files\Keys" /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null; $rc = [Math]::Max($rc, $LASTEXITCODE)
robocopy "$root" "$files" PROJECT-MEMORY.md CLAUDE.md /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null; $rc = [Math]::Max($rc, $LASTEXITCODE)
robocopy "$site\App_Data" "$files\App_Data" *.json.gz held-reports.txt checked-values.json /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null; $rc = [Math]::Max($rc, $LASTEXITCODE)
robocopy "$site\App_Data\reads" "$files\App_Data\reads" /MIR /MT:32 /R:1 /W:1 /XF *.pdf *.png *.jpg *.jpeg *.tif /NFL /NDL /NJH /NJS /NP | Out-Null; $rc = [Math]::Max($rc, $LASTEXITCODE)
if ($rc -ge 8) { $bad++; Log "FILES FAILED (robocopy $rc)" } else { Log "files ok" }

# 4. Off-PC: encrypted zip -> IIS server by FTP
if (-not $SkipUpload) {
    # Secrets: D:\SQLBackups\orebrain\secrets\ftp.bin / zip.bin (made by backup-setup.ps1, DPAPI this computer), else Windows saved credentials.
    Add-Type -AssemblyName System.Security
    function Secret($n) { $f = Join-Path $dest "secrets\$n.bin"; if (Test-Path $f) { [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($f), $null, 'LocalMachine')) } }
    $ftp = $null; $zip = $null
    if ($p = Secret 'ftp') { $ftp = @('northerncs', $p) } else { $ftp = [OB.Cred]::Get('orebrain-backup-ftp') }
    if ($p = Secret 'zip') { $zip = @('zip', $p) } else { $zip = [OB.Cred]::Get('orebrain-backup-zip') }
    Remove-Variable p -ErrorAction SilentlyContinue
    if (-not $ftp -or -not $zip) { Log "server upload skipped: run Tools\Backup\backup-setup.ps1 once to save the FTP password and zip passphrase" }
    else {
        $arch = Join-Path $env:TEMP "orebrain-backup-$day.7z"
        try {
            if (Test-Path $arch) { Remove-Item $arch -Force }
            $bundle = Join-Path $dest "orebrain-site-$day.bundle"
            $list = @($bak, $bundle, $files) | Where-Object { Test-Path $_ }
            & 'C:\Program Files\7-Zip\7z.exe' a -t7z -mx=3 -mhe=on "-p$($zip[1])" $arch @list | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "7-Zip exit $LASTEXITCODE" }
            $cfg = Join-Path $env:TEMP "ob-ftp-$PID.cfg"   # login passed in a temp file, not on the command line
            Set-Content $cfg -Encoding ascii -Value ("user = `"{0}:{1}`"" -f $ftp[0], $ftp[1])
            try {
                $o = & curl.exe -sS --config $cfg --ftp-create-dirs -T $arch "ftp://$ftpHost$ftpDir/" 2>&1
                if ($LASTEXITCODE -ne 0) { throw "upload: $o" }
                Log ("server upload ok: {0:N0} MB to {1}" -f ((Get-Item $arch).Length / 1MB), $ftpDir)
                $names = (& curl.exe -sS --config $cfg --list-only "ftp://$ftpHost$ftpDir/" 2>$null) | Where-Object { $_ -like 'orebrain-backup-*.7z' } | Sort-Object -Descending
                foreach ($old in ($names | Select-Object -Skip 7)) { & curl.exe -sS --config $cfg "ftp://$ftpHost$ftpDir/" -Q "DELE $ftpDir/$old" -o NUL 2>$null | Out-Null; Log "server: removed $old" }
            } finally { Remove-Item $cfg -Force -ErrorAction SilentlyContinue }
        } catch { $bad++; Log "SERVER UPLOAD FAILED: $_" } finally { Remove-Item $arch -Force -ErrorAction SilentlyContinue }
    }
}
Log ("---- done, {0} problem(s)" -f $bad)
exit $bad
