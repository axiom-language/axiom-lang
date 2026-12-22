param(
    [string]$Axc = "",
    [string]$IncludeDir = "",
    [string]$LibDir = ""
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..")).Path

if ([string]::IsNullOrWhiteSpace($Axc)) {
    $Axc = Join-Path $repoRoot "dist\bin\axc.exe"
}
if (-not (Test-Path $Axc)) {
    Write-Error ("axc.exe not found at '" + $Axc + "'. Build src\Axc\Axc.vbproj first or pass -Axc <path>.")
    exit 2
}
$Axc = (Resolve-Path $Axc).Path
$bclSrc = Join-Path $repoRoot "bcl\src"
if (-not (Test-Path $bclSrc)) {
    Write-Error ("BCL source directory not found: " + $bclSrc)
    exit 2
}
if ([string]::IsNullOrWhiteSpace($IncludeDir)) {
    $IncludeDir = Join-Path $repoRoot "dist\include"
}
if ([string]::IsNullOrWhiteSpace($LibDir)) {
    $LibDir = Join-Path $repoRoot "dist\lib"
}
$IncludeDir = [System.IO.Path]::GetFullPath($IncludeDir)
$LibDir = [System.IO.Path]::GetFullPath($LibDir)
New-Item -ItemType Directory -Path $IncludeDir -Force | Out-Null
New-Item -ItemType Directory -Path $LibDir -Force | Out-Null
$tempDir = Join-Path $repoRoot ".tmp"
if (-not (Test-Path $tempDir)) {
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
}

function Quote-Arg([string]$Value) {
    if ($Value -match '[\s"]') {
        return '"' + ($Value -replace '"', '\"') + '"'
    }
    return $Value
}

function Invoke-Axc([string[]]$CliArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Axc
    $psi.Arguments = (($CliArgs | ForEach-Object { Quote-Arg $_ }) -join " ")
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $repoRoot
    $psi.EnvironmentVariables["TEMP"] = $tempDir
    $psi.EnvironmentVariables["TMP"] = $tempDir

    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()

    return [pscustomobject]@{
        ExitCode = $proc.ExitCode
        StdOut = $stdout
        StdErr = $stderr
    }
}

function Get-ReferencedProjectPaths($ProjectFile) {
    $result = @()
    try {
        $meta = [System.IO.File]::ReadAllText($ProjectFile.FullName) | ConvertFrom-Json
        if ($null -ne $meta.references) {
            foreach ($ref in @($meta.references)) {
                $refText = [string]$ref
                if (-not [string]::IsNullOrWhiteSpace($refText)) {
                    $result += [System.IO.Path]::GetFullPath((Join-Path $ProjectFile.DirectoryName $refText))
                }
            }
        }
    } catch {
    }
    return $result
}

# Discover BCL projects under bcl/src and order them by axproj references.
$projects = @(Get-ChildItem -Path $bclSrc -Directory | Sort-Object Name | ForEach-Object {
    Get-ChildItem -Path $_.FullName -Filter "*.axproj" -File
})
if ($projects.Count -eq 0) {
    Write-Error ("No *.axproj projects found under " + $bclSrc)
    exit 2
}

$ordered = New-Object System.Collections.ArrayList
$remaining = New-Object System.Collections.ArrayList
foreach ($p in $projects) { [void]$remaining.Add($p) }
while ($remaining.Count -gt 0) {
    $picked = $null
    foreach ($p in $remaining) {
        $pending = $false
        foreach ($refFull in (Get-ReferencedProjectPaths $p)) {
            foreach ($r in $remaining) {
                if ([System.IO.Path]::GetFullPath($r.FullName) -ieq $refFull) {
                    $pending = $true
                    break
                }
            }
            if ($pending) { break }
        }
        if (-not $pending) {
            $picked = $p
            break
        }
    }
    if ($null -eq $picked) {
        $names = @($remaining | ForEach-Object { $_.FullName }) -join ", "
        Write-Error ("Cyclic project references detected among BCL projects: " + $names)
        exit 2
    }
    [void]$ordered.Add($picked)
    for ($i = $remaining.Count - 1; $i -ge 0; $i--) {
        if ($remaining[$i].FullName -eq $picked.FullName) {
            $remaining.RemoveAt($i)
        }
    }
}

# Clean every BCL output directory so libraries and headers are rebuilt from scratch.
foreach ($p in $ordered) {
    $binDir = Join-Path $p.DirectoryName "bin"
    if (Test-Path $binDir) {
        Remove-Item -Path $binDir -Recurse -Force
    }
}

$pairs = @()
foreach ($p in $ordered) {
    Write-Host ("Building " + $p.FullName)
    $r = Invoke-Axc @("build", $p.FullName, "--diags=json")
    if ($r.ExitCode -ne 0) {
        Write-Host $r.StdOut
        Write-Host $r.StdErr
        Write-Error ("Failed to build " + $p.FullName)
        exit 1
    }
    $j = $null
    try {
        $j = $r.StdOut.Trim() | ConvertFrom-Json
    } catch {
        Write-Host $r.StdOut
        Write-Error ("Unable to parse axc JSON output for " + $p.FullName)
        exit 1
    }
    if ($j.ok -ne $true) {
        Write-Host $r.StdOut
        Write-Host $r.StdErr
        Write-Error ("Build did not succeed for " + $p.FullName)
        exit 1
    }
    if ($j.mode -ne "staticlibrary") {
        Write-Error ("BCL project is not a staticLibrary project: " + $p.FullName + " (mode=" + [string]$j.mode + ")")
        exit 1
    }
    $headerPath = [string]$j.outputs.header
    $libPath = [string]$j.outputs.staticLibrary
    if ([string]::IsNullOrWhiteSpace($headerPath) -or -not (Test-Path $headerPath)) {
        Write-Error ("C/C++ header was not generated for " + $p.FullName)
        exit 1
    }
    if ([string]::IsNullOrWhiteSpace($libPath) -or -not (Test-Path $libPath)) {
        Write-Error ("Static library was not generated for " + $p.FullName)
        exit 1
    }
    $pairs += [pscustomobject]@{
        Project = $p.FullName
        Header = (Resolve-Path $headerPath).Path
        Library = (Resolve-Path $libPath).Path
    }
}

# Publish: remove stale published headers/libraries, then copy the fresh outputs.
Get-ChildItem -Path $IncludeDir -Filter "*.h" -File -ErrorAction SilentlyContinue | Remove-Item -Force
Get-ChildItem -Path $LibDir -Filter "*.lib" -File -ErrorAction SilentlyContinue | Remove-Item -Force
foreach ($pair in $pairs) {
    $headerName = Split-Path -Leaf $pair.Header
    $libName = Split-Path -Leaf $pair.Library
    Copy-Item -Path $pair.Header -Destination (Join-Path $IncludeDir $headerName) -Force
    Copy-Item -Path $pair.Library -Destination (Join-Path $LibDir $libName) -Force
    Write-Host ("  published " + $headerName + " -> " + $IncludeDir)
    Write-Host ("  published " + $libName + " -> " + $LibDir)
}

Write-Host ""
Write-Host ("Published " + $pairs.Count + " BCL static libraries")
Write-Host ("  include: " + $IncludeDir)
Write-Host ("  lib:     " + $LibDir)
exit 0
