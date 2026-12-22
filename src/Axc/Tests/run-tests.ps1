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

# 10. LLVM backend: IR object/text generation, native build, native run, diagnostics.
$llvmFeatures = Join-Path $here "Valid\llvm_features.axm"
$exit42 = Join-Path $here "Valid\exit42.axm"
$tmpDir = Join-Path $here "tmp_llvm"
if (Test-Path $tmpDir) { Remove-Item $tmpDir -Recurse -Force }
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

try {
    $r = Invoke-Axc @("--ir", $llvmFeatures)
    Check "ir exit 0" ($r.ExitCode -eq 0)
    Check "ir target triple" ($r.StdOut -like '*target triple = "x86_64-pc-windows-msvc"*')
    Check "ir defines main" ($r.StdOut -like '*define dso_local i32 @main()*')
    Check "ir helper print_i64" ($r.StdOut -like '*@axm_rt_print_i64*')
    Check "ir helper read_int" ($r.StdOut -like '*@axm_rt_read_int*')

    $irOut = Join-Path $tmpDir "features.ll"
    $r = Invoke-Axc @("--ir", $llvmFeatures, "--out", $irOut)
    Check "ir --out exit 0" ($r.ExitCode -eq 0)
    Check "ir --out file exists" (Test-Path $irOut)
    if (Test-Path $irOut) {
        $irText = [System.IO.File]::ReadAllText($irOut)
        Check "ir --out content" ($irText -like '*define internal*' -and $irText -like '*@axm_fn_sum_to*')
    }

    $buildExe = Join-Path $tmpDir "features.exe"
    $buildIr = Join-Path $tmpDir "features_build.ll"
    $r = Invoke-Axc @("build", $llvmFeatures, "--out", $buildExe, "--ir-out", $buildIr, "--diags=json")
    Check "llvm build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "llvm build json ok" ($j.ok -eq $true -and $j.mode -eq "build")
    Check "llvm build exe exists" (Test-Path $buildExe)
    Check "llvm build ll exists" (Test-Path $buildIr)
    if (Test-Path $buildExe) {
        Check "llvm build produced PE" ([System.IO.File]::ReadAllBytes($buildExe).Length -gt 10000)
    }

    $r = Invoke-Axc @("build", $fact, "--out", (Join-Path $tmpDir "fact.exe"), "--ir-out", (Join-Path $tmpDir "fact.ll"), "--diags=json")
    Check "fact llvm build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "fact llvm build ok" ($j.ok -eq $true -and $j.mode -eq "build")

    $r = Invoke-Axc @("run", $llvmFeatures, "--out", (Join-Path $tmpDir "features_run.exe"), "--ir-out", (Join-Path $tmpDir "features_run.ll"))
    Check "llvm run exit 0" ($r.ExitCode -eq 0)
    $out = $r.StdOut
    Check "run output sum_to=45" ($out -match '(?m)^45\r?$')
    Check "run output fib=55" ($out -match '(?m)^55\r?$')
    Check "run output euclid div -7 2=-4" ($out -match '(?m)^-4\r?$')
    Check "run output euclid div 7 -2=-3" ($out -match '(?m)^-3\r?$')
    Check "run output cond text" ($out -match '(?m)^zero\r?$' -and $out -match '(?m)^pos\r?$')
    Check "run output when_ok" ($out -match '(?m)^when_ok\r?$')
    Check "run output reverse for range" ($out -match '(?ms)3\r?\n2\r?\n1\r?\n')
    Check "run output bools" ($out -match '(?m)^true\r?$' -and $out -match '(?m)^false\r?$')

    $r = Invoke-Axc @("run", $exit42, "--out", (Join-Path $tmpDir "exit42.exe"))
    Check "run propagates AXIOM main exit code" ($r.ExitCode -eq 42)

    $r = Invoke-Axc @("build", $features, "--out", (Join-Path $tmpDir "unsupported.exe"), "--ir-out", (Join-Path $tmpDir "unsupported.ll"), "--diags=json")
    Check "unsupported backend exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "unsupported backend reports G0001" ((Get-Codes $j) -contains "G0001")

    $r = Invoke-Axc @("build", $missingElse, "--out", (Join-Path $tmpDir "bad.exe"), "--ir-out", (Join-Path $tmpDir "bad.ll"), "--diags=json")
    Check "build parse error exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "build parse error reports P0104" ((Get-Codes $j) -contains "P0104")

    $r = Invoke-Axc @("--ir", $missingElse)
    Check "ir parse error exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "ir parse error ok false" ($j.ok -eq $false -and (Get-Codes $j) -contains "P0104")

    $r = Invoke-Axc @("explain", "G0001")
    Check "explain G0001" ($r.ExitCode -eq 0 -and $r.StdOut -like "*LLVM backend*")
    $r = Invoke-Axc @("explain", "G0005")
    Check "explain G0005" ($r.ExitCode -eq 0 -and $r.StdOut -like "*LLVM*")
} finally {
    if (Test-Path $tmpDir) { Remove-Item $tmpDir -Recurse -Force }
}

# 10b. safe mode placeholder.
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
Check "version text" ($r.StdOut -like "*axc 0.2.0*")

Write-Host ("checks: " + $script:checks + ", failures: " + $script:failures)
if ($script:failures -gt 0) {
    exit 1
}
exit 0
