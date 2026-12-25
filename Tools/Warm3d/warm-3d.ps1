# Opens every demo area's 3D ground and photos once, so the 3D view opens in seconds during a demo (2026-12-25, Graham: "Copy it to Tools").
# The ground and photos come from Ontario the first time an area is opened (1-3 min each) and are then kept in App_Data/terrain-cache.
# Covers: every property with an outline in every highlight set (own ground and neighbours), and every set / hand / locked property pack
# at its own pack box. An area already in the cache answers in seconds. Read-only apart from filling the cache; costs nothing.
#
#   This PC (DevAutoLogin signs localhost in):  powershell -ExecutionPolicy Bypass -File Tools\Warm3d\warm-3d.ps1
#   Another port:                               ... -Base http://localhost:5310
#   The live server: sign in as an Admin in a browser, copy the cookie .AspNetCore.Identity.Application, then
#                                               ... -Base https://orebrain.ca -SqlServer NORTHERNSQL2022 -Database orebrain -AuthCookie "<value>"
# A photo 404 is normal: Ontario has no picture there from that service, and the page fills in from the next one.
param(
    [string]$Base = "http://localhost:5300",
    [string]$SqlServer = ".",
    [string]$Database = "orebrain_dev",
    [string]$AuthCookie = ""
)
$ErrorActionPreference = "Stop"
$Base = $Base.TrimEnd('/')
$uri = [Uri]$Base

$web = New-Object Microsoft.PowerShell.Commands.WebRequestSession
if ($AuthCookie) { $web.Cookies.Add((New-Object System.Net.Cookie(".AspNetCore.Identity.Application", $AuthCookie, "/", $uri.Host))) }
Invoke-WebRequest "$Base/map" -WebSession $web -UseBasicParsing | Out-Null   # (on localhost this is where DevAutoLogin signs in)

function Get-Code([string]$url) {
    try { (Invoke-WebRequest $url -WebSession $web -UseBasicParsing -TimeoutSec 600).StatusCode }
    catch { if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "error" } }
}
function Use-Set([string]$slug) {   # the set that is on comes from the ob_set cookie
    $web.Cookies.Add((New-Object System.Net.Cookie("ob_set", $slug, "/", $uri.Host)))
}
function Warm-Area([string]$label, [string]$query) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    try { $scene = Invoke-RestMethod "$Base/api/3d/scene?$query" -WebSession $web -TimeoutSec 120 }
    catch { Write-Host "FAIL scene | $label"; $script:failed++; return }
    $ground = Get-Code "$Base/api/3d/ground?$query"
    $photos = for ($i = 0; $i -lt $scene.photos; $i++) { Get-Code "$Base/api/3d/photo/$i`?$query" }
    if ($ground -ne 200) { $script:failed++ }
    Write-Host ("{0,4}s | ground {1} | photos {2} | {3}" -f [int]$t.Elapsed.TotalSeconds, $ground, ($photos -join " "), $label)
}
function Query-Sql([string]$sql) {
    sqlcmd -S $SqlServer -d $Database -E -W -h -1 -Q "SET NOCOUNT ON; $sql" | ForEach-Object { $_.Trim() } | Where-Object { $_ }
}

$failed = 0
foreach ($set in Query-Sql "SELECT Slug FROM HighlightSets ORDER BY Id") {
    Use-Set $set
    foreach ($name in Query-Sql "SELECT p.Name FROM HighlightProperties p JOIN HighlightSets s ON s.Id = p.SetId WHERE s.Slug = '$($set -replace "'", "''")' AND p.Outline IS NOT NULL ORDER BY p.IsNeighbour, p.SortOrder") {
        Warm-Area "$set`: $name" ("p=" + [Uri]::EscapeDataString($name))
    }
}
# packs open on their own box (PropertyPacks.Box3d), read off the 3D page; the API then takes that box
foreach ($slug in Query-Sql "SELECT Slug FROM Properties WHERE Source = 'set' OR Locked = 1 ORDER BY Slug") {
    $page = (Invoke-WebRequest "$Base/map/3d?prop=$slug" -WebSession $web -UseBasicParsing).Content
    if ($page -match 'data-box="([^"]+)"') { Warm-Area "pack: $slug" "box=$($Matches[1])" } else { Write-Host "FAIL no box | pack: $slug"; $failed++ }
}
if ($failed) { Write-Host "Done, $failed failed: run it again (a server restart part way through is the usual cause)." } else { Write-Host "Done, all in the cache." }
