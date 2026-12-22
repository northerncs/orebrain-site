# One-time setup for the Ore Brain nightly backup's server copy (Graham runs this himself; works in any window).
# Asks for the IIS server's FTP password and a passphrase for the backup zip, and keeps each one encrypted
# (Windows DPAPI, this computer only) in D:\SQLBackups\orebrain\secrets, a folder only this user, SYSTEM and Administrators can open.
# Nothing is shown or written in plain text. Run it again to change either one.
$dir = 'D:\SQLBackups\orebrain\secrets'
New-Item -ItemType Directory -Force $dir | Out-Null
Add-Type -AssemblyName System.Security
function Save($name, $prompt) {
    $s = Read-Host -AsSecureString $prompt
    $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($s)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }
    if (-not $plain) { Write-Host "  (nothing typed - $name left as it was)"; return }
    $enc = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($plain), $null, 'LocalMachine')
    [IO.File]::WriteAllBytes((Join-Path $dir "$name.bin"), $enc)
    Write-Host "  saved $name"
}
Save 'ftp'  'FTP password for northerncs on 216.223.91.118'
Save 'zip'  'Passphrase for the backup zip (keep a copy in your password manager)'
Write-Host 'Done. The nightly backup will now send its encrypted copy to the server.'
