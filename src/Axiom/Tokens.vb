Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.Numerics

Namespace Syntax

    Public Enum TokenKind
        None = 0
        EndOfFile
        LeftParen
        RightParen
        LeftBracket
        RightBracket
        LeftBrace
        RightBrace
        SetOpen
        Number
        StringLiteral
        CharLiteral
        BoolLiteral
        ValueIdentifier
        TypeIdentifier
        SymbolicIdentifier
        FieldAccessor
        QualifiedName
        Keyword
    End Enum

    Public NotInheritable Class NumberTokenInfo
        Public ReadOnly Property RawText As String
        Public ReadOnly Property IsDecimal As Boolean
        Public ReadOnly Property Base As Integer
        Public ReadOnly Property Suffix As String
        Public ReadOnly Property Negative As Boolean
        Public ReadOnly Property HasIntegerValue As Boolean
        Public ReadOnly Property IntegerValue As BigInteger
        Public ReadOnly Property HasFloatValue As Boolean
        Public ReadOnly Property FloatValue As Double

        Public Sub New(rawText As String,
                       isDecimal As Boolean,
                       numberBase As Integer,
                       suffix As String,
                       negative As Boolean,
                       hasIntegerValue As Boolean,
                       integerValue As BigInteger,
                       hasFloatValue As Boolean,
                       floatValue As Double)
            Me.RawText = rawText
            Me.IsDecimal = isDecimal
            Me.Base = numberBase
            Me.Suffix = suffix
            Me.Negative = negative
            Me.HasIntegerValue = hasIntegerValue
            Me.IntegerValue = integerValue
            Me.HasFloatValue = hasFloatValue
            Me.FloatValue = floatValue
        End Sub

        Public Overrides Function ToString() As String
            Return RawText
        End Function
    End Class

    Public NotInheritable Class Token
        Public ReadOnly Property Kind As TokenKind
        Public ReadOnly Property Text As String
        Public ReadOnly Property Span As SourceSpan

        ' Number payload (when Kind = Number).
        Public ReadOnly Property Number As NumberTokenInfo

        ' String / char payload.
        Public ReadOnly Property StringValue As String
        Public ReadOnly Property CharValue As String
        Public ReadOnly Property CharCodePoint As Integer

        ' Qualified-name payload (when Kind = QualifiedName).
        Public ReadOnly Property ModuleName As String
        Public ReadOnly Property MemberName As String
        Public ReadOnly Property MemberKind As TokenKind

        Public Sub New(kind As TokenKind,
                       text As String,
                       span As SourceSpan,
                       Optional number As NumberTokenInfo = Nothing,
                       Optional stringValue As String = Nothing,
                       Optional charValue As String = Nothing,
                       Optional charCodePoint As Integer = -1,
                       Optional moduleName As String = Nothing,
                       Optional memberName As String = Nothing,
                       Optional memberKind As TokenKind = TokenKind.None)
            Me.Kind = kind
            Me.Text = If(text, String.Empty)
            Me.Span = span
            Me.Number = number
            Me.StringValue = stringValue
            Me.CharValue = charValue
            Me.CharCodePoint = charCodePoint
            Me.ModuleName = moduleName
            Me.MemberName = memberName
            Me.MemberKind = memberKind
        End Sub

        Public ReadOnly Property IsKeyword As Boolean
            Get
                Return Kind = TokenKind.Keyword
            End Get
        End Property

        Public Function IsKeyword(keyword As String) As Boolean
            Return Kind = TokenKind.Keyword AndAlso String.Equals(Text, keyword, StringComparison.Ordinal)
        End Function

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.InvariantCulture, "{0}({1}) @ {2}", Kind, Text, Span.Start)
        End Function
    End Class

End Namespace
