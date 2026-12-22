Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>
    ''' AXIOM -&gt; LLVM IR object model -&gt; IR text -&gt; native x64 executable pipeline.
    ''' Uses the LLVM wrapper in VisualStudio.NET5.vbproj (IRModule, IRFunction,
    ''' IR instructions, LLVMCompiler and the LLVM-C.dll / clang toolchain).
    ''' </summary>
    Public NotInheritable Class AxiomLLVMCompiler

        ''' <summary>Parse AXIOM source and lower the AST to the managed LLVM IR object model.</summary>
        Public Shared Function EmitIR(source As String, fileName As String, Optional moduleName As String = "axiom_module") As AxiomIrResult
            Return EmitIR(New AxiomSourceUnit() {New AxiomSourceUnit(fileName, source)}, fileName, moduleName, AxiomModuleKind.Executable, Nothing)
        End Function

        ''' <summary>
        ''' Parse multiple AXIOM source files into one program and lower them to one LLVM IR module.
        ''' In library mode all top-level defn functions (or the export filter) are exported with C ABI.
        ''' </summary>
        Public Shared Function EmitIR(units As IEnumerable(Of AxiomSourceUnit), fallbackFileName As String, Optional moduleName As String = "axiom_module",
                                      Optional moduleKind As AxiomModuleKind = AxiomModuleKind.Executable,
                                      Optional exportNames As IEnumerable(Of String) = Nothing,
                                      Optional externalFunctions As IEnumerable(Of AxiomExternalFunction) = Nothing) As AxiomIrResult
            Dim unitList = If(units, Enumerable.Empty(Of AxiomSourceUnit)()).ToList()
            If unitList.Count = 0 Then
                Dim pos As New SourcePosition(1, 1, 0)
                Dim diag As New AxiomDiagnostic(fallbackFileName, DiagnosticCodes.IRCompileFailure, "error", New SourceSpan(pos, pos),
                                                 "no AXIOM source files were supplied to the LLVM backend", "add at least one .axm source file")
                Return New AxiomIrResult(False, Nothing, New List(Of AxiomDiagnostic)() From {diag}, Nothing, Nothing)
            End If

            Dim parsedUnits As New List(Of KeyValuePair(Of String, ProgramNode))()
            Dim parseDiagnostics As New List(Of AxiomDiagnostic)()
            Dim parseFailed As Boolean = False
            For Each unit In unitList
                Dim fileName = If(String.IsNullOrWhiteSpace(unit.FileName), fallbackFileName, unit.FileName)
                Dim parsed = AxiomParser.Parse(unit.SourceText, fileName)
                If parsed.HasErrors Then parseFailed = True
                parseDiagnostics.AddRange(parsed.Diagnostics)
                parsedUnits.Add(New KeyValuePair(Of String, ProgramNode)(fileName, parsed.Program))
            Next

            Dim firstProgram = parsedUnits(0).Value
            If parseFailed Then
                Return New AxiomIrResult(False, firstProgram, parseDiagnostics, Nothing, Nothing)
            End If

            Dim firstFile = parsedUnits(0).Key
            Dim bag As New DiagnosticBag(firstFile)
            Try
                Dim generator As New LlvmIRGenerator(parsedUnits, bag, moduleName, moduleKind, exportNames, externalFunctions)
                Dim irModule = generator.Generate()
                Dim irText = irModule.ToString()
                Return New AxiomIrResult(True, firstProgram, Combine(parseDiagnostics, bag.Items), irModule, irText, generator.ExportedFunctions)
            Catch ex As AxiomCompileException
                Dim fileForDiag = If(String.IsNullOrWhiteSpace(ex.FileName), firstFile, ex.FileName)
                Dim exBag As New DiagnosticBag(fileForDiag)
                exBag.AddError(ex.Code, ex.Span, ex.Message, ex.Hint)
                Return New AxiomIrResult(False, firstProgram, Combine(parseDiagnostics, exBag.Items), Nothing, Nothing)
            Catch ex As Exception
                bag.AddError(DiagnosticCodes.IRCompileFailure, DummySpan(), "LLVM IR generation failed: " & ex.Message,
                             "this is an internal LLVM backend error; inspect --ast output and report the unsupported construct")
                Return New AxiomIrResult(False, firstProgram, Combine(parseDiagnostics, bag.Items), Nothing, Nothing)
            End Try
        End Function

        ''' <summary>
        ''' Parse AXIOM source, generate IR objects and textual IR, save the .ll file, then
        ''' compile/link it to a native x86-64 executable through the LLVM toolchain.
        ''' </summary>
        ''' <param name="source">AXIOM source text.</param>
        ''' <param name="fileName">Source file name/path used in diagnostics and source_filename.</param>
        ''' <param name="outputFile">Destination executable path (.exe).</param>
        ''' <param name="irFile">Optional destination .ll path; defaults to the output path with .ll extension.</param>
        ''' <param name="llvmBinDir">Optional LLVM bin directory override (contains LLVM-C.dll and clang.exe).</param>
        Public Shared Function CompileToExecutable(source As String, fileName As String, outputFile As String,
                                                   Optional irFile As String = Nothing,
                                                   Optional llvmBinDir As String = Nothing) As AxiomBuildResult
            If String.IsNullOrWhiteSpace(outputFile) Then
                outputFile = Path.ChangeExtension(Path.GetFullPath(fileName), ".exe")
            Else
                outputFile = Path.GetFullPath(outputFile)
            End If
            If String.IsNullOrWhiteSpace(irFile) Then
                irFile = Path.ChangeExtension(outputFile, ".ll")
            Else
                irFile = Path.GetFullPath(irFile)
            End If

            Dim moduleName = Path.GetFileNameWithoutExtension(If(String.IsNullOrWhiteSpace(fileName), "axiom_program", fileName))
            If String.IsNullOrWhiteSpace(moduleName) Then moduleName = "axiom_program"
            Dim irResult = EmitIR(source, fileName, moduleName)
            If Not irResult.Success Then
                Return New AxiomBuildResult(irResult, False, outputFile, irFile, irResult.Diagnostics, -1, "IR generation failed")
            End If

            Try
                EnsureParentDirectory(irFile)
                irResult.IRModule.Save(irFile)
            Catch ex As Exception
                Dim diags = AppendDiagnostic(irResult.Diagnostics, fileName, DiagnosticCodes.LLVMCompileFailure,
                                             "unable to write LLVM IR file '" & irFile & "': " & ex.Message,
                                             "check the output path and write permissions")
                Return New AxiomBuildResult(irResult, False, outputFile, irFile, diags, -1, ex.Message)
            End Try

            Try
                EnsureParentDirectory(outputFile)
                Dim options As New LLVMOptions With {
                    .TargetTriple = "x86_64-pc-windows-msvc",
                    .TimeoutMs = 120000
                }
                If Not String.IsNullOrWhiteSpace(llvmBinDir) Then
                    options.LLVMBinDir = llvmBinDir
                Else
                    options.LLVMBinDir = LLVMConfig.ResolveBinDir()
                End If
                Dim binDir = options.LLVMBinDir

                Dim objectFile = Path.ChangeExtension(outputFile, ".obj")
                Dim objTool = LLVMCompiler.CompileIR(irFile, objectFile, options, LLVMOutputKind.ObjectFile)
                If Not objTool.Success Then
                    Dim detailObj = If(String.IsNullOrWhiteSpace(objTool.ErrorMessage), objTool.StandardError, objTool.ErrorMessage)
                    If String.IsNullOrWhiteSpace(detailObj) Then detailObj = objTool.StandardOutput
                    If String.IsNullOrWhiteSpace(detailObj) Then detailObj = "LLVM object emission failed without diagnostics"
                    Dim failedObjDiags = AppendDiagnostic(irResult.Diagnostics, fileName, DiagnosticCodes.LLVMCompileFailure,
                                                          "LLVM object emission failed (exit " & objTool.ExitCode & "): " & detailObj.Trim(),
                                                          "verify that LLVM-C.dll and clang.exe in " & binDir & " match the process architecture")
                    Return New AxiomBuildResult(irResult, False, outputFile, irFile, failedObjDiags, objTool.ExitCode, detailObj.Trim())
                End If

                Dim rtError As String = Nothing
                Dim runtimeObject = AxiomRuntime.EnsureRuntimeObject(binDir, options.TimeoutMs, rtError)
                If runtimeObject Is Nothing Then
                    Dim rtDiags = AppendDiagnostic(irResult.Diagnostics, fileName, DiagnosticCodes.LLVMCompileFailure,
                                                   rtError, "verify that clang.exe can compile the embedded AXIOM standard-library runtime")
                    Return New AxiomBuildResult(irResult, False, outputFile, irFile, rtDiags, -1, If(rtError, "runtime compile failed"))
                End If

                Dim clangExe = Path.Combine(binDir, "clang.exe")
                Dim link = RunLinkTool(clangExe, New String() {objectFile, runtimeObject, "-o", outputFile, "--target=x86_64-pc-windows-msvc"},
                                       Path.GetDirectoryName(outputFile), options.TimeoutMs)
                If link.Success Then
                    Return New AxiomBuildResult(irResult, True, outputFile, irFile, irResult.Diagnostics, 0, String.Empty)
                End If

                Dim detail = If(String.IsNullOrWhiteSpace(link.ErrorMessage), link.StdErr, link.ErrorMessage)
                If String.IsNullOrWhiteSpace(detail) Then detail = link.StdOut
                If String.IsNullOrWhiteSpace(detail) Then detail = "LLVM compilation failed without diagnostics"
                detail = detail.Trim()
                Dim failedDiags = AppendDiagnostic(irResult.Diagnostics, fileName, DiagnosticCodes.LLVMCompileFailure,
                                                   "LLVM compilation/link failed (exit " & link.ExitCode & "): " & detail,
                                                   "verify that LLVM-C.dll and clang.exe in " & LLVMConfig.ResolveBinDir() & " match the process architecture")
                Return New AxiomBuildResult(irResult, False, outputFile, irFile, failedDiags, link.ExitCode, detail)
            Catch ex As Exception
                Dim diags = AppendDiagnostic(irResult.Diagnostics, fileName, DiagnosticCodes.LLVMCompileFailure,
                                             "LLVM compilation failed: " & ex.Message,
                                             "set LLVM_BIN_DIR or llvmBinDir to a matching x64 LLVM installation")
                Return New AxiomBuildResult(irResult, False, outputFile, irFile, diags, -1, ex.Message)
            End Try
        End Function

        Private NotInheritable Class LinkToolResult
            Public Property Success As Boolean
            Public Property ExitCode As Integer
            Public Property StdOut As String = String.Empty
            Public Property StdErr As String = String.Empty
            Public Property ErrorMessage As String = String.Empty
        End Class

        Private Shared Function RunLinkTool(exe As String, args As String(), workDir As String, timeoutMs As Integer) As LinkToolResult
            Dim result As New LinkToolResult()
            Try
                If Not File.Exists(exe) Then
                    result.ErrorMessage = "clang.exe was not found at " & exe
                    result.ExitCode = -1
                    Return result
                End If
                Dim psi As New ProcessStartInfo With {
                    .FileName = exe,
                    .UseShellExecute = False,
                    .RedirectStandardOutput = True,
                    .RedirectStandardError = True,
                    .CreateNoWindow = True
                }
                If Not String.IsNullOrWhiteSpace(workDir) AndAlso Directory.Exists(workDir) Then psi.WorkingDirectory = workDir
                For Each arg In args
                    psi.ArgumentList.Add(arg)
                Next
                Using proc = Process.Start(psi)
                    If proc Is Nothing Then
                        result.ErrorMessage = "failed to start " & exe
                        Return result
                    End If
                    Dim outTask = proc.StandardOutput.ReadToEndAsync()
                    Dim errTask = proc.StandardError.ReadToEndAsync()
                    If timeoutMs > 0 Then
                        If Not proc.WaitForExit(timeoutMs) Then
                            Try
                                proc.Kill(True)
                            Catch
                            End Try
                            result.ExitCode = -1
                            result.ErrorMessage = "link tool timed out: " & exe
                            Return result
                        End If
                    Else
                        proc.WaitForExit()
                    End If
                    result.StdOut = outTask.GetAwaiter().GetResult()
                    result.StdErr = errTask.GetAwaiter().GetResult()
                    result.ExitCode = proc.ExitCode
                    result.Success = proc.ExitCode = 0
                End Using
            Catch ex As Exception
                result.ExitCode = -1
                result.ErrorMessage = ex.Message
            End Try
            Return result
        End Function

        ''' <summary>Optional LLVM bin directory used by the default compiler pipeline.</summary>
        Public Shared ReadOnly Property DefaultLlvmBinDir As String
            Get
                Return LLVMConfig.ResolveBinDir()
            End Get
        End Property

        Private Shared Function Combine(parseDiagnostics As IEnumerable(Of AxiomDiagnostic), irDiagnostics As IEnumerable(Of AxiomDiagnostic)) As IReadOnlyList(Of AxiomDiagnostic)
            Dim list As New List(Of AxiomDiagnostic)()
            If parseDiagnostics IsNot Nothing Then list.AddRange(parseDiagnostics)
            If irDiagnostics IsNot Nothing Then list.AddRange(irDiagnostics)
            Return list
        End Function

        Private Shared Function AppendDiagnostic(source As IEnumerable(Of AxiomDiagnostic), fileName As String, code As String, message As String, hint As String) As IReadOnlyList(Of AxiomDiagnostic)
            Dim list As New List(Of AxiomDiagnostic)()
            If source IsNot Nothing Then list.AddRange(source)
            list.Add(New AxiomDiagnostic(fileName, code, "error", DummySpan(), message, hint))
            Return list
        End Function

        Private Shared Function DummySpan() As SourceSpan
            Dim pos As New SourcePosition(1, 1, 0)
            Return New SourceSpan(pos, pos)
        End Function

        Private Shared Sub EnsureParentDirectory(filePath As String)
            Dim dir = Path.GetDirectoryName(Path.GetFullPath(filePath))
            If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then
                Directory.CreateDirectory(dir)
            End If
        End Sub

    End Class

End Namespace
