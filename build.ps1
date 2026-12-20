param([string]$Game = 'E:\Koikatu-Game', [switch]$Test)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'CharaStudio_Data\Managed'
$refs = @('mscorlib','System','System.Core','System.Xml','System.Xml.Linq','UnityEngine','UnityEngine.UI','Assembly-CSharp','Assembly-CSharp-firstpass') | ForEach-Object { "/reference:$managed\$_.dll" }
$refs += "/reference:$Game\BepInEx\core\BepInEx.dll", "/reference:$Game\BepInEx\plugins\KK_BepisPlugins\Sideloader.dll", "/reference:$Game\BepInEx\plugins\KKAPI.dll", "/reference:$Game\BepInEx\plugins\KK_BepisPlugins\ICSharpCode.SharpZipLib.dll"
$refs += "/resource:$PSScriptRoot\SearchAliases.txt,StudioTagBrowser.SearchAliases.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\code-pattern.txt,StudioTagBrowser.code-pattern.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\categories.txt,StudioTagBrowser.categories.txt"
$refs += "/resource:$PSScriptRoot\StudioTagAI\ui.tsv,StudioTagBrowser.ui.tsv"
$sources = @('UiText.cs','SideCompatibility.cs','Workspace.cs','Inventory.cs','Annotations.cs','ChineseAliases.cs','StudioTagBrowser.cs','BrowserCatalog.cs','BrowserSearch.cs','ItemPreviews.cs','PreviewSurvey.cs','PreviewFocus.cs','PreviewAssembly.cs','PreviewSource.cs','BrowserPerformance.cs','TagFile.cs','BrowserLayout.cs','BrowserTheme.cs','BrowserWindow.cs','BrowserSidebar.cs','BrowserGrid.cs','BrowserDialogs.cs','BrowserNavigation.cs','PreviewViewer.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$compiler = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
& $compiler /nologo /codepage:65001 /noconfig /nostdlib /target:library /optimize+ "/out:$PSScriptRoot\StudioTagBrowser.dll" @refs @sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if ($Test) {
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ("StudioTagBrowser-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $scratch | Out-Null
    $runner = Join-Path $scratch 'Regression.exe'
    & $compiler /nologo /codepage:65001 /noconfig /nostdlib /target:exe /optimize+ "/out:$runner" @refs @sources "$PSScriptRoot\tests\Regression.cs"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & $runner $Game $PSScriptRoot $scratch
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
