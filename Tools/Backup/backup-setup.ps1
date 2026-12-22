# One-time setup for the Ore Brain nightly backup's server copy (Graham runs this himself; works in any window).
# Asks for the IIS server's FTP password and a passphrase for the backup zip, and keeps each one encrypted
# (Windows DPAPI, this computer only) in D:\SQLBackups\orebrain\secrets, a folder only this user, SYSTEM and Administrators can open.
# Nothing is shown or written in plain text. Run it again to change either one; press Enter on a question to keep what is saved.
$dir = 'D:\SQLBackups\orebrain\secrets'
New-Item -ItemType Directory -Force $dir | Out-Null
Add-Type -AssemblyName System.Security
function Plain($s) { $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($s); try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) } }
function Put($name, $plain) {
    $enc = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($plain), $null, 'LocalMachine')
    [IO.File]::WriteAllBytes((Join-Path $dir "$name.bin"), $enc)
}
function Ask($name, $prompt, [switch]$Twice) {
    $have = Test-Path (Join-Path $dir "$name.bin")
    while ($true) {
        $p = Plain (Read-Host -AsSecureString ($prompt + $(if ($have) { ' (Enter = keep the saved one)' } else { '' })))
        if (-not $p) { if ($have) { Write-Host "  kept the saved $name"; return } ; Write-Host '  Nothing was typed. Please type it (nothing shows while you type), then press Enter.'; continue }
        if ($Twice) {
            $q = Plain (Read-Host -AsSecureString '  Type it again to check')
            if ($p -ne $q) { Write-Host '  The two did not match. Try again.'; continue }
        }
        Put $name $p; Write-Host "  saved $name"; return
    }
}
if ($args -contains '-MakeZip') {
    # Makes a random 28-character passphrase, saves it, and puts it ONLY on the clipboard (never on screen or in a file).
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $b = New-Object byte[] 28; $rng.GetBytes($b)
    $p = -join ($b | ForEach-Object { $chars[$_ % $chars.Length] })
    Put 'zip' $p; Set-Clipboard -Value $p; $p = $null
    Write-Host '  made a zip passphrase, saved it, and copied it to the clipboard: paste it into your password manager now'
} else {
    Ask 'ftp' 'FTP password for northerncs on 216.223.91.118'
    Ask 'zip' 'Make up a passphrase for the backup zip (keep a copy in your password manager)' -Twice
}
if ((Test-Path "$dir\ftp.bin") -and (Test-Path "$dir\zip.bin")) { Write-Host 'Done: both saved. The nightly backup will now send its encrypted copy to the server.' }
else { Write-Host 'NOT DONE: something is still missing. Run this again.' }
