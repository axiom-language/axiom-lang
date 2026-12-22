Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>Deserialized AXIOM project file (*.axproj, JSON).</summary>
    Public NotInheritable Class AxiomProject
        Public Property ProjectFile As String = String.Empty
        Public Property ProjectDirectory As String = String.Empty
        Public Property Name As String = String.Empty
        Public Property Version As String = "1.0.0"
        Public Property Description As String = String.Empty
        Public Property Author As String = String.Empty
        Public Property OutputType As String = "library"
        Public Property OutputName As String = String.Empty
        Public Property OutputDirectory As String = "bin"
        Public Property RootNamespace As String = String.Empty
        Public Property InteropModule As String = String.Empty
        Public Property InteropFile As String = String.Empty
        Public Property GenerateInterop As Boolean = True
        ''' <summary>Generate a C/C++ header for exported functions (default true for library/staticLibrary projects).</summary>
        Public Property GenerateHeader As Boolean = True
        Public Property HeaderFile As String = String.Empty
        Public Property TargetTriple As String = "x86_64-pc-windows-msvc"
        Public Property LlvmBinDir As String = Nothing
        Public Property Sources As New List(Of String)()
        Public Property Excludes As New List(Of String)()
        Public Property Exports As New List(Of String)()
        Public Property References As New List(Of String)()

        Public ReadOnly Property IsStaticLibrary As Boolean
            Get
                Return String.Equals(OutputType, "staticlibrary", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property IsLibrary As Boolean
            Get
                Return String.Equals(OutputType, "library", StringComparison.OrdinalIgnoreCase) OrElse IsStaticLibrary
            End Get
        End Property

        Public Function ResolveProjectPath(relativeOrAbsolute As String) As String
            If String.IsNullOrWhiteSpace(relativeOrAbsolute) Then relativeOrAbsolute = "."
            If Path.IsPathRooted(relativeOrAbsolute) Then Return Path.GetFullPath(relativeOrAbsolute)
            Return Path.GetFullPath(Path.Combine(ProjectDirectory, relativeOrAbsolute))
        End Function

        Public Function ResolveOutputDirectory() As String
            Return ResolveProjectPath(OutputDirectory)
        End Function

        Public Function ResolveInteropFile() As String
            If Not String.IsNullOrWhiteSpace(InteropFile) Then Return ResolveProjectPath(InteropFile)
            Return Path.Combine(ResolveOutputDirectory(), InteropModule & ".vb")
        End Function

        Public Function ResolveHeaderFile() As String
            If Not String.IsNullOrWhiteSpace(HeaderFile) Then Return ResolveProjectPath(HeaderFile)
            Return Path.Combine(ResolveOutputDirectory(), OutputName & ".h")
        End Function

        Public Function GetDllFileName() As String
            Return OutputName & ".dll"
        End Function
    End Class

    Public NotInheritable Class AxiomProjectLoadResult
        Public ReadOnly Property Project As AxiomProject
        Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)

        Public Sub New(project As AxiomProject, diagnostics As IReadOnlyList(Of AxiomDiagnostic))
            Me.Project = project
            Me.Diagnostics = diagnostics
        End Sub

        Public ReadOnly Property Success As Boolean
            Get
                If Project Is Nothing Then Return False
                For Each d In Diagnostics
                    If String.Equals(d.Severity, "error", StringComparison.OrdinalIgnoreCase) Then Return False
                Next
                Return True
            End Get
        End Property
    End Class

    Public NotInheritable Class AxiomProjectSourceFile
        Public ReadOnly Property FullPath As String
        Public ReadOnly Property RelativePath As String

        Public Sub New(fullPath As String, relativePath As String)
            Me.FullPath = fullPath
            Me.RelativePath = relativePath
        End Sub
    End Class

    ''' <summary>Loads *.axproj JSON files and discovers .axm source files using vbproj-like default globbing.</summary>
    Public Module AxiomProjectLoader
        Private ReadOnly VbProjectDefaults As String() = {"**/*.axm"}
        Private ReadOnly VbTrue As Boolean = True

        Public Function LoadProject(projectFile As String) As AxiomProjectLoadResult
            Dim bag As New DiagnosticBag(projectFile)
            If String.IsNullOrWhiteSpace(projectFile) Then
                bag.AddError(DiagnosticCodes.ProjectIoFailure, DummySpan(), "project file path is empty", "pass a *.axproj path")
                Return New AxiomProjectLoadResult(Nothing, bag.Items)
            End If

            Dim fullPath As String
            Try
                fullPath = Path.GetFullPath(projectFile)
            Catch ex As Exception
                bag.AddError(DiagnosticCodes.ProjectIoFailure, DummySpan(), "invalid project path: " & ex.Message, "check the *.axproj path")
                Return New AxiomProjectLoadResult(Nothing, bag.Items)
            End Try

            If Not File.Exists(fullPath) Then
                bag.AddError(DiagnosticCodes.ProjectIoFailure, DummySpan(), "project file not found: " & projectFile, "verify the *.axproj path")
                Return New AxiomProjectLoadResult(Nothing, bag.Items)
            End If

            Dim text As String
            Try
                text = File.ReadAllText(fullPath, Encoding.UTF8)
            Catch ex As Exception
                bag.AddError(DiagnosticCodes.ProjectIoFailure, DummySpan(), "unable to read project file: " & ex.Message, "check file permissions")
                Return New AxiomProjectLoadResult(Nothing, bag.Items)
            End Try

            Dim doc As JsonDocument
            Try
                Dim jopts As New JsonDocumentOptions With {
                    .AllowTrailingCommas = True,
                    .CommentHandling = JsonCommentHandling.Skip
                }
                doc = JsonDocument.Parse(text, jopts)
            Catch ex As JsonException
                Dim line = CInt(ex.LineNumber.GetValueOrDefault()) + 1
                Dim col = CInt(ex.BytePositionInLine.GetValueOrDefault()) + 1
                Dim span As New SourceSpan(New SourcePosition(line, col, 0), New SourcePosition(line, col + 1, 1))
                bag.AddError(DiagnosticCodes.ProjectJsonInvalid, span, "invalid axproj JSON: " & ex.Message, "the .axproj file must be a valid JSON object (like a vbproj file in JSON form)")
                Return New AxiomProjectLoadResult(Nothing, bag.Items)
            End Try

            Using doc
                Dim root = doc.RootElement
                If root.ValueKind <> JsonValueKind.Object Then
                    bag.AddError(DiagnosticCodes.ProjectJsonInvalid, DummySpan(), "axproj root must be a JSON object", "wrap project properties in { ... }")
                    Return New AxiomProjectLoadResult(Nothing, bag.Items)
                End If

                Try
                    Dim project = ParseProject(root, fullPath)
                    Return New AxiomProjectLoadResult(project, bag.Items)
                Catch ex As AxiomCompileException
                    bag.AddError(ex.Code, ex.Span, ex.Message, ex.Hint)
                    Return New AxiomProjectLoadResult(Nothing, bag.Items)
                End Try
            End Using
        End Function

        Private Function ParseProject(root As JsonElement, fullPath As String) As AxiomProject
            Dim projectDir = Path.GetDirectoryName(fullPath)
            Dim projectName = Path.GetFileNameWithoutExtension(fullPath)
            Dim metadata As JsonElement? = Nothing
            Dim metaEl As JsonElement
            If TryGetProp(root, "metadata", metaEl) AndAlso metaEl.ValueKind = JsonValueKind.Object Then
                metadata = metaEl
            End If

            Dim rawOutputType = If(ReadString(root, Nothing, "outputType", Nothing), "library")
            Dim normalizedOutputType = rawOutputType.Trim().ToLowerInvariant()
            Dim canonicalOutputType As String
            Select Case normalizedOutputType
                Case "library", "dll"
                    canonicalOutputType = "library"
                Case "staticlibrary", "static_library", "static-library"
                    canonicalOutputType = "staticlibrary"
                Case Else
                    ProjectError(DiagnosticCodes.ProjectMetadataInvalid,
                                 "outputType '" & rawOutputType & "' is not supported",
                                 "supported outputType values: ""library"" (DLL + static .lib + VB interop) or ""staticLibrary"" (AXIOM static .lib only)")
                    canonicalOutputType = "library"
            End Select

            Dim project As New AxiomProject With {
                .ProjectFile = fullPath,
                .ProjectDirectory = projectDir,
                .Name = If(ReadString(root, metadata, "name", Nothing), projectName),
                .Version = If(ReadString(root, metadata, "version", Nothing), "1.0.0"),
                .Description = If(ReadString(root, metadata, "description", Nothing), String.Empty),
                .Author = If(ReadString(root, metadata, "author", Nothing), String.Empty),
                .OutputType = canonicalOutputType,
                .OutputName = ReadString(root, Nothing, "outputName", Nothing),
                .OutputDirectory = If(ReadString(root, Nothing, "outputDirectory", Nothing), "bin"),
                .GenerateInterop = ReadBool(root, Nothing, "generateInterop", canonicalOutputType = "library"),
                .GenerateHeader = ReadBool(root, Nothing, "generateHeader", True),
                .TargetTriple = If(ReadString(root, Nothing, "targetTriple", Nothing), "x86_64-pc-windows-msvc"),
                .LlvmBinDir = ReadString(root, Nothing, "llvmBinDir", Nothing)
            }

            If String.IsNullOrWhiteSpace(project.Name) Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "project 'name' cannot be empty", "provide a non-empty name or omit it to use the .axproj file name")
            End If
            If String.IsNullOrWhiteSpace(project.OutputName) Then project.OutputName = project.Name
            If project.IsStaticLibrary AndAlso project.GenerateInterop Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid,
                             "generateInterop is not supported for outputType ""staticLibrary""",
                             "static AXIOM libraries are linked directly by other AXIOM projects and do not emit a VB.NET interop module")
            End If

            If String.IsNullOrWhiteSpace(project.OutputDirectory) Then project.OutputDirectory = "bin"
            ValidateOutputName(project.OutputName)

            Dim nsValue = ReadString(root, None, "rootNamespace", CStr(Nothing))
            If nsValue Is Nothing Then
                project.RootNamespace = VbInteropGenerator.SanitizeNamespace(project.Name)
            Else
                project.RootNamespace = VbInteropGenerator.SanitizeNamespace(nsValue)
            End If

            Dim requestedModule = ReadString(root, None, "interopModule", Nothing)
            If String.IsNullOrWhiteSpace(requestedModule) Then
                project.InteropModule = VbInteropGenerator.SanitizeVbIdentifier(project.OutputName & "Interop", "AxiomInterop")
            Else
                project.InteropModule = VbInteropGenerator.SanitizeVbIdentifier(requestedModule, "AxiomInterop")
            End If

            project.InteropFile = ReadString(root, None, "interopFile", Nothing)
            If String.IsNullOrWhiteSpace(project.InteropFile) Then
                project.InteropFile = String.Empty
            End If

            project.HeaderFile = ReadString(root, None, "headerFile", Nothing)
            If String.IsNullOrWhiteSpace(project.HeaderFile) Then
                project.HeaderFile = String.Empty
            End If

            ' Sources / include globs.
            Dim sourcesEl As JsonElement
            If TryGetProp(root, "sources", sourcesEl) Then
                If sourcesEl.ValueKind = JsonValueKind.Array Then
                    project.Sources = ReadStringArray(sourcesEl, "sources")
                ElseIf sourcesEl.ValueKind = JsonValueKind.Object Then
                    Dim includeEl As JsonElement
                    If TryGetProp(sourcesEl, "include", includeEl) Then
                        project.Sources = ReadStringArray(includeEl, "sources.include")
                    Else
                        project.Sources = New List(Of String)(VbProjectDefaults)
                    End If
                    Dim excludeEl As JsonElement
                    If TryGetProp(sourcesEl, "exclude", excludeEl) Then
                        project.Excludes.AddRange(ReadStringArray(excludeEl, "sources.exclude"))
                    End If
                ElseIf sourcesEl.ValueKind = JsonValueKind.String Then
                    project.Sources = ReadStringOrSingle(sourcesEl, "sources")
                Else
                    ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "'sources' must be an array of glob strings or { include, exclude }", "example: ""sources"": { ""include"": [""**/*.axm""], ""exclude"": [""bin/**""] }")
                End If
            Else
                project.Sources = New List(Of String)(VbProjectDefaults)
            End If

            For Each excludeKey In {"exclude", "excludes"}
                Dim exEl As JsonElement
                If TryGetProp(root, excludeKey, exEl) Then
                    project.Excludes.AddRange(ReadStringOrArray(exEl, excludeKey))
                End If
            Next

            ' Exports filter.
            Dim exportsEl As JsonElement
            If TryGetProp(root, "exports", exportsEl) Then
                Dim values = ReadStringOrArray(exportsEl, "exports")
                For Each item In values
                    Dim name = If(item, String.Empty).Trim()
                    If name.Length > 0 AndAlso name <> "*" Then project.Exports.Add(name)
                Next
            End If

            ' References to other AXIOM static library projects.
            Dim refsEl As JsonElement
            If TryGetProp(root, "references", refsEl) Then
                Dim refValues = ReadStringOrArray(refsEl, "references")
                For Each item In refValues
                    Dim v = If(item, String.Empty).Trim()
                    If v.Length > 0 Then project.References.Add(v)
                Next
            End If

            ' Always ignore common build output folders and this project's output directory.
            AddDefaultExclude(project, "bin/**")
            AddDefaultExclude(project, "obj/**")
            Dim outRel = GetProjectRelativeDirectory(project, project.ResolveOutputDirectory())
            If Not String.IsNullOrEmpty(outRel) AndAlso outRel <> "." Then
                AddDefaultExclude(project, outRel & "/**")
            End If

            Return project
        End Function

        Private Function None() As JsonElement?
            Return Nothing
        End Function

        Private Sub ValidateOutputName(outputName As String)
            If String.IsNullOrWhiteSpace(outputName) Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "'outputName' cannot be empty", "provide a base file name such as ""MyMathLib""")
            End If
            If Path.GetFileName(outputName) <> outputName OrElse outputName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid,
                             "outputName '" & outputName & "' must be a simple base file name without path separators",
                             "example: ""outputName"": ""MyMathLib"" produces MyMathLib.dll, MyMathLib.lib, MyMathLib.ll and MyMathLib.obj in outputDirectory")
            End If
        End Sub

        Private Sub AddDefaultExclude(project As AxiomProject, pattern As String)
            If Not project.Excludes.Any(Function(p) String.Equals(p, pattern, StringComparison.OrdinalIgnoreCase)) Then
                project.Excludes.Add(pattern)
            End If
        End Sub

        Private Function GetProjectRelativeDirectory(project As AxiomProject, fullDir As String) As String
            Try
                Dim rel = Path.GetRelativePath(project.ProjectDirectory, fullDir).Replace("\"c, "/"c)
                If rel.StartsWith("..", StringComparison.Ordinal) Then Return Nothing
                Return rel.TrimEnd("/"c)
            Catch
                Return Nothing
            End Try
        End Function

        ''' <summary>Enumerate and filter .axm files under the project directory using include/exclude globs.</summary>
        Public Function DiscoverSources(project As AxiomProject, diagnostics As DiagnosticBag) As List(Of AxiomProjectSourceFile)
            Dim files As New List(Of AxiomProjectSourceFile)()
            If project Is Nothing Then Return files

            Dim includes = If(project.Sources IsNot Nothing AndAlso project.Sources.Count > 0, project.Sources, New List(Of String)())
            Dim excludes = If(project.Excludes, New List(Of String)())

            Dim includeRegexes As New List(Of Regex)()
            For Each pattern In includes
                If Not String.IsNullOrWhiteSpace(pattern) Then includeRegexes.Add(GlobToRegex(pattern))
            Next
            Dim excludeRegexes As New List(Of Regex)()
            For Each pattern In excludes
                If Not String.IsNullOrWhiteSpace(pattern) Then excludeRegexes.Add(GlobToRegex(pattern))
            Next

            Try
                For Each fullPath In Directory.EnumerateFiles(project.ProjectDirectory, "*", SearchOption.AllDirectories)
                    If Not String.Equals(Path.GetExtension(fullPath), ".axm", StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim rel = Path.GetRelativePath(project.ProjectDirectory, fullPath).Replace("\"c, "/"c)
                    Dim included = False
                    For Each rx In includeRegexes
                        If rx.IsMatch(rel) Then
                            included = True
                            Exit For
                        End If
                    Next
                    If Not included Then Continue For
                    Dim excluded = False
                    For Each rx In excludeRegexes
                        If rx.IsMatch(rel) Then
                            excluded = True
                            Exit For
                        End If
                    Next
                    If excluded Then Continue For
                    files.Add(New AxiomProjectSourceFile(fullPath, rel))
                Next
            Catch ex As Exception
                diagnostics.AddError(DiagnosticCodes.ProjectIoFailure, DummySpan(), "failed to enumerate project source files: " & ex.Message, "check project directory permissions")
                Return files
            End Try

            files.Sort(Function(a, b)
                           Dim cmp = String.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase)
                           If cmp <> 0 Then Return cmp
                           Return String.CompareOrdinal(a.RelativePath, b.RelativePath)
                       End Function)

            If files.Count = 0 Then
                diagnostics.AddError(DiagnosticCodes.ProjectNoSources, DummySpan(),
                                     "no .axm source files matched project source globs in " & project.ProjectDirectory,
                                     "place .axm files in the project folder or configure ""sources"": { ""include"": [""**/*.axm""] }")
            End If
            Return files
        End Function

        Private Function GlobToRegex(pattern As String) As Regex
            Dim p = pattern.Trim().Replace("\"c, "/"c)
            If p.StartsWith("./", StringComparison.Ordinal) Then p = p.Substring(2)
            Dim sb As New StringBuilder("^")
            If Not p.Contains("/") Then sb.Append("(?:.*/)?")
            Dim i As Integer = 0
            While i < p.Length
                Dim c = p(i)
                If c = "*"c AndAlso i + 1 < p.Length AndAlso p(i + 1) = "*"c Then
                    i += 2
                    If i < p.Length AndAlso p(i) = "/"c Then
                        sb.Append("(?:.*/)?")
                        i += 1
                    Else
                        sb.Append(".*")
                    End If
                ElseIf c = "*"c Then
                    sb.Append("[^/]*")
                    i += 1
                ElseIf c = "?"c Then
                    sb.Append("[^/]")
                    i += 1
                Else
                    sb.Append(Regex.Escape(c.ToString()))
                    i += 1
                End If
            End While
            sb.Append("$")
            Dim opts = RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant Or RegexOptions.Compiled
            Return New Regex(sb.ToString(), opts)
        End Function

        Private Function TryGetProp(container As JsonElement, name As String, ByRef value As JsonElement) As Boolean
            If container.ValueKind <> JsonValueKind.Object Then Return False
            For Each p In container.EnumerateObject()
                If String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) Then
                    value = p.Value
                    Return True
                End If
            Next
            Return False
        End Function

        Private Function TryGetFlexible(root As JsonElement, metadata As JsonElement?, name As String, ByRef value As JsonElement) As Boolean
            If TryGetProp(root, name, value) Then Return True
            If metadata.HasValue AndAlso metadata.Value.ValueKind = JsonValueKind.Object Then
                Return TryGetProp(metadata.Value, name, value)
            End If
            Return False
        End Function

        Private Function ReadString(root As JsonElement, metadata As JsonElement?, name As String, defaultValue As String) As String
            Dim value As JsonElement
            If Not TryGetFlexible(root, metadata, name, value) Then Return defaultValue
            If value.ValueKind = JsonValueKind.Null Then Return defaultValue
            If value.ValueKind <> JsonValueKind.String Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "project property '" & name & "' must be a string", Nothing)
            End If
            Return value.GetString()
        End Function

        Private Function ReadBool(root As JsonElement, metadata As JsonElement?, name As String, defaultValue As Boolean) As Boolean
            Dim value As JsonElement
            If Not TryGetFlexible(root, metadata, name, value) Then Return defaultValue
            If value.ValueKind = JsonValueKind.True Then Return True
            If value.ValueKind = JsonValueKind.False Then Return False
            If value.ValueKind = JsonValueKind.Null Then Return defaultValue
            ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "project property '" & name & "' must be a boolean", "use true or false")
            Return defaultValue
        End Function

        Private Function ReadStringArray(element As JsonElement, propertyName As String) As List(Of String)
            If element.ValueKind <> JsonValueKind.Array Then
                ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "project property '" & propertyName & "' must be an array of strings", Nothing)
            End If
            Dim list As New List(Of String)()
            For Each item In element.EnumerateArray()
                If item.ValueKind <> JsonValueKind.String Then
                    ProjectError(DiagnosticCodes.ProjectMetadataInvalid, "project property '" & propertyName & "' must contain only strings", Nothing)
                End If
                list.Add(item.GetString())
            Next
            Return list
        End Function

        Private Function ReadStringOrArray(element As JsonElement, propertyName As String) As List(Of String)
            If element.ValueKind = JsonValueKind.String Then
                Return New List(Of String) From {element.GetString()}
            End If
            Return ReadStringArray(element, propertyName)
        End Function

        Private Function ReadStringOrSingle(element As JsonElement, propertyName As String) As List(Of String)
            If element.ValueKind = JsonValueKind.String Then
                Return New List(Of String) From {element.GetString()}
            End If
            Return ReadStringArray(element, propertyName)
        End Function

        Private Function DummySpan() As SourceSpan
            Dim pos As New SourcePosition(1, 1, 0)
            Return New SourceSpan(pos, pos)
        End Function

        Private Sub ProjectError(code As String, message As String, hint As String)
            Throw New AxiomCompileException(code, DummySpan(), message, hint)
        End Sub
    End Module

End Namespace
