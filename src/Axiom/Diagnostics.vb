Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text

Namespace Syntax

    ''' <summary>A position in source text. Lines and columns are 1-based; columns are exclusive end columns in spans.</summary>
    Public Structure SourcePosition
        Implements IEquatable(Of SourcePosition)

        Public ReadOnly Line As Integer
        Public ReadOnly Column As Integer
        Public ReadOnly Offset As Integer

        Public Sub New(line As Integer, column As Integer, offset As Integer)
            Me.Line = line
            Me.Column = column
            Me.Offset = offset
        End Sub

        Public Overloads Function Equals(other As SourcePosition) As Boolean Implements IEquatable(Of SourcePosition).Equals
            Return Line = other.Line AndAlso Column = other.Column AndAlso Offset = other.Offset
        End Function

        Public Overrides Function Equals(obj As Object) As Boolean
            Return TypeOf obj Is SourcePosition AndAlso Equals(DirectCast(obj, SourcePosition))
        End Function

        Public Overrides Function GetHashCode() As Integer
            Return HashCode.Combine(Line, Column, Offset)
        End Function

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.InvariantCulture, "{0}:{1}", Line, Column)
        End Function
    End Structure

    ''' <summary>A half-open source span [Start, End).</summary>
    Public Structure SourceSpan
        Implements IEquatable(Of SourceSpan)

        Public ReadOnly Start As SourcePosition
        Public ReadOnly EndPosition As SourcePosition

        Public Sub New(startPos As SourcePosition, endPos As SourcePosition)
            Me.Start = startPos
            Me.EndPosition = endPos
        End Sub

        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return Start.Offset >= EndPosition.Offset
            End Get
        End Property

        Public Shared Function Between(first As SourceSpan, last As SourceSpan) As SourceSpan
            Return New SourceSpan(first.Start, last.EndPosition)
        End Function

        Public Shared Function FromPosition(pos As SourcePosition) As SourceSpan
            Return New SourceSpan(pos, pos)
        End Function

        Public Overloads Function Equals(other As SourceSpan) As Boolean Implements IEquatable(Of SourceSpan).Equals
            Return Start.Equals(other.Start) AndAlso EndPosition.Equals(other.EndPosition)
        End Function

        Public Overrides Function Equals(obj As Object) As Boolean
            Return TypeOf obj Is SourceSpan AndAlso Equals(DirectCast(obj, SourceSpan))
        End Function

        Public Overrides Function GetHashCode() As Integer
            Return HashCode.Combine(Start, EndPosition)
        End Function

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.InvariantCulture, "{0}-{1}", Start, EndPosition)
        End Function
    End Structure

    Public NotInheritable Class AxiomDiagnostic
        Public ReadOnly Property FileName As String
        Public ReadOnly Property Span As SourceSpan
        Public ReadOnly Property Code As String
        Public ReadOnly Property Severity As String
        Public ReadOnly Property Message As String
        Public ReadOnly Property Hint As String

        Public ReadOnly Property Line As Integer
            Get
                Return Span.Start.Line
            End Get
        End Property

        Public ReadOnly Property Column As Integer
            Get
                Return Span.Start.Column
            End Get
        End Property

        Public ReadOnly Property EndLine As Integer
            Get
                Return Span.EndPosition.Line
            End Get
        End Property

        Public ReadOnly Property EndColumn As Integer
            Get
                Return Span.EndPosition.Column
            End Get
        End Property

        Public Sub New(fileName As String, code As String, severity As String, span As SourceSpan, message As String, Optional hint As String = Nothing)
            Me.FileName = fileName
            Me.Code = code
            Me.Severity = severity
            Me.Span = span
            Me.Message = message
            Me.Hint = hint
        End Sub

        Public Overrides Function ToString() As String
            Dim text As String = String.Format(CultureInfo.InvariantCulture, "{0}({1},{2}): {3} {4}: {5}", FileName, Line, Column, Severity, Code, Message)
            If Not String.IsNullOrEmpty(Hint) Then
                text &= " (" & Hint & ")"
            End If
            Return text
        End Function
    End Class

    Public NotInheritable Class DiagnosticBag
        Private ReadOnly _items As New List(Of AxiomDiagnostic)()
        Private ReadOnly _fileName As String

        Public Sub New(fileName As String)
            _fileName = If(fileName, "<memory>")
        End Sub

        Public ReadOnly Property FileName As String
            Get
                Return _fileName
            End Get
        End Property

        Public ReadOnly Property Items As IReadOnlyList(Of AxiomDiagnostic)
            Get
                Return _items
            End Get
        End Property

        Public ReadOnly Property HasErrors As Boolean
            Get
                For Each item In _items
                    If String.Equals(item.Severity, "error", StringComparison.OrdinalIgnoreCase) Then
                        Return True
                    End If
                Next
                Return False
            End Get
        End Property

        Public Sub AddError(code As String, span As SourceSpan, message As String, Optional hint As String = Nothing)
            _items.Add(New AxiomDiagnostic(_fileName, code, "error", span, message, hint))
        End Sub

        Public Sub AddWarning(code As String, span As SourceSpan, message As String, Optional hint As String = Nothing)
            _items.Add(New AxiomDiagnostic(_fileName, code, "warning", span, message, hint))
        End Sub

        Public Function ToJson() As String
            Return ToJson(Not HasErrors)
        End Function

        Public Function ToJson(ok As Boolean) As String
            Dim sb As New StringBuilder()
            sb.Append("{""ok"":")
            sb.Append(If(ok, "true", "false"))
            sb.Append(",""diags"":[")
            For i As Integer = 0 To _items.Count - 1
                If i > 0 Then sb.Append(",")
                sb.Append(DiagnosticJson(_items(i)))
            Next
            sb.Append("]}")
            Return sb.ToString()
        End Function

        Public Shared Function DiagnosticJson(d As AxiomDiagnostic) As String
            Dim sb As New StringBuilder()
            sb.Append("{")
            sb.Append("""file"":").Append(JsonString(d.FileName)).Append(",")
            sb.Append("""line"":").Append(d.Line.ToString(CultureInfo.InvariantCulture)).Append(",")
            sb.Append("""col"":").Append(d.Column.ToString(CultureInfo.InvariantCulture)).Append(",")
            sb.Append("""end_line"":").Append(d.EndLine.ToString(CultureInfo.InvariantCulture)).Append(",")
            sb.Append("""end_col"":").Append(d.EndColumn.ToString(CultureInfo.InvariantCulture)).Append(",")
            sb.Append("""code"":").Append(JsonString(d.Code)).Append(",")
            sb.Append("""severity"":").Append(JsonString(d.Severity)).Append(",")
            sb.Append("""msg"":").Append(JsonString(d.Message))
            If Not String.IsNullOrEmpty(d.Hint) Then
                sb.Append(",""hint"":").Append(JsonString(d.Hint))
            End If
            sb.Append("}")
            Return sb.ToString()
        End Function

        Private Shared Function JsonString(value As String) As String
            If value Is Nothing Then Return "null"
            Dim sb As New StringBuilder(value.Length + 2)
            sb.Append(""""c)
            For Each ch In value
                Select Case ch
                    Case """"c
                        sb.Append("\"c).Append(""""c)
                    Case "\"c
                        sb.Append("\\")
                    Case ChrW(8)
                        sb.Append("\b")
                    Case ChrW(12)
                        sb.Append("\f")
                    Case ChrW(10)
                        sb.Append("\n")
                    Case ChrW(13)
                        sb.Append("\r")
                    Case ChrW(9)
                        sb.Append("\t")
                    Case Else
                        If AscW(ch) < 32 Then
                            sb.Append("\u").Append(AscW(ch).ToString("x4", CultureInfo.InvariantCulture))
                        Else
                            sb.Append(ch)
                        End If
                End Select
            Next
            sb.Append(""""c)
            Return sb.ToString()
        End Function
    End Class

    Public Module DiagnosticCodes
        ' Lexer diagnostics
        Public Const InvalidCharacter As String = "L0001"
        Public Const UnterminatedBlockComment As String = "L0002"
        Public Const UnterminatedString As String = "L0003"
        Public Const InvalidEscapeSequence As String = "L0004"
        Public Const InvalidCharacterLiteral As String = "L0005"
        Public Const InvalidNumberLiteral As String = "L0006"
        Public Const InvalidNumericSuffix As String = "L0007"
        Public Const InvalidQualifiedName As String = "L0008"
        Public Const InvalidNumberRange As String = "L0009"

        ' Reader / parser diagnostics
        Public Const UnclosedDelimiter As String = "P0101"
        Public Const UnexpectedClosingDelimiter As String = "P0102"
        Public Const MismatchedDelimiter As String = "P0103"
        Public Const MalformedForm As String = "P0104"
        Public Const InvalidPattern As String = "P0105"
        Public Const InvalidType As String = "P0106"
        Public Const InvalidExpression As String = "P0107"
        Public Const InvalidDefinition As String = "P0108"

        ' LLVM IR backend diagnostics
        Public Const IRUnsupported As String = "G0001"
        Public Const IRUndefinedName As String = "G0002"
        Public Const IRTypeMismatch As String = "G0003"
        Public Const IRCompileFailure As String = "G0004"
        Public Const LLVMCompileFailure As String = "G0005"

        ' Project (.axproj) diagnostics
        Public Const ProjectJsonInvalid As String = "J0001"
        Public Const ProjectMetadataInvalid As String = "J0002"
        Public Const ProjectNoSources As String = "J0003"
        Public Const ProjectIoFailure As String = "J0004"
    End Module

End Namespace
