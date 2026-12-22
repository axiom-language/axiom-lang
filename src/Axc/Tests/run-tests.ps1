param(
    [string]$Axc = ""
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

if ([string]::IsNullOrWhiteSpace($Axc)) {
    $candidate = Join-Path $here "..\bin\Debug\net10.0\axc.exe"
    if (Test-Path $candidate) {
        $Axc = (Resolve-Path $candidate).Path
    } else {
        $candidate = Join-Path $here "..\bin\Release\net10.0\axc.exe"
        if (Test-Path $candidate) {
            $Axc = (Resolve-Path $candidate).Path
        }
    }
}

if (-not (Test-Path $Axc)) {
    Write-Error "axc.exe not found. Build src\Axc first or pass -Axc <path>."
    exit 2
}

$script:checks = 0
$script:failures = 0

function Check([string]$Name, [bool]$Condition) {
    $script:checks++
    if (-not $Condition) {
        $script:failures++
        Write-Host ("FAIL: " + $Name)
    }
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
    $psi.WorkingDirectory = $here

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

function Convert-Json([string]$Text) {
    return ($Text.Trim() | ConvertFrom-Json)
}

function Get-Codes($Json) {
    return @($Json.diags | ForEach-Object { $_.code })
}

$fact = Join-Path $here "Valid\fact.axm"
$features = Join-Path $here "Valid\features.axm"
$missingElse = Join-Path $here "Invalid\missing_else.axm"
$lexErrors = Join-Path $here "Invalid\lex_errors.axm"
$unclosed = Join-Path $here "Invalid\unclosed.axm"
$unicode = Join-Path $here "Invalid\unicode.axm"

# 1. Valid programs: JSON diagnostics.
$r = Invoke-Axc @("--diags=json", $fact)
Check "valid fact exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "valid fact ok true" ($j.ok -eq $true)
Check "valid fact no diags" (@($j.diags).Count -eq 0)

$r = Invoke-Axc @("--diags=json", $features)
Check "valid features exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "valid features ok true" ($j.ok -eq $true)
Check "valid features no diags" (@($j.diags).Count -eq 0)

# 2. Invalid syntax: malformed if form.
$r = Invoke-Axc @("--diags=json", $missingElse)
Check "missing_else exit code 1" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
Check "missing_else ok false" ($j.ok -eq $false)
Check "missing_else has P0104" ((Get-Codes $j) -contains "P0104")
Check "missing_else file field" (@($j.diags)[0].file -like "*missing_else.axm")
Check "missing_else msg mentions if" (@($j.diags)[0].msg -like "*if requires*")

# 3. Invalid lexer diagnostics: L0009 range, L0006 base digit, L0007 suffix.
$r = Invoke-Axc @("--diags=json", $lexErrors)
Check "lex_errors exit code 1" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
$codes = Get-Codes $j
Check "lex_errors ok false" ($j.ok -eq $false)
Check "lex_errors has L0009" ($codes -contains "L0009")
Check "lex_errors has L0006" ($codes -contains "L0006")
Check "lex_errors has L0007" ($codes -contains "L0007")

# 4. Unclosed delimiter and non-ASCII outside literals.
$r = Invoke-Axc @("--diags=json", $unclosed)
Check "unclosed exit code 1" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
Check "unclosed has P0101" ((Get-Codes $j) -contains "P0101")

$r = Invoke-Axc @("--diags=json", $unicode)
Check "unicode exit code 1" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
Check "unicode has L0001" ((Get-Codes $j) -contains "L0001")

# 5. Missing file produces IO diagnostic A0001.
$missing = Join-Path $here "Missing\does_not_exist.axm"
$r = Invoke-Axc @("--diags=json", $missing)
Check "missing file exit code 1" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
Check "missing file has A0001" ((Get-Codes $j) -contains "A0001")

# 6. Debug output commands.
$r = Invoke-Axc @("--ast", $fact)
Check "ast exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "ast ok true" ($j.ok -eq $true)
Check "ast node type" ($j.ast.nodeType -eq "ProgramNode")
Check "ast forms count" ($j.summary.forms -eq 3)

$r = Invoke-Axc @("--tokens", $fact)
Check "tokens exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "tokens ok true" ($j.ok -eq $true)
Check "tokens non-empty" (@($j.tokens).Count -gt 0)

$r = Invoke-Axc @("--debug", $fact)
Check "debug exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "debug has tokens and ast" (@($j.tokens).Count -gt 0 -and $j.ast.nodeType -eq "ProgramNode")

# 7. Canonical formatting round-trip (parse -> fmt -> parse -> fmt idempotent).
$r = Invoke-Axc @("--fmt", $fact)
Check "fmt exit code 0" ($r.ExitCode -eq 0)
$formatted = $r.StdOut.Trim()
Check "fmt contains defn fact" ($formatted -like "*(defn fact*")

$tmp1 = Join-Path $here "tmp_formatted.axm"
$tmp2 = Join-Path $here "tmp_formatted_2.axm"
try {
    [System.IO.File]::WriteAllText($tmp1, $formatted + [Environment]::NewLine)
    $r = Invoke-Axc @("--diags=json", $tmp1)
    Check "formatted file reparses" ($r.ExitCode -eq 0)

    $r = Invoke-Axc @("--fmt", $tmp1)
    Check "second fmt exit code 0" ($r.ExitCode -eq 0)
    $formatted2 = $r.StdOut.Trim()
    Check "fmt is idempotent" ($formatted -eq $formatted2)
} finally {
    if (Test-Path $tmp1) { Remove-Item $tmp1 -Force }
    if (Test-Path $tmp2) { Remove-Item $tmp2 -Force }
}

# 8. Grammar export JSON.
$r = Invoke-Axc @("--grammar")
Check "grammar exit code 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "grammar language" ($j.language -eq "AXIOM")
Check "grammar has module keyword" (@($j.reserved_words) -contains "module")
Check "grammar has P0104 code" (@($j.diagnostic_codes | Where-Object { $_.code -eq "P0104" }).Count -eq 1)

# 9. explain catalog.
$r = Invoke-Axc @("explain", "P0104")
Check "explain P0104 exit 0" ($r.ExitCode -eq 0)
Check "explain P0104 text" ($r.StdOut -like "*P0104*" -and $r.StdOut -like "*Repair plan*")

$r = Invoke-Axc @("explain", "E1002")
Check "explain E1002 exit 0" ($r.ExitCode -eq 0)
Check "explain E1002 type mismatch" ($r.StdOut -like "*type mismatch*")

$r = Invoke-Axc @("explain", "NO_SUCH_CODE")
Check "explain unknown exit 1" ($r.ExitCode -eq 1)

# 10. build / run / safe modes.
$r = Invoke-Axc @("build", $fact, "--diags=json")
Check "build exit 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "build ok true" ($j.ok -eq $true -and $j.mode -eq "build")

$r = Invoke-Axc @("run", $fact, "--diags=json")
Check "run exit 2 (M3 pending)" ($r.ExitCode -eq 2)
$j = Convert-Json $r.StdOut
Check "run reports R0001" ((Get-Codes $j) -contains "R0001")

$r = Invoke-Axc @("--safe", $fact)
Check "safe exit 1 (M6 pending)" ($r.ExitCode -eq 1)
$j = Convert-Json $r.StdOut
Check "safe json fields" ($j.safe -eq $false -and $j.implemented -eq $false)
Check "safe reports S0001" ((Get-Codes $j) -contains "S0001")

# 11. Framework slash aliases and version.
$r = Invoke-Axc @("/diags", "--file", $fact, "--json")
Check "slash diags exit 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
Check "slash diags ok true" ($j.ok -eq $true)

$r = Invoke-Axc @("--version")
Check "version exit 0" ($r.ExitCode -eq 0)
Check "version text" ($r.StdOut -like "*axc 0.1.0*")

Write-Host ("checks: " + $script:checks + ", failures: " + $script:failures)
if ($script:failures -gt 0) {
    exit 1
}
exit 0
