param(
    [string]$Axc = ""
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

if ([string]::IsNullOrWhiteSpace($Axc)) {
    $candidate = Join-Path $here "..\src\Axc\bin\Debug\net10.0\axc.exe"
    if (Test-Path $candidate) {
        $Axc = (Resolve-Path $candidate).Path
    } else {
        $candidate = Join-Path $here "..\src\Axc\bin\Release\net10.0\axc.exe"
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

function Invoke-Cmd([string]$FileName, [string[]]$Arguments, [string]$WorkDir, [string]$TempDir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join " ")
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $WorkDir
    $psi.EnvironmentVariables["TEMP"] = $TempDir
    $psi.EnvironmentVariables["TMP"] = $TempDir
    $psi.EnvironmentVariables["MSBUILDNOINPROCNODE"] = "1"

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

# 10a. SIMD backend: vector types, LLVM vector IR, intrinsics, masks and runtime output.
$simdFeatures = Join-Path $here "Valid\simd_features.axm"
$tmpSimdDir = Join-Path $here "tmp_simd"
if (Test-Path $tmpSimdDir) { Remove-Item $tmpSimdDir -Recurse -Force }
New-Item -ItemType Directory -Path $tmpSimdDir -Force | Out-Null
try {
    $r = Invoke-Axc @("--ir", $simdFeatures)
    Check "simd ir exit 0" ($r.ExitCode -eq 0)
    Check "simd ir vector arithmetic" ($r.StdOut -like '*fmul <4 x double>*' -and $r.StdOut -like '*fadd <4 x double>*')
    Check "simd ir fma intrinsic" ($r.StdOut -like '*@llvm.fma.v4f64*' -and $r.StdOut -like '*@llvm.fma.v4f32*')
    Check "simd ir sqrt intrinsic" ($r.StdOut -like '*@llvm.sqrt.v4f64*' -and $r.StdOut -like '*@llvm.sqrt.f64*')
    Check "simd ir comparison masks" ($r.StdOut -like '*fcmp olt <4 x double>*' -and $r.StdOut -like '*icmp sge <4 x i32>*')
    Check "simd ir mask select" ($r.StdOut -like '*select <4 x i1>*')
    Check "simd ir wide vectors" ($r.StdOut -like '*<8 x double>*' -and $r.StdOut -like '*<16 x i32>*')

    $simdRunExe = Join-Path $tmpSimdDir "simd_features.exe"
    $simdRunIr = Join-Path $tmpSimdDir "simd_features.ll"
    $r = Invoke-Axc @("run", $simdFeatures, "--out", $simdRunExe, "--ir-out", $simdRunIr)
    Check "simd run exit 0" ($r.ExitCode -eq 0)
    $expectedSimd = @(
        "70", "36", "-16", "-10", "12", "10", "-10", "10", "7", "24",
        "10", "70", "74", "5", "10", "10",
        "true", "true", "true", "3",
        "true", "false", "23", "true", "true", "true", "false", "true", "2",
        "100", "50", "4", "false", "9",
        "10", "10", "false", "34",
        "4", "36", "8", "16", "30", "8",
        "9", "10", "7"
    )
    $actualSimd = (($r.StdOut -replace "`r", "") -split "`n" | Where-Object { $_ -ne "" }) -join ","
    Check "simd run output sequence" ($actualSimd -eq ($expectedSimd -join ","))

    $simdBad = Join-Path $tmpSimdDir "bad_mix.axm"
    [System.IO.File]::WriteAllText($simdBad, "(use io [println])`n(println (+ (v4 1.0 2.0 3.0 4.0) 1.0))`n")
    $r = Invoke-Axc @("build", $simdBad, "--out", (Join-Path $tmpSimdDir "bad_mix.exe"), "--ir-out", (Join-Path $tmpSimdDir "bad_mix.ll"), "--diags=json")
    Check "simd mixed vector/scalar exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "simd mixed vector/scalar reports G0003" ((Get-Codes $j) -contains "G0003")

    $simdBadIdx = Join-Path $tmpSimdDir "bad_idx.axm"
    [System.IO.File]::WriteAllText($simdBadIdx, "(use io [println])`n(let ((v (v4 1.0 2.0 3.0 4.0)) (i 1)) (println (at v i)))`n")
    $r = Invoke-Axc @("build", $simdBadIdx, "--out", (Join-Path $tmpSimdDir "bad_idx.exe"), "--ir-out", (Join-Path $tmpSimdDir "bad_idx.ll"), "--diags=json")
    Check "simd dynamic lane index exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "simd dynamic lane index reports G0003" ((Get-Codes $j) -contains "G0003")
} finally {
    if (Test-Path $tmpSimdDir) { Remove-Item $tmpSimdDir -Recurse -Force }
}

# 10c. Standard library conformance fixture (prelude, coll, math, str, io, test, rand, algo).
$stdlibFeatures = Join-Path $here "Valid\stdlib_features.axm"
$tmpStdDir = Join-Path $here "tmp_stdlib"
if (Test-Path $tmpStdDir) { Remove-Item $tmpStdDir -Recurse -Force }
New-Item -ItemType Directory -Path $tmpStdDir -Force | Out-Null
try {
    $r = Invoke-Axc @("--ir", $stdlibFeatures)
    Check "stdlib ir exit 0" ($r.ExitCode -eq 0)
    Check "stdlib ir declares runtime helpers" ($r.StdOut -like '*@axm_vec_new*' -and $r.StdOut -like '*@axm_map_new*' -and $r.StdOut -like '*@axm_dijkstra*')

    $stdlibExe = Join-Path $tmpStdDir "stdlib_features.exe"
    $stdlibIr = Join-Path $tmpStdDir "stdlib_features.ll"
    $r = Invoke-Axc @("run", $stdlibFeatures, "--out", $stdlibExe, "--ir-out", $stdlibIr)
    Check "stdlib run exit 0" ($r.ExitCode -eq 0)
    $expectedStdlib = @(
        "6", "24", "31", "3", "9", "true", "false", "{2 2 3 1 7 1}", "[2 3 5 7 11 13]", "15",
        "12", "14", "144", "2.0", "3.0", "2.0", "4.0", "-2.0", "true", "Lt", "Lt", "256", "8.0", "7", "3",
        "2 + 3 = 5", "a,b,c", "x", "-42", "None", "15", "97", "a", "[h i]", "true", "true",
        "(Some 2)", "(Some b)", "bcd", "abcd",
        "5", "15", "120", "[0 1 3 6 10 15]", "[2 4 6 8 10]", "[3 4 5]", "15", "3", "3",
        "(Some 4)", "(Some 3)", "false", "(Some 1)", "(Some 5)", "[1 2 3]", "[2 3 4]",
        "[1 2 3 4 5 6]", "[1 2 3]", "[1 1 2 2]", "[(1 a) (2 b)]", "[(0 x) (1 y)]",
        "{0 [2 4] 1 [1 3]}", "2", "3", "true", "[1 2 3]", "[3 2 1]", "[1 2 3 4]",
        "[1 2 3]", "(Some 3)", "[2]", "[2]", "0",
        "{1 a 2 b 3 c}", "[1 2 3]", "[a b c]", "{2 B 3 c}", "true", "None",
        "#{1 2 3}", "#{1 3}", "7", "a", "(Some 1)", "2",
        "[[19 22] [43 50]]", "[[1 4] [2 5] [3 6]]", "[[1.0 0.0] [0.0 1.0]]", "[[7 7 7] [7 7 7]]",
        "1546998764402558742", "0.3789802506626686", "[4 1 3 2]",
        "true", "false", "0", "2", "2", "2", "1", "1", "14", "5",
        "[0 1 1 -1]", "[0 1 2]", "[(Some 0) (Some 1) (Some 3) None]", "(Some [0 1 2 3])", "[[0] [1] [2] [3]]"
    )
    $actualStdlib = (($r.StdOut -replace "`r", "") -split "`n" | Where-Object { $_ -ne "" }) -join "`n"
    Check "stdlib run output sequence" ($actualStdlib -eq ($expectedStdlib -join "`n"))

    $stdlibBad = Join-Path $tmpStdDir "bad_rat.axm"
    [System.IO.File]::WriteAllText($stdlibBad, "(use io [println])`n(println (toRat 1))`n")
    $r = Invoke-Axc @("build", $stdlibBad, "--out", (Join-Path $tmpStdDir "bad_rat.exe"), "--ir-out", (Join-Path $tmpStdDir "bad_rat.ll"), "--diags=json")
    Check "stdlib Rat unsupported exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "stdlib Rat unsupported reports G0001" ((Get-Codes $j) -contains "G0001")
} finally {
    if (Test-Path $tmpStdDir) { Remove-Item $tmpStdDir -Recurse -Force }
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
Check "version text" ($r.StdOut -like "*axc 0.3.0*")

# 12. AXIOM project files (*.axproj): multi-file library build, static lib, DLL, VB interop.
$mathProjDir = Join-Path $here "ProjectSamples\MathLib"
$mathProj = Join-Path $mathProjDir "MathLib.axproj"
$consumerDir = Join-Path $here "ProjectSamples\InteropConsumer"
$consumerProj = Join-Path $consumerDir "InteropConsumer.vbproj"
$mathBin = Join-Path $mathProjDir "bin"
$badProjDir = Join-Path $here "tmp_axproj_bad"
$emptyProjDir = Join-Path $here "tmp_axproj_empty"
$dotnetTemp = Join-Path $here "tmp_dotnet_build"

try {
    if (Test-Path $mathBin) { Remove-Item $mathBin -Recurse -Force }
    if (Test-Path $consumerDir\bin) { Remove-Item (Join-Path $consumerDir "bin") -Recurse -Force }
    if (Test-Path $consumerDir\obj) { Remove-Item (Join-Path $consumerDir "obj") -Recurse -Force }
    if (Test-Path $dotnetTemp) { Remove-Item $dotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $dotnetTemp -Force | Out-Null

    $r = Invoke-Axc @("build", $mathProj, "--diags=json")
    Check "axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "axproj sources recursive/excluded" ((@($j.sources) -join ",") -eq "core.axm,extra.axm,text.axm")
    Check "axproj project metadata in json" ($j.project.name -eq "MathLib" -and $j.project.version -eq "1.0.0")
    Check "axproj dll exists" (Test-Path $j.outputs.dll)
    Check "axproj static lib exists" (Test-Path $j.outputs.staticLibrary)
    Check "axproj obj exists" (Test-Path $j.outputs.object)
    Check "axproj ir exists" (Test-Path $j.outputs.ir)
    Check "axproj interop module exists" (Test-Path $j.outputs.interopModule)

    $exportNames = @($j.exports | ForEach-Object { $_.name })
    Check "axproj exports filter keeps listed APIs" (($exportNames -contains "add") -and ($exportNames -contains "toggle") -and ($exportNames -contains "describe"))
    Check "axproj exports filter excludes hidden/both" (-not ($exportNames -contains "hidden_twice") -and -not ($exportNames -contains "both"))
    $addExport = @($j.exports | Where-Object { $_.name -eq "add" })[0]
    Check "axproj export symbol/signature" ($addExport.symbol -eq "axm_fn_add" -and $addExport.returnType -eq "Int64" -and @($addExport.parameters).Count -eq 2)

    $interopText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "interop namespace is global rooted" ($interopText -like "*Namespace Global.Axiom.Test.Interop*")
    Check "interop module declaration" ($interopText -like "*Public Module MathLibInterop*")
    Check "interop DllImport entrypoint" ($interopText -like '*<DllImport("MathLib.dll", EntryPoint:="axm_fn_add"*CallingConvention:=CallingConvention.Cdecl*')
    Check "interop public wrapper" ($interopText -like "*Public Function add(a As Long, b As Long) As Long*")
    Check "interop string marshaling" ($interopText -like "*Marshal.StringToCoTaskMemUTF8*" -and $interopText -like "*Marshal.PtrToStringUTF8*")
    Check "interop boolean marshaling" ($interopText -like "*CByte(1)*" -and $interopText -like "*<> 0*")

    # Build and run the VB.NET consumer that P/Invokes the generated DLL through the generated module.
    $dotnetExe = (Get-Command dotnet).Source
    $dotnetBuild = Invoke-Cmd $dotnetExe @("build", $consumerProj, "-v", "minimal", "--nologo", "-m:1") $here $dotnetTemp
    Check "VB interop consumer builds" ($dotnetBuild.ExitCode -eq 0)
    if ($dotnetBuild.ExitCode -ne 0) {
        Write-Host $dotnetBuild.StdOut
        Write-Host $dotnetBuild.StdErr
    } else {
        $consumerExe = Join-Path $consumerDir "bin\Debug\net10.0\InteropConsumer.exe"
        Check "VB interop consumer exe exists" (Test-Path $consumerExe)
        if (Test-Path $consumerExe) {
            $runConsumer = Invoke-Cmd $consumerExe @() $consumerDir $dotnetTemp
            Check "VB interop consumer exits 0" ($runConsumer.ExitCode -eq 0)
            Check "VB interop calls succeed" ($runConsumer.StdOut -like "*interop checks: 17, failures: 0*")
        }
    }

    # Project metadata/source diagnostics.
    New-Item -ItemType Directory -Path $badProjDir -Force | Out-Null
    New-Item -ItemType Directory -Path $emptyProjDir -Force | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $badProjDir "Bad.axproj"), '{"name":"Bad","outputType":"executable"}')
    [System.IO.File]::WriteAllText((Join-Path $emptyProjDir "Empty.axproj"), '{"name":"Empty","outputType":"library"}')

    $r = Invoke-Axc @("build", (Join-Path $badProjDir "Bad.axproj"), "--diags=json")
    Check "bad axproj outputType exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "bad axproj reports J0002" ((Get-Codes $j) -contains "J0002")

    $r = Invoke-Axc @("build", (Join-Path $emptyProjDir "Empty.axproj"), "--diags=json")
    Check "empty axproj exit 1" ($r.ExitCode -eq 1)
    $j = Convert-Json $r.StdOut
    Check "empty axproj reports J0003" ((Get-Codes $j) -contains "J0003")

    $r = Invoke-Axc @("explain", "J0002")
    Check "explain J0002" ($r.ExitCode -eq 0 -and $r.StdOut -like "*axproj*")
} finally {
    if (Test-Path $mathBin) { Remove-Item $mathBin -Recurse -Force }
    if (Test-Path (Join-Path $consumerDir "bin")) { Remove-Item (Join-Path $consumerDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $consumerDir "obj")) { Remove-Item (Join-Path $consumerDir "obj") -Recurse -Force }
    if (Test-Path $badProjDir) { Remove-Item $badProjDir -Recurse -Force }
    if (Test-Path $emptyProjDir) { Remove-Item $emptyProjDir -Recurse -Force }
    if (Test-Path $dotnetTemp) { Remove-Item $dotnetTemp -Recurse -Force }
}

# 12b. SIMD library sample: V4 F64 load/store kernels + VB.NET interop consumer.
$simdProjDir = Join-Path $here "ProjectSamples\SimdLib"
$simdProj = Join-Path $simdProjDir "SimdLib.axproj"
$simdConsumerDir = Join-Path $here "ProjectSamples\SimdConsumer"
$simdConsumerProj = Join-Path $simdConsumerDir "SimdConsumer.vbproj"
$simdLibBin = Join-Path $simdProjDir "bin"
$simdDotnetTemp = Join-Path $here "tmp_simd_dotnet"
try {
    if (Test-Path $simdLibBin) { Remove-Item $simdLibBin -Recurse -Force }
    if (Test-Path (Join-Path $simdConsumerDir "bin")) { Remove-Item (Join-Path $simdConsumerDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $simdConsumerDir "obj")) { Remove-Item (Join-Path $simdConsumerDir "obj") -Recurse -Force }
    if (Test-Path $simdDotnetTemp) { Remove-Item $simdDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $simdDotnetTemp -Force | Out-Null

    $r = Invoke-Axc @("build", $simdProj, "--diags=json")
    Check "SimdLib axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "SimdLib axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "SimdLib sources" ((@($j.sources) -join ",") -eq "simd.axm")
    Check "SimdLib dll/lib/ir/interop exist" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    $simdLibIr = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "SimdLib IR vector load/store" ($simdLibIr -like '*load <4 x double>, ptr*' -and $simdLibIr -like '*store <4 x double> %*')
    Check "SimdLib IR fma/sqrt intrinsics" ($simdLibIr -like '*@llvm.sqrt.f64*')

    $simdInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "SimdLib interop dot_f64" ($simdInteropText -like "*Public Function dot_f64(a As Double(), b As Double(), n As Long) As Double*")
    Check "SimdLib interop saxpy_f64" ($simdInteropText -like "*Public Sub saxpy_f64(alpha As Double, x As Double(), y As Double(), dst As Double(), n As Long)*")

    $dotnetExe = (Get-Command dotnet).Source
    $simdBuild = Invoke-Cmd $dotnetExe @("build", $simdConsumerProj, "-v", "minimal", "--nologo", "-m:1") $here $simdDotnetTemp
    Check "VB SimdConsumer builds" ($simdBuild.ExitCode -eq 0)
    if ($simdBuild.ExitCode -ne 0) {
        Write-Host $simdBuild.StdOut
        Write-Host $simdBuild.StdErr
    } else {
        $simdConsumerExe = Join-Path $simdConsumerDir "bin\Debug\net10.0\SimdConsumer.exe"
        Check "VB SimdConsumer exe exists" (Test-Path $simdConsumerExe)
        if (Test-Path $simdConsumerExe) {
            $simdRun = Invoke-Cmd $simdConsumerExe @() $simdConsumerDir $simdDotnetTemp
            Check "VB SimdConsumer exits 0" ($simdRun.ExitCode -eq 0)
            Check "VB SimdConsumer checks pass" ($simdRun.StdOut -like "*simd checks: 14, failures: 0*")
        }
    }
} finally {
    if (Test-Path $simdLibBin) { Remove-Item $simdLibBin -Recurse -Force }
    if (Test-Path (Join-Path $simdConsumerDir "bin")) { Remove-Item (Join-Path $simdConsumerDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $simdConsumerDir "obj")) { Remove-Item (Join-Path $simdConsumerDir "obj") -Recurse -Force }
    if (Test-Path $simdDotnetTemp) { Remove-Item $simdDotnetTemp -Recurse -Force }
}

# 12c. AXIOM BCL CSV static library + AXIOM test project referencing it + VB.NET CSV consumer.
$bclCsvDir = Join-Path $here "..\bcl\src\Csv"
$bclCsvProj = Join-Path $bclCsvDir "Csv.axproj"
$bclCsvBin = Join-Path $bclCsvDir "bin"
$csvTestDir = Join-Path $here "ProjectSamples\CsvTestAxiom"
$csvTestProj = Join-Path $csvTestDir "CsvTest.axproj"
$csvTestBin = Join-Path $csvTestDir "bin"
$csvConsumerDir = Join-Path $here "ProjectSamples\CsvTestConsumer"
$csvConsumerProj = Join-Path $csvConsumerDir "CsvTestConsumer.vbproj"
$csvDotnetTemp = Join-Path $here "tmp_csv_bcl_dotnet"
try {
    if (Test-Path $bclCsvBin) { Remove-Item $bclCsvBin -Recurse -Force }
    if (Test-Path $csvTestBin) { Remove-Item $csvTestBin -Recurse -Force }
    if (Test-Path (Join-Path $csvConsumerDir "bin")) { Remove-Item (Join-Path $csvConsumerDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $csvConsumerDir "obj")) { Remove-Item (Join-Path $csvConsumerDir "obj") -Recurse -Force }
    if (Test-Path $csvDotnetTemp) { Remove-Item $csvDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $csvDotnetTemp -Force | Out-Null

    # 1) AXIOM-only BCL CSV static library: .lib only, no DLL and no VB.NET interop module.
    $r = Invoke-Axc @("build", $bclCsvProj, "--diags=json")
    Check "BCL CSV static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL CSV build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL CSV sources" ((@($j.sources) -join ",") -eq "csv.axm")
    Check "BCL CSV outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL CSV emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule) -and -not (Test-Path (Join-Path $bclCsvBin "Axiom.BCL.Csv.dll")) -and -not (Test-Path (Join-Path $bclCsvBin "Axiom.BCL.CsvInterop.vb")))
    $bclCsvIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL CSV IR exports csv APIs" ($bclCsvIrText -like '*define dso_local ptr @axm_fn_csv_parse*' -and $bclCsvIrText -like '*define dso_local ptr @axm_fn_csv_read_file*' -and $bclCsvIrText -like '*define dso_local ptr @axm_fn_csv_encode*')

    # 2) AXIOM test project references the BCL static library project; emits DLL + VB interop for the consumer.
    $r = Invoke-Axc @("build", $csvTestProj, "--diags=json")
    Check "CsvTest AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "CsvTest AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "CsvTest AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "CsvTest exports 9 APIs" (@($j.exports).Count -eq 9)
    $csvTestIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "CsvTest IR declares referenced BCL functions" ($csvTestIrText -like '*declare ptr @axm_fn_csv_read_file*' -and $csvTestIrText -like '*declare i64 @axm_fn_csv_row_count*')
    $csvInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "CsvTest VB interop reads BCL-backed APIs" ($csvInteropText -like "*Public Function csv_test_iris_features(path As String, dst As Double(), max_rows As Long) As Long*" -and $csvInteropText -like "*Public Function csv_test_roundtrip(path As String, tmp_path As String) As Boolean*")

    # 3) VB.NET consumer reads demo/bezdekIris.csv through the AXIOM test project API (which uses the CSV BCL).
    $dotnetExe = (Get-Command dotnet).Source
    $csvBuild = Invoke-Cmd $dotnetExe @("build", $csvConsumerProj, "-v", "minimal", "--nologo", "-m:1") $here $csvDotnetTemp
    Check "VB CsvTestConsumer builds" ($csvBuild.ExitCode -eq 0)
    if ($csvBuild.ExitCode -ne 0) {
        Write-Host $csvBuild.StdOut
        Write-Host $csvBuild.StdErr
    } else {
        $csvConsumerExe = Join-Path $csvConsumerDir "bin\Debug\net10.0\CsvTestConsumer.exe"
        Check "VB CsvTestConsumer exe exists" (Test-Path $csvConsumerExe)
        if (Test-Path $csvConsumerExe) {
            $csvRun = Invoke-Cmd $csvConsumerExe @() $csvConsumerDir $csvDotnetTemp
            Check "VB CsvTestConsumer exits 0" ($csvRun.ExitCode -eq 0)
            Check "VB CsvTestConsumer checks pass" ($csvRun.StdOut -like "*CSV BCL test checks: 36, failures: 0*")
        }
    }
} finally {
    if (Test-Path $bclCsvBin) { Remove-Item $bclCsvBin -Recurse -Force }
    if (Test-Path $csvTestBin) { Remove-Item $csvTestBin -Recurse -Force }
    if (Test-Path (Join-Path $csvConsumerDir "bin")) { Remove-Item (Join-Path $csvConsumerDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $csvConsumerDir "obj")) { Remove-Item (Join-Path $csvConsumerDir "obj") -Recurse -Force }
    if (Test-Path $csvDotnetTemp) { Remove-Item $csvDotnetTemp -Recurse -Force }
}

# 12d. AXIOM BCL DataFrame static library + DataFrame AXIOM demo project + VB.NET DataFrame test.
$bclDfDir = Join-Path $here "..\bcl\src\DataFrame"
$bclDfProj = Join-Path $bclDfDir "DataFrame.axproj"
$bclDfBin = Join-Path $bclDfDir "bin"
$dfDemoDir = Join-Path $here "..\demo\DataFrameAxiom"
$dfDemoProj = Join-Path $dfDemoDir "DataFrameDemo.axproj"
$dfDemoBin = Join-Path $dfDemoDir "bin"
$vbDfDir = Join-Path $here "..\demo\VbDataFrameDemo"
$vbDfProj = Join-Path $vbDfDir "VbDataFrameDemo.vbproj"
$dfDotnetTemp = Join-Path $here "tmp_dataframe_dotnet"
try {
    if (Test-Path $bclDfBin) { Remove-Item $bclDfBin -Recurse -Force }
    if (Test-Path $dfDemoBin) { Remove-Item $dfDemoBin -Recurse -Force }
    if (Test-Path (Join-Path $vbDfDir "bin")) { Remove-Item (Join-Path $vbDfDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbDfDir "obj")) { Remove-Item (Join-Path $vbDfDir "obj") -Recurse -Force }
    if (Test-Path $dfDotnetTemp) { Remove-Item $dfDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $dfDotnetTemp -Force | Out-Null

    # 1) DataFrame BCL static library (references the CSV BCL static library transitively).
    $r = Invoke-Axc @("build", $bclDfProj, "--diags=json")
    Check "BCL DataFrame static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL DataFrame build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL DataFrame sources" ((@($j.sources) -join ",") -eq "dataframe.axm")
    Check "BCL DataFrame outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL DataFrame emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule))
    $bclDfIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL DataFrame IR exports df APIs" ($bclDfIrText -like '*define dso_local ptr @axm_fn_df_from_csv*' -and $bclDfIrText -like '*define dso_local ptr @axm_fn_df_select*' -and $bclDfIrText -like '*define dso_local ptr @axm_fn_df_group_mean_f64*')

    # 2) DataFrame demo AXIOM project references the DataFrame BCL and exposes APIs to VB.NET.
    $r = Invoke-Axc @("build", $dfDemoProj, "--diags=json")
    Check "DataFrame demo AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "DataFrame demo AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "DataFrame demo AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "DataFrame demo exports 15 APIs" (@($j.exports).Count -eq 15)
    $dfDemoIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "DataFrame demo IR declares referenced BCL functions" ($dfDemoIrText -like '*declare ptr @axm_fn_df_from_csv*' -and $dfDemoIrText -like '*declare ptr @axm_fn_df_filter*' -and $dfDemoIrText -like '*declare ptr @axm_fn_df_from_csv_text*')
    $dfInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "DataFrame demo VB interop APIs" ($dfInteropText -like "*Public Function df_demo_filter_class(path As String, class_name As String, dst As Double(), max_rows As Long) As Long*" -and $dfInteropText -like "*Public Function df_demo_group_mean_csv(path As String, group_col As Long, value_col As Long) As String*")

    # 3) VB.NET demo exercises DataFrame operations on demo/bezdekIris.csv.
    $dotnetExe = (Get-Command dotnet).Source
    $dfBuild = Invoke-Cmd $dotnetExe @("build", $vbDfProj, "-v", "minimal", "--nologo", "-m:1") $here $dfDotnetTemp
    Check "VB DataFrame demo builds" ($dfBuild.ExitCode -eq 0)
    if ($dfBuild.ExitCode -ne 0) {
        Write-Host $dfBuild.StdOut
        Write-Host $dfBuild.StdErr
    } else {
        $dfExe = Join-Path $vbDfDir "bin\Debug\net10.0\VbDataFrameDemo.exe"
        Check "VB DataFrame demo exe exists" (Test-Path $dfExe)
        if (Test-Path $dfExe) {
            $dfRun = Invoke-Cmd $dfExe @() $vbDfDir $dfDotnetTemp
            Check "VB DataFrame demo exits 0" ($dfRun.ExitCode -eq 0)
            Check "VB DataFrame demo checks pass" ($dfRun.StdOut -like "*DataFrame demo checks: 72, failures: 0*")
        }
    }
} finally {
    if (Test-Path $dfDotnetTemp) { Remove-Item $dfDotnetTemp -Recurse -Force }
}

# 12e. AXIOM BCL Stats static library (t-tests + BH FDR) + Stats AXIOM demo + VB.NET statistical test.
$bclStDir = Join-Path $here "..\bcl\src\Stats"
$bclStProj = Join-Path $bclStDir "Stats.axproj"
$bclStBin = Join-Path $bclStDir "bin"
$stDemoDir = Join-Path $here "..\demo\StatsAxiom"
$stDemoProj = Join-Path $stDemoDir "StatsDemo.axproj"
$stDemoBin = Join-Path $stDemoDir "bin"
$vbStDir = Join-Path $here "..\demo\VbStatsDemo"
$vbStProj = Join-Path $vbStDir "VbStatsDemo.vbproj"
$stDotnetTemp = Join-Path $here "tmp_stats_dotnet"
try {
    if (Test-Path $bclStBin) { Remove-Item $bclStBin -Recurse -Force }
    if (Test-Path $stDemoBin) { Remove-Item $stDemoBin -Recurse -Force }
    if (Test-Path (Join-Path $vbStDir "bin")) { Remove-Item (Join-Path $vbStDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbStDir "obj")) { Remove-Item (Join-Path $vbStDir "obj") -Recurse -Force }
    if (Test-Path $stDotnetTemp) { Remove-Item $stDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $stDotnetTemp -Force | Out-Null

    # 1) Stats BCL static library (transitively references DataFrame and CSV BCL static libraries).
    $r = Invoke-Axc @("build", $bclStProj, "--diags=json")
    Check "BCL Stats static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL Stats build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL Stats sources" ((@($j.sources) -join ",") -eq "stats.axm")
    Check "BCL Stats outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL Stats emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule))
    $bclStIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL Stats IR exports t-test/FDR APIs" ($bclStIrText -like '*define dso_local ptr @axm_fn_stats_t_test_student*' -and $bclStIrText -like '*define dso_local ptr @axm_fn_stats_fdr_bh*' -and $bclStIrText -like '*define dso_local double @axm_fn_stats_t_pvalue_two_sided*')

    # 2) Stats demo AXIOM project uses Stats BCL + DataFrame/CSV BCL and exposes APIs to VB.NET.
    $r = Invoke-Axc @("build", $stDemoProj, "--diags=json")
    Check "Stats demo AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "Stats demo AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "Stats demo AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "Stats demo exports 7 APIs" (@($j.exports).Count -eq 7)
    $stDemoIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "Stats demo IR declares BCL functions" ($stDemoIrText -like '*declare ptr @axm_fn_df_from_csv*' -and $stDemoIrText -like '*declare ptr @axm_fn_stats_t_test_ind*' -and $stDemoIrText -like '*declare ptr @axm_fn_stats_t_test_df_groups*')
    $stInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "Stats demo VB interop APIs" ($stInteropText -like "*Public Function stats_demo_t_test_csv(path As String, value_col As Long, group_col As Long, group_a As String, group_b As String, equal_var As Boolean, dst As Double()) As Boolean*" -and $stInteropText -like "*Public Function stats_demo_pairwise_fdr(path As String, equal_var As Boolean, dst As Double()) As Long*")

    # 3) VB.NET demo tests t-tests and BH FDR on demo/bezdekIris.csv through the AXIOM APIs.
    $dotnetExe = (Get-Command dotnet).Source
    $stBuild = Invoke-Cmd $dotnetExe @("build", $vbStProj, "-v", "minimal", "--nologo", "-m:1") $here $stDotnetTemp
    Check "VB Stats demo builds" ($stBuild.ExitCode -eq 0)
    if ($stBuild.ExitCode -ne 0) {
        Write-Host $stBuild.StdOut
        Write-Host $stBuild.StdErr
    } else {
        $stExe = Join-Path $vbStDir "bin\Debug\net10.0\VbStatsDemo.exe"
        Check "VB Stats demo exe exists" (Test-Path $stExe)
        if (Test-Path $stExe) {
            $stRun = Invoke-Cmd $stExe @() $vbStDir $stDotnetTemp
            Check "VB Stats demo exits 0" ($stRun.ExitCode -eq 0)
            Check "VB Stats demo checks pass" ($stRun.StdOut -like "*Stats BCL demo checks: 84, failures: 0*")
        }
    }
} finally {
    if (Test-Path $stDotnetTemp) { Remove-Item $stDotnetTemp -Recurse -Force }
}

# 12f. AXIOM BCL Tensor static library (FP64/FP32 TensorFlow-like tensors) + Tensor AXIOM demo + VB.NET tensor tests.
$bclTnDir = Join-Path $here "..\bcl\src\Tensor"
$bclTnProj = Join-Path $bclTnDir "Tensor.axproj"
$bclTnBin = Join-Path $bclTnDir "bin"
$tnDemoDir = Join-Path $here "..\demo\TensorAxiom"
$tnDemoProj = Join-Path $tnDemoDir "TensorDemo.axproj"
$tnDemoBin = Join-Path $tnDemoDir "bin"
$vbTnDir = Join-Path $here "..\demo\VbTensorDemo"
$vbTnProj = Join-Path $vbTnDir "VbTensorDemo.vbproj"
$tensorDotnetTemp = Join-Path $here "tmp_tensor_dotnet"
try {
    if (Test-Path $bclTnBin) { Remove-Item $bclTnBin -Recurse -Force }
    if (Test-Path $tnDemoBin) { Remove-Item $tnDemoBin -Recurse -Force }
    if (Test-Path (Join-Path $vbTnDir "bin")) { Remove-Item (Join-Path $vbTnDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbTnDir "obj")) { Remove-Item (Join-Path $vbTnDir "obj") -Recurse -Force }
    if (Test-Path $tensorDotnetTemp) { Remove-Item $tensorDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $tensorDotnetTemp -Force | Out-Null

    # 1) Tensor BCL static library.
    $r = Invoke-Axc @("build", $bclTnProj, "--diags=json")
    Check "BCL Tensor static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL Tensor build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL Tensor sources" ((@($j.sources) -join ",") -eq "tensor.axm")
    Check "BCL Tensor outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL Tensor emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule))
    $bclTnIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL Tensor IR exports FP64/FP32 tensor APIs" ($bclTnIrText -like '*define dso_local ptr @axm_fn_tensor_f64_matmul*' -and $bclTnIrText -like '*define dso_local ptr @axm_fn_tensor_f64_softmax*' -and $bclTnIrText -like '*define dso_local ptr @axm_fn_tensor_f32_add*' -and $bclTnIrText -like '*define dso_local ptr @axm_fn_tensor_f32_matmul*')

    # 2) Tensor demo AXIOM project references the Tensor BCL and exposes APIs to VB.NET.
    $r = Invoke-Axc @("build", $tnDemoProj, "--diags=json")
    Check "Tensor demo AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "Tensor demo AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "Tensor demo AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "Tensor demo exports 17 APIs" (@($j.exports).Count -eq 17)
    $tnDemoIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "Tensor demo IR declares referenced BCL functions" ($tnDemoIrText -like '*declare ptr @axm_fn_tensor_f64_matmul*' -and $tnDemoIrText -like '*declare ptr @axm_fn_tensor_f64_softmax*' -and $tnDemoIrText -like '*declare ptr @axm_fn_tensor_f32_add*')
    $tnInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "Tensor demo VB interop APIs" ($tnInteropText -like "*Public Function tensor_demo_selfcheck() As Boolean*" -and $tnInteropText -like "*Public Function tensor_demo_mlp_forward(x As Double(), batch As Long, features As Long, w As Double(), classes As Long, b As Double(), dst As Double(), max_elems As Long) As Long*" -and $tnInteropText -like "*Public Function tensor_demo_at(a As Double(), rows As Long, cols As Long, r As Long, c As Long) As Double*")

    # 3) VB.NET demo exercises FP64/FP32 tensor creation, broadcasting, matmul, reductions, softmax, MLP forward and f32 precision.
    $dotnetExe = (Get-Command dotnet).Source
    $tnBuild = Invoke-Cmd $dotnetExe @("build", $vbTnProj, "-v", "minimal", "--nologo", "-m:1") $here $tensorDotnetTemp
    Check "VB Tensor demo builds" ($tnBuild.ExitCode -eq 0)
    if ($tnBuild.ExitCode -ne 0) {
        Write-Host $tnBuild.StdOut
        Write-Host $tnBuild.StdErr
    } else {
        $tnExe = Join-Path $vbTnDir "bin\Debug\net10.0\VbTensorDemo.exe"
        Check "VB Tensor demo exe exists" (Test-Path $tnExe)
        if (Test-Path $tnExe) {
            $tnRun = Invoke-Cmd $tnExe @() $vbTnDir $tensorDotnetTemp
            Check "VB Tensor demo exits 0" ($tnRun.ExitCode -eq 0)
            Check "VB Tensor demo checks pass" ($tnRun.StdOut -like "*Tensor BCL demo checks: 255, failures: 0*")
        }
    }
} finally {
    if (Test-Path $tensorDotnetTemp) { Remove-Item $tensorDotnetTemp -Recurse -Force }
}

# 12g. AXIOM BCL KMeans static library (tensor-based K-Means) + KMeans AXIOM demo + VB.NET Iris clustering test.
$bclKmDir = Join-Path $here "..\bcl\src\KMeans"
$bclKmProj = Join-Path $bclKmDir "KMeans.axproj"
$bclKmBin = Join-Path $bclKmDir "bin"
$kmDemoDir = Join-Path $here "..\demo\KMeansAxiom"
$kmDemoProj = Join-Path $kmDemoDir "KMeansDemo.axproj"
$kmDemoBin = Join-Path $kmDemoDir "bin"
$vbKmDir = Join-Path $here "..\demo\VbKMeansDemo"
$vbKmProj = Join-Path $vbKmDir "VbKMeansDemo.vbproj"
$kmDotnetTemp = Join-Path $here "tmp_kmeans_dotnet"
try {
    if (Test-Path $bclKmBin) { Remove-Item $bclKmBin -Recurse -Force }
    if (Test-Path $kmDemoBin) { Remove-Item $kmDemoBin -Recurse -Force }
    if (Test-Path (Join-Path $vbKmDir "bin")) { Remove-Item (Join-Path $vbKmDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbKmDir "obj")) { Remove-Item (Join-Path $vbKmDir "obj") -Recurse -Force }
    if (Test-Path $kmDotnetTemp) { Remove-Item $kmDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $kmDotnetTemp -Force | Out-Null

    # 1) KMeans BCL static library (references the Tensor BCL).
    $r = Invoke-Axc @("build", $bclKmProj, "--diags=json")
    Check "BCL KMeans static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL KMeans build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL KMeans sources" ((@($j.sources) -join ",") -eq "kmeans.axm")
    Check "BCL KMeans outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL KMeans emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule))
    $bclKmIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL KMeans IR exports K-Means APIs" ($bclKmIrText -like '*define dso_local ptr @axm_fn_kmeans_fit*' -and $bclKmIrText -like '*define dso_local ptr @axm_fn_kmeans_predict*' -and $bclKmIrText -like '*define dso_local double @axm_fn_kmeans_inertia*')
    Check "BCL KMeans IR references Tensor BCL" ($bclKmIrText -like '*declare ptr @axm_fn_tensor_f64_matmul*' -or $bclKmIrText -like '*@axm_fn_tensor_f64_sub*')

    # 2) KMeans demo AXIOM project uses KMeans BCL + DataFrame/CSV BCL on demo/bezdekIris.csv.
    $r = Invoke-Axc @("build", $kmDemoProj, "--diags=json")
    Check "KMeans demo AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "KMeans demo AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "KMeans demo AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "KMeans demo exports 4 APIs" (@($j.exports).Count -eq 4)
    $kmDemoIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "KMeans demo IR declares BCL functions" ($kmDemoIrText -like '*declare ptr @axm_fn_kmeans_fit*' -and $kmDemoIrText -like '*declare ptr @axm_fn_df_from_csv*' -and $kmDemoIrText -like '*declare ptr @axm_fn_df_col_f64*')
    $kmInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "KMeans demo VB interop APIs" ($kmInteropText -like "*Public Function kmeans_demo_iris_fit(path As String, k As Long, max_iters As Long, seed As Long, labels_out As Double(), centroids_out As Double(), stats_out As Double()) As Long*" -and $kmInteropText -like "*Public Function kmeans_demo_iris_purity(path As String, labels_in As Double(), n As Long, k As Long) As Double*")

    # 3) VB.NET demo clusters demo/bezdekIris.csv through the AXIOM APIs and verifies WCSS/purity/predict/determinism.
    $dotnetExe = (Get-Command dotnet).Source
    $kmBuild = Invoke-Cmd $dotnetExe @("build", $vbKmProj, "-v", "minimal", "--nologo", "-m:1") $here $kmDotnetTemp
    Check "VB KMeans demo builds" ($kmBuild.ExitCode -eq 0)
    if ($kmBuild.ExitCode -ne 0) {
        Write-Host $kmBuild.StdOut
        Write-Host $kmBuild.StdErr
    } else {
        $kmExe = Join-Path $vbKmDir "bin\Debug\net10.0\VbKMeansDemo.exe"
        Check "VB KMeans demo exe exists" (Test-Path $kmExe)
        if (Test-Path $kmExe) {
            $kmRun = Invoke-Cmd $kmExe @() $vbKmDir $kmDotnetTemp
            Check "VB KMeans demo exits 0" ($kmRun.ExitCode -eq 0)
            Check "VB KMeans demo checks pass" ($kmRun.StdOut -like "*KMeans BCL demo checks: 33, failures: 0*")
            Check "VB KMeans demo reports Iris inertia/purity" ($kmRun.StdOut -like "*inertia=78.85144142614598*" -and $kmRun.StdOut -like "*purity=0.8933333333333333*")
        }
    }
} finally {
    if (Test-Path $kmDotnetTemp) { Remove-Item $kmDotnetTemp -Recurse -Force }
}

# 12h. AXIOM BCL Mlp static library (tensor-based MLP) + MlpTensor AXIOM demo + VB.NET Iris MLP test.
$bclMlDir = Join-Path $here "..\bcl\src\Mlp"
$bclMlProj = Join-Path $bclMlDir "Mlp.axproj"
$bclMlBin = Join-Path $bclMlDir "bin"
$mlDemoDir = Join-Path $here "..\demo\MlpTensorAxiom"
$mlDemoProj = Join-Path $mlDemoDir "MlpTensorDemo.axproj"
$mlDemoBin = Join-Path $mlDemoDir "bin"
$vbMlDir = Join-Path $here "..\demo\VbMlpTensorDemo"
$vbMlProj = Join-Path $vbMlDir "VbMlpTensorDemo.vbproj"
$mlDotnetTemp = Join-Path $here "tmp_mlp_tensor_dotnet"
try {
    if (Test-Path $bclMlBin) { Remove-Item $bclMlBin -Recurse -Force }
    if (Test-Path $mlDemoBin) { Remove-Item $mlDemoBin -Recurse -Force }
    if (Test-Path (Join-Path $vbMlDir "bin")) { Remove-Item (Join-Path $vbMlDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbMlDir "obj")) { Remove-Item (Join-Path $vbMlDir "obj") -Recurse -Force }
    if (Test-Path $mlDotnetTemp) { Remove-Item $mlDotnetTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $mlDotnetTemp -Force | Out-Null

    # 1) Mlp BCL static library (references the Tensor BCL).
    $r = Invoke-Axc @("build", $bclMlProj, "--diags=json")
    Check "BCL Mlp static lib build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "BCL Mlp build ok + staticlibrary mode" ($j.ok -eq $true -and $j.mode -eq "staticlibrary")
    Check "BCL Mlp sources" ((@($j.sources) -join ",") -eq "mlp.axm")
    Check "BCL Mlp outputs lib/obj/ir exist" ((Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.object) -and (Test-Path $j.outputs.ir))
    Check "BCL Mlp emits no dll/interop" ([string]::IsNullOrEmpty($j.outputs.dll) -and [string]::IsNullOrEmpty($j.outputs.interopModule))
    $bclMlIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "BCL Mlp IR exports MLP APIs" ($bclMlIrText -like '*define dso_local ptr @axm_fn_mlp_model_init*' -and $bclMlIrText -like '*define dso_local ptr @axm_fn_mlp_fit*' -and $bclMlIrText -like '*define dso_local double @axm_fn_mlp_loss*')
    Check "BCL Mlp IR references Tensor BCL" ($bclMlIrText -like '*declare ptr @axm_fn_tensor_f64_matmul*')

    # 2) MlpTensor demo AXIOM project uses Mlp BCL + DataFrame/CSV BCL on demo/bezdekIris.csv.
    $r = Invoke-Axc @("build", $mlDemoProj, "--diags=json")
    Check "MlpTensor demo AXIOM project build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "MlpTensor demo AXIOM project build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "MlpTensor demo AXIOM project outputs" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "MlpTensor demo exports 2 APIs" (@($j.exports).Count -eq 2)
    $mlDemoIrText = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "MlpTensor demo IR declares BCL functions" ($mlDemoIrText -like '*declare ptr @axm_fn_mlp_fit*' -and $mlDemoIrText -like '*declare ptr @axm_fn_mlp_model_init*' -and $mlDemoIrText -like '*declare ptr @axm_fn_df_from_csv*')
    $mlInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "MlpTensor demo VB interop APIs" ($mlInteropText -like "*Public Function mlp_demo_iris_run(path As String, hidden As Long, act As Long, epochs As Long, lr As Double, seed As Long, metrics As Double(), test_labels_out As Double(), test_preds_out As Double(), test_probs_out As Double()) As Long*" -and $mlInteropText -like "*Public Function mlp_demo_selfcheck() As Boolean*")

    # 3) VB.NET demo trains/evaluates the tensor MLP on demo/bezdekIris.csv (stratified split, deterministic).
    $dotnetExe = (Get-Command dotnet).Source
    $mlBuild = Invoke-Cmd $dotnetExe @("build", $vbMlProj, "-v", "minimal", "--nologo", "-m:1") $here $mlDotnetTemp
    Check "VB MlpTensor demo builds" ($mlBuild.ExitCode -eq 0)
    if ($mlBuild.ExitCode -ne 0) {
        Write-Host $mlBuild.StdOut
        Write-Host $mlBuild.StdErr
    } else {
        $mlExe = Join-Path $vbMlDir "bin\Debug\net10.0\VbMlpTensorDemo.exe"
        Check "VB MlpTensor demo exe exists" (Test-Path $mlExe)
        if (Test-Path $mlExe) {
            $mlRun = Invoke-Cmd $mlExe @() $vbMlDir $mlDotnetTemp
            Check "VB MlpTensor demo exits 0" ($mlRun.ExitCode -eq 0)
            Check "VB MlpTensor demo checks pass" ($mlRun.StdOut -like "*MLP BCL demo checks: 29, failures: 0*")
            Check "VB MlpTensor demo reports accuracy/loss" ($mlRun.StdOut -like "*MLP 4->16 tanh->3*" -and $mlRun.StdOut -like "*train_acc=0.9833333333333333, test_acc=0.9666666666666667*")
        }
    }
} finally {
    if (Test-Path $mlDotnetTemp) { Remove-Item $mlDotnetTemp -Recurse -Force }
}

# 12i. C/C++ header generation for AXIOM static libraries.
$tnProjH = Join-Path $here "..\bcl\src\Tensor\Tensor.axproj"
$csvProjH = Join-Path $here "..\bcl\src\Csv\Csv.axproj"
$dfProjH = Join-Path $here "..\bcl\src\DataFrame\DataFrame.axproj"

$r = Invoke-Axc @("build", $tnProjH, "--diags=json")
Check "header: Tensor BCL build exit 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
$tnHeader = [string]$j.outputs.header
Check "header: Tensor BCL reports header output" ($j.ok -eq $true -and -not [string]::IsNullOrEmpty($tnHeader) -and (Test-Path $tnHeader))
Check "header: Tensor header filename" ([System.IO.Path]::GetFileName($tnHeader) -eq "Axiom.BCL.Tensor.h")
if (Test-Path $tnHeader) {
    $hdrText = [System.IO.File]::ReadAllText($tnHeader)
    Check "header: Tensor guard/includes/extern C" ($hdrText.Contains("#ifndef AXIOM_BCL_TENSOR_H") -and $hdrText.Contains("#include <stdbool.h>") -and $hdrText.Contains("#include <stdint.h>") -and $hdrText.Contains("extern ""C"" {"))
    Check "header: Tensor C ABI prototypes (f64)" ($hdrText.Contains("void* axm_fn_tensor_f64_add(void* a, void* b);") -and $hdrText.Contains("double axm_fn_tensor_f64_item(void* a);") -and $hdrText.Contains("const char* axm_fn_tensor_f64_dtype(void* a);"))
    Check "header: Tensor C ABI prototypes (f32/scalar params)" ($hdrText.Contains("void* axm_fn_tensor_f32_matmul(void* a, void* b);") -and $hdrText.Contains("void* axm_fn_tensor_f64_arange(double start, double stop, double step);"))
}
$r = Invoke-Axc @("build", $csvProjH, "--diags=json")
Check "header: Csv BCL build exit 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
$csvHeader = [string]$j.outputs.header
Check "header: Csv BCL reports header output" ($j.ok -eq $true -and -not [string]::IsNullOrEmpty($csvHeader) -and (Test-Path $csvHeader))
if (Test-Path $csvHeader) {
    $csvHdrText = [System.IO.File]::ReadAllText($csvHeader)
    Check "header: Csv prototypes map Str/Char/pointer" ($csvHdrText.Contains("void* axm_fn_csv_parse_delim(const char* text, int32_t delim);") -and $csvHdrText.Contains("const char* axm_fn_csv_encode(void* rows);"))
}

$r = Invoke-Axc @("build", $dfProjH, "--diags=json")
Check "header: DataFrame BCL build exit 0" ($r.ExitCode -eq 0)
$j = Convert-Json $r.StdOut
$dfHeader = [string]$j.outputs.header
Check "header: DataFrame BCL reports header output" ($j.ok -eq $true -and -not [string]::IsNullOrEmpty($dfHeader) -and (Test-Path $dfHeader))
if (Test-Path $dfHeader) {
    $dfHdrText = [System.IO.File]::ReadAllText($dfHeader)
    Check "header: DataFrame prototypes map string/opaque pointers" ($dfHdrText.Contains("void* axm_fn_df_from_csv(const char* path);") -and $dfHdrText.Contains("void* axm_fn_df_col_f64(void* df, int64_t col);") -and $dfHdrText.Contains("const char* axm_fn_df_to_csv_text(void* df);"))
}

# 13. Demo: AXIOM PCA library project + VB.NET demo consuming bezdekIris.csv and the generated API.
$demoDir = [System.IO.Path]::GetFullPath((Join-Path $here "..\demo"))
$pcaProj = Join-Path $demoDir "PcaAxiom\PcaDemo.axproj"
$vbDemoDir = Join-Path $demoDir "VbPcaDemo"
$vbDemoProj = Join-Path $vbDemoDir "VbPcaDemo.vbproj"
$demoTemp = Join-Path $here "tmp_demo_dotnet"

try {
    if (Test-Path $demoTemp) { Remove-Item $demoTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $demoTemp -Force | Out-Null

    $r = Invoke-Axc @("build", $pcaProj, "--diags=json")
    Check "PCA axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "PCA axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "PCA axproj sources" ((@($j.sources) -join ",") -eq "pca.axm")
    Check "PCA axproj dll/lib/ir/interop exist" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "PCA export pca_fit only" ((@($j.exports).Count -eq 1) -and (@($j.exports)[0].name -eq "pca_fit"))
    Check "PCA export ABI params" ((@($j.exports)[0].returnType -eq "Void") -and (@($j.exports)[0].parameters.Count -eq 10) -and (@($j.exports)[0].parameters[0].type -eq "F64Array"))

    $pcaInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "PCA interop pins Double arrays" ($pcaInteropText -like "*Public Sub pca_fit(*samples As Double()*" -and $pcaInteropText -like "*GCHandle.Alloc*GCHandleType.Pinned*")

    if (Test-Path (Join-Path $vbDemoDir "bin")) { Remove-Item (Join-Path $vbDemoDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbDemoDir "obj")) { Remove-Item (Join-Path $vbDemoDir "obj") -Recurse -Force }

    $dotnetExe = (Get-Command dotnet).Source
    $demoBuild = Invoke-Cmd $dotnetExe @("build", $vbDemoProj, "-v", "minimal", "--nologo", "-m:1") $here $demoTemp
    Check "VB PCA demo builds" ($demoBuild.ExitCode -eq 0)
    if ($demoBuild.ExitCode -ne 0) {
        Write-Host $demoBuild.StdOut
        Write-Host $demoBuild.StdErr
    } else {
        $demoExe = Join-Path $vbDemoDir "bin\Debug\net10.0\VbPcaDemo.exe"
        Check "VB PCA demo exe exists" (Test-Path $demoExe)
        if (Test-Path $demoExe) {
            $demoRun = Invoke-Cmd $demoExe @() $vbDemoDir $demoTemp
            Check "VB PCA demo exits 0" ($demoRun.ExitCode -eq 0)
            $demoOut = $demoRun.StdOut
            Check "VB PCA demo reads Iris 150x4" ($demoOut -like "*Rows: 150, Features (d): 4, Components (k): 4*")
            Check "VB PCA demo means" ($demoOut -like "*D1:     5.84333333*" -and $demoOut -like "*D4:     1.19933333*")
            Check "VB PCA demo PC1 ratio" ($demoOut -like "*PC1     4.20005343     0.92461872     0.92461872*")
            Check "VB PCA demo PC2 ratio" ($demoOut -like "*PC2     0.24105294     0.05306648     0.97768521*")
            Check "VB PCA demo loadings" ($demoOut -like "*PC1: 0.36138659  -0.08452251  0.85667061  0.35828920*")
            Check "VB PCA demo scores" ($demoOut -like "*-2.68412563*0.31939725*Iris-setosa*")
            Check "VB PCA demo self checks" ($demoOut -like "*PCA demo checks: 30, failures: 0*")
        }
    }
} finally {
    if (Test-Path $demoTemp) { Remove-Item $demoTemp -Recurse -Force }
}

# 14. Demo: AXIOM MLP library project + VB.NET training/inference demo on bezdekIris.csv.
$mlpProj = Join-Path $demoDir "MlpAxiom\MlpDemo.axproj"
$vbMlpDir = Join-Path $demoDir "VbMlpDemo"
$vbMlpProj = Join-Path $vbMlpDir "VbMlpDemo.vbproj"
$mlpTemp = Join-Path $here "tmp_mlp_dotnet"

try {
    if (Test-Path $mlpTemp) { Remove-Item $mlpTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $mlpTemp -Force | Out-Null

    $r = Invoke-Axc @("build", $mlpProj, "--diags=json")
    Check "MLP axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "MLP axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "MLP axproj sources" ((@($j.sources) -join ",") -eq "mlp.axm")
    Check "MLP axproj dll/lib/ir/interop exist" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    $mlpExports = @($j.exports | ForEach-Object { $_.name })
    Check "MLP exports three APIs" (@($mlpExports).Count -eq 3 -and ($mlpExports -contains "mlp_init") -and ($mlpExports -contains "mlp_train_epoch") -and ($mlpExports -contains "mlp_predict_proba"))

    $mlpInteropText = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "MLP interop training API" ($mlpInteropText -like "*Public Function mlp_train_epoch(*w1 As Double()*ws As Double()) As Double*")
    Check "MLP interop inference API" ($mlpInteropText -like "*Public Sub mlp_predict_proba(*probs As Double()*")

    if (Test-Path (Join-Path $vbMlpDir "bin")) { Remove-Item (Join-Path $vbMlpDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbMlpDir "obj")) { Remove-Item (Join-Path $vbMlpDir "obj") -Recurse -Force }

    $dotnetExe = (Get-Command dotnet).Source
    $mlpBuild = Invoke-Cmd $dotnetExe @("build", $vbMlpProj, "-v", "minimal", "--nologo", "-m:1") $here $mlpTemp
    Check "VB MLP demo builds" ($mlpBuild.ExitCode -eq 0)
    if ($mlpBuild.ExitCode -ne 0) {
        Write-Host $mlpBuild.StdOut
        Write-Host $mlpBuild.StdErr
    } else {
        $mlpExe = Join-Path $vbMlpDir "bin\Debug\net10.0\VbMlpDemo.exe"
        Check "VB MLP demo exe exists" (Test-Path $mlpExe)
        if (Test-Path $mlpExe) {
            $mlpRun = Invoke-Cmd $mlpExe @() $vbMlpDir $mlpTemp
            Check "VB MLP demo exits 0" ($mlpRun.ExitCode -eq 0)
            $mlpOut = $mlpRun.StdOut
            Check "VB MLP demo split" ($mlpOut -like "*Split: train=120, test=30*")
            Check "VB MLP demo check summary" ($mlpOut -like "*MLP demo checks: 7, failures: 0*")
            Check "VB MLP demo predicts classes" ($mlpOut -like "*Iris-setosa*" -and $mlpOut -like "*Iris-versicolor*" -and $mlpOut -like "*Iris-virginica*")
            if ($mlpOut -match 'Test accuracy:\s+([0-9.]+)\s*%') {
                Check "VB MLP test accuracy >= 90%" ([double]$Matches[1] -ge 90.0)
            } else {
                Check "VB MLP test accuracy parsed" $false
            }
            if ($mlpOut -match 'Train accuracy:\s+([0-9.]+)\s*%') {
                Check "VB MLP train accuracy >= 90%" ([double]$Matches[1] -ge 90.0)
            } else {
                Check "VB MLP train accuracy parsed" $false
            }
        }
    }
} finally {
    if (Test-Path $mlpTemp) { Remove-Item $mlpTemp -Recurse -Force }
}

# 15. Demo: AXIOM SIMD PCA library project + VB.NET demo consuming bezdekIris.csv.
$pcaSimdDir = Join-Path $demoDir "PcaSimdAxiom"
$pcaSimdProj = Join-Path $pcaSimdDir "PcaSimdDemo.axproj"
$vbPcaSimdDir = Join-Path $demoDir "VbPcaSimdDemo"
$vbPcaSimdProj = Join-Path $vbPcaSimdDir "VbPcaSimdDemo.vbproj"
$pcaSimdTemp = Join-Path $here "tmp_pca_simd_dotnet"

try {
    if (Test-Path $pcaSimdTemp) { Remove-Item $pcaSimdTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $pcaSimdTemp -Force | Out-Null
    if (Test-Path (Join-Path $pcaSimdDir "bin")) { Remove-Item (Join-Path $pcaSimdDir "bin") -Recurse -Force }

    $r = Invoke-Axc @("build", $pcaSimdProj, "--diags=json")
    Check "PCA SIMD axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "PCA SIMD axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "PCA SIMD axproj sources" ((@($j.sources) -join ",") -eq "pca_simd.axm")
    Check "PCA SIMD axproj dll/lib/ir/interop exist" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    Check "PCA SIMD export pca_fit only" ((@($j.exports).Count -eq 1) -and (@($j.exports)[0].name -eq "pca_fit"))
    Check "PCA SIMD export ABI params" ((@($j.exports)[0].returnType -eq "Void") -and (@($j.exports)[0].parameters.Count -eq 10) -and (@($j.exports)[0].parameters[0].type -eq "F64Array"))

    $pcaSimdIr = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "PCA SIMD IR contains vector ops" ($pcaSimdIr -like '*fadd <4 x double>*' -and $pcaSimdIr -like '*fmul <4 x double>*' -and $pcaSimdIr -like '*load <4 x double>, ptr*')
    $pcaSimdInterop = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "PCA SIMD interop pins Double arrays" ($pcaSimdInterop -like "*Public Sub pca_fit(*samples As Double()*" -and $pcaSimdInterop -like "*GCHandle.Alloc*GCHandleType.Pinned*")

    if (Test-Path (Join-Path $vbPcaSimdDir "bin")) { Remove-Item (Join-Path $vbPcaSimdDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbPcaSimdDir "obj")) { Remove-Item (Join-Path $vbPcaSimdDir "obj") -Recurse -Force }
    $dotnetExe = (Get-Command dotnet).Source
    $pcaSimdBuild = Invoke-Cmd $dotnetExe @("build", $vbPcaSimdProj, "-v", "minimal", "--nologo", "-m:1") $here $pcaSimdTemp
    Check "VB PCA SIMD demo builds" ($pcaSimdBuild.ExitCode -eq 0)
    if ($pcaSimdBuild.ExitCode -ne 0) {
        Write-Host $pcaSimdBuild.StdOut
        Write-Host $pcaSimdBuild.StdErr
    } else {
        $pcaSimdExe = Join-Path $vbPcaSimdDir "bin\Debug\net10.0\VbPcaSimdDemo.exe"
        Check "VB PCA SIMD demo exe exists" (Test-Path $pcaSimdExe)
        if (Test-Path $pcaSimdExe) {
            $pcaSimdRun = Invoke-Cmd $pcaSimdExe @() $vbPcaSimdDir $pcaSimdTemp
            Check "VB PCA SIMD demo exits 0" ($pcaSimdRun.ExitCode -eq 0)
            $pcaSimdOut = $pcaSimdRun.StdOut
            Check "VB PCA SIMD demo reads Iris 150x4" ($pcaSimdOut -like "*Rows: 150, Features (d): 4, Components (k): 4*")
            Check "VB PCA SIMD demo means" ($pcaSimdOut -like "*D1:     5.84333333*" -and $pcaSimdOut -like "*D4:     1.19933333*")
            Check "VB PCA SIMD demo PC1 ratio" ($pcaSimdOut -like "*PC1     4.20005343     0.92461872     0.92461872*")
            Check "VB PCA SIMD demo PC2 ratio" ($pcaSimdOut -like "*PC2     0.24105294     0.05306648     0.97768521*")
            Check "VB PCA SIMD demo loadings" ($pcaSimdOut -like "*PC1: 0.36138659  -0.08452251  0.85667061  0.35828920*")
            Check "VB PCA SIMD demo scores" ($pcaSimdOut -like "*-2.68412563*0.31939725*Iris-setosa*")
            Check "VB PCA SIMD demo self checks" ($pcaSimdOut -like "*PCA SIMD demo checks: 34, failures: 0*")
        }
    }
} finally {
    if (Test-Path $pcaSimdTemp) { Remove-Item $pcaSimdTemp -Recurse -Force }
}

# 16. Demo: AXIOM SIMD MLP library project + VB.NET training/inference demo.
$mlpSimdDir = Join-Path $demoDir "MlpSimdAxiom"
$mlpSimdProj = Join-Path $mlpSimdDir "MlpSimdDemo.axproj"
$vbMlpSimdDir = Join-Path $demoDir "VbMlpSimdDemo"
$vbMlpSimdProj = Join-Path $vbMlpSimdDir "VbMlpSimdDemo.vbproj"
$mlpSimdTemp = Join-Path $here "tmp_mlp_simd_dotnet"

try {
    if (Test-Path $mlpSimdTemp) { Remove-Item $mlpSimdTemp -Recurse -Force }
    New-Item -ItemType Directory -Path $mlpSimdTemp -Force | Out-Null
    if (Test-Path (Join-Path $mlpSimdDir "bin")) { Remove-Item (Join-Path $mlpSimdDir "bin") -Recurse -Force }

    $r = Invoke-Axc @("build", $mlpSimdProj, "--diags=json")
    Check "MLP SIMD axproj build exit 0" ($r.ExitCode -eq 0)
    $j = Convert-Json $r.StdOut
    Check "MLP SIMD axproj build ok" ($j.ok -eq $true -and $j.mode -eq "library")
    Check "MLP SIMD axproj sources" ((@($j.sources) -join ",") -eq "mlp_simd.axm")
    Check "MLP SIMD axproj dll/lib/ir/interop exist" ((Test-Path $j.outputs.dll) -and (Test-Path $j.outputs.staticLibrary) -and (Test-Path $j.outputs.ir) -and (Test-Path $j.outputs.interopModule))
    $mlpSimdExports = @($j.exports | ForEach-Object { $_.name })
    Check "MLP SIMD exports three APIs" (@($mlpSimdExports).Count -eq 3 -and ($mlpSimdExports -contains "mlp_init") -and ($mlpSimdExports -contains "mlp_train_epoch") -and ($mlpSimdExports -contains "mlp_predict_proba"))

    $mlpSimdIr = [System.IO.File]::ReadAllText($j.outputs.ir)
    Check "MLP SIMD IR contains vector ops" ($mlpSimdIr -like '*fmul <4 x double>*' -and $mlpSimdIr -like '*fsub <4 x double>*' -and $mlpSimdIr -like '*load <4 x double>, ptr*')
    $mlpSimdInterop = [System.IO.File]::ReadAllText($j.outputs.interopModule)
    Check "MLP SIMD interop training API" ($mlpSimdInterop -like "*Public Function mlp_train_epoch(*w1 As Double()*ws As Double()) As Double*")
    Check "MLP SIMD interop inference API" ($mlpSimdInterop -like "*Public Sub mlp_predict_proba(*probs As Double()*")

    if (Test-Path (Join-Path $vbMlpSimdDir "bin")) { Remove-Item (Join-Path $vbMlpSimdDir "bin") -Recurse -Force }
    if (Test-Path (Join-Path $vbMlpSimdDir "obj")) { Remove-Item (Join-Path $vbMlpSimdDir "obj") -Recurse -Force }
    $dotnetExe = (Get-Command dotnet).Source
    $mlpSimdBuild = Invoke-Cmd $dotnetExe @("build", $vbMlpSimdProj, "-v", "minimal", "--nologo", "-m:1") $here $mlpSimdTemp
    Check "VB MLP SIMD demo builds" ($mlpSimdBuild.ExitCode -eq 0)
    if ($mlpSimdBuild.ExitCode -ne 0) {
        Write-Host $mlpSimdBuild.StdOut
        Write-Host $mlpSimdBuild.StdErr
    } else {
        $mlpSimdExe = Join-Path $vbMlpSimdDir "bin\Debug\net10.0\VbMlpSimdDemo.exe"
        Check "VB MLP SIMD demo exe exists" (Test-Path $mlpSimdExe)
        if (Test-Path $mlpSimdExe) {
            $mlpSimdRun = Invoke-Cmd $mlpSimdExe @() $vbMlpSimdDir $mlpSimdTemp
            Check "VB MLP SIMD demo exits 0" ($mlpSimdRun.ExitCode -eq 0)
            $mlpSimdOut = $mlpSimdRun.StdOut
            Check "VB MLP SIMD demo split" ($mlpSimdOut -like "*Split: train=120, test=30*")
            Check "VB MLP SIMD demo check summary" ($mlpSimdOut -like "*MLP SIMD demo checks: 7, failures: 0*")
            Check "VB MLP SIMD demo predicts classes" ($mlpSimdOut -like "*Iris-setosa*" -and $mlpSimdOut -like "*Iris-versicolor*" -and $mlpSimdOut -like "*Iris-virginica*")
            if ($mlpSimdOut -match 'Test accuracy:\s+([0-9.]+)\s*%') {
                Check "VB MLP SIMD test accuracy >= 90%" ([double]$Matches[1] -ge 90.0)
            } else {
                Check "VB MLP SIMD test accuracy parsed" $false
            }
            if ($mlpSimdOut -match 'Train accuracy:\s+([0-9.]+)\s*%') {
                Check "VB MLP SIMD train accuracy >= 90%" ([double]$Matches[1] -ge 90.0)
            } else {
                Check "VB MLP SIMD train accuracy parsed" $false
            }
        }
    }
} finally {
    if (Test-Path $mlpSimdTemp) { Remove-Item $mlpSimdTemp -Recurse -Force }
}

Write-Host ("checks: " + $script:checks + ", failures: " + $script:failures)
if ($script:failures -gt 0) {
    exit 1
}
exit 0
