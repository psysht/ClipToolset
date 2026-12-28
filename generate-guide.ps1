param([Parameter(Mandatory=$true)][string]$OutputPath)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'docs\USER_GUIDE.md') -Encoding UTF8
$lines = New-Object 'System.Collections.Generic.List[string]'
$lines.Add('<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>ClipToolset</title><style>body{font:16px/1.55 Segoe UI,sans-serif;max-width:900px;margin:2em auto;padding:0 1em;color:#20242a}img{max-width:100%;height:auto;border:1px solid #ddd}code{background:#eee;padding:0 .2em}a{color:#005aaf}</style></head><body>')
foreach ($raw in $source) {
    $line = [System.Web.HttpUtility]::HtmlEncode($raw)
    $line = [regex]::Replace($line, '!\[([^\]]*)\]\(([^)]+)\)', '<img src="$2" alt="$1">')
    $line = [regex]::Replace($line, '\[([^\]]+)\]\(([^)]+)\)', '<a href="$2">$1</a>')
    $line = [regex]::Replace($line, '\*\*([^*]+)\*\*', '<strong>$1</strong>')
    $line = [regex]::Replace($line, '`([^`]+)`', '<code>$1</code>')
    $line = [regex]::Replace($line, '^\*([^*]+)\*$', '<em>$1</em>')
    if ($line -match '^# (.+)$') { $lines.Add('<h1>' + $Matches[1] + '</h1>') }
    elseif ($line -match '^## (.+)$') { $lines.Add('<h2>' + $Matches[1] + '</h2>') }
    elseif ($line.Trim()) { $lines.Add('<p>' + $line + '</p>') }
}
$lines.Add('</body></html>')
[IO.File]::WriteAllText($OutputPath, ($lines -join "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
