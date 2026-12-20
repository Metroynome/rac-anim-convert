param([string]$games = "$PSScriptRoot/../../Horizon/wrench/games")

$ErrorActionPreference = 'Stop'
$games = (Resolve-Path -LiteralPath $games).Path
Push-Location $PSScriptRoot
try {
	dotnet build -c Release
	if ($LASTEXITCODE) { throw 'Build failed' }

	$app = 'bin/Release/net10.0/rac-anim-convert.dll'
	$rac1 = "$games/rac_scus_971_99"
	$rac2 = "$games/gc_scus_972_68_v200"
	$rac3 = "$games/uya_scus_973_53"
	$rac4 = "$games/dl_scus_974_65/moby_classes/unsorted"
	$hero = 'moby_classes/hero/0_ratchet/core.bin'
	$cores = [ordered]@{
		rac1 = "$rac1/$hero"
		rac2 = "$rac2/$hero"
		rac3 = "$rac3/$hero"
		rac3mp = "$rac3/moby_classes/unsorted/5916/core.bin"
		rac4 = "$rac4/9207/core.bin"
		rac4mp = "$rac4/9500/core.bin"
	}
	$folders = @{
		rac1 = $rac1
		rac2 = "$rac2/levels"
		rac3 = "$rac3/levels/singleplayer"
	}
	$failed = 0
	foreach ($source in $cores.Keys) {
		$inputPath = if ($folders.ContainsKey($source)) { $folders[$source] } else { '@all' }
		foreach ($target in $cores.Keys) {
			if ($source -eq $target) { continue }
			dotnet $app hero-check $source $cores[$source] $inputPath $target $cores[$target]
			if ($LASTEXITCODE) { $failed++ }
		}
	}
	if ($failed) { throw "$failed routes failed" }
} finally {
	Pop-Location
}
