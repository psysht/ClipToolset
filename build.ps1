param(
    [switch]$Installer,
    [string]$InnoCompiler,
    [switch]$Portable,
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
$documents = @('README.md', 'LICENSE.txt') | ForEach-Object { "/resource:$(Join-Path $PSScriptRoot $_),portable.$_" }
$drawingReferences = @("/r:$framework\System.Xaml.dll", "/r:$framework\System.IO.Compression.dll", "/r:$framework\System.IO.Compression.FileSystem.dll") + (@('WindowsBase','PresentationCore') | ForEach-Object { "/r:$framework\WPF\$_.dll" })
$stage = Join-Path ([IO.Path]::GetTempPath()) ("ClipToolset-build-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
$outputName = Join-Path $stage 'ClipToolset.exe'
$testOutput = Join-Path $stage 'ClipToolset.Tests.exe'
$setup = Join-Path $stage 'ClipToolset-Setup.exe'
$portableZip = Join-Path $stage 'ClipToolset-Portable.zip'
$guideHtml = Join-Path $stage 'USER_GUIDE.html'
try {
    & (Join-Path $PSScriptRoot 'generate-guide.ps1') -OutputPath $guideHtml
    $guideResources = @("/resource:$guideHtml,guide.USER_GUIDE.html", "/resource:$(Join-Path $PSScriptRoot 'docs\USER_GUIDE.md'),guide.USER_GUIDE.md")
    $guideResources += Get-ChildItem -LiteralPath 'docs\images' -File | Where-Object { $_.Name -ne 'settings-example.png' } | ForEach-Object { "/resource:$($_.FullName),guide.images.$($_.Name)" }
    if ($Test) {
        & "$framework\csc.exe" /nologo /target:exe /main:ClipToolsetTests /platform:x64 /codepage:65001 "/out:$testOutput" /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$framework\System.Runtime.WindowsRuntime.dll" "/r:$framework\System.Runtime.dll" "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll" @references @drawingReferences @icons @documents @guideResources src\*.cs tests\*.cs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        & $testOutput
        exit $LASTEXITCODE
    }

    & "$framework\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$outputName" /win32manifest:src\app.manifest /win32icon:assets\icons\cliptoolset.ico /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$framework\System.Runtime.WindowsRuntime.dll" "/r:$framework\System.Runtime.dll" "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll" @references @drawingReferences @icons @documents @guideResources src\*.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if ($Installer) {
        & $InnoCompiler /Qp "/O$stage" "/DAppBinary=$outputName" "/DGuideHtml=$guideHtml" installer.iss
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    if ($Portable) {
        $portableStage = Join-Path $stage 'portable'
        New-Item -ItemType Directory -Force -Path $portableStage | Out-Null
        Copy-Item -LiteralPath $outputName -Destination (Join-Path $portableStage 'ClipToolset.exe') -Force
        if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'README.md')) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $portableStage 'README.md') -Force
        }
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE.txt') -Destination (Join-Path $portableStage 'LICENSE.txt')
        New-Item -ItemType Directory -Force -Path (Join-Path $portableStage 'docs\images') | Out-Null
        Copy-Item -Path (Join-Path $PSScriptRoot 'docs\*.md') -Destination (Join-Path $portableStage 'docs')
        Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'docs\images') -File | Where-Object { $_.Name -ne 'settings-example.png' } | Copy-Item -Destination (Join-Path $portableStage 'docs\images')
        Copy-Item -LiteralPath $guideHtml -Destination (Join-Path $portableStage 'docs\USER_GUIDE.html')
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory($portableStage, $portableZip)
    }
    $oldUpdate = Join-Path $PSScriptRoot "dist\ClipToolset-update.exe"
    foreach ($process in (Get-Process -Name ClipToolset,ClipToolset-update -ErrorAction SilentlyContinue)) {
        if ($process.Path -in @($target, $oldUpdate)) {
            & $outputName --quit | Out-Null
            if (!$process.HasExited -and !$process.WaitForExit(2000)) {
                $process.Kill()
                if (!$process.WaitForExit(5000)) { throw "ClipToolset не завершился." }
            }
        }
    }
    Copy-Item -LiteralPath $outputName -Destination $target -Force
    if ($Installer) { Copy-Item -LiteralPath $setup -Destination (Join-Path $PSScriptRoot "dist\ClipToolset-Setup.exe") -Force }
    if ($Portable) { Copy-Item -LiteralPath $portableZip -Destination (Join-Path $PSScriptRoot "dist\ClipToolset-Portable.zip") -Force }
    if (Test-Path -LiteralPath $oldUpdate) { Remove-Item -LiteralPath $oldUpdate }
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
