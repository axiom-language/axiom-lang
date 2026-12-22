Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports Axiom.Syntax
Imports Axiom.CodeGen
Imports Microsoft.VisualBasic
Imports Microsoft.VisualBasic.CommandLine
Imports Microsoft.VisualBasic.CommandLine.InteropService.SharedORM
Imports Microsoft.VisualBasic.CommandLine.Reflection

''' <summary>
''' AXIOM compiler command line interface (axc). Commands emit README-compatible diagnostics
''' and debug data for the lexer, S-expression reader and AST parser.
''' </summary>
<CLI>
Public Module CLI

    ''' <summary>Parse an AXIOM file and emit structured or text diagnostics.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 when parsing succeeds; 1 when diagnostics contain errors.</returns>
    <ExportAPI("--diags")>
    <Description("Parse an AXIOM source file and output diagnostics (JSON by default).")>
    <Usage("axc --diags=json &lt;file.axm&gt; [--ast] [--tokens]")>
    <Argument("--diags", False, CLITypes.String, Description:="Diagnostic output format: json or text.")>
    <Argument("--file", True, CLITypes.File, Description:="Input .axm source file.")>
    <Argument("--ast", True, CLITypes.Boolean, Description:="Include the JSON AST in debug output.")>
    <Argument("--tokens", True, CLITypes.Boolean, Description:="Include JSON tokens in debug output.")>
    Public Function DiagsCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        If cliArgs.HasFlag("--ast") OrElse cliArgs.HasFlag("--tokens") OrElse cliArgs.HasFlag("--debug") Then
            Dim includeTokens = cliArgs.HasFlag("--tokens") OrElse cliArgs.HasFlag("--debug")
            Dim includeAst = cliArgs.HasFlag("--ast") OrElse cliArgs.HasFlag("--debug")
            Return RunDebugCommand(cliArgs, includeTokens, includeAst)
        End If
        Return RunParseCommand(cliArgs)
    End Function

    ''' <summary>Alias for --diags using the slash command style.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code.</returns>
    <ExportAPI("/diags")>
    <Description("Alias of --diags.")>
    <Usage("axc /diags [--file &lt;file.axm&gt;] [--json]")>
    Public Function SlashDiagsCommand(args As CommandLine) As Integer
        Return DiagsCommand(args)
    End Function

    ''' <summary>Parse an AXIOM file and report syntax/lexical diagnostics.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 on errors.</returns>
    <ExportAPI("parse")>
    <Description("Parse an AXIOM source file and print diagnostics.")>
    <Usage("axc parse &lt;file.axm&gt; [--json] [--text]")>
    Public Function ParseCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=True)
        Return RunParseCommand(cliArgs)
    End Function

    ''' <summary>Slash-style parse alias.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 on errors.</returns>
    <ExportAPI("/parse")>
    <Description("Alias of parse.")>
    <Usage("axc /parse &lt;file.axm&gt; [--json]")>
    Public Function SlashParseCommand(args As CommandLine) As Integer
        Return ParseCommand(args)
    End Function

    ''' <summary>Parse an AXIOM file and emit a JSON AST + diagnostics debug document.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 on errors.</returns>
    <ExportAPI("--ast")>
    <Description("Parse an AXIOM file and output JSON AST, tokens and diagnostics for debugging.")>
    <Usage("axc --ast &lt;file.axm&gt;")>
    Public Function AstCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        Return RunDebugCommand(cliArgs, includeTokens:=False, includeAst:=True)
    End Function

    ''' <summary>Lex an AXIOM file and emit JSON tokens + diagnostics.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 on errors.</returns>
    <ExportAPI("--tokens")>
    <Description("Lex an AXIOM file and output JSON tokens + diagnostics.")>
    <Usage("axc --tokens &lt;file.axm&gt;")>
    Public Function TokensCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        Return RunTokensCommand(cliArgs)
    End Function

    ''' <summary>Emit combined tokens, AST and diagnostics debug JSON.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 on errors.</returns>
    <ExportAPI("--debug")>
    <Description("Parse an AXIOM file and output tokens, AST and diagnostics as one JSON document.")>
    <Usage("axc --debug &lt;file.axm&gt;")>
    Public Function DebugCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        Return RunDebugCommand(cliArgs, includeTokens:=True, includeAst:=True)
    End Function

    ''' <summary>Format an AXIOM file in canonical form.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 when the file has diagnostics.</returns>
    <ExportAPI("--fmt")>
    <Description("Canonical formatting: parse -> print -> parse yields an identical AST.")>
    <Usage("axc --fmt &lt;file.axm&gt; [--out &lt;formatted.axm&gt;]")>
    <Argument("--out", True, CLITypes.File, Description:="Write canonical output to this file instead of stdout.")>
    Public Function FmtCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=False)
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError(cliArgs.OutputFormat, "<command-line>", DiagnosticCodesInvalidArg(), "missing input file", "usage: axc --fmt <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim formatted = AxiomCanonicalFormatter.Format(source, file)
        If Not formatted.Ok Then
            WriteDiagnosticsList(cliArgs.OutputFormat, file, formatted.Diagnostics, ok:=False)
            Return 1
        End If

        Dim outPath = cliArgs.GetOption("out")
        If Not String.IsNullOrEmpty(outPath) Then
            Try
                System.IO.File.WriteAllText(outPath, formatted.Output, New UTF8Encoding(False))
            Catch ex As Exception
                Return EmitCliError(cliArgs.OutputFormat, outPath, "A0002", "unable to write output file: " & ex.Message, "check the output path and permissions")
            End Try
        Else
            Console.Write(formatted.Output)
        End If
        Return 0
    End Function

    ''' <summary>Slash alias for --fmt.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code.</returns>
    <ExportAPI("/fmt")>
    <Description("Alias of --fmt.")>
    <Usage("axc /fmt &lt;file.axm&gt; [--out &lt;file.axm&gt;]")>
    Public Function SlashFmtCommand(args As CommandLine) As Integer
        Return FmtCommand(args)
    End Function

    ''' <summary>Export the complete AXIOM grammar and diagnostic catalog as JSON.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success.</returns>
    <ExportAPI("--grammar")>
    <Description("Export the complete AXIOM grammar and diagnostic reference as JSON.")>
    <Usage("axc --grammar [--out &lt;grammar.json&gt;]")>
    Public Function GrammarCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=False)
        Dim json = GrammarProvider.GetGrammarJson()
        Dim outPath = cliArgs.GetOption("out")
        If Not String.IsNullOrEmpty(outPath) Then
            Try
                System.IO.File.WriteAllText(outPath, json, New UTF8Encoding(False))
            Catch ex As Exception
                Return EmitCliError("text", outPath, "A0002", "unable to write output file: " & ex.Message, "check the output path and permissions")
            End Try
        Else
            Console.WriteLine(json)
        End If
        Return 0
    End Function

    ''' <summary>Slash alias for --grammar.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code.</returns>
    <ExportAPI("/grammar")>
    <Description("Alias of --grammar.")>
    <Usage("axc /grammar [--out &lt;grammar.json&gt;]")>
    Public Function SlashGrammarCommand(args As CommandLine) As Integer
        Return GrammarCommand(args)
    End Function

    ''' <summary>Explain a diagnostic code and print its repair plan.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 if the code is known; 1 otherwise.</returns>
    <ExportAPI("explain")>
    <Description("Print the full explanation and repair plan for a diagnostic code.")>
    <Usage("axc explain &lt;CODE&gt; [--list] [--json]")>
    Public Function ExplainCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=False)
        If cliArgs.HasFlag("--list") OrElse cliArgs.HasFlag("-list") Then
            For Each entry In DiagnosticCatalog.AllEntries()
                Console.WriteLine(entry.Code & "  " & entry.Title)
            Next
            Return 0
        End If

        Dim code = cliArgs.GetOption("code")
        If String.IsNullOrWhiteSpace(code) AndAlso cliArgs.Files.Count > 0 Then
            code = cliArgs.Files(0)
        End If
        If String.IsNullOrWhiteSpace(code) Then
            Console.Error.WriteLine("missing diagnostic code. usage: axc explain <CODE>")
            Return 1
        End If

        Dim helpEntry = DiagnosticCatalog.Find(code)
        If helpEntry Is Nothing Then
            Console.Error.WriteLine("unknown diagnostic code '" & code & "'. Run 'axc explain --list' to list known codes.")
            Return 1
        End If

        If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine("{""code"":" & JsonDebug.Quote(helpEntry.Code) &
                              ",""title"":" & JsonDebug.Quote(helpEntry.Title) &
                              ",""explanation"":" & JsonDebug.Quote(helpEntry.Explanation) &
                              ",""repair_plan"":" & JsonDebug.Quote(helpEntry.RepairPlan) & "}")
        Else
            Console.WriteLine(helpEntry.FormatText())
        End If
        Return 0
    End Function

    ''' <summary>Alias for explain with a -- prefix.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code.</returns>
    <ExportAPI("--explain")>
    <Description("Alias of explain.")>
    <Usage("axc --explain &lt;CODE&gt;")>
    Public Function DashExplainCommand(args As CommandLine) As Integer
        Return ExplainCommand(args)
    End Function

    ''' <summary>Run --safe mode (parse plus M6 trap-elimination placeholder).</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Non-zero in this build because M6 is not implemented.</returns>
    <ExportAPI("--safe")>
    <Description("Run --safe mode: reject expressions that could trap. The M6 analysis is not implemented in this build; only syntax parsing runs and S0001 is reported.")>
    <Usage("axc --safe &lt;file.axm&gt;")>
    Public Function SafeCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError(cliArgs.OutputFormat, "<command-line>", "C0001", "missing input file", "usage: axc --safe <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim parsed = AxiomParser.Parse(source, file)
        Dim diags As New List(Of AxiomDiagnostic)()
        diags.AddRange(parsed.Diagnostics)
        Dim pos As New SourcePosition(1, 1, 0)
        diags.Add(New AxiomDiagnostic(file, "S0001", "error", New SourceSpan(pos, pos),
                                       "--safe trap-elimination analysis is not implemented in this build (M6); only syntax parsing was performed",
                                       "use --diags=json for syntax diagnostics; full --safe proof is planned for M6"))

        If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(JsonDebug.Envelope(False, file, diags,
                New KeyValuePair(Of String, Object)() {
                    New KeyValuePair(Of String, Object)("mode", "safe"),
                    New KeyValuePair(Of String, Object)("safe", False),
                    New KeyValuePair(Of String, Object)("implemented", False)
                }))
        Else
            For Each d In diags
                Console.Error.WriteLine(d.ToString())
            Next
        End If
        Return 1
    End Function

    ''' <summary>Parse an AXIOM file and emit textual LLVM IR (or write it with --out).</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 on success; 1 when lexing/parsing/IR generation fails.</returns>
    <ExportAPI("--ir")>
    <Description("Parse AXIOM, lower the AST to LLVM IR objects, and output textual LLVM IR.")>
    <Usage("axc --ir &lt;file.axm&gt; [--out &lt;file.ll&gt;] [--diags=json]")>
    Public Function IrCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "json", allowLeadingFormat:=True)
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError(cliArgs.OutputFormat, "<command-line>", "C0001", "missing input file", "usage: axc --ir <file.axm> [--out <file.ll>]")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim moduleName = Path.GetFileNameWithoutExtension(file)
        If String.IsNullOrWhiteSpace(moduleName) Then moduleName = "axiom_module"
        Dim irResult = AxiomLLVMCompiler.EmitIR(source, file, moduleName)
        If Not irResult.Success Then
            If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
                Console.WriteLine(JsonDebug.Envelope(False, file, irResult.Diagnostics))
            Else
                For Each d In irResult.Diagnostics
                    Console.Error.WriteLine(d.ToString())
                Next
            End If
            Return 1
        End If

        Dim outPath = cliArgs.GetOption("out")
        If Not String.IsNullOrWhiteSpace(outPath) Then
            Try
                Dim dir = Path.GetDirectoryName(Path.GetFullPath(outPath))
                If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)
                System.IO.File.WriteAllText(outPath, irResult.IRText, New UTF8Encoding(False))
            Catch ex As Exception
                Return EmitCliError(cliArgs.OutputFormat, outPath, "A0002", "unable to write IR file: " & ex.Message, "check the output path and permissions")
            End Try
        Else
            Console.Write(irResult.IRText)
        End If
        Return 0
    End Function

    ''' <summary>Alias for --ir.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code.</returns>
    <ExportAPI("--emit-ir")>
    <Description("Alias of --ir.")>
    <Usage("axc --emit-ir &lt;file.axm&gt; [--out &lt;file.ll&gt;]")>
    Public Function EmitIrCommand(args As CommandLine) As Integer
        Return IrCommand(args)
    End Function

    ''' <summary>Parse and compile an AXIOM source file to a native x64 executable with LLVM.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 when compilation succeeds; 1 on lexer/parser/IR/LLVM errors.</returns>
    <ExportAPI("build")>
    <Description("Parse AXIOM, lower to LLVM IR, emit .ll and compile/link to a native x86-64 executable using LLVM.")>
    <Usage("axc build &lt;file.axm&gt; [--out &lt;program.exe&gt;] [--ir-out &lt;file.ll&gt;] [--diags=json]")>
    Public Function BuildCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=True)
        Return RunBuildOrRunCommand(cliArgs, "build")
    End Function

    ''' <summary>Compile an AXIOM file with LLVM and run the resulting native executable.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>Exit code of the compiled program; 1 on compile/start failure.</returns>
    <ExportAPI("run")>
    <Description("Compile AXIOM to a native x86-64 executable with LLVM, then execute it and return its exit code.")>
    <Usage("axc run &lt;file.axm&gt; [--out &lt;program.exe&gt;] [--ir-out &lt;file.ll&gt;] [--diags=json]")>
    Public Function RunCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=True)
        Return RunBuildOrRunCommand(cliArgs, "run")
    End Function

    ''' <summary>Print the axc version.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0.</returns>
    <ExportAPI("--version")>
    <Description("Print the axc version and current compiler stage.")>
    <Usage("axc --version")>
    Public Function VersionCommand(args As CommandLine) As Integer
        Console.WriteLine("axc 0.3.0 (AXIOM parser + LLVM x64 backend + axproj library projects/VB interop)")
        Return 0
    End Function

    ''' <summary>Alias for --version.</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0.</returns>
    <ExportAPI("version")>
    <Description("Alias of --version.")>
    <Usage("axc version")>
    Public Function TextVersionCommand(args As CommandLine) As Integer
        Return VersionCommand(args)
    End Function

    ' -----------------------------------------------------------------
    ' Command implementations
    ' -----------------------------------------------------------------

    Private Function RunParseCommand(cliArgs As CliArgumentSet) As Integer
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError(cliArgs.OutputFormat, "<command-line>", "C0001", "missing input file",
                                "usage: axc --diags=json <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001",
                                "unable to read input file: " & readError,
                                "check that the path exists and is readable")
        End If

        Dim parsed = AxiomParser.Parse(source, file)
        If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(parsed.ToJson())
        Else
            For Each d In parsed.Diagnostics
                Console.Error.WriteLine(d.ToString())
            Next
            If Not parsed.HasErrors Then
                Console.WriteLine(file & ": ok (" & parsed.Program.Forms.Count & " forms, " & parsed.Tokens.Count & " tokens, 0 diagnostics)")
            End If
        End If
        If parsed.HasErrors Then Return 1
        Return 0
    End Function

    Private Function RunDebugCommand(cliArgs As CliArgumentSet, includeTokens As Boolean, includeAst As Boolean) As Integer
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError("json", "<command-line>", "C0001", "missing input file",
                                "usage: axc --ast <file.axm> or axc --debug <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError("json", file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim parsed = AxiomParser.Parse(source, file)
        Console.WriteLine(JsonDebug.WriteParseDebug(parsed, file, includeTokens, includeAst))
        If parsed.HasErrors Then Return 1
        Return 0
    End Function

    Private Function RunTokensCommand(cliArgs As CliArgumentSet) As Integer
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError("json", "<command-line>", "C0001", "missing input file", "usage: axc --tokens <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError("json", file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim lexed = AxiomLexer.Tokenize(source, file)
        Dim sb As New StringBuilder()
        sb.Append("{""ok"":").Append(If(lexed.HasErrors, "false", "true"))
        sb.Append(",""file"":").Append(JsonDebug.Quote(file))
        sb.Append(",""count"":").Append(lexed.Tokens.Count.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""diags"":").Append(JsonDebug.DiagnosticsArray(lexed.Diagnostics))
        sb.Append(",""tokens"":[")
        For i As Integer = 0 To lexed.Tokens.Count - 1
            If i > 0 Then sb.Append(",")
            sb.Append(JsonDebug.TokenJson(lexed.Tokens(i)))
        Next
        sb.Append("]}")
        Console.WriteLine(sb.ToString())
        If lexed.HasErrors Then Return 1
        Return 0
    End Function

    Private Function RunBuildOrRunCommand(cliArgs As CliArgumentSet, mode As String) As Integer
        Dim file = cliArgs.FirstFile()
        If String.IsNullOrWhiteSpace(file) Then
            Return EmitCliError(cliArgs.OutputFormat, "<command-line>", "C0001", "missing input file",
                                "usage: axc " & mode & " <file.axm|file.axproj>")
        End If

        If String.Equals(mode, "build", StringComparison.OrdinalIgnoreCase) AndAlso
           String.Equals(System.IO.Path.GetExtension(file), ".axproj", StringComparison.OrdinalIgnoreCase) Then
            Return RunProjectLibraryBuild(cliArgs, file)
        End If
        If String.Equals(mode, "run", StringComparison.OrdinalIgnoreCase) AndAlso
           String.Equals(System.IO.Path.GetExtension(file), ".axproj", StringComparison.OrdinalIgnoreCase) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "C0001", "project libraries cannot be executed directly",
                                "use 'axc build <project.axproj>' to produce the native DLL/.lib and VB.NET interop module")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim outPath = cliArgs.GetOption("out")
        Dim fullSource = System.IO.Path.GetFullPath(file)
        If String.IsNullOrWhiteSpace(outPath) Then
            If String.Equals(mode, "build", StringComparison.OrdinalIgnoreCase) Then
                outPath = System.IO.Path.ChangeExtension(fullSource, ".exe")
            Else
                Dim runDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "axc-run")
                outPath = System.IO.Path.Combine(runDir, System.IO.Path.GetFileNameWithoutExtension(fullSource) & ".exe")
            End If
        End If
        Dim irOut = cliArgs.GetOption("irout")

        Dim buildResult = AxiomLLVMCompiler.CompileToExecutable(source, file, outPath, irOut)
        If Not buildResult.Success Then
            WriteBuildFailure(cliArgs.OutputFormat, file, buildResult, mode)
            Return 1
        End If

        If String.Equals(mode, "build", StringComparison.OrdinalIgnoreCase) Then
            If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
                Console.WriteLine(JsonDebug.Envelope(True, file, buildResult.Diagnostics,
                    New KeyValuePair(Of String, Object)() {
                        New KeyValuePair(Of String, Object)("mode", "build"),
                        New KeyValuePair(Of String, Object)("output", buildResult.OutputFile),
                        New KeyValuePair(Of String, Object)("ir", buildResult.IrFile)
                    }))
            Else
                Console.WriteLine("build ok: " & file & " -> " & buildResult.OutputFile & " (IR: " & buildResult.IrFile & ")")
            End If
            Return 0
        End If

        Try
            Dim psi As New ProcessStartInfo With {
                .FileName = buildResult.OutputFile,
                .UseShellExecute = False
            }
            Using proc As Process = Process.Start(psi)
                If proc Is Nothing Then
                    Throw New InvalidOperationException("Process.Start returned no process")
                End If
                proc.WaitForExit()
                Return proc.ExitCode
            End Using
        Catch ex As Exception
            Dim pos As New SourcePosition(1, 1, 0)
            Dim diag As New AxiomDiagnostic(file, "R0001", "error", New SourceSpan(pos, pos),
                                            "failed to start compiled program '" & buildResult.OutputFile & "': " & ex.Message,
                                            "check that the output executable exists and is runnable")
            Dim diags As New List(Of AxiomDiagnostic)()
            diags.Add(diag)
            If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
                Console.WriteLine(JsonDebug.Envelope(False, file, diags,
                    New KeyValuePair(Of String, Object)() {
                        New KeyValuePair(Of String, Object)("mode", "run"),
                        New KeyValuePair(Of String, Object)("output", buildResult.OutputFile),
                        New KeyValuePair(Of String, Object)("ir", buildResult.IrFile)
                    }))
            Else
                For Each d In diags
                    Console.Error.WriteLine(d.ToString())
                Next
            End If
            Return 1
        End Try
    End Function

    Private Function RunProjectLibraryBuild(cliArgs As CliArgumentSet, projectFile As String) As Integer
        Dim result = AxiomProjectCompiler.CompileProject(projectFile)
        If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(BuildProjectJson(result))
        ElseIf result.Success Then
            If result.Project IsNot Nothing AndAlso result.Project.IsStaticLibrary Then
                Console.WriteLine("static library build ok: " & result.Project.Name & " (" & result.SourceFiles.Count & " sources)")
            Else
                Console.WriteLine("library build ok: " & result.Project.Name & " (" & result.SourceFiles.Count & " sources, " & result.ExportedFunctions.Count & " API functions)")
            End If
            If Not String.IsNullOrEmpty(result.DllFile) Then Console.WriteLine("  dll:     " & result.DllFile)
            Console.WriteLine("  lib:     " & result.StaticLibraryFile)
            Console.WriteLine("  obj:     " & result.ObjectFile)
            Console.WriteLine("  ir:      " & result.IrFile)
            If Not String.IsNullOrEmpty(result.InteropFile) Then Console.WriteLine("  interop: " & result.InteropFile)
            If Not String.IsNullOrEmpty(result.HeaderFile) Then Console.WriteLine("  header:  " & result.HeaderFile)
        Else
            For Each d In result.Diagnostics
                Console.Error.WriteLine(d.ToString())
            Next
        End If
        If result.Success Then Return 0
        Return 1
    End Function

    Private Function BuildProjectJson(result As AxiomProjectBuildResult) As String
        Dim sb As New System.Text.StringBuilder()
        sb.Append("{""ok"":").Append(If(result.Success, "true", "false"))
        Dim projectFile = If(result.Project IsNot Nothing AndAlso result.Project.ProjectFile IsNot Nothing, result.Project.ProjectFile, "")
        sb.Append(",""file"":").Append(JsonDebug.Quote(projectFile))
        Dim isStatic = (result.Project IsNot Nothing AndAlso result.Project.IsStaticLibrary)
        sb.Append(",""mode"":").Append(JsonDebug.Quote(If(isStatic, "staticlibrary", "library")))
        If result.Project IsNot Nothing Then
            sb.Append(",""project"":{")
            sb.Append("""name"":").Append(JsonDebug.Quote(result.Project.Name)).Append(",")
            sb.Append("""version"":").Append(JsonDebug.Quote(result.Project.Version)).Append(",")
            sb.Append("""description"":").Append(JsonDebug.Quote(result.Project.Description)).Append(",")
            sb.Append("""author"":").Append(JsonDebug.Quote(result.Project.Author)).Append(",")
            sb.Append("""outputType"":").Append(JsonDebug.Quote(result.Project.OutputType))
            sb.Append("}")
        End If
        sb.Append(",""sources"":[")
        If result.SourceFiles IsNot Nothing Then
            For i As Integer = 0 To result.SourceFiles.Count - 1
                If i > 0 Then sb.Append(",")
                sb.Append(JsonDebug.Quote(result.SourceFiles(i)))
            Next
        End If
        sb.Append("]")
        sb.Append(",""outputs"":{")
        sb.Append("""ir"":").Append(JsonDebug.Quote(If(result.IrFile, ""))).Append(",")
        sb.Append("""object"":").Append(JsonDebug.Quote(If(result.ObjectFile, ""))).Append(",")
        sb.Append("""staticLibrary"":").Append(JsonDebug.Quote(If(result.StaticLibraryFile, ""))).Append(",")
        sb.Append("""dll"":").Append(JsonDebug.Quote(If(result.DllFile, ""))).Append(",")
        sb.Append("""interopModule"":").Append(JsonDebug.Quote(If(result.InteropFile, ""))).Append(",")
        sb.Append("""header"":").Append(JsonDebug.Quote(If(result.HeaderFile, "")))
        sb.Append("}")
        sb.Append(",""exports"":[")
        If result.ExportedFunctions IsNot Nothing Then
            For i As Integer = 0 To result.ExportedFunctions.Count - 1
                If i > 0 Then sb.Append(",")
                Dim fn = result.ExportedFunctions(i)
                sb.Append("{""name"":").Append(JsonDebug.Quote(fn.Name))
                sb.Append(",""symbol"":").Append(JsonDebug.Quote(fn.SymbolName))
                sb.Append(",""returnType"":").Append(JsonDebug.Quote(fn.ReturnType.ToString()))
                sb.Append(",""parameters"":[")
                For j As Integer = 0 To fn.Parameters.Count - 1
                    If j > 0 Then sb.Append(",")
                    Dim p = fn.Parameters(j)
                    sb.Append("{""name"":").Append(JsonDebug.Quote(p.Name))
                    sb.Append(",""type"":").Append(JsonDebug.Quote(p.Type.ToString())).Append("}")
                Next
                sb.Append("]}")
            Next
        End If
        sb.Append("]")
        sb.Append(",""diags"":").Append(JsonDebug.DiagnosticsArray(result.Diagnostics))
        sb.Append("}")
        Return sb.ToString()
    End Function

    Private Sub WriteBuildFailure(format As String, file As String, buildResult As AxiomBuildResult, mode As String)
        If String.Equals(format, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(JsonDebug.Envelope(False, file, buildResult.Diagnostics,
                New KeyValuePair(Of String, Object)() {
                    New KeyValuePair(Of String, Object)("mode", mode),
                    New KeyValuePair(Of String, Object)("output", If(buildResult.OutputFile, "")),
                    New KeyValuePair(Of String, Object)("ir", If(buildResult.IrFile, ""))
                }))
        Else
            For Each d In buildResult.Diagnostics
                Console.Error.WriteLine(d.ToString())
            Next
        End If
    End Sub

    Private Function EmitCliError(format As String, file As String, code As String, message As String, hint As String) As Integer
        Dim bag As New DiagnosticBag(file)
        Dim pos As New SourcePosition(1, 1, 0)
        Dim span As New SourceSpan(pos, pos)
        bag.AddError(code, span, message, hint)
        If String.Equals(format, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(bag.ToJson())
        Else
            For Each d In bag.Items
                Console.Error.WriteLine(d.ToString())
            Next
        End If
        Return 1
    End Function

    Private Sub WriteDiagnosticsList(format As String, file As String, diags As IReadOnlyList(Of AxiomDiagnostic), ok As Boolean)
        If String.Equals(format, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(JsonDebug.Envelope(ok, file, diags))
        Else
            For Each d In diags
                Console.Error.WriteLine(d.ToString())
            Next
        End If
    End Sub

    Private Function TryReadSource(file As String, ByRef source As String, ByRef errorMessage As String) As Boolean
        Try
            source = System.IO.File.ReadAllText(file, Encoding.UTF8)
            Return True
        Catch ex As Exception
            source = Nothing
            errorMessage = ex.Message
            Return False
        End Try
    End Function

    Private Function DiagnosticCodesInvalidArg() As String
        Return "C0001"
    End Function

End Module
