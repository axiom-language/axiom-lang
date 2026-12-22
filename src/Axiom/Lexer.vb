Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Numerics
Imports System.Text

Namespace Syntax

    Public NotInheritable Class LexResult
        Public ReadOnly Property Tokens As IReadOnlyList(Of Token)
        Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)

        Public Sub New(tokens As IReadOnlyList(Of Token), diagnostics As IReadOnlyList(Of AxiomDiagnostic))
            Me.Tokens = tokens
            Me.Diagnostics = diagnostics
        End Sub

        Public ReadOnly Property HasErrors As Boolean
            Get
                For Each d In Diagnostics
                    If String.Equals(d.Severity, "error", StringComparison.OrdinalIgnoreCase) Then Return True
                Next
                Return False
            End Get
        End Property
    End Class

    ''' <summary>Lexer for AXIOM source text. Produces a token stream with source spans and diagnostics.</summary>
    Public NotInheritable Class AxiomLexer
        Private Shared ReadOnly ReservedWords As New HashSet(Of String)(StringComparer.Ordinal) From {
            "def", "defn", "data", "use", "module", "if", "when", "guard",
            "let", "fn", "loop", "recur", "for", "for_collect", "while",
            "match", "and", "or", "set!", "cond", "else", "_", "as", "at", "->"
        }

        Private Shared ReadOnly IntegerSuffixNames As New HashSet(Of String)(StringComparer.Ordinal) From {
            "i8", "i16", "i32", "i64", "u8", "u16", "u32", "u64"
        }

        Private Shared ReadOnly FloatSuffixNames As New HashSet(Of String)(StringComparer.Ordinal) From {
            "f32", "f64"
        }

        Private Shared ReadOnly NamedCharacters As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
            {"newline", vbLf},
            {"tab", vbTab},
            {"space", " "}
        }

        Private Const SymbolicCharacters As String = "!$%&*+-./<=>?@^|~"

        Private ReadOnly _source As String
        Private ReadOnly _diagnostics As DiagnosticBag
        Private _pos As Integer
        Private _line As Integer = 1
        Private _col As Integer = 1

        Public Sub New(source As String, Optional fileName As String = "<memory>", Optional diagnostics As DiagnosticBag = Nothing)
            Me._source = If(source, String.Empty)
            Me._diagnostics = If(diagnostics, New DiagnosticBag(fileName))
            If _source.Length > 0 AndAlso AscW(_source(0)) = &HFEFF Then
                _pos = 1 ' skip UTF-8 BOM while keeping line 1 column 1
            End If
        End Sub

        Public ReadOnly Property Diagnostics As DiagnosticBag
            Get
                Return _diagnostics
            End Get
        End Property

        Public Shared Function Tokenize(source As String, Optional fileName As String = "<memory>") As LexResult
            Dim bag As New DiagnosticBag(fileName)
            Dim lexer As New AxiomLexer(source, fileName, bag)
            Dim tokens = lexer.Tokenize()
            Return New LexResult(tokens, bag.Items)
        End Function

        Public Function Tokenize() As List(Of Token)
            Dim tokens As New List(Of Token)()

            Do
                SkipTrivia()

                If _pos >= _source.Length Then
                    Dim eofPos = CurrentPosition()
                    Dim eofSpan As New SourceSpan(eofPos, eofPos)
                    tokens.Add(New Token(TokenKind.EndOfFile, String.Empty, eofSpan))
                    Exit Do
                End If

                Dim startPos = CurrentPosition()
                Dim c = Peek(0)

                Select Case c
                    Case "("c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.LeftParen, startPos))
                    Case ")"c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.RightParen, startPos))
                    Case "["c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.LeftBracket, startPos))
                    Case "]"c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.RightBracket, startPos))
                    Case "{"c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.LeftBrace, startPos))
                    Case "}"c
                        AdvanceChar()
                        tokens.Add(MakeToken(TokenKind.RightBrace, startPos))
                    Case "#"c
                        ScanHash(tokens, startPos)
                    Case """"c
                        ScanString(tokens, startPos)
                    Case Else
                        If IsAsciiDigit(c) OrElse (c = "-"c AndAlso IsNegativeLiteralStart()) Then
                            ScanNumber(tokens, startPos)
                        ElseIf IsValueStart(c) OrElse IsUpperAscii(c) Then
                            ScanIdentifierOrQualified(tokens, startPos)
                        ElseIf c = "."c AndAlso (IsAsciiLetter(Peek(1)) OrElse Peek(1) = "_"c) Then
                            ScanFieldAccessor(tokens, startPos)
                        ElseIf IsSymbolicChar(c) Then
                            ScanSymbolic(tokens, startPos)
                        ElseIf c = ":"c AndAlso Peek(1) = ":"c Then
                            AdvanceChar()
                            AdvanceChar()
                            Dim span = New SourceSpan(startPos, CurrentPosition())
                            _diagnostics.AddError(DiagnosticCodes.InvalidQualifiedName, span,
                                               "qualified name must be written module::name",
                                               "place a module name before :: and a member name after it")
                        Else
                            ' Non-ASCII or otherwise invalid character outside strings/comments/char literals.
                            Dim ch = Peek(0)
                            AdvanceChar()
                            If Char.IsHighSurrogate(ch) AndAlso _pos < _source.Length AndAlso Char.IsLowSurrogate(Peek(0)) Then
                                AdvanceChar()
                            End If
                            Dim span = New SourceSpan(startPos, CurrentPosition())
                            _diagnostics.AddError(DiagnosticCodes.InvalidCharacter, span,
                                               String.Format(CultureInfo.InvariantCulture, "invalid character {0} (U+{1:X4})", DescribeChar(ch), AscW(ch)),
                                               "AXIOM syntax is ASCII-only; non-ASCII text is allowed only inside strings, character literals and comments")
                        End If
                End Select
            Loop

            Return tokens
        End Function

        Private Sub SkipTrivia()
            Do
                If _pos >= _source.Length Then Exit Do
                Dim c = Peek(0)

                If IsWhitespace(c) Then
                    AdvanceChar()
                    Continue Do
                End If

                If c = ";"c Then
                    AdvanceChar()
                    While _pos < _source.Length
                        Dim ch = Peek(0)
                        If ch = vbLf OrElse ch = vbCr Then Exit While
                        AdvanceChar()
                    End While
                    Continue Do
                End If

                If c = "#"c AndAlso Peek(1) = "|"c Then
                    Dim start = CurrentPosition()
                    AdvanceChar()
                    AdvanceChar()
                    Dim closed As Boolean = False
                    While _pos < _source.Length
                        If Peek(0) = "|"c AndAlso Peek(1) = "#"c Then
                            AdvanceChar()
                            AdvanceChar()
                            closed = True
                            Exit While
                        End If
                        AdvanceChar()
                    End While
                    If Not closed Then
                        _diagnostics.AddError(DiagnosticCodes.UnterminatedBlockComment,
                                           New SourceSpan(start, CurrentPosition()),
                                           "unterminated block comment",
                                           "close the comment with |#")
                    End If
                    Continue Do
                End If

                Exit Do
            Loop
        End Sub

        Private Sub ScanHash(tokens As List(Of Token), startPos As SourcePosition)
            Dim nextChar = Peek(1)
            If nextChar = "{"c Then
                AdvanceChar()
                AdvanceChar()
                tokens.Add(MakeToken(TokenKind.SetOpen, startPos))
            ElseIf nextChar = "\"c Then
                ScanCharLiteral(tokens, startPos)
            Else
                AdvanceChar()
                Dim span = New SourceSpan(startPos, CurrentPosition())
                _diagnostics.AddError(DiagnosticCodes.InvalidCharacter, span,
                                   "invalid use of '#'",
                                   "'#' starts only #{ (set literal), #\\ (character literal) or #| (block comment)")
            End If
        End Sub

        Private Sub ScanCharLiteral(tokens As List(Of Token), startPos As SourcePosition)
            AdvanceChar() ' '#'
            AdvanceChar() ' '\'

            Dim value As String = String.Empty
            Dim codePoint As Integer = -1

            If _pos >= _source.Length Then
                Dim span0 = New SourceSpan(startPos, CurrentPosition())
                _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral, span0,
                                   "unterminated character literal",
                                   "write a character after #\\, e.g. #\\a, #\\newline or #\\u{1F600}")
                tokens.Add(New Token(TokenKind.CharLiteral, _source.Substring(startPos.Offset, _pos - startPos.Offset), span0,
                                     charValue:=value, charCodePoint:=codePoint))
                Return
            End If

            Dim c = Peek(0)

            If c = "u"c AndAlso Peek(1) = "{"c Then
                AdvanceChar() ' 'u'
                AdvanceChar() ' '{'
                Dim digits As New StringBuilder()
                Dim closed As Boolean = False
                While _pos < _source.Length
                    Dim ch = Peek(0)
                    If ch = "}"c Then
                        AdvanceChar()
                        closed = True
                        Exit While
                    End If
                    If IsHexDigit(ch) Then
                        digits.Append(ch)
                        AdvanceChar()
                    Else
                        Exit While
                    End If
                End While

                If Not closed Then
                    _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral,
                                       New SourceSpan(startPos, CurrentPosition()),
                                       "unterminated Unicode escape in character literal",
                                       "close the escape with '}'")
                ElseIf digits.Length = 0 OrElse digits.Length > 6 Then
                    _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral,
                                       New SourceSpan(startPos, CurrentPosition()),
                                       "Unicode escape must contain 1 to 6 hex digits",
                                       "example: #\\u{1F600}")
                Else
                    Dim cp As Integer = Integer.Parse(digits.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    If cp > &H10FFFF OrElse (cp >= &HD800 AndAlso cp <= &HDFFF) Then
                        _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral,
                                           New SourceSpan(startPos, CurrentPosition()),
                                           String.Format(CultureInfo.InvariantCulture, "U+{0:X} is not a Unicode scalar value", cp),
                                           "valid code points are U+0000..U+D7FF and U+E000..U+10FFFF")
                    Else
                        codePoint = cp
                        value = Char.ConvertFromUtf32(cp)
                    End If
                End If
            ElseIf IsAsciiLetter(c) Then
                Dim endIndex = _pos
                While endIndex < _source.Length AndAlso IsAsciiLetter(_source(endIndex))
                    endIndex += 1
                End While
                Dim word = _source.Substring(_pos, endIndex - _pos)

                If NamedCharacters.ContainsKey(word) Then
                    value = NamedCharacters(word)
                    codePoint = AscW(value(0))
                    For i As Integer = 0 To word.Length - 1
                        AdvanceChar()
                    Next
                ElseIf word.Length = 1 Then
                    AdvanceChar()
                    value = word
                    codePoint = AscW(c)
                Else
                    For i As Integer = 0 To word.Length - 1
                        AdvanceChar()
                    Next
                    _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral,
                                       New SourceSpan(startPos, CurrentPosition()),
                                       String.Format(CultureInfo.InvariantCulture, "unknown character name '#\{0}'", word),
                                       "use one character (#\\a), #\\newline, #\\tab, #\\space or #\\u{...}")
                End If
            Else
                Dim ch = Peek(0)
                If Char.IsHighSurrogate(ch) AndAlso _pos + 1 < _source.Length AndAlso Char.IsLowSurrogate(Peek(1)) Then
                    Dim hi = AdvanceChar()
                    Dim lo = AdvanceChar()
                    value = New String({hi, lo})
                    codePoint = Char.ConvertToUtf32(hi, lo)
                Else
                    AdvanceChar()
                    value = ch.ToString()
                    codePoint = AscW(ch)
                    If Char.IsSurrogate(ch) Then
                        _diagnostics.AddError(DiagnosticCodes.InvalidCharacterLiteral,
                                           New SourceSpan(startPos, CurrentPosition()),
                                           "character literal contains an unpaired surrogate",
                                           "use a valid Unicode scalar value")
                        value = String.Empty
                        codePoint = -1
                    End If
                End If
            End If

            Dim rawText = _source.Substring(startPos.Offset, _pos - startPos.Offset)
            Dim span = New SourceSpan(startPos, CurrentPosition())
            tokens.Add(New Token(TokenKind.CharLiteral, rawText, span, charValue:=value, charCodePoint:=codePoint))
        End Sub

        Private Sub ScanString(tokens As List(Of Token), startPos As SourcePosition)
            AdvanceChar() ' opening quote
            Dim decoded As New StringBuilder()

            While _pos < _source.Length
                Dim c = Peek(0)
                If c = """"c Then
                    AdvanceChar()
                    Dim rawText = _source.Substring(startPos.Offset, _pos - startPos.Offset)
                    Dim span = New SourceSpan(startPos, CurrentPosition())
                    tokens.Add(New Token(TokenKind.StringLiteral, rawText, span, stringValue:=decoded.ToString()))
                    Return
                End If

                If c = "\"c Then
                    AdvanceChar()
                    If _pos >= _source.Length Then Exit While
                    Dim esc = AdvanceChar()
                    Select Case esc
                        Case "n"c
                            decoded.Append(vbLf)
                        Case "t"c
                            decoded.Append(vbTab)
                        Case "r"c
                            decoded.Append(vbCr)
                        Case """"c
                            decoded.Append(""""c)
                        Case "\"c
                            decoded.Append("\"c)
                        Case "0"c
                            decoded.Append(ChrW(0))
                        Case "u"c
                            If Peek(0) <> "{"c Then
                                _diagnostics.AddError(DiagnosticCodes.InvalidEscapeSequence,
                                                   New SourceSpan(startPos, CurrentPosition()),
                                                   "invalid Unicode escape",
                                                   "write \u{HEX}, e.g. \u{1F600}")
                            Else
                                AdvanceChar() ' '{'
                                Dim hex As New StringBuilder()
                                Dim closed As Boolean = False
                                While _pos < _source.Length
                                    Dim h = Peek(0)
                                    If h = "}"c Then
                                        AdvanceChar()
                                        closed = True
                                        Exit While
                                    End If
                                    If IsHexDigit(h) Then
                                        hex.Append(h)
                                        AdvanceChar()
                                    Else
                                        Exit While
                                    End If
                                End While
                                If Not closed Then
                                    _diagnostics.AddError(DiagnosticCodes.InvalidEscapeSequence,
                                                       New SourceSpan(startPos, CurrentPosition()),
                                                       "unterminated Unicode escape in string",
                                                       "close the escape with '}'")
                                ElseIf hex.Length = 0 OrElse hex.Length > 6 Then
                                    _diagnostics.AddError(DiagnosticCodes.InvalidEscapeSequence,
                                                       New SourceSpan(startPos, CurrentPosition()),
                                                       "Unicode escape must contain 1 to 6 hex digits",
                                                       "example: \u{1F600}")
                                Else
                                    Dim cp = Integer.Parse(hex.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                                    If cp > &H10FFFF OrElse (cp >= &HD800 AndAlso cp <= &HDFFF) Then
                                        _diagnostics.AddError(DiagnosticCodes.InvalidEscapeSequence,
                                                           New SourceSpan(startPos, CurrentPosition()),
                                                           String.Format(CultureInfo.InvariantCulture, "U+{0:X} is not a Unicode scalar value", cp),
                                                           "valid code points are U+0000..U+D7FF and U+E000..U+10FFFF")
                                    Else
                                        decoded.Append(Char.ConvertFromUtf32(cp))
                                    End If
                                End If
                            End If
                        Case Else
                            _diagnostics.AddError(DiagnosticCodes.InvalidEscapeSequence,
                                               New SourceSpan(startPos, CurrentPosition()),
                                               String.Format(CultureInfo.InvariantCulture, "invalid escape sequence '\{0}'", esc),
                                               "valid escapes are \n \t \r, the quote, backslash, \0 and \u{...} escapes")
                    End Select
                Else
                    decoded.Append(c)
                    AdvanceChar()
                End If
            End While

            Dim raw = _source.Substring(startPos.Offset, _pos - startPos.Offset)
            Dim span2 = New SourceSpan(startPos, CurrentPosition())
            _diagnostics.AddError(DiagnosticCodes.UnterminatedString, span2,
                               "unterminated string literal",
                               "close the string with a double quote")
            tokens.Add(New Token(TokenKind.StringLiteral, raw, span2, stringValue:=decoded.ToString()))
        End Sub

        Private Sub ScanNumber(tokens As List(Of Token), startPos As SourcePosition)
            Dim startOffset = startPos.Offset
            Dim negative As Boolean = False

            If Peek(0) = "-"c Then
                negative = True
                AdvanceChar()
            End If

            Dim isDecimal As Boolean = False
            Dim numberBase As Integer = 10
            Dim digits As New StringBuilder()
            Dim hasDigits As Boolean = False
            Dim invalidDigit As Boolean = False
            Dim syntaxError As Boolean = False

            Dim isPrefixed As Boolean = False
            Dim prefixChar = Peek(1)
            If Peek(0) = "0"c AndAlso (prefixChar = "x"c OrElse prefixChar = "X"c OrElse prefixChar = "b"c OrElse prefixChar = "B"c OrElse prefixChar = "o"c OrElse prefixChar = "O"c) Then
                isPrefixed = True
                AdvanceChar() ' '0'
                AdvanceChar() ' prefix
                Select Case Char.ToLowerInvariant(prefixChar)
                    Case "x"c
                        numberBase = 16
                    Case "b"c
                        numberBase = 2
                    Case Else
                        numberBase = 8
                End Select

                While _pos < _source.Length
                    Dim ch = Peek(0)
                    If ch = "_"c Then
                        AdvanceChar()
                    ElseIf IsDigitForBase(ch, numberBase) Then
                        digits.Append(ch)
                        hasDigits = True
                        AdvanceChar()
                    ElseIf IsAsciiDigit(ch) Then
                        ' A decimal digit that is invalid in this base.
                        invalidDigit = True
                        syntaxError = True
                        AdvanceChar()
                    Else
                        Exit While
                    End If
                End While

                If Not hasDigits Then
                    syntaxError = True
                    _diagnostics.AddError(DiagnosticCodes.InvalidNumberLiteral,
                                       New SourceSpan(startPos, CurrentPosition()),
                                       String.Format(CultureInfo.InvariantCulture, "expected digits after base-{0} prefix", numberBase),
                                       "example: 0xFF, 0b1010, 0o17")
                End If
            Else
                ScanDecimalDigitRun(digits, hasDigits)

                If Peek(0) = "."c AndAlso IsAsciiDigit(Peek(1)) Then
                    isDecimal = True
                    AdvanceChar() ' '.'
                    Dim unused As New StringBuilder()
                    Dim unusedHas As Boolean = False
                    ScanDecimalDigitRun(unused, unusedHas)
                End If

                If Peek(0) = "e"c OrElse Peek(0) = "E"c Then
                    isDecimal = True
                    AdvanceChar()
                    If Peek(0) = "+"c OrElse Peek(0) = "-"c Then AdvanceChar()
                    Dim expDigits As New StringBuilder()
                    Dim expHas As Boolean = False
                    ScanDecimalDigitRun(expDigits, expHas)
                    If Not expHas Then
                        syntaxError = True
                        _diagnostics.AddError(DiagnosticCodes.InvalidNumberLiteral,
                                           New SourceSpan(startPos, CurrentPosition()),
                                           "exponent has no digits",
                                           "write a decimal exponent such as 1e9 or 1.5e-3")
                    End If
                End If
            End If

            ' Optional suffix immediately following the numeric body.
            Dim suffix As String = String.Empty
            If _pos < _source.Length AndAlso (IsAsciiLetter(Peek(0)) OrElse Peek(0) = "_"c) Then
                Dim suffixStart = _pos
                While _pos < _source.Length
                    Dim ch = Peek(0)
                    If IsAsciiLetter(ch) OrElse IsAsciiDigit(ch) OrElse ch = "_"c Then
                        AdvanceChar()
                    Else
                        Exit While
                    End If
                End While
                suffix = _source.Substring(suffixStart, _pos - suffixStart)
            End If

            Dim rawText = _source.Substring(startOffset, _pos - startOffset)
            Dim span = New SourceSpan(startPos, CurrentPosition())
            Dim suffixValid As Boolean = True

            If suffix.Length > 0 Then
                If isDecimal Then
                    If Not FloatSuffixNames.Contains(suffix) Then
                        suffixValid = False
                        _diagnostics.AddError(DiagnosticCodes.InvalidNumericSuffix, span,
                                           String.Format(CultureInfo.InvariantCulture, "invalid suffix '{0}' on decimal literal", suffix),
                                           "decimal literals accept only f32 or f64 suffixes")
                    End If
                Else
                    If Not IntegerSuffixNames.Contains(suffix) Then
                        suffixValid = False
                        _diagnostics.AddError(DiagnosticCodes.InvalidNumericSuffix, span,
                                           String.Format(CultureInfo.InvariantCulture, "invalid suffix '{0}' on integer literal", suffix),
                                           "integer literals accept i8 i16 i32 i64 u8 u16 u32 u64; decimals use 1.0f32 / 1.0f64")
                    End If
                End If
            End If

            If invalidDigit Then
                _diagnostics.AddError(DiagnosticCodes.InvalidNumberLiteral, span,
                                   "digit is not valid for this numeric base",
                                   "hex uses 0-9a-fA-F, binary uses 0-1, octal uses 0-7")
            End If

            Dim hasIntegerValue As Boolean = False
            Dim integerValue As BigInteger = BigInteger.Zero
            Dim hasFloatValue As Boolean = False
            Dim floatValue As Double = 0.0

            If isDecimal Then
                If Not syntaxError Then
                    Dim numericText = rawText
                    If suffix.Length > 0 Then
                        numericText = numericText.Substring(0, numericText.Length - suffix.Length)
                    End If
                    numericText = numericText.Replace("_", String.Empty)
                    Dim parsed As Double
                    If Double.TryParse(numericText, NumberStyles.Float, CultureInfo.InvariantCulture, parsed) Then
                        hasFloatValue = True
                        floatValue = parsed
                    Else
                        _diagnostics.AddError(DiagnosticCodes.InvalidNumberLiteral, span,
                                           "malformed decimal literal",
                                           "examples: 1.5, 1e9, 1.5e-3, 1.0f64")
                    End If
                End If
            Else
                If Not syntaxError AndAlso hasDigits Then
                    Dim magnitude As BigInteger = BigInteger.Zero
                    For Each ch In digits.ToString()
                        Dim d = DigitValue(ch)
                        magnitude = magnitude * numberBase + d
                    Next
                    integerValue = If(negative, -magnitude, magnitude)
                    hasIntegerValue = True

                    If suffix.Length > 0 AndAlso suffixValid AndAlso IntegerSuffixNames.Contains(suffix) Then
                        Dim minValue As BigInteger
                        Dim maxValue As BigInteger
                        If TryGetFixedWidthRange(suffix, minValue, maxValue) Then
                            If integerValue < minValue OrElse integerValue > maxValue Then
                                _diagnostics.AddError(DiagnosticCodes.InvalidNumberRange, span,
                                                   String.Format(CultureInfo.InvariantCulture, "literal {0} is out of range for {1}", rawText, suffix),
                                                   String.Format(CultureInfo.InvariantCulture, "value must be in [{0}, {1}]", minValue, maxValue))
                            End If
                        End If
                    End If
                End If
            End If

            Dim info As New NumberTokenInfo(rawText, isDecimal, numberBase, suffix, negative,
                                            hasIntegerValue, integerValue, hasFloatValue, floatValue)
            tokens.Add(New Token(TokenKind.Number, rawText, span, number:=info))
        End Sub

        Private Sub ScanDecimalDigitRun(target As StringBuilder, ByRef anyDigit As Boolean)
            While _pos < _source.Length
                Dim ch = Peek(0)
                If IsAsciiDigit(ch) Then
                    target.Append(ch)
                    anyDigit = True
                    AdvanceChar()
                ElseIf ch = "_"c Then
                    AdvanceChar()
                Else
                    Exit While
                End If
            End While
        End Sub

        Private Sub ScanIdentifierOrQualified(tokens As List(Of Token), startPos As SourcePosition)
            Dim isTypeName = IsUpperAscii(Peek(0))
            Dim sb As New StringBuilder()
            sb.Append(AdvanceChar())

            While _pos < _source.Length AndAlso IsIdentifierPart(Peek(0))
                sb.Append(AdvanceChar())
            End While

            If Not isTypeName AndAlso _pos < _source.Length AndAlso (Peek(0) = "!"c OrElse Peek(0) = "?"c) Then
                sb.Append(AdvanceChar())
            ElseIf Not isTypeName AndAlso _pos < _source.Length AndAlso Peek(0) = "="c AndAlso Not (_pos + 1 < _source.Length AndAlso Peek(1) = "="c) Then
                ' standard-library names such as assert=
                sb.Append(AdvanceChar())
            ElseIf Not isTypeName AndAlso _pos < _source.Length AndAlso (Peek(0) = "+"c OrElse Peek(0) = "-"c OrElse Peek(0) = "*"c) Then
                ' standard-library names such as wrap+, wrap-, wrap*
                sb.Append(AdvanceChar())
            End If

            Dim baseText = sb.ToString()

            If _pos + 1 < _source.Length AndAlso Peek(0) = ":"c AndAlso Peek(1) = ":"c Then
                AdvanceChar()
                AdvanceChar()
                Dim memberName As String = String.Empty
                Dim memberKind As TokenKind = TokenKind.None
                Dim memberStart = CurrentPosition()
                Dim memberSb As New StringBuilder()

                If _pos >= _source.Length Then
                    _diagnostics.AddError(DiagnosticCodes.InvalidQualifiedName,
                                       New SourceSpan(memberStart, CurrentPosition()),
                                       "missing member name after '::'",
                                       "write module::name, e.g. str::join")
                Else
                    Dim mc = Peek(0)
                    If IsValueStart(mc) Then
                        memberKind = TokenKind.ValueIdentifier
                        memberSb.Append(AdvanceChar())
                        While _pos < _source.Length AndAlso IsIdentifierPart(Peek(0))
                            memberSb.Append(AdvanceChar())
                        End While
                        If _pos < _source.Length AndAlso (Peek(0) = "!"c OrElse Peek(0) = "?"c) Then
                            memberSb.Append(AdvanceChar())
                        ElseIf _pos < _source.Length AndAlso Peek(0) = "="c Then
                            memberSb.Append(AdvanceChar())
                        End If
                    ElseIf IsUpperAscii(mc) Then
                        memberKind = TokenKind.TypeIdentifier
                        memberSb.Append(AdvanceChar())
                        While _pos < _source.Length AndAlso IsIdentifierPart(Peek(0))
                            memberSb.Append(AdvanceChar())
                        End While
                    ElseIf IsSymbolicChar(mc) Then
                        memberKind = TokenKind.SymbolicIdentifier
                        While _pos < _source.Length AndAlso IsSymbolicChar(Peek(0))
                            memberSb.Append(AdvanceChar())
                        End While
                    Else
                        _diagnostics.AddError(DiagnosticCodes.InvalidQualifiedName,
                                           New SourceSpan(memberStart, CurrentPosition()),
                                           "invalid member name after '::'",
                                           "write module::name, e.g. str::join")
                    End If
                    memberName = memberSb.ToString()
                End If

                Dim raw = _source.Substring(startPos.Offset, _pos - startPos.Offset)
                Dim span = New SourceSpan(startPos, CurrentPosition())
                tokens.Add(New Token(TokenKind.QualifiedName, raw, span,
                                     moduleName:=baseText, memberName:=memberName, memberKind:=memberKind))
                Return
            End If

            Dim resultKind As TokenKind
            If baseText = "true" OrElse baseText = "false" Then
                resultKind = TokenKind.BoolLiteral
            ElseIf ReservedWords.Contains(baseText) Then
                resultKind = TokenKind.Keyword
            ElseIf isTypeName Then
                resultKind = TokenKind.TypeIdentifier
            Else
                resultKind = TokenKind.ValueIdentifier
            End If

            tokens.Add(MakeToken(resultKind, startPos, baseText))
        End Sub

        Private Sub ScanFieldAccessor(tokens As List(Of Token), startPos As SourcePosition)
            Dim sb As New StringBuilder()
            sb.Append(AdvanceChar()) ' '.'
            sb.Append(AdvanceChar()) ' first letter or underscore
            While _pos < _source.Length AndAlso IsIdentifierPart(Peek(0))
                sb.Append(AdvanceChar())
            End While
            tokens.Add(MakeToken(TokenKind.FieldAccessor, startPos, sb.ToString()))
        End Sub

        Private Sub ScanSymbolic(tokens As List(Of Token), startPos As SourcePosition)
            Dim sb As New StringBuilder()
            While _pos < _source.Length AndAlso IsSymbolicChar(Peek(0))
                sb.Append(AdvanceChar())
            End While
            Dim text = sb.ToString()
            Dim kind = If(text = "->", TokenKind.Keyword, TokenKind.SymbolicIdentifier)
            tokens.Add(MakeToken(kind, startPos, text))
        End Sub

        Private Function IsNegativeLiteralStart() As Boolean
            If Peek(0) <> "-"c Then Return False
            If Not IsAsciiDigit(Peek(1)) Then Return False
            If _pos = 0 Then Return True
            Dim prev = _source(_pos - 1)
            If IsWhitespace(prev) Then Return True
            If prev = ")"c OrElse prev = "]"c OrElse prev = "}"c Then Return False
            If IsAsciiLetter(prev) OrElse IsAsciiDigit(prev) OrElse prev = "_"c OrElse prev = "'"c OrElse prev = "?"c OrElse prev = "!"c Then
                Return False
            End If
            Return True
        End Function

        Private Function MakeToken(kind As TokenKind, startPos As SourcePosition, Optional text As String = Nothing) As Token
            Dim span = New SourceSpan(startPos, CurrentPosition())
            If text Is Nothing Then
                text = _source.Substring(startPos.Offset, _pos - startPos.Offset)
            End If
            Return New Token(kind, text, span)
        End Function

        Private Function CurrentPosition() As SourcePosition
            Return New SourcePosition(_line, _col, _pos)
        End Function

        Private Function Peek(offset As Integer) As Char
            Dim idx = _pos + offset
            If idx < 0 OrElse idx >= _source.Length Then Return ChrW(0)
            Return _source(idx)
        End Function

        Private Function AdvanceChar() As Char
            Dim c = _source(_pos)
            If c = ChrW(13) Then
                _pos += 1
                If _pos < _source.Length AndAlso _source(_pos) = ChrW(10) Then
                    _pos += 1
                End If
                _line += 1
                _col = 1
                Return ChrW(13)
            ElseIf c = ChrW(10) Then
                _pos += 1
                _line += 1
                _col = 1
                Return ChrW(10)
            Else
                _pos += 1
                _col += 1
                Return c
            End If
        End Function

        Private Shared Function TryGetFixedWidthRange(suffix As String, ByRef minValue As BigInteger, ByRef maxValue As BigInteger) As Boolean
            Select Case suffix
                Case "i8"
                    minValue = BigInteger.Parse("-128", CultureInfo.InvariantCulture)
                    maxValue = BigInteger.Parse("127", CultureInfo.InvariantCulture)
                Case "i16"
                    minValue = BigInteger.Parse("-32768", CultureInfo.InvariantCulture)
                    maxValue = BigInteger.Parse("32767", CultureInfo.InvariantCulture)
                Case "i32"
                    minValue = BigInteger.Parse("-2147483648", CultureInfo.InvariantCulture)
                    maxValue = BigInteger.Parse("2147483647", CultureInfo.InvariantCulture)
                Case "i64"
                    minValue = BigInteger.Parse("-9223372036854775808", CultureInfo.InvariantCulture)
                    maxValue = BigInteger.Parse("9223372036854775807", CultureInfo.InvariantCulture)
                Case "u8"
                    minValue = BigInteger.Zero
                    maxValue = BigInteger.Parse("255", CultureInfo.InvariantCulture)
                Case "u16"
                    minValue = BigInteger.Zero
                    maxValue = BigInteger.Parse("65535", CultureInfo.InvariantCulture)
                Case "u32"
                    minValue = BigInteger.Zero
                    maxValue = BigInteger.Parse("4294967295", CultureInfo.InvariantCulture)
                Case "u64"
                    minValue = BigInteger.Zero
                    maxValue = BigInteger.Parse("18446744073709551615", CultureInfo.InvariantCulture)
                Case Else
                    minValue = BigInteger.Zero
                    maxValue = BigInteger.Zero
                    Return False
            End Select
            Return True
        End Function

        Private Shared Function IsWhitespace(c As Char) As Boolean
            Return c = " "c OrElse c = vbTab OrElse c = vbLf OrElse c = vbCr
        End Function

        Private Shared Function IsAsciiDigit(c As Char) As Boolean
            Dim code = AscW(c)
            Return code >= 48 AndAlso code <= 57
        End Function

        Private Shared Function IsUpperAscii(c As Char) As Boolean
            Dim code = AscW(c)
            Return code >= 65 AndAlso code <= 90
        End Function

        Private Shared Function IsLowerAscii(c As Char) As Boolean
            Dim code = AscW(c)
            Return code >= 97 AndAlso code <= 122
        End Function

        Private Shared Function IsAsciiLetter(c As Char) As Boolean
            Return IsUpperAscii(c) OrElse IsLowerAscii(c)
        End Function

        Private Shared Function IsHexDigit(c As Char) As Boolean
            Dim code = AscW(c)
            Return (code >= 48 AndAlso code <= 57) OrElse (code >= 65 AndAlso code <= 70) OrElse (code >= 97 AndAlso code <= 102)
        End Function

        Private Shared Function IsDigitForBase(c As Char, numberBase As Integer) As Boolean
            Select Case numberBase
                Case 2
                    Return c = "0"c OrElse c = "1"c
                Case 8
                    Return AscW(c) >= 48 AndAlso AscW(c) <= 55
                Case 16
                    Return IsHexDigit(c)
                Case Else
                    Return IsAsciiDigit(c)
            End Select
        End Function

        Private Shared Function DigitValue(c As Char) As Integer
            Dim code = AscW(c)
            If code >= 48 AndAlso code <= 57 Then Return code - 48
            If code >= 65 AndAlso code <= 70 Then Return code - 65 + 10
            If code >= 97 AndAlso code <= 102 Then Return code - 97 + 10
            Return 0
        End Function

        Private Shared Function IsValueStart(c As Char) As Boolean
            Return IsLowerAscii(c) OrElse c = "_"c
        End Function

        Private Shared Function IsIdentifierPart(c As Char) As Boolean
            Return IsAsciiLetter(c) OrElse IsAsciiDigit(c) OrElse c = "_"c OrElse c = "'"c
        End Function

        Private Shared Function IsSymbolicChar(c As Char) As Boolean
            Return SymbolicCharacters.IndexOf(c) >= 0
        End Function

        Private Shared Function DescribeChar(c As Char) As String
            If AscW(c) < 32 OrElse AscW(c) = 127 Then
                Return String.Format(CultureInfo.InvariantCulture, "U+{0:X4}", AscW(c))
            End If
            Return "'" & c.ToString() & "'"
        End Function
    End Class

End Namespace
