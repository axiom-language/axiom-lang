Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic

Namespace Syntax

    ''' <summary>Generic S-expression node produced by the reader before syntax reduction.</summary>
    Public MustInherit Class SExpr
        Public ReadOnly Property Span As SourceSpan

        Protected Sub New(span As SourceSpan)
            Me.Span = span
        End Sub
    End Class

    Public NotInheritable Class SAtom
        Inherits SExpr

        Public ReadOnly Property Token As Token

        Public Sub New(token As Token)
            MyBase.New(token.Span)
            Me.Token = token
        End Sub

        Public Overrides Function ToString() As String
            Return Token.Text
        End Function
    End Class

    Public MustInherit Class SContainer
        Inherits SExpr

        Public ReadOnly Property Items As List(Of SExpr)

        Protected Sub New(items As List(Of SExpr), span As SourceSpan)
            MyBase.New(span)
            Me.Items = items
        End Sub
    End Class

    Public NotInheritable Class SList
        Inherits SContainer

        Public Sub New(items As List(Of SExpr), span As SourceSpan)
            MyBase.New(items, span)
        End Sub
    End Class

    Public NotInheritable Class SVector
        Inherits SContainer

        Public Sub New(items As List(Of SExpr), span As SourceSpan)
            MyBase.New(items, span)
        End Sub
    End Class

    Public NotInheritable Class SMap
        Inherits SContainer

        Public Sub New(items As List(Of SExpr), span As SourceSpan)
            MyBase.New(items, span)
        End Sub
    End Class

    Public NotInheritable Class SSet
        Inherits SContainer

        Public Sub New(items As List(Of SExpr), span As SourceSpan)
            MyBase.New(items, span)
        End Sub
    End Class

    Friend Enum ContainerKind
        ListContainer
        VectorContainer
        MapContainer
        SetContainer
    End Enum

    ''' <summary>Generic S-expression reader over lexical tokens. Handles delimiter matching and recovery.</summary>
    Public NotInheritable Class SExpressionReader
        Private ReadOnly _tokens As IReadOnlyList(Of Token)
        Private ReadOnly _diagnostics As DiagnosticBag
        Private _index As Integer

        Public Sub New(tokens As IReadOnlyList(Of Token), diagnostics As DiagnosticBag)
            Me._tokens = tokens
            Me._diagnostics = diagnostics
        End Sub

        Public Function ReadAll() As List(Of SExpr)
            Dim result As New List(Of SExpr)()
            While _index < _tokens.Count AndAlso _tokens(_index).Kind <> TokenKind.EndOfFile
                Dim datum = ReadDatum()
                If datum IsNot Nothing Then result.Add(datum)
            End While
            Return result
        End Function

        Private Function ReadDatum() As SExpr
            If _index >= _tokens.Count Then Return Nothing
            Dim token = _tokens(_index)

            Select Case token.Kind
                Case TokenKind.EndOfFile
                    Return Nothing
                Case TokenKind.LeftParen
                    Return ReadContainer(token, TokenKind.RightParen, ContainerKind.ListContainer)
                Case TokenKind.LeftBracket
                    Return ReadContainer(token, TokenKind.RightBracket, ContainerKind.VectorContainer)
                Case TokenKind.LeftBrace
                    Return ReadContainer(token, TokenKind.RightBrace, ContainerKind.MapContainer)
                Case TokenKind.SetOpen
                    Return ReadContainer(token, TokenKind.RightBrace, ContainerKind.SetContainer)
                Case TokenKind.RightParen, TokenKind.RightBracket, TokenKind.RightBrace
                    _index += 1
                    _diagnostics.AddError(DiagnosticCodes.UnexpectedClosingDelimiter, token.Span,
                                       String.Format("unexpected closing delimiter '{0}'", token.Text),
                                       "remove the extra closing delimiter or add its matching opening delimiter")
                    Return Nothing
                Case Else
                    _index += 1
                    Return New SAtom(token)
            End Select
        End Function

        Private Function ReadContainer(openToken As Token, expectedClose As TokenKind, kind As ContainerKind) As SExpr
            _index += 1
            Dim items As New List(Of SExpr)()
            Dim span As SourceSpan = openToken.Span

            Do
                If _index >= _tokens.Count Then
                    span = New SourceSpan(openToken.Span.Start, openToken.Span.EndPosition)
                    _diagnostics.AddError(DiagnosticCodes.UnclosedDelimiter, span,
                                       String.Format("unclosed delimiter '{0}'", openToken.Text),
                                       String.Format("add a matching closing delimiter '{0}'", ClosingText(expectedClose)))
                    Exit Do
                End If

                Dim token = _tokens(_index)
                If token.Kind = TokenKind.EndOfFile Then
                    span = New SourceSpan(openToken.Span.Start, token.Span.EndPosition)
                    _diagnostics.AddError(DiagnosticCodes.UnclosedDelimiter, span,
                                       String.Format("unclosed delimiter '{0}'", openToken.Text),
                                       String.Format("add a matching closing delimiter '{0}'", ClosingText(expectedClose)))
                    Exit Do
                End If

                If IsClosingDelimiter(token.Kind) Then
                    If token.Kind = expectedClose Then
                        _index += 1
                        span = New SourceSpan(openToken.Span.Start, token.Span.EndPosition)
                    Else
                        _diagnostics.AddError(DiagnosticCodes.MismatchedDelimiter, token.Span,
                                           String.Format("mismatched delimiter: expected '{0}' but found '{1}'", ClosingText(expectedClose), token.Text),
                                           String.Format("close '{0}' with '{1}'", openToken.Text, ClosingText(expectedClose)))
                        _index += 1
                        span = New SourceSpan(openToken.Span.Start, token.Span.EndPosition)
                    End If
                    Exit Do
                End If

                Dim item = ReadDatum()
                If item IsNot Nothing Then items.Add(item)
            Loop

            Return MakeContainer(kind, items, span)
        End Function

        Private Shared Function MakeContainer(kind As ContainerKind, items As List(Of SExpr), span As SourceSpan) As SExpr
            Select Case kind
                Case ContainerKind.ListContainer
                    Return New SList(items, span)
                Case ContainerKind.VectorContainer
                    Return New SVector(items, span)
                Case ContainerKind.MapContainer
                    Return New SMap(items, span)
                Case Else
                    Return New SSet(items, span)
            End Select
        End Function

        Private Shared Function IsClosingDelimiter(kind As TokenKind) As Boolean
            Return kind = TokenKind.RightParen OrElse kind = TokenKind.RightBracket OrElse kind = TokenKind.RightBrace
        End Function

        Private Shared Function ClosingText(kind As TokenKind) As String
            Select Case kind
                Case TokenKind.RightParen
                    Return ")"
                Case TokenKind.RightBracket
                    Return "]"
                Case TokenKind.RightBrace
                    Return "}"
                Case Else
                    Return "?"
            End Select
        End Function
    End Class

End Namespace
