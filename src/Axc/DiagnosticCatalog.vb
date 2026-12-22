Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq

''' <summary>Human-readable explanation for a diagnostic code.</summary>
Public NotInheritable Class DiagnosticHelpEntry
    Public ReadOnly Property Code As String
    Public ReadOnly Property Title As String
    Public ReadOnly Property Explanation As String
    Public ReadOnly Property RepairPlan As String

    Public Sub New(code As String, title As String, explanation As String, repairPlan As String)
        Me.Code = code
        Me.Title = title
        Me.Explanation = explanation
        Me.RepairPlan = repairPlan
    End Sub

    Public Function FormatText() As String
        Return Code & " — " & Title & Environment.NewLine &
               Environment.NewLine &
               "Explanation:" & Environment.NewLine &
               Explanation & Environment.NewLine &
               Environment.NewLine &
               "Repair plan:" & Environment.NewLine &
               RepairPlan
    End Function
End Class

''' <summary>Catalog used by 'axc explain CODE'.</summary>
Public Module DiagnosticCatalog
    Private ReadOnly _entries As Dictionary(Of String, DiagnosticHelpEntry) = BuildEntries()

    Private Function BuildEntries() As Dictionary(Of String, DiagnosticHelpEntry)
        Dim list As New List(Of DiagnosticHelpEntry) From {
            New DiagnosticHelpEntry("E1002", "type mismatch",
                "The expected type and the inferred type of an expression do not match. AXIOM only permits lossless Int -> Rat promotion; Int/Rat -> F64, fixed-width mixing, and other numeric mixes are rejected.",
                "Check the function signature and the literal type. Write 1.0 for an F64 literal; use toF64, toRat or toInt for explicit conversions; annotate let bindings when inference is ambiguous."),
            New DiagnosticHelpEntry("L0001", "invalid character",
                "A character outside the AXIOM ASCII syntax was encountered outside a string, character literal or comment, or '#' was used in an unsupported way.",
                "Remove or escape the character. Non-ASCII text is allowed only inside strings, character literals and comments."),
            New DiagnosticHelpEntry("L0002", "unterminated block comment",
                "A #| block comment reached end of file before its closing |# delimiter.",
                "Add the matching |# delimiter. Block comments are non-nesting."),
            New DiagnosticHelpEntry("L0003", "unterminated string literal",
                "A string literal reached end of file without a closing double quote.",
                "Close the string with a double quote and escape embedded quotes with a backslash."),
            New DiagnosticHelpEntry("L0004", "invalid escape sequence",
                "A string escape is not one of the supported escapes or a \u{...} escape is malformed/out of range.",
                "Use only \n \t \r, the quote and backslash escapes, \0, or \u{HEX} with a valid Unicode scalar value."),
            New DiagnosticHelpEntry("L0005", "invalid character literal",
                "A character literal is unterminated, uses an unknown character name, or encodes an invalid Unicode scalar value.",
                "Use #\a, #\newline, #\tab, #\space or #\u{HEX} with 1..6 hexadecimal digits representing a non-surrogate scalar value."),
            New DiagnosticHelpEntry("L0006", "invalid number literal",
                "A numeric literal has no digits after a base prefix, uses an invalid digit for its base, or has a malformed exponent.",
                "Check 0x/0b/0o prefixes, use binary digits 0-1, octal 0-7, hexadecimal 0-9a-fA-F, and give every exponent at least one digit (for example 1e9 or 1.5e-3)."),
            New DiagnosticHelpEntry("L0007", "invalid numeric suffix",
                "A numeric literal carries a suffix that is not valid for its kind.",
                "Integer literals accept i8 i16 i32 i64 u8 u16 u32 u64; decimal literals accept f32 and f64 (for example 1i64 or 1.0f64)."),
            New DiagnosticHelpEntry("L0008", "invalid qualified name",
                "A module-qualified name after :: is missing or malformed.",
                "Write module::name, for example str::join or algo::dsu_find."),
            New DiagnosticHelpEntry("L0009", "number out of fixed-width range",
                "A literal with a fixed-width suffix does not fit the range of that type.",
                "Choose a wider suffix (i16/i32/i64 or u8/u16/u32/u64) or remove the suffix to use arbitrary-precision Int."),
            New DiagnosticHelpEntry("P0101", "unclosed delimiter",
                "An opening parenthesis, bracket or brace was not closed before end of file.",
                "Add the matching closing delimiter: ) for (, ] for [, } for { or })."),
            New DiagnosticHelpEntry("P0102", "unexpected closing delimiter",
                "A closing delimiter appears with no matching open delimiter.",
                "Remove the extra closing delimiter or add its matching opening delimiter."),
            New DiagnosticHelpEntry("P0103", "mismatched delimiter",
                "A closing delimiter does not match the currently open delimiter.",
                "Close each (, [ and { with its corresponding ), ] or }."),
            New DiagnosticHelpEntry("P0104", "malformed form",
                "A special form or top-level definition does not have the shape required by the grammar.",
                "Check the template for this form in README/SKILL (for example if requires exactly three arguments and cond requires a final else clause)."),
            New DiagnosticHelpEntry("P0105", "invalid pattern",
                "A pattern is not one of: _, a variable, a literal, a nullary constructor, (Ctor pattern...), a tuple pattern, (as name pattern), or (guard pattern condition). The binder of for/for_collect must also be irrefutable.",
                "Rewrite the pattern using only documented pattern forms; use a variable or _ as the for/for_collect binder."),
            New DiagnosticHelpEntry("P0106", "invalid type",
                "A type annotation is not a type name, type variable, (), (-> ...), (Tuple ...), or a type application starting with an uppercase name.",
                "Check the type syntax, for example Int, (Vec Int), (Map K V), (-> A B R) or ()."),
            New DiagnosticHelpEntry("P0107", "invalid expression",
                "An expression position contains a reserved keyword, a definition form, or a token that cannot be an expression.",
                "Move definitions to top level and use only documented expression forms and special forms in expression positions."),
            New DiagnosticHelpEntry("P0108", "invalid definition",
                "A top-level definition has an invalid name or an unsupported shape.",
                "Check defn/def/data/use/module syntax: names are lowercase value identifiers (except data type and constructor names, which are uppercase), and defn must contain -> and a body."),
            New DiagnosticHelpEntry("G0001", "unsupported construct in LLVM backend",
                "The AXIOM construct or type is valid in the language design but is not implemented by the current LLVM backend.",
                "Use the supported subset: scalar/aggregate types (Int/Bool/Char/Str/F32/F64, (Vec T), (Opt T), (Res T E), (List T), (Set T), (Map K V), (Ref T), (Tuple ...), function values, (V2/V4/V8/V16 T) SIMD vectors, handles Dsu/Heap/Deque/SegTree/Fenwick/Graph/Rng) and the implemented standard library (prelude, coll, math, str/io/test/rand, algo). Rat/Bytes/arr/user data declarations are not implemented yet. Native libraries still pass raw (Arr F64) buffers."),
            New DiagnosticHelpEntry("G0002", "undefined name in LLVM backend",
                "A variable or function referenced by the compiled program is not defined in the current scope or top-level definitions.",
                "Check spelling and define the name with let/loop binding, defn parameter, top-level def or defn."),
            New DiagnosticHelpEntry("G0003", "type mismatch in LLVM backend",
                "The LLVM backend inference found incompatible operand, argument, binding, branch or return types.",
                "Make both sides use the same type. AXIOM has no implicit conversions except Int->Rat; use explicit toF64/toInt and matching literals (1 vs 1.0)."),
            New DiagnosticHelpEntry("G0004", "internal LLVM IR generation failure",
                "An unexpected internal error occurred while lowering the AST to LLVM IR objects/text.",
                "Inspect the source with --ast and report the construct together with this message."),
            New DiagnosticHelpEntry("G0005", "LLVM compilation or linking failed",
                "LLVM-C.dll/clang reported an error while verifying, emitting x64 code or linking the generated executable.",
                "Check that C:\clang+llvm-23.1.7-x86_64-pc-windows-msvc\bin exists and matches the process architecture, and inspect the LLVM error text."),
            New DiagnosticHelpEntry("J0001", "invalid axproj project JSON",
                "The *.axproj project file is not valid JSON or its root is not a JSON object.",
                "Fix the JSON syntax (comments and trailing commas are accepted by the loader) and ensure the root is { ... }."),
            New DiagnosticHelpEntry("J0002", "invalid axproj project metadata",
                "A project property has an unsupported type/value or unsupported outputType/targetTriple.",
                "Use outputType ""library"" (or staticLibrary/dll), targetTriple ""x86_64-pc-windows-msvc"", a simple outputName without path separators, and string/boolean/string-array values for metadata fields."),
            New DiagnosticHelpEntry("J0003", "no AXIOM source files found",
                "The project source include/exclude globs did not match any .axm file under the project directory.",
                "Place the .axm files in the project folder or adjust ""sources"": { ""include"": [""**/*.axm""], ""exclude"": [...] }; bin/**, obj/** and the output directory are excluded by default."),
            New DiagnosticHelpEntry("J0004", "project build I/O failure",
                "The project compiler could not enumerate/read a source file, create an output directory, or write the generated interop/artifact files.",
                "Check that the project directory, source files and outputDirectory/interopFile paths exist and are writable."),
            New DiagnosticHelpEntry("A0001", "unable to read input file",
                "axc could not read the source file from the supplied path.",
                "Verify that the path exists, is a readable file, and is passed as a separate argument (quote paths containing spaces)."),
            New DiagnosticHelpEntry("C0001", "missing or invalid CLI argument",
                "The command was invoked without a required input file or with malformed CLI arguments.",
                "Use axc --diags=json <file.axm>, axc --ir <file.axm>, axc build <file.axm|file.axproj>, axc run <file.axm>, axc --fmt <file.axm>, axc --grammar, or axc explain <CODE>."),
            New DiagnosticHelpEntry("S0001", "--safe analysis is not implemented",
                "The --safe trap-elimination pass (M6) is not available in this build; only syntax parsing was performed and no partiality-free proof was produced.",
                "Use --diags=json for syntax diagnostics now. Treat --safe as unavailable until the M6 analysis is implemented."),
            New DiagnosticHelpEntry("R0001", "compiled program execution failed",
                "The native executable was produced by LLVM, but axc could not start or execute it.",
                "Verify that the output executable exists, is not blocked by permissions/security policy, and can be launched directly.")
        }
        Dim map As New Dictionary(Of String, DiagnosticHelpEntry)(StringComparer.OrdinalIgnoreCase)
        For Each entry In list
            map(entry.Code) = entry
        Next
        Return map
    End Function

    Public Function Find(code As String) As DiagnosticHelpEntry
        If String.IsNullOrWhiteSpace(code) Then Return Nothing
        Dim entry As DiagnosticHelpEntry = Nothing
        If _entries.TryGetValue(code.Trim(), entry) Then Return entry
        Return Nothing
    End Function

    Public Function AllEntries() As IReadOnlyList(Of DiagnosticHelpEntry)
        Return _entries.Values.OrderBy(Function(e) e.Code, StringComparer.Ordinal).ToList()
    End Function
End Module
