Option Strict On
Option Explicit On
Option Infer On

Imports System.Collections.Generic
Imports System.Text
Imports Axiom.Syntax

''' <summary>Result of canonical formatting attempt.</summary>
Public NotInheritable Class CanonicalFormatResult
    Public ReadOnly Property Output As String
    Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)
    Public ReadOnly Property Ok As Boolean

    Public Sub New(output As String, diagnostics As IReadOnlyList(Of AxiomDiagnostic), ok As Boolean)
        Me.Output = output
        Me.Diagnostics = diagnostics
        Me.Ok = ok
    End Sub
End Class

''' <summary>
''' Canonical AXIOM source printer. Comments and insignificant whitespace are removed; one
''' top-level form is printed per line with single spaces inside containers. Applying it twice
''' yields identical text and reparses to the same S-expression tree and AST.
''' </summary>
Public NotInheritable Class AxiomCanonicalFormatter

    Public Shared Function Format(source As String, fileName As String) As CanonicalFormatResult
        Dim parsed = AxiomParser.Parse(source, fileName)
        If parsed.HasErrors Then
            Return New CanonicalFormatResult(Nothing, parsed.Diagnostics, False)
        End If

        Dim bag As New DiagnosticBag(fileName)
        Dim lexer As New AxiomLexer(source, fileName, bag)
        Dim tokens = lexer.Tokenize()
        Dim reader As New SExpressionReader(tokens, bag)
        Dim data = reader.ReadAll()

        If bag.HasErrors Then
            Return New CanonicalFormatResult(Nothing, bag.Items, False)
        End If

        Dim sb As New StringBuilder()
        For i As Integer = 0 To data.Count - 1
            If i > 0 Then sb.Append(vbLf)
            AppendInline(data(i), sb)
        Next
        If data.Count > 0 Then sb.Append(vbLf)

        Return New CanonicalFormatResult(sb.ToString(), parsed.Diagnostics, True)
    End Function

    Private Shared Sub AppendInline(node As SExpr, sb As StringBuilder)
        Dim atom = TryCast(node, SAtom)
        If atom IsNot Nothing Then
            sb.Append(atom.Token.Text)
            Return
        End If

        Dim list = TryCast(node, SList)
        If list IsNot Nothing Then
            AppendContainer(sb, "("c, ")"c, list.Items)
            Return
        End If

        Dim vec = TryCast(node, SVector)
        If vec IsNot Nothing Then
            AppendContainer(sb, "["c, "]"c, vec.Items)
            Return
        End If

        Dim map = TryCast(node, SMap)
        If map IsNot Nothing Then
            AppendContainer(sb, "{"c, "}"c, map.Items)
            Return
        End If

        Dim setNode = TryCast(node, SSet)
        If setNode IsNot Nothing Then
            sb.Append("#{")
            For i As Integer = 0 To setNode.Items.Count - 1
                If i > 0 Then sb.Append(" "c)
                AppendInline(setNode.Items(i), sb)
            Next
            sb.Append("}"c)
        End If
    End Sub

    Private Shared Sub AppendContainer(sb As StringBuilder, openChar As Char, closeChar As Char, items As List(Of SExpr))
        sb.Append(openChar)
        For i As Integer = 0 To items.Count - 1
            If i > 0 Then sb.Append(" "c)
            AppendInline(items(i), sb)
        Next
        sb.Append(closeChar)
    End Sub

End Class
