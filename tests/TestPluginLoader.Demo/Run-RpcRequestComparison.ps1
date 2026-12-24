param(
    [Parameter(Mandatory)][string] $Baseline,
    [Parameter(Mandatory)][string] $Candidate,
    [Parameter(Mandatory)][string] $Output,
    [switch] $CandidateFirst
)

$ErrorActionPreference = 'Stop'
$baselineRoot = (Resolve-Path -LiteralPath $Baseline).Path
$candidateRoot = (Resolve-Path -LiteralPath $Candidate).Path
if (Test-Path -LiteralPath $Output) {
    throw "The comparison output already exists: $Output"
}
$outputRoot = (New-Item -ItemType Directory -Path $Output).FullName
$roots = @{ baseline = $baselineRoot; candidate = $candidateRoot }
$rows = for ($pair = 1; $pair -le 5; $pair++) {
    $order = if (($pair % 2 -eq 1) -xor $CandidateFirst) {
        'baseline', 'candidate'
    } else {
        'candidate', 'baseline'
    }
    for ($index = 0; $index -lt $order.Count; $index++) {
        $role = $order[$index]
        $root = $roots[$role]
        $exe = Join-Path $root 'host/TestPluginLoader.Demo.exe'
        $loader = Join-Path $root 'loader/TestPluginLoader.dll'
        $stdout = Join-Path $outputRoot "pair-$pair-$role.csv"
        $stderr = Join-Path $outputRoot "pair-$pair-$role.stderr.txt"
        $arguments = '"{0}" --benchmark' -f $loader
        Write-Host "Pair $pair of 5, $role"
        $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
        try {
            if (!$process.WaitForExit(300000)) {
                $process.Kill()
                throw "Timed out waiting for $exe"
            }
            if ($process.ExitCode -ne 0) {
                throw "Benchmark exited with code $($process.ExitCode). See $stdout and $stderr"
            }
        } finally {
            $process.Dispose()
        }
        $run = @(Get-Content -LiteralPath $stdout | Where-Object { !($_.StartsWith('#')) } | ConvertFrom-Csv)
        if ($run.Count -ne 4 -or $run[-1].scenario -ne 'saturated') {
            throw "Expected four complete scenarios in $stdout"
        }
        foreach ($row in $run) {
            if ([int]$row.attempts -lt 1000 -or [double]$row.seconds -lt 5) {
                throw "Incomplete measurement for $($row.scenario) in $stdout"
            }
            $row | Select-Object @{n='pair';e={$pair}}, @{n='order';e={$index + 1}}, `
                @{n='role';e={$role}}, *
        }
    }
}
$rows | Export-Csv -LiteralPath (Join-Path $outputRoot 'combined.csv') -NoTypeInformation
