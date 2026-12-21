# Writes docs/help.md and docs/help.ar.md from the app's Help strings, so the help on GitHub
# always says the same as the help in the app. Run it after changing Help_* in the .resx files.
$root = Split-Path $PSScriptRoot -Parent
$strings = Join-Path $root "src\SpaceShift.App\Strings"

foreach ($lang in @(@{ Resx = "Strings.resx"; Out = "help.md"; Other = "help.ar.md"; Dir = "" },
                    @{ Resx = "Strings.ar.resx"; Out = "help.ar.md"; Other = "help.md"; Dir = 'dir="rtl"' })) {
    [xml]$xml = [IO.File]::ReadAllText((Join-Path $strings $lang.Resx), [Text.Encoding]::UTF8)
    $t = @{}
    foreach ($d in $xml.root.data) { $t[$d.name] = $d.value }
    $lines = New-Object System.Collections.Generic.List[string]
    if ($lang.Dir) { $lines.Add("<div $($lang.Dir)>"); $lines.Add("") }
    $lines.Add("# SpaceShift: $($t['Nav_Help'])")
    $lines.Add("")
    # Lang_SwitchTo is the name of the other language, written in that language.
    $lines.Add($t['Help_Subtitle'] + " [" + $t['Lang_SwitchTo'] + "](" + $lang.Other + ")")
    for ($i = 1; $i -le [int]$t['Help_Count']; $i++) {
        $lines.Add("")
        $lines.Add("## " + $t["Help_${i}_Title"])
        $lines.Add("")
        $lines.Add($t["Help_${i}_Body"])
    }
    if ($lang.Dir) { $lines.Add(""); $lines.Add("</div>") }
    $docs = Join-Path $root "docs"
    New-Item -ItemType Directory -Force $docs | Out-Null
    [IO.File]::WriteAllLines((Join-Path $docs $lang.Out), $lines, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Wrote docs\$($lang.Out)"
}
