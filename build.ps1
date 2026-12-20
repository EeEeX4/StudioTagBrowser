param(
    [string]$Game,
    [switch]$Test,
    [ValidateSet('KK','KKS')][string]$Target = 'KK'
)
$ErrorActionPreference = 'Stop'
$Target = $Target.ToUpperInvariant()
if (!$Game) {
    $Game = if ($Target -eq 'KKS') { 'E:\KKS' } else { 'E:\Koikatu-Game' }
}
$managed = Join-Path $Game 'CharaStudio_Data\Managed'
$plugins = Join-Path $Game 'BepInEx\plugins'
$bepis = Join-Path $plugins ($Target + '_BepisPlugins')
$api = Join-Path $plugins ($Target + 'API.dll')
$names = if ($Target -eq 'KKS') { 'KKS_Sideloader.dll','KKS_Sideloader_zh-CN.dll','Sideloader.dll' } else { 'Sideloader.dll','KK_Sideloader.dll' }
$side = $names | ForEach-Object { Join-Path $bepis $_ } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (!$side -or !(Test-Path -LiteralPath $api)) { throw "Missing $Target API or Sideloader in $plugins" }
$outDir = Join-Path $PSScriptRoot "bin\$Target"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$refs = @('mscorlib','System','System.Core','System.Xml','System.Xml.Linq','Assembly-CSharp','Assembly-CSharp-firstpass') | ForEach-Object { "/reference:$managed\$_.dll" }
if ($Target -eq 'KKS') {
    $refs += '/define:KKS', "/reference:$managed\netstandard.dll"
    $refs += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object { "/reference:$($_.FullName)" }
} else {
    $refs += "/reference:$managed\UnityEngine.dll", "/reference:$managed\UnityEngine.UI.dll"
}
$refs += "/reference:$Game\BepInEx\core\BepInEx.dll", "/reference:$side", "/reference:$api", "/reference:$bepis\ICSharpCode.SharpZipLib.dll"
Write-Host "Building $Target with $side -> $outDir"
$refs += "/resource:$PSScriptRoot\SearchAliases.txt,StudioTagBrowser.SearchAliases.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\code-pattern.txt,StudioTagBrowser.code-pattern.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\categories.txt,StudioTagBrowser.categories.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\ui.tsv,StudioTagBrowser.ui.tsv"
$sources = @('GameCompatibility.cs','UiText.cs','SideCompatibility.cs','Workspace.cs','Inventory.cs','Annotations.cs','ChineseAliases.cs','StudioTagBrowser.cs','BrowserCatalog.cs','BrowserSearch.cs','ItemPreviews.cs','PreviewSurvey.cs','PreviewFocus.cs','PreviewAssembly.cs','PreviewSource.cs','BrowserPerformance.cs','TagFile.cs','BrowserLayout.cs','BrowserTheme.cs','BrowserWindow.cs','BrowserSidebar.cs','BrowserGrid.cs','BrowserDialogs.cs','BrowserNavigation.cs','PreviewViewer.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$compiler = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
& $compiler /nologo /codepage:65001 /noconfig /nostdlib /target:library /optimize+ "/out:$outDir\StudioTagBrowser.dll" @refs @sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if ($Test) {
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ("StudioTagBrowser-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $scratch | Out-Null
    $runner = Join-Path $scratch 'Regression.exe'
    & $compiler /nologo /codepage:65001 /noconfig /nostdlib /target:exe /optimize+ "/out:$runner" @refs @sources "$PSScriptRoot\tests\Regression.cs"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & $runner $Game $PSScriptRoot $scratch $bepis $side
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Regression fixtures retained in $scratch"
        exit $LASTEXITCODE
    }
    foreach ($name in @('Regression.exe','roundtrip.xml','roundtrip.xml.previous','fixture.xml','fixture.xml.previous')) {
        $artifact = Join-Path $scratch $name
        if (Test-Path -LiteralPath $artifact) { Remove-Item -LiteralPath $artifact }
    }
    [IO.Directory]::Delete($scratch, $false)
}
exit $LASTEXITCODE
