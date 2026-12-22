Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>Result of compiling an *.axproj project into a native library and VB.NET interop module.</summary>
    Public NotInheritable Class AxiomProjectBuildResult
        Public Property Project As AxiomProject
        Public Property SourceFiles As IReadOnlyList(Of String)
        Public Property IrResult As AxiomIrResult
        Public Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)
        Public Property Success As Boolean
        Public Property OutputDirectory As String
        Public Property IrFile As String
        Public Property ObjectFile As String
        Public Property StaticLibraryFile As String
        Public Property DllFile As String
        Public Property InteropFile As String
        Public Property HeaderFile As String = String.Empty
        Public Property ExportedFunctions As IReadOnlyList(Of AxiomApiFunction)
        Public Property LlvmExitCode As Integer
        Public Property LlvmErrorText As String
    End Class

    ''' <summary>
    ''' Compiles an AXIOM project file (*.axproj):
    ''' discover *.axm sources -> parse/AST/IR objects -> LLVM IR text -> COFF object ->
    ''' static library (.lib) + native DLL for P/Invoke + generated VB.NET interop module,
    ''' or a static AXIOM library (.lib only) that other AXIOM projects can reference.
    ''' </summary>
    Public NotInheritable Class AxiomProjectCompiler

        Public Shared Function CompileProject(projectFile As String) As AxiomProjectBuildResult
            Return CompileProjectCore(projectFile, New HashSet(Of String)(StringComparer.OrdinalIgnoreCase))
        End Function

        Private Shared Function CompileProjectCore(projectFile As String, stack As HashSet(Of String)) As AxiomProjectBuildResult
            Dim loadResult = AxiomProjectLoader.LoadProject(projectFile)
            If Not loadResult.Success Then
                Return New AxiomProjectBuildResult With {
                    .Project = loadResult.Project,
                    .Diagnostics = loadResult.Diagnostics,
                    .Success = False,
                    .ExportedFunctions = New List(Of AxiomApiFunction)()
                }
            End If

            Dim project = loadResult.Project
            Dim allDiags As New List(Of AxiomDiagnostic)()
            allDiags.AddRange(loadResult.Diagnostics)

            Dim projectKey = Path.GetFullPath(project.ProjectFile)
            If stack.Contains(projectKey) Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectMetadataInvalid,
                                      "cyclic axproj reference detected: " & project.ProjectFile,
                                      "remove the circular 'references' entry between AXIOM projects"))
                Return Failure(project, allDiags, Nothing, Nothing)
            End If
            stack.Add(projectKey)
            Try
                Return CompileProjectInner(project, stack, allDiags)
            Finally
                stack.Remove(projectKey)
            End Try
        End Function

        Private Shared Function CompileProjectInner(project As AxiomProject, stack As HashSet(Of String), allDiags As List(Of AxiomDiagnostic)) As AxiomProjectBuildResult
            If Not String.Equals(project.TargetTriple, "x86_64-pc-windows-msvc", StringComparison.OrdinalIgnoreCase) Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectMetadataInvalid,
                                      "targetTriple '" & project.TargetTriple & "' is not supported by the current LLVM backend",
                                      "use ""x86_64-pc-windows-msvc"" (the LLVM wrapper targets x86-64 Windows)"))
                Return Failure(project, allDiags, Nothing, Nothing)
            End If

            Dim sourceBag As New DiagnosticBag(project.ProjectFile)
            Dim sourceFiles = AxiomProjectLoader.DiscoverSources(project, sourceBag)
            If sourceBag.HasErrors OrElse sourceFiles.Count = 0 Then
                allDiags.AddRange(sourceBag.Items)
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
            End If

            Dim units As New List(Of AxiomSourceUnit)()
            For Each sf In sourceFiles
                Try
                    Dim text = File.ReadAllText(sf.FullPath, Encoding.UTF8)
                    units.Add(New AxiomSourceUnit(sf.RelativePath, text))
                Catch ex As Exception
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                          "unable to read source file '" & sf.RelativePath & "': " & ex.Message,
                                          "check file permissions and encoding"))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End Try
            Next

            ' Resolve referenced static AXIOM libraries (build on demand + collect exported signatures).
            Dim referenceLibraries As New List(Of String)()
            Dim externalFunctions As New List(Of AxiomExternalFunction)()
            Dim externalNames As New HashSet(Of String)(StringComparer.Ordinal)
            For Each refEntry In project.References
                Dim refFull As String
                Try
                    refFull = project.ResolveProjectPath(refEntry)
                Catch ex As Exception
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectMetadataInvalid,
                                          "invalid reference path '" & refEntry & "': " & ex.Message,
                                          "use a path relative to the .axproj file, e.g. ""../../bcl/src/Csv/Csv.axproj"""))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End Try
                Dim refLoad = AxiomProjectLoader.LoadProject(refFull)
                If Not refLoad.Success Then
                    allDiags.AddRange(refLoad.Diagnostics)
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End If
                Dim refProject = refLoad.Project
                If Not refProject.IsStaticLibrary Then
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectMetadataInvalid,
                                          "referenced project '" & refFull & "' is not a static AXIOM library",
                                          "referenced projects must declare ""outputType"": ""staticLibrary"" (AXIOM-only static .lib)"))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End If

                Dim refBuild = EnsureReferenceBuilt(refProject, stack, allDiags)
                If refBuild Is Nothing OrElse Not refBuild.Success Then
                    If refBuild IsNot Nothing AndAlso refBuild.Diagnostics IsNot Nothing Then
                        For Each d In refBuild.Diagnostics
                            If Not allDiags.Contains(d) Then allDiags.Add(d)
                        Next
                    End If
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End If
                referenceLibraries.Add(Path.Combine(refProject.ResolveOutputDirectory(), refProject.OutputName & ".lib"))
                Dim visitedRefs As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                visitedRefs.Add(Path.GetFullPath(refFull))
                If Not CollectReferenceFunctions(refProject, externalFunctions, externalNames, allDiags, visitedRefs, True) Then
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), Nothing)
                End If
            Next

            Dim exportsFilter As IEnumerable(Of String) = Nothing
            If project.Exports.Count > 0 Then exportsFilter = project.Exports
            Dim moduleKind = If(project.IsStaticLibrary, AxiomModuleKind.StaticLibrary, AxiomModuleKind.Library)
            Dim irResult = AxiomLLVMCompiler.EmitIR(units, sourceFiles(0).RelativePath, project.Name, moduleKind, exportsFilter, externalFunctions)
            If irResult IsNot Nothing AndAlso irResult.Diagnostics IsNot Nothing Then allDiags.AddRange(irResult.Diagnostics)
            If Not irResult.Success Then
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult)
            End If

            Dim outDir As String
            Try
                outDir = project.ResolveOutputDirectory()
                Directory.CreateDirectory(outDir)
            Catch ex As Exception
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                      "unable to create output directory: " & ex.Message, "check the outputDirectory path and permissions"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult)
            End Try

            Dim baseName = project.OutputName
            Dim irFile = Path.Combine(outDir, baseName & ".ll")
            Dim objFile = Path.Combine(outDir, baseName & ".obj")
            Dim libFile = Path.Combine(outDir, baseName & ".lib")
            Dim dllFile = Path.Combine(outDir, baseName & ".dll")
            Dim interopFile As String = Nothing
            If project.GenerateInterop AndAlso Not project.IsStaticLibrary Then interopFile = project.ResolveInteropFile()
            Dim headerFile As String = Nothing
            If project.GenerateHeader AndAlso project.IsLibrary Then headerFile = project.ResolveHeaderFile()

            Try
                irResult.IRModule.Save(irFile)
            Catch ex As Exception
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                      "unable to write LLVM IR file '" & irFile & "': " & ex.Message, "check the output path and permissions"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
            End Try

            Dim llvmBinDir As String
            If String.IsNullOrWhiteSpace(project.LlvmBinDir) Then
                llvmBinDir = LLVMConfig.ResolveBinDir()
            Else
                llvmBinDir = project.ResolveProjectPath(project.LlvmBinDir)
            End If
            Dim options As New LLVMOptions With {
                .TargetTriple = project.TargetTriple,
                .LLVMBinDir = llvmBinDir,
                .TimeoutMs = 120000
            }

            ' 1) Emit the COFF object through LLVM-C.dll.
            Dim objTool = LLVMCompiler.CompileIR(irFile, objFile, options, LLVMOutputKind.ObjectFile)
            If Not objTool.Success Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      "LLVM object emission failed: " & ToolFailureText(objTool),
                                      "verify LLVM-C.dll/clang in " & llvmBinDir & " and the generated IR"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile, objTool.ExitCode, ToolFailureText(objTool))
            End If

            Dim runtimeError As String = Nothing
            Dim runtimeObject = AxiomRuntime.EnsureRuntimeObject(llvmBinDir, options.TimeoutMs, runtimeError)
            If runtimeObject Is Nothing Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      If(runtimeError, "AXIOM runtime compile failed"),
                                      "verify that clang.exe can compile the embedded AXIOM standard-library runtime"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
            End If

            Dim llvmLibExe = Path.Combine(llvmBinDir, "llvm-lib.exe")
            If Not File.Exists(llvmLibExe) Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      "llvm-lib.exe was not found in " & llvmBinDir, "set LLVM_BIN_DIR / llvmBinDir to a full LLVM x64 installation"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
            End If

            If project.IsStaticLibrary Then
                ' 2s) AXIOM static library: only the COFF archive (.lib) is produced; no DLL and no VB interop.
                Dim libArgsS As New List(Of String) From {"/nologo", "/out:" & libFile, objFile, runtimeObject}
                libArgsS.AddRange(referenceLibraries)
                Dim libRunS = RunTool(llvmLibExe, libArgsS.ToArray(), outDir, options.TimeoutMs)
                If Not libRunS.Success Then
                    Dim detailS = If(String.IsNullOrWhiteSpace(libRunS.ErrorMessage), libRunS.StdErr, libRunS.ErrorMessage)
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                          "static library creation failed (llvm-lib exit " & libRunS.ExitCode & "): " & detailS.Trim(),
                                          "check that llvm-lib.exe can write '" & libFile & "'"))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, Nothing, Nothing, libRunS.ExitCode, detailS)
                End If
                If headerFile IsNot Nothing Then
                    Dim headerError As String = Nothing
                    If Not TryWriteHeader(project, irResult.ExportedFunctions, headerFile, headerError) Then
                        allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                              "unable to write C/C++ header '" & headerFile & "': " & headerError,
                                              "check the headerFile setting and output directory permissions"))
                        Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, String.Empty, String.Empty)
                    End If
                End If
                Return New AxiomProjectBuildResult With {
                    .Project = project,
                    .SourceFiles = sourceFiles.Select(Function(s) s.RelativePath).ToList().AsReadOnly(),
                    .IrResult = irResult,
                    .Diagnostics = allDiags.AsReadOnly(),
                    .Success = True,
                    .OutputDirectory = outDir,
                    .IrFile = irFile,
                    .ObjectFile = objFile,
                    .StaticLibraryFile = libFile,
                    .DllFile = String.Empty,
                    .InteropFile = String.Empty,
                    .HeaderFile = If(headerFile, String.Empty),
                    .ExportedFunctions = irResult.ExportedFunctions,
                    .LlvmExitCode = 0,
                    .LlvmErrorText = String.Empty
                }
            End If

            ' 2) Link a native DLL from the object using clang -shared (honors dllexport directives in the object).
            Dim clangExe = Path.Combine(llvmBinDir, "clang.exe")
            If Not File.Exists(clangExe) Then
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      "clang.exe was not found in " & llvmBinDir, "set LLVM_BIN_DIR / llvmBinDir to a full LLVM x64 installation"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
            End If
            Dim clangArgs As New List(Of String) From {
                "-shared",
                "-o", dllFile,
                objFile,
                runtimeObject,
                "--target=" & project.TargetTriple
            }
            clangArgs.AddRange(referenceLibraries)
            Dim dllRun = RunTool(clangExe, clangArgs.ToArray(), outDir, options.TimeoutMs)
            If Not dllRun.Success Then
                Dim detail = If(String.IsNullOrWhiteSpace(dllRun.ErrorMessage), dllRun.StdErr, dllRun.ErrorMessage)
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      "DLL link failed (clang exit " & dllRun.ExitCode & "): " & detail.Trim(),
                                      "verify clang/lld-link and the MSVC CRT are available in " & llvmBinDir))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile, dllRun.ExitCode, detail)
            End If

            ' 3) Archive the object into a static COFF library (.lib) with llvm-lib.exe.
            Dim libArgs As New List(Of String) From {"/nologo", "/out:" & libFile, objFile, runtimeObject}
            libArgs.AddRange(referenceLibraries)
            Dim libRun = RunTool(llvmLibExe, libArgs.ToArray(), outDir, options.TimeoutMs)
            If Not libRun.Success Then
                Dim detail = If(String.IsNullOrWhiteSpace(libRun.ErrorMessage), libRun.StdErr, libRun.ErrorMessage)
                allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.LLVMCompileFailure,
                                      "static library creation failed (llvm-lib exit " & libRun.ExitCode & "): " & detail.Trim(),
                                      "check that llvm-lib.exe can write '" & libFile & "'"))
                Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile, libRun.ExitCode, detail)
            End If

            ' 4) Generate the VB.NET marshal interop module.
            If project.GenerateInterop Then
                Try
                    Dim interopCode = VbInteropGenerator.Generate(project, irResult.ExportedFunctions)
                    Dim interopDir = Path.GetDirectoryName(Path.GetFullPath(interopFile))
                    If Not String.IsNullOrEmpty(interopDir) AndAlso Not Directory.Exists(interopDir) Then Directory.CreateDirectory(interopDir)
                    File.WriteAllText(interopFile, interopCode, New UTF8Encoding(False))
                Catch ex As Exception
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                          "unable to write VB.NET interop module '" & interopFile & "': " & ex.Message,
                                          "check the interopFile/interopModule settings and permissions"))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
                End Try
            End If

            ' 5) Generate the C/C++ header for exported C ABI functions.
            If headerFile IsNot Nothing Then
                Dim headerError As String = Nothing
                If Not TryWriteHeader(project, irResult.ExportedFunctions, headerFile, headerError) Then
                    allDiags.Add(MakeDiag(project.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                          "unable to write C/C++ header '" & headerFile & "': " & headerError,
                                          "check the headerFile setting and output directory permissions"))
                    Return Failure(project, allDiags, sourceFiles.Select(Function(s) s.RelativePath).ToList(), irResult, outDir, irFile, objFile, libFile, dllFile, interopFile)
                End If
            End If

            Return New AxiomProjectBuildResult With {
                .Project = project,
                .SourceFiles = sourceFiles.Select(Function(s) s.RelativePath).ToList().AsReadOnly(),
                .IrResult = irResult,
                .Diagnostics = allDiags.AsReadOnly(),
                .Success = True,
                .OutputDirectory = outDir,
                .IrFile = irFile,
                .ObjectFile = objFile,
                .StaticLibraryFile = libFile,
                .DllFile = dllFile,
                .InteropFile = If(interopFile, String.Empty),
                .HeaderFile = If(headerFile, String.Empty),
                .ExportedFunctions = irResult.ExportedFunctions,
                .LlvmExitCode = 0,
                .LlvmErrorText = String.Empty
            }
        End Function

        Private Shared Function TryWriteHeader(project As AxiomProject, functions As IReadOnlyList(Of AxiomApiFunction), headerFile As String, ByRef errorText As String) As Boolean
            Try
                Dim headerCode = CHeaderGenerator.Generate(project, functions)
                Dim headerDir = Path.GetDirectoryName(Path.GetFullPath(headerFile))
                If Not String.IsNullOrEmpty(headerDir) AndAlso Not Directory.Exists(headerDir) Then Directory.CreateDirectory(headerDir)
                File.WriteAllText(headerFile, headerCode, New UTF8Encoding(False))
                Return True
            Catch ex As Exception
                errorText = ex.Message
                Return False
            End Try
        End Function

        Private Shared Function EnsureReferenceBuilt(refProject As AxiomProject, stack As HashSet(Of String), allDiags As List(Of AxiomDiagnostic)) As AxiomProjectBuildResult
            Dim libFile = Path.Combine(refProject.ResolveOutputDirectory(), refProject.OutputName & ".lib")
            If File.Exists(libFile) AndAlso Not IsReferenceStale(refProject, libFile) Then
                Return New AxiomProjectBuildResult With {
                    .Project = refProject,
                    .Success = True,
                    .StaticLibraryFile = libFile,
                    .Diagnostics = New List(Of AxiomDiagnostic)()
                }
            End If
            Dim res = CompileProjectCore(refProject.ProjectFile, stack)
            If res IsNot Nothing AndAlso res.Diagnostics IsNot Nothing Then
                For Each d In res.Diagnostics
                    If Not allDiags.Contains(d) Then allDiags.Add(d)
                Next
            End If
            Return res
        End Function

        Private Shared Function IsReferenceStale(refProject As AxiomProject, libFile As String) As Boolean
            Try
                Dim libTime = File.GetLastWriteTimeUtc(libFile)
                If File.GetLastWriteTimeUtc(refProject.ProjectFile) > libTime Then Return True
                Dim bag As New DiagnosticBag(refProject.ProjectFile)
                Dim sources = AxiomProjectLoader.DiscoverSources(refProject, bag)
                For Each sf In sources
                    If File.GetLastWriteTimeUtc(sf.FullPath) > libTime Then Return True
                Next
            Catch
                Return True
            End Try
            Return False
        End Function

        Private Shared Function CollectReferenceFunctions(refProject As AxiomProject, externalFunctions As List(Of AxiomExternalFunction), externalNames As HashSet(Of String),
                                                          allDiags As List(Of AxiomDiagnostic), visitedRefs As HashSet(Of String), isDirect As Boolean) As Boolean
            Dim bag As New DiagnosticBag(refProject.ProjectFile)
            Dim sources = AxiomProjectLoader.DiscoverSources(refProject, bag)
            If bag.HasErrors OrElse sources.Count = 0 Then
                allDiags.AddRange(bag.Items)
                Return False
            End If
            Dim exportFilter As HashSet(Of String) = Nothing
            If refProject.Exports.Count > 0 Then
                exportFilter = New HashSet(Of String)(refProject.Exports, StringComparer.Ordinal)
            End If
            For Each sf In sources
                Dim text As String
                Try
                    text = File.ReadAllText(sf.FullPath, Encoding.UTF8)
                Catch ex As Exception
                    allDiags.Add(MakeDiag(refProject.ProjectFile, DiagnosticCodes.ProjectIoFailure,
                                          "unable to read referenced source '" & sf.RelativePath & "': " & ex.Message, Nothing))
                    Return False
                End Try
                Dim parsed = AxiomParser.Parse(text, sf.RelativePath)
                If parsed.HasErrors Then
                    allDiags.AddRange(parsed.Diagnostics)
                    Return False
                End If
                If Not CollectReferenceDefns(parsed.Program.Forms, exportFilter, sf.RelativePath, externalFunctions, externalNames, allDiags) Then Return False
            Next
            ' Transitively expose exported functions of projects referenced by this library (BCL layering),
            ' so a referencing project only needs to list the top-level BCL project.
            For Each depEntry In refProject.References
                Dim depFull As String
                Try
                    depFull = refProject.ResolveProjectPath(depEntry)
                Catch ex As Exception
                    allDiags.Add(MakeDiag(refProject.ProjectFile, DiagnosticCodes.ProjectMetadataInvalid,
                                          "invalid transitive reference '" & depEntry & "' in '" & refProject.Name & "': " & ex.Message, Nothing))
                    Return False
                End Try
                Dim depKey = Path.GetFullPath(depFull)
                If Not visitedRefs.Add(depKey) Then Continue For
                Dim depLoad = AxiomProjectLoader.LoadProject(depFull)
                If Not depLoad.Success Then
                    allDiags.AddRange(depLoad.Diagnostics)
                    Return False
                End If
                If Not CollectReferenceFunctions(depLoad.Project, externalFunctions, externalNames, allDiags, visitedRefs, False) Then Return False
            Next
            Return True
        End Function

        Private Shared Function CollectReferenceDefns(forms As IEnumerable(Of AstNode), exportFilter As HashSet(Of String), sourceFile As String,
                                                      externalFunctions As List(Of AxiomExternalFunction), externalNames As HashSet(Of String), allDiags As List(Of AxiomDiagnostic)) As Boolean
            For Each form In forms
                Dim modDecl = TryCast(form, ModuleDeclaration)
                If modDecl IsNot Nothing Then
                    If Not CollectReferenceDefns(modDecl.Forms, exportFilter, sourceFile, externalFunctions, externalNames, allDiags) Then Return False
                    Continue For
                End If
                Dim defn = TryCast(form, DefnDeclaration)
                If defn Is Nothing Then Continue For
                If exportFilter IsNot Nothing AndAlso Not exportFilter.Contains(defn.Name) Then Continue For
                If Not externalNames.Add(defn.Name) Then
                    allDiags.Add(MakeDiag(sourceFile, DiagnosticCodes.ProjectMetadataInvalid,
                                          "duplicate referenced function '" & defn.Name & "'",
                                          "referenced AXIOM libraries must export distinct function names"))
                    Return False
                End If
                externalFunctions.Add(New AxiomExternalFunction(defn.Name, sourceFile, defn))
            Next
            Return True
        End Function

        Private Shared Function Failure(project As AxiomProject, diags As List(Of AxiomDiagnostic), sourceFiles As IReadOnlyList(Of String),
                                        irResult As AxiomIrResult, Optional outDir As String = Nothing, Optional irFile As String = Nothing,
                                        Optional objFile As String = Nothing, Optional libFile As String = Nothing, Optional dllFile As String = Nothing,
                                        Optional interopFile As String = Nothing, Optional llvmExitCode As Integer = -1, Optional llvmError As String = "") As AxiomProjectBuildResult
            Dim exported As IReadOnlyList(Of AxiomApiFunction) = If(irResult IsNot Nothing AndAlso irResult.ExportedFunctions IsNot Nothing,
                                                                  irResult.ExportedFunctions, CType(New List(Of AxiomApiFunction)(), IReadOnlyList(Of AxiomApiFunction)))
            Return New AxiomProjectBuildResult With {
                .Project = project,
                .SourceFiles = If(sourceFiles, New List(Of String)()),
                .IrResult = irResult,
                .Diagnostics = diags.AsReadOnly(),
                .Success = False,
                .OutputDirectory = outDir,
                .IrFile = irFile,
                .ObjectFile = objFile,
                .StaticLibraryFile = libFile,
                .DllFile = dllFile,
                .InteropFile = interopFile,
                .ExportedFunctions = exported,
                .LlvmExitCode = llvmExitCode,
                .LlvmErrorText = If(llvmError, String.Empty)
            }
        End Function

        Private Shared Function MakeDiag(fileName As String, code As String, message As String, hint As String) As AxiomDiagnostic
            Dim pos As New SourcePosition(1, 1, 0)
            Return New AxiomDiagnostic(fileName, code, "error", New SourceSpan(pos, pos), message, hint)
        End Function

        Private Shared Function ToolFailureText(tool As LLVMToolResult) As String
            If tool Is Nothing Then Return "unknown LLVM error"
            Dim detail = If(String.IsNullOrWhiteSpace(tool.ErrorMessage), tool.StandardError, tool.ErrorMessage)
            If String.IsNullOrWhiteSpace(detail) Then detail = tool.StandardOutput
            If String.IsNullOrWhiteSpace(detail) Then detail = "exit code " & tool.ExitCode.ToString()
            Return detail.Trim()
        End Function

        Private NotInheritable Class ToolRun
            Public Property Success As Boolean
            Public Property ExitCode As Integer
            Public Property StdOut As String = String.Empty
            Public Property StdErr As String = String.Empty
            Public Property ErrorMessage As String = String.Empty
        End Class

        Private Shared Function RunTool(exe As String, args As String(), workDir As String, timeoutMs As Integer) As ToolRun
            Dim result As New ToolRun()
            Try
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

                Using proc As Process = Process.Start(psi)
                    If proc Is Nothing Then
                        result.ErrorMessage = "failed to start process " & exe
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
                            result.ErrorMessage = "tool timed out after " & timeoutMs & " ms: " & exe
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
                result.Success = False
                result.ExitCode = -1
                result.ErrorMessage = ex.Message
            End Try
            Return result
        End Function

    End Class

End Namespace
