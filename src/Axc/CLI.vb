Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports Axiom.Syntax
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

    ''' <summary>Parse a file and report build status (backend compilation is not implemented yet).</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>0 when parsing succeeds; 1 on parse errors.</returns>
    <ExportAPI("build")>
    <Description("Parse an AXIOM source file and report build diagnostics (code generation is a later milestone).")>
    <Usage("axc build &lt;file.axm&gt; [--diags=json]")>
    Public Function BuildCommand(args As CommandLine) As Integer
        Dim cliArgs = CliArgumentParser.Parse(args, "text", allowLeadingFormat:=True)
        Return RunBuildOrRunCommand(cliArgs, "build")
    End Function

    ''' <summary>Parse and run an AXIOM file (evaluation is not implemented yet).</summary>
    ''' <param name="args">Framework command line container.</param>
    ''' <returns>1 on parse errors; 2 when parsing succeeds but execution is unavailable.</returns>
    <ExportAPI("run")>
    <Description("Parse and run an AXIOM source file (interpreter/evaluator M3 is not implemented in this build).")>
    <Usage("axc run &lt;file.axm&gt; [--diags=json]")>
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
        Console.WriteLine("axc 0.1.0 (AXIOM M1 parser: lexer + S-expression reader + AST, structured diagnostics)")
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
                                "usage: axc " & mode & " <file.axm>")
        End If

        Dim source As String = Nothing
        Dim readError As String = Nothing
        If Not TryReadSource(file, source, readError) Then
            Return EmitCliError(cliArgs.OutputFormat, file, "A0001", "unable to read input file: " & readError, "check that the path exists and is readable")
        End If

        Dim parsed = AxiomParser.Parse(source, file)
        If parsed.HasErrors Then
            If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
                Console.WriteLine(parsed.ToJson())
            Else
                For Each d In parsed.Diagnostics
                    Console.Error.WriteLine(d.ToString())
                Next
            End If
            Return 1
        End If

        If String.Equals(mode, "build", StringComparison.OrdinalIgnoreCase) Then
            If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
                Console.WriteLine(JsonDebug.Envelope(True, file, parsed.Diagnostics,
                    New KeyValuePair(Of String, Object)() {
                        New KeyValuePair(Of String, Object)("mode", "build"),
                        New KeyValuePair(Of String, Object)("forms", parsed.Program.Forms.Count),
                        New KeyValuePair(Of String, Object)("tokens", parsed.Tokens.Count)
                    }))
            Else
                Console.WriteLine("build ok: " & file & " (" & parsed.Program.Forms.Count & " forms, " & parsed.Tokens.Count & " tokens)")
            End If
            Return 0
        End If

        Dim runDiag As New AxiomDiagnostic(file, "R0001", "error",
                                           New SourceSpan(New SourcePosition(1, 1, 0), New SourcePosition(1, 1, 0)),
                                           "axc run: parsing succeeded, but evaluation is not implemented in this build (M3 pending)",
                                           "use --diags=json or --ast to inspect the parsed program; execution is a later milestone")
        Dim diags As New List(Of AxiomDiagnostic)()
        diags.AddRange(parsed.Diagnostics)
        diags.Add(runDiag)
        If String.Equals(cliArgs.OutputFormat, "json", StringComparison.OrdinalIgnoreCase) Then
            Console.WriteLine(JsonDebug.Envelope(False, file, diags,
                New KeyValuePair(Of String, Object)() {
                    New KeyValuePair(Of String, Object)("mode", "run"),
                    New KeyValuePair(Of String, Object)("implemented", False)
                }))
        Else
            For Each d In diags
                Console.Error.WriteLine(d.ToString())
            Next
        End If
        Return 2
    End Function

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
