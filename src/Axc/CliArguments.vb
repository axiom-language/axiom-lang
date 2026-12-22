Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports Microsoft.VisualBasic.CommandLine

''' <summary>Argument values parsed from the raw tokens of a CommandLine.</summary>
Public NotInheritable Class CliArgumentSet
    Public Property OutputFormat As String = String.Empty
    Public ReadOnly Property Files As New List(Of String)()
    Public ReadOnly Property Flags As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Public ReadOnly Property Options As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

    Public Function FirstFile() As String
        For Each item In Files
            If Not String.IsNullOrWhiteSpace(item) Then Return item
        Next
        Return Nothing
    End Function

    Public Function HasFlag(flag As String) As Boolean
        Return Flags.Contains(flag)
    End Function

    Public Function GetOption(name As String) As String
        Dim value As String = Nothing
        If Options.TryGetValue(name, value) Then Return value
        Return Nothing
    End Function
End Class

''' <summary>
''' Parses raw AXIOM CLI tokens while retaining the framework CommandLine object and hooks.
''' Supports README forms such as --diags=json file.axm and framework forms such as /parse --file file.axm --json.
''' </summary>
Public Module CliArgumentParser

    Public Function Parse(args As CommandLine, Optional defaultFormat As String = "text", Optional allowLeadingFormat As Boolean = False) As CliArgumentSet
        Dim result As New CliArgumentSet()
        Dim tokens As String() = args.Parameters
        Dim i As Integer = 0

        While i < tokens.Length
            Dim token = tokens(i)
            If String.IsNullOrEmpty(token) Then
                i += 1
                Continue While
            End If

            Dim lower = token.ToLowerInvariant()

            ' --diags=json / --safe=json split into: <command>, "json", <file>.
            If allowLeadingFormat AndAlso i = 0 AndAlso IsFormatWord(lower) Then
                result.OutputFormat = lower
                i += 1
                Continue While
            End If

            If IsOptionToken(token) Then
                Select Case lower
                    Case "--json", "/json"
                        result.OutputFormat = "json"
                    Case "--text", "/text"
                        result.OutputFormat = "text"
                    Case "--format", "-format", "/format"
                        If i + 1 < tokens.Length Then
                            result.OutputFormat = tokens(i + 1).ToLowerInvariant()
                            i += 1
                        End If
                    Case "--diags", "/diags"
                        If i + 1 < tokens.Length AndAlso IsFormatWord(tokens(i + 1).ToLowerInvariant()) Then
                            result.OutputFormat = tokens(i + 1).ToLowerInvariant()
                            i += 1
                        Else
                            result.OutputFormat = "json"
                        End If
                    Case "--file", "/file", "--path", "/path", "-file", "-path", "-f"
                        If i + 1 < tokens.Length Then
                            result.Files.Add(tokens(i + 1))
                            i += 1
                        End If
                    Case "--out", "/out", "--output", "/output", "-out", "-o"
                        If i + 1 < tokens.Length Then
                            result.Options("out") = tokens(i + 1)
                            i += 1
                        End If
                    Case "--ir-out", "/ir-out", "--ll", "/ll", "--ll-out", "/ll-out"
                        If i + 1 < tokens.Length Then
                            result.Options("irout") = tokens(i + 1)
                            i += 1
                        End If
                    Case "--code", "/code", "--explain-code"
                        If i + 1 < tokens.Length Then
                            result.Options("code") = tokens(i + 1)
                            i += 1
                        End If
                    Case Else
                        result.Flags.Add(lower)
                End Select
            Else
                result.Files.Add(token)
            End If

            i += 1
        End While

        If String.IsNullOrEmpty(result.OutputFormat) Then
            result.OutputFormat = defaultFormat
        End If
        Return result
    End Function

    Private Function IsFormatWord(text As String) As Boolean
        Dim lower = text.ToLowerInvariant()
        Return lower = "json" OrElse lower = "text"
    End Function

    Private Function IsOptionToken(token As String) As Boolean
        If token.StartsWith("--", StringComparison.Ordinal) OrElse token.StartsWith("/", StringComparison.Ordinal) Then
            Return True
        End If
        If token.StartsWith("-", StringComparison.Ordinal) AndAlso token.Length > 1 Then
            ' Negative numeric literals are not options, but file paths are not expected to be negative numbers.
            Dim second = AscW(token(1))
            If second >= 48 AndAlso second <= 57 Then Return False
            Return True
        End If
        Return False
    End Function

End Module
