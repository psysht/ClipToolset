param(
    [switch]$Installer,
    [string]$InnoCompiler,
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
if ($Installer) {
    if (!$InnoCompiler) {
        $command = Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue
        if ($command) { $InnoCompiler = $command.Source }
        else {
            $roots = @(
                [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData) + '\Programs',
                [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86),
                [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
            )
            foreach ($root in $roots) {
                foreach ($folder in 'Inno Setup 7','Inno Setup 6') {
                    $candidate = Join-Path $root "$folder\ISCC.exe"
                    if (Test-Path -LiteralPath $candidate) {
                        $InnoCompiler = $candidate
                        break
                    }
                }
                if ($InnoCompiler) { break }
            }
        }
    }
    if (!$InnoCompiler -or !(Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) {
        throw 'Для сборки установщика укажите путь к ISCC.exe в параметре -InnoCompiler.'
    }
    $InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).ProviderPath
}
Set-Location $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$metadata = "$env:WINDIR\System32\WinMetadata"
$references = @('Windows.Foundation','Windows.Graphics','Windows.Media','Windows.Globalization','Windows.Storage') | ForEach-Object { "/r:$metadata\$_.winmd" }
New-Item -ItemType Directory -Force dist | Out-Null
$target = Join-Path $PSScriptRoot "dist\ClipToolset.exe"

$icons = Get-ChildItem -LiteralPath assets\icons -Filter *.svg | ForEach-Object { "/resource:$($_.FullName),icons.$($_.Name)" }
$drawingReferences = @("/r:$framework\System.Xaml.dll") + (@('WindowsBase','PresentationCore') | ForEach-Object { "/r:$framework\WPF\$_.dll" })
$stage = Join-Path ([IO.Path]::GetTempPath()) ("ClipToolset-build-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
$outputName = Join-Path $stage 'ClipToolset.exe'
$testOutput = Join-Path $stage 'ClipToolset.Tests.exe'
$setup = Join-Path $stage 'ClipToolset-Setup.exe'
try {
    if ($Test) {
        & "$framework\csc.exe" /nologo /target:exe /main:ClipToolsetTests /platform:x64 /codepage:65001 "/out:$testOutput" /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$framework\System.Runtime.WindowsRuntime.dll" "/r:$framework\System.Runtime.dll" "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll" @references @drawingReferences @icons src\*.cs tests\*.cs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        & $testOutput
        exit $LASTEXITCODE
    }

    & "$framework\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$outputName" /win32manifest:src\app.manifest /win32icon:assets\icons\cliptoolset.ico /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$framework\System.Runtime.WindowsRuntime.dll" "/r:$framework\System.Runtime.dll" "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll" @references @drawingReferences @icons src\*.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if ($Installer) {
        & $InnoCompiler /Qp "/O$stage" "/DAppBinary=$outputName" installer.iss
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    $oldUpdate = Join-Path $PSScriptRoot "dist\ClipToolset-update.exe"
    foreach ($process in (Get-Process -Name ClipToolset,ClipToolset-update -ErrorAction SilentlyContinue)) {
        if ($process.Path -in @($target, $oldUpdate)) {
            $process.Kill()
            if (!$process.WaitForExit(5000)) { throw "ClipToolset не завершился." }
        }
    }
    Copy-Item -LiteralPath $outputName -Destination $target -Force
    if ($Installer) { Copy-Item -LiteralPath $setup -Destination (Join-Path $PSScriptRoot "dist\ClipToolset-Setup.exe") -Force }
    if (Test-Path -LiteralPath $oldUpdate) { Remove-Item -LiteralPath $oldUpdate }
} finally {
    foreach ($artifact in $outputName,$testOutput,$setup) {
        if (Test-Path -LiteralPath $artifact) { Remove-Item -LiteralPath $artifact }
    }
    Remove-Item -LiteralPath $stage -ErrorAction SilentlyContinue
}
