Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Numerics
Imports System.Reflection
Imports System.Text
Imports Axiom.Syntax

''' <summary>JSON debug serializers for tokens, AST nodes and parse results.</summary>
Public Module JsonDebug

    Public Function Quote(value As String) As String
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

    Public Function DiagnosticsArray(diags As IEnumerable(Of AxiomDiagnostic)) As String
        Dim sb As New StringBuilder()
        sb.Append("[")
        Dim first = True
        If diags IsNot Nothing Then
            For Each d In diags
                If Not first Then sb.Append(",")
                first = False
                sb.Append(DiagnosticBag.DiagnosticJson(d))
            Next
        End If
        sb.Append("]")
        Return sb.ToString()
    End Function

    Public Function Envelope(ok As Boolean, file As String, diags As IEnumerable(Of AxiomDiagnostic), Optional extraProperties As IEnumerable(Of KeyValuePair(Of String, Object)) = Nothing) As String
        Dim sb As New StringBuilder()
        sb.Append("{""ok"":").Append(If(ok, "true", "false"))
        If file IsNot Nothing Then
            sb.Append(",""file"":").Append(Quote(file))
        End If
        If extraProperties IsNot Nothing Then
            For Each pair In extraProperties
                sb.Append(",").Append(Quote(pair.Key)).Append(":")
                AppendValue(pair.Value, sb)
            Next
        End If
        sb.Append(",""diags"":").Append(DiagnosticsArray(diags))
        sb.Append("}")
        Return sb.ToString()
    End Function

    Public Function TokenJson(token As Token) As String
        Dim sb As New StringBuilder()
        AppendToken(token, sb)
        Return sb.ToString()
    End Function

    Public Function WriteParseDebug(parse As ParseResult, file As String, includeTokens As Boolean, includeAst As Boolean) As String
        Dim sb As New StringBuilder()
        sb.Append("{""ok"":").Append(If(parse.HasErrors, "false", "true"))
        sb.Append(",""file"":").Append(Quote(file))
        sb.Append(",""summary"":{""forms"":").Append(parse.Program.Forms.Count.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""tokens"":").Append(parse.Tokens.Count.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""diagnostics"":").Append(parse.Diagnostics.Count.ToString(CultureInfo.InvariantCulture))
        sb.Append("}")
        sb.Append(",""diags"":").Append(DiagnosticsArray(parse.Diagnostics))

        If includeTokens Then
            sb.Append(",""tokens"":[")
            For i As Integer = 0 To parse.Tokens.Count - 1
                If i > 0 Then sb.Append(",")
                AppendToken(parse.Tokens(i), sb)
            Next
            sb.Append("]")
        End If

        If includeAst Then
            sb.Append(",""ast"":")
            AppendAstNode(parse.Program, sb)
        End If

        sb.Append("}")
        Return sb.ToString()
    End Function

    Private Sub AppendToken(token As Token, sb As StringBuilder)
        sb.Append("{""kind"":").Append(Quote(token.Kind.ToString()))
        sb.Append(",""text"":").Append(Quote(token.Text))
        sb.Append(",""line"":").Append(token.Span.Start.Line.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""col"":").Append(token.Span.Start.Column.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""end_line"":").Append(token.Span.EndPosition.Line.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""end_col"":").Append(token.Span.EndPosition.Column.ToString(CultureInfo.InvariantCulture))

        Select Case token.Kind
            Case TokenKind.Number
                If token.Number IsNot Nothing Then
                    sb.Append(",""number"":{")
                    sb.Append("""raw"":").Append(Quote(token.Number.RawText))
                    sb.Append(",""is_decimal"":").Append(If(token.Number.IsDecimal, "true", "false"))
                    sb.Append(",""base"":").Append(token.Number.Base.ToString(CultureInfo.InvariantCulture))
                    sb.Append(",""suffix"":").Append(Quote(token.Number.Suffix))
                    sb.Append(",""negative"":").Append(If(token.Number.Negative, "true", "false"))
                    If token.Number.HasIntegerValue Then
                        sb.Append(",""integer_value"":").Append(token.Number.IntegerValue.ToString(CultureInfo.InvariantCulture))
                    End If
                    If token.Number.HasFloatValue Then
                        sb.Append(",""float_value"":")
                        AppendDouble(token.Number.FloatValue, sb)
                    End If
                    sb.Append("}")
                End If
            Case TokenKind.StringLiteral
                sb.Append(",""string_value"":").Append(Quote(token.StringValue))
            Case TokenKind.CharLiteral
                sb.Append(",""char_value"":").Append(Quote(token.CharValue))
                sb.Append(",""code_point"":").Append(token.CharCodePoint.ToString(CultureInfo.InvariantCulture))
            Case TokenKind.QualifiedName
                sb.Append(",""module"":").Append(Quote(token.ModuleName))
                sb.Append(",""member"":").Append(Quote(token.MemberName))
                sb.Append(",""member_kind"":").Append(Quote(token.MemberKind.ToString()))
        End Select

        sb.Append("}")
    End Sub

    Private Sub AppendAstNode(node As Object, sb As StringBuilder)
        If node Is Nothing Then
            sb.Append("null")
            Return
        End If

        Dim ast = TryCast(node, AstNode)
        If ast Is Nothing Then
            AppendValue(node, sb)
            Return
        End If

        sb.Append("{""nodeType"":").Append(Quote(ast.GetType().Name))
        sb.Append(",""span"":")
        AppendSpan(ast.Span, sb)

        Dim props = ast.GetType().GetProperties(BindingFlags.Public Or BindingFlags.Instance)
        Dim ordered As New List(Of PropertyInfo)()
        For Each p In props
            If p.GetIndexParameters().Length <> 0 Then Continue For
            If String.Equals(p.Name, "Span", StringComparison.Ordinal) Then Continue For
            If Not p.CanRead Then Continue For
            ordered.Add(p)
        Next
        ordered.Sort(Function(a, b) String.CompareOrdinal(a.Name, b.Name))

        For Each p In ordered
            sb.Append(",").Append(Quote(Char.ToLowerInvariant(p.Name(0)) & p.Name.Substring(1))).Append(":")
            Dim value As Object = Nothing
            Try
                value = p.GetValue(ast, Nothing)
            Catch ex As Exception
                value = Nothing
            End Try
            AppendValue(value, sb)
        Next

        sb.Append("}")
    End Sub

    Private Sub AppendSpan(span As SourceSpan, sb As StringBuilder)
        sb.Append("{")
        sb.Append("""line"":").Append(span.Start.Line.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""col"":").Append(span.Start.Column.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""end_line"":").Append(span.EndPosition.Line.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""end_col"":").Append(span.EndPosition.Column.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""offset"":").Append(span.Start.Offset.ToString(CultureInfo.InvariantCulture))
        sb.Append(",""end_offset"":").Append(span.EndPosition.Offset.ToString(CultureInfo.InvariantCulture))
        sb.Append("}")
    End Sub

    Private Sub AppendValue(value As Object, sb As StringBuilder)
        If value Is Nothing Then
            sb.Append("null")
            Return
        End If

        If TypeOf value Is String Then
            sb.Append(Quote(DirectCast(value, String)))
            Return
        End If

        If TypeOf value Is Boolean Then
            sb.Append(If(DirectCast(value, Boolean), "true", "false"))
            Return
        End If

        If TypeOf value Is Char Then
            sb.Append(Quote(DirectCast(value, Char).ToString()))
            Return
        End If

        If TypeOf value Is BigInteger Then
            sb.Append(DirectCast(value, BigInteger).ToString(CultureInfo.InvariantCulture))
            Return
        End If

        If TypeOf value Is Byte OrElse TypeOf value Is SByte OrElse TypeOf value Is Short OrElse TypeOf value Is UShort OrElse
           TypeOf value Is Integer OrElse TypeOf value Is UInteger OrElse TypeOf value Is Long OrElse TypeOf value Is ULong Then
            sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture))
            Return
        End If

        If TypeOf value Is Double Then
            AppendDouble(DirectCast(value, Double), sb)
            Return
        End If

        If TypeOf value Is Single Then
            AppendDouble(CDbl(DirectCast(value, Single)), sb)
            Return
        End If

        If TypeOf value Is Decimal Then
            sb.Append(DirectCast(value, Decimal).ToString(CultureInfo.InvariantCulture))
            Return
        End If

        If value.GetType().IsEnum Then
            sb.Append(Quote(value.ToString()))
            Return
        End If

        If TypeOf value Is AstNode Then
            AppendAstNode(value, sb)
            Return
        End If

        If TypeOf value Is Token Then
            AppendToken(DirectCast(value, Token), sb)
            Return
        End If

        Dim seq = TryCast(value, IEnumerable)
        If seq IsNot Nothing Then
            sb.Append("[")
            Dim first = True
            For Each item In seq
                If Not first Then sb.Append(",")
                first = False
                AppendValue(item, sb)
            Next
            sb.Append("]")
            Return
        End If

        sb.Append(Quote(value.ToString()))
    End Sub

    Private Sub AppendDouble(value As Double, sb As StringBuilder)
        If Double.IsNaN(value) Then
            sb.Append(Quote("NaN"))
        ElseIf Double.IsPositiveInfinity(value) Then
            sb.Append(Quote("Infinity"))
        ElseIf Double.IsNegativeInfinity(value) Then
            sb.Append(Quote("-Infinity"))
        Else
            sb.Append(value.ToString("R", CultureInfo.InvariantCulture))
        End If
    End Sub

End Module
