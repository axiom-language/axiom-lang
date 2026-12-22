Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Text.Json

''' <summary>Exports the AXIOM v1.0 grammar and lexical summary as JSON (axc --grammar).</summary>
Public Module GrammarProvider

    Public Function GetGrammarJson() As String
        Dim reservedWords As String() = {
            "def", "defn", "data", "use", "module", "if", "when", "guard",
            "let", "fn", "loop", "recur", "for", "for_collect", "while",
            "match", "and", "or", "set!", "cond", "else", "_", "as", "at", "->", "true", "false"
        }

        Dim rules As New Dictionary(Of String, String) From {
            {"program", "form*"},
            {"form", "def | expr"},
            {"def", "(defn ident param* -> type expr+) | (def ident type expr) | (data Uident (ident*) ctor*) | (use modid ([ident*] | *)) | (module modid form*)"},
            {"param", "(ident type)"},
            {"fparam", "ident | (ident type)"},
            {"ctor", "Uident | (Uident field*)"},
            {"field", "type | (ident type)"},
            {"type", "Uident | () | (-> type* type) | (Tuple type*) | (Uident type*) | ident"},
            {"literal", "number | string | char | true | false | ()"},
            {"expr", "literal | ident | qualid | () | (expr expr*) | (at expr+) | (if expr expr expr) | (when expr expr+) | (let (binding*) expr+) | (fn (fparam*) [-> type] expr+) | (loop (binding*) expr+) | (recur expr*) | (for (pattern expr) expr+) | (for_collect (pattern expr) expr) | (while expr expr+) | (match expr clause+) | (cond (expr expr)* (else expr)) | (and expr*) | (or expr*) | (set! place expr) | [expr*] | {expr*} | #{expr*}"},
            {"binding", "(ident expr) | (ident type expr)"},
            {"clause", "(pattern expr+)"},
            {"pattern", "_ | ident | literal | Uident | (Uident pattern*) | (pattern+) | (as ident pattern) | (guard pattern expr)"},
            {"place", "(at expr+)"}
        }

        Dim tokens As New Dictionary(Of String, Object) From {
            {"value_identifier", "[a-z_][a-zA-Z0-9_']*!?"},
            {"type_identifier", "[A-Z][a-zA-Z0-9_']*"},
            {"symbolic_identifier", "[!$%&*+-./<=>?@^|~]+"},
            {"field_accessor", ".[a-zA-Z_][a-zA-Z0-9_']*"},
            {"qualified_name", "ident::ident"},
            {"whitespace", "spaces, tabs, LF, CR are insignificant"},
            {"line_comment", "; to end of line"},
            {"block_comment", "#| ... |# (non-nesting)"},
            {"string_literal", "double-quoted UTF-8 with escapes: backslash n, t, r, quote, backslash, 0, u{HEX}"},
            {"char_literal", "#\a, #\newline, #\tab, #\space, #\u{HEX}"},
            {"integer_literal", "decimal, 0x hex, 0b binary, 0o octal, optional _ separators, optional - at token start"},
            {"decimal_literal", "digits with optional fraction and exponent"},
            {"fixed_width_suffix", "i8 i16 i32 i64 u8 u16 u32 u64"},
            {"float_suffix", "f32 f64"},
            {"set_literal", "#{expr*}"},
            {"vector_literal", "[expr*]"},
            {"map_literal", "{expr*}"}
        }

        Dim semantics As New Dictionary(Of String, Object) From {
            {"whitespace_insignificant", True},
            {"core_forms_not_imported", New String() {"at", "set!"}},
            {"prelude_auto_imported", True},
            {"map_constructor", "literal {} / {k v ...}; there is no (map ...) constructor"},
            {"guard_keyword", "guard (pattern guard); guarded patterns do not count toward exhaustiveness"},
            {"fn_parameter_list", "one parenthesized list; each fparam is x or (x T)"},
            {"for_pattern", "must be irrefutable"},
            {"conditional_forms", New String() {"if", "when", "cond", "match"}},
            {"reserved_word_mod", "mod is a prelude function, not a keyword; module declaration uses keyword module"}
        }

        Dim diagnosticCodes As New List(Of Object)()
        For Each entry In DiagnosticCatalog.AllEntries()
            diagnosticCodes.Add(New Dictionary(Of String, Object) From {
                {"code", entry.Code},
                {"title", entry.Title},
                {"explanation", entry.Explanation},
                {"repair_plan", entry.RepairPlan}
            })
        Next

        Dim grammar As New Dictionary(Of String, Object) From {
            {"language", "AXIOM"},
            {"version", "1.0"},
            {"file_extension", ".axm"},
            {"compiler", "axc"},
            {"reserved_words", reservedWords},
            {"tokens", tokens},
            {"rules", rules},
            {"semantics", semantics},
            {"diagnostic_codes", diagnosticCodes}
        }

        Dim options As New JsonSerializerOptions With {
            .WriteIndented = True
        }
        Return JsonSerializer.Serialize(grammar, options)
    End Function

End Module
