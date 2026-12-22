Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>Prelude / str / io / test / rand standard-library builtins.</summary>
    Friend Partial Class LlvmIRGenerator

        Private Const StdTrapMsgAssertEq As String = "assert= failed: values are not equal"
        Private Const StdTrapMsgAssertClose As String = "assert_close!: condition failed"

        ' -----------------------------------------------------------------
        ' Top-level dispatch
        ' -----------------------------------------------------------------

        Friend Function TryInferStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            If TryInferPreludeStdCall(name, expr, scope, result) Then Return True
            If TryInferStrIoStdCall(name, expr, scope, result) Then Return True
            If TryInferCollStdCall(name, expr, scope, result) Then Return True
            If TryInferMathStdCall(name, expr, scope, result) Then Return True
            If TryInferAlgoStdCall(name, expr, scope, result) Then Return True
            Return False
        End Function

        Friend Function TryInferStdCallWithExpected(name As String, expr As CallExprNode, expected As AxType, scope As InferScope) As AxType
            If Not expected.IsVec AndAlso Not expected.IsSet AndAlso Not expected.IsList AndAlso Not expected.IsMap AndAlso Not expected.IsHandle Then Return Nothing
            Select Case name
                Case "vec"
                    If expected.IsVec AndAlso expr.Arguments.Count = 0 Then
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "set"
                    If expected.IsSet AndAlso expr.Arguments.Count = 0 Then
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "list"
                    If expected.IsList AndAlso expr.Arguments.Count = 0 Then
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "identity", "mat"
                    ' handled by math group
            End Select
            If (name = "identity" OrElse name = "mat" OrElse name = "fenwick" OrElse name = "heap" OrElse name = "deque" OrElse name = "segtree") Then
                Return TryInferStdCallWithExpectedMathAlgo(name, expr, expected, scope)
            End If
            Return Nothing
        End Function

        Friend Function TryEmitStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue, ByRef handled As Boolean) As Boolean
            handled = False
            If TryEmitPreludeStdCall(ctx, name, callExpr, value) Then
                handled = True
                Return True
            End If
            If TryEmitStrIoStdCall(ctx, name, callExpr, value) Then
                handled = True
                Return True
            End If
            If TryEmitCollStdCall(ctx, name, callExpr, value) Then
                handled = True
                Return True
            End If
            If TryEmitMathStdCall(ctx, name, callExpr, value) Then
                handled = True
                Return True
            End If
            If TryEmitAlgoStdCall(ctx, name, callExpr, value) Then
                handled = True
                Return True
            End If
            Return False
        End Function

        Private Sub RequireStdArgCount(name As String, expr As CallExprNode, minCount As Integer, maxCount As Integer)
            If expr.Arguments.Count < minCount OrElse expr.Arguments.Count > maxCount Then
                Dim expected = If(minCount = maxCount, minCount.ToString(), minCount.ToString() & ".." & maxCount.ToString())
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " expects " & expected & " argument(s), found " & expr.Arguments.Count.ToString(), Nothing)
            End If
        End Sub

        ' -----------------------------------------------------------------
        ' Prelude additions
        ' -----------------------------------------------------------------

        Private Function TryInferPreludeStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "pow"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not (t.IsNumeric AndAlso Not t.IsVector) Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "pow base must be Int, F32 or F64, found " & t.Describe(), Nothing)
                    Dim e = InferExpr(expr.Arguments(1), scope)
                    RequireArrayIndex(e, expr.Arguments(1).Span, "pow exponent")
                    result = t
                Case "gcd", "lcm"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    Dim b = InferExprExpected(expr.Arguments(1), a, scope, name & " argument")
                    If Not a.IsInteger Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires integer operands", Nothing)
                    result = a
                Case "floor", "ceil", "trunc", "round"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not t.IsNumeric Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a numeric argument", Nothing)
                    result = t
                Case "exp", "log", "sin", "cos", "tan"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not (t.IsFloat) Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires an F32/F64 argument", Nothing)
                    result = t
                Case "nan?"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not t.IsFloat Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "nan? requires an F32/F64 argument", Nothing)
                    result = AxType.BoolType
                Case "total_cmp"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    If Not a.IsFloat OrElse a.IRType.Kind <> IRTypeKind.Float64 Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "total_cmp requires F64 arguments", Nothing)
                    InferExprExpected(expr.Arguments(1), a, scope, "total_cmp argument")
                    result = AxType.OrderingType
                Case "cmp"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    InferExprExpected(expr.Arguments(1), a, scope, "cmp argument")
                    EnsureStdComparable(a, expr.Span, "cmp")
                    result = AxType.OrderingType
                Case "wrap+", "wrap-", "wrap*"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    Dim b = InferExprExpected(expr.Arguments(1), a, scope, name & " argument")
                    If Not a.IsInteger Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires integer operands", Nothing)
                    result = a
                Case "toI8", "toI16", "toI32", "toI64", "toU8", "toU16", "toU32", "toU64"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not t.IsInteger Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires an integer argument", Nothing)
                    result = AxType.IntegerType(IRType.Int(StdIntWidthOfConversion(name)))
                Case "assert="
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    InferExprExpected(expr.Arguments(1), a, scope, "assert= argument")
                    EnsureStdComparable(a, expr.Span, "assert=")
                    result = AxType.UnitType
                Case "assert_close!"
                    RequireStdArgCount(name, expr, 3, 3)
                    For Each arg In expr.Arguments
                        Dim at = InferExpr(arg, scope)
                        If Not at.IsFloat OrElse at.IRType.Kind <> IRTypeKind.Float64 Then Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "assert_close! requires F64 arguments", Nothing)
                    Next
                    result = AxType.UnitType
                Case "str"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    EnsureStdPrintable(t, expr.Arguments(0).Span, "str")
                    result = AxType.StrType
                Case "fmt"
                    If expr.Arguments.Count < 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "fmt requires at least a format string argument", Nothing)
                    Dim ft = InferExpr(expr.Arguments(0), scope)
                    EnsureAssignable(AxType.StrType, ft, expr.Arguments(0).Span, "fmt format string")
                    For i As Integer = 1 To expr.Arguments.Count - 1
                        Dim at = InferExpr(expr.Arguments(i), scope)
                        EnsureStdPrintable(at, expr.Arguments(i).Span, "fmt argument")
                    Next
                    result = AxType.StrType
                Case "assert!"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim ct = InferExpr(expr.Arguments(0), scope)
                    EnsureAssignable(AxType.BoolType, ct, expr.Arguments(0).Span, "assert! condition")
                    result = AxType.UnitType
                Case "panic"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim pt = InferExpr(expr.Arguments(0), scope)
                    EnsureAssignable(AxType.StrType, pt, expr.Arguments(0).Span, "panic message")
                    result = AxType.BottomType
                Case "read_int"
                    RequireStdArgCount(name, expr, 0, 0)
                    result = AxType.IntegerType(IRType.I64)
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Function StdIntWidthOfConversion(name As String) As Integer
            Select Case name
                Case "toI8", "toU8" : Return 8
                Case "toI16", "toU16" : Return 16
                Case "toI32", "toU32" : Return 32
                Case Else : Return 64
            End Select
        End Function

        Private Function TryEmitPreludeStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Dim args As List(Of IRValue)
            Select Case name
                Case "pow"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    If t.IsInteger Then
                        Dim aw = EmitToWord(ctx, args(0), t)
                        Dim w = CallRuntime(ctx, "axm_pow_i64", IRType.I64, aw, args(1))
                        value = EmitFromWord(ctx, w, t)
                    Else
                        Dim d = ToDoubleValue(ctx, args(0), t)
                        Dim r = CallRuntime(ctx, "axm_pow_f64", IRType.Double, d, args(1))
                        value = FromDoubleValue(ctx, r, t)
                    End If
                Case "gcd", "lcm"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim aw = EmitToWord(ctx, args(0), t)
                    Dim bw = EmitToWord(ctx, args(1), t)
                    Dim fnName = If(name = "gcd", "axm_gcd_i64", "axm_lcm_i64")
                    Dim r = CallRuntime(ctx, fnName, IRType.I64, aw, bw)
                    value = EmitFromWord(ctx, r, t)
                Case "floor", "ceil", "trunc", "round"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    If t.IsInteger Then
                        value = args(0)
                    Else
                        Dim d = ToDoubleValue(ctx, args(0), t)
                        Dim r = CallRuntime(ctx, "axm_" & name & "_f64", IRType.Double, d)
                        value = FromDoubleValue(ctx, r, t)
                    End If
                Case "exp", "log", "sin", "cos", "tan"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim d = ToDoubleValue(ctx, args(0), t)
                    Dim r = CallRuntime(ctx, "axm_" & name & "_f64", IRType.Double, d)
                    value = FromDoubleValue(ctx, r, t)
                Case "nan?"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim d = ToDoubleValue(ctx, args(0), t)
                    Dim r = CallRuntime(ctx, "axm_nan", IRType.I64, d)
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "total_cmp"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_total_cmp", IRType.I32, args(0), args(1))
                Case "cmp"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    value = EmitCompareValues(ctx, args(0), args(1), t)
                Case "wrap+", "wrap-", "wrap*"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim code = If(name = "wrap+", IRBinaryOp.[Add], If(name = "wrap-", IRBinaryOp.[Sub], IRBinaryOp.[Mul]))
                    value = EmitBinary(ctx, code, args(0), args(1), t.IRType)
                Case "toI8", "toI16", "toI32", "toI64", "toU8", "toU16", "toU32", "toU64"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim target = TypeOfExpr(callExpr)
                    Dim w = EmitToWord(ctx, args(0), t)
                    value = EmitFromWord(ctx, w, target)
                Case "assert="
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim eq = EmitEqualValues(ctx, args(0), args(1), t)
                    Dim eqWord = EmitCast(ctx, IRCastOp.ZExt, eq, IRType.I1, IRType.I64)
                    CallRuntimeVoid(ctx, "axm_assert", eqWord, New IRGlobalRef(GetStringGlobal(StdTrapMsgAssertEq), IRType.Ptr))
                    value = Nothing
                Case "assert_close!"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_assert_close", args(0), args(1), args(2))
                    value = Nothing
                Case "str"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    value = EmitValueToStr(ctx, args(0), t)
                Case "fmt"
                    args = EvalArgs(ctx, callExpr)
                    Dim sv = CallRuntime(ctx, "axm_vec_new", IRType.Ptr, IRConstant.Int(0, 64))
                    For i As Integer = 1 To args.Count - 1
                        Dim at = TypeOfExpr(callExpr.Arguments(i))
                        Dim part = EmitValueToStr(ctx, args(i), at)
                        CallRuntimeVoid(ctx, "axm_vec_push", sv, EmitPtrWord(ctx, part))
                    Next
                    value = CallRuntime(ctx, "axm_fmt", IRType.Ptr, args(0), sv)
                Case "assert!"
                    args = EvalArgs(ctx, callExpr)
                    Dim condWord = EmitCast(ctx, IRCastOp.ZExt, args(0), IRType.I1, IRType.I64)
                    CallRuntimeVoid(ctx, "axm_assert", condWord, New IRGlobalRef(GetStringGlobal("assert! failed"), IRType.Ptr))
                    value = Nothing
                Case "panic"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_trap", args(0))
                    EmitRawUnreachable(ctx)
                    value = Nothing
                Case "read_int"
                    value = CallRuntime(ctx, "axm_read_int", IRType.I64)
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Function ToDoubleValue(ctx As FunctionContext, value As IRValue, t As AxType) As IRValue
            If t.IRType.Kind = IRTypeKind.Float32 Then
                Return EmitCast(ctx, IRCastOp.FPExt, value, IRType.Float, IRType.Double)
            End If
            If t.IsInteger Then
                Dim w = EmitToWord(ctx, value, t)
                Return EmitCast(ctx, IRCastOp.SIToFP, w, IRType.I64, IRType.Double)
            End If
            Return value
        End Function

        Private Function FromDoubleValue(ctx As FunctionContext, value As IRValue, t As AxType) As IRValue
            If t.IRType.Kind = IRTypeKind.Float32 Then
                Return EmitCast(ctx, IRCastOp.FPTrunc, value, IRType.Double, IRType.Float)
            End If
            Return value
        End Function

        ' -----------------------------------------------------------------
        ' str / io / test / rand
        ' -----------------------------------------------------------------

        Private Function TryInferStrIoStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "chars"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "chars argument")
                    result = AxType.VecOf(AxType.CharType)
                Case "split"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "split string")
                    InferExprExpected(expr.Arguments(1), AxType.StrType, scope, "split separator")
                    result = AxType.VecOf(AxType.StrType)
                Case "join"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "join separator")
                    InferExprExpected(expr.Arguments(1), AxType.VecOf(AxType.StrType), scope, "join vector")
                    result = AxType.StrType
                Case "parse_int"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "parse_int argument")
                    result = AxType.OptOf(AxType.IntegerType(IRType.I64))
                Case "parse_f64"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "parse_f64 argument")
                    result = AxType.OptOf(AxType.FloatType(IRType.Double))
                Case "parse_rat"
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported, "parse_rat/Rat values are not supported by the LLVM backend yet", Nothing)
                    result = AxType.BottomType
                Case "char_at"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "char_at string")
                    Dim idx = InferExpr(expr.Arguments(1), scope)
                    RequireArrayIndex(idx, expr.Arguments(1).Span, "char_at index")
                    result = AxType.OptOf(AxType.CharType)
                Case "ord"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.CharType, scope, "ord argument")
                    result = AxType.IntegerType(IRType.I64)
                Case "chr"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim cp = InferExpr(expr.Arguments(0), scope)
                    RequireArrayIndex(cp, expr.Arguments(0).Span, "chr code point")
                    result = AxType.CharType
                Case "starts_with?", "ends_with?"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, name & " string")
                    InferExprExpected(expr.Arguments(1), AxType.StrType, scope, name & " prefix/suffix")
                    result = AxType.BoolType
                Case "find_str"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "find_str string")
                    InferExprExpected(expr.Arguments(1), AxType.StrType, scope, "find_str needle")
                    result = AxType.OptOf(AxType.IntegerType(IRType.I64))
                Case "trim"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "trim argument")
                    result = AxType.StrType
                Case "print", "println", "eprint", "eprintln"
                    If expr.Arguments.Count > 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " accepts at most one argument", Nothing)
                    If expr.Arguments.Count = 1 Then
                        Dim at = InferExpr(expr.Arguments(0), scope)
                        EnsureStdPrintable(at, expr.Arguments(0).Span, name)
                    End If
                    result = AxType.UnitType
                Case "write"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "write argument")
                    result = AxType.UnitType
                Case "flush!"
                    RequireStdArgCount(name, expr, 0, 0)
                    result = AxType.UnitType
                Case "read_line"
                    RequireStdArgCount(name, expr, 0, 0)
                    result = AxType.OptOf(AxType.StrType)
                Case "read_ints"
                    RequireStdArgCount(name, expr, 0, 0)
                    result = AxType.VecOf(AxType.IntegerType(IRType.I64))
                Case "read_all"
                    RequireStdArgCount(name, expr, 0, 0)
                    result = AxType.StrType
                Case "read_file"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "read_file path")
                    result = AxType.StrType
                Case "write_file"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "write_file path")
                    InferExprExpected(expr.Arguments(1), AxType.StrType, scope, "write_file content")
                    result = AxType.UnitType
                Case "file_exists?"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.StrType, scope, "file_exists? path")
                    result = AxType.BoolType
                Case "bytes", "read_bytes"
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported, "Bytes values are not supported by the LLVM backend yet", "use Str / read_all (UTF-8 text) instead")
                    result = AxType.BottomType
                Case "rng"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim seed = InferExpr(expr.Arguments(0), scope)
                    RequireArrayIndex(seed, expr.Arguments(0).Span, "rng seed")
                    result = AxType.HandleOf("Rng")
                Case "next_int"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Rng"), scope, "next_int generator")
                    result = AxType.IntegerType(IRType.I64)
                Case "next_f64"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Rng"), scope, "next_f64 generator")
                    result = AxType.FloatType(IRType.Double)
                Case "shuffle!"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Rng"), scope, "shuffle! generator")
                    Dim vecT = InferExpr(expr.Arguments(1), scope)
                    If Not vecT.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "shuffle! requires a (Vec T) as second argument", Nothing)
                    result = AxType.UnitType
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Function TryEmitStrIoStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Dim args As List(Of IRValue)
            Select Case name
                Case "chars"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_chars", IRType.Ptr, args(0))
                Case "split"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_split", IRType.Ptr, args(0), args(1))
                Case "join"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_join", IRType.Ptr, args(0), args(1))
                Case "parse_int"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_parse_int_opt", IRType.Ptr, args(0))
                Case "parse_f64"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_parse_f64_opt", IRType.Ptr, args(0))
                Case "char_at"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_get_opt", IRType.Ptr, args(0), args(1))
                Case "ord"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_ord", IRType.I64, args(0))
                Case "chr"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_chr", IRType.I32, args(0))
                Case "starts_with?"
                    args = EvalArgs(ctx, callExpr)
                    Dim r = CallRuntime(ctx, "axm_str_starts_with", IRType.I64, args(0), args(1))
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "ends_with?"
                    args = EvalArgs(ctx, callExpr)
                    Dim r = CallRuntime(ctx, "axm_str_ends_with", IRType.I64, args(0), args(1))
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "find_str"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_find_opt", IRType.Ptr, args(0), args(1))
                Case "trim"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_str_trim", IRType.Ptr, args(0))
                Case "print", "println", "eprint", "eprintln"
                    Dim isErr = (name = "eprint" OrElse name = "eprintln")
                    Dim printFn = If(isErr, "axm_eprint_str", "axm_print_str")
                    If callExpr.Arguments.Count = 1 Then
                        Dim v = EmitExpr(ctx, callExpr.Arguments(0))
                        Dim at = TypeOfExpr(callExpr.Arguments(0))
                        Dim s = EmitValueToStr(ctx, v, at)
                        CallRuntimeVoid(ctx, printFn, s)
                    End If
                    If name = "println" OrElse name = "eprintln" Then
                        CallRuntimeVoid(ctx, printFn, New IRGlobalRef(GetStringGlobal(ChrW(10)), IRType.Ptr))
                    End If
                    value = Nothing
                Case "write"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_print_str", args(0))
                    value = Nothing
                Case "flush!"
                    CallRuntimeVoid(ctx, "axm_flush")
                    value = Nothing
                Case "read_line"
                    value = CallRuntime(ctx, "axm_read_line_opt", IRType.Ptr)
                Case "read_ints"
                    value = CallRuntime(ctx, "axm_read_ints", IRType.Ptr)
                Case "read_all"
                    value = CallRuntime(ctx, "axm_read_all", IRType.Ptr)
                Case "read_file"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_read_file", IRType.Ptr, args(0))
                Case "write_file"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_write_file", args(0), args(1))
                    value = Nothing
                Case "file_exists?"
                    args = EvalArgs(ctx, callExpr)
                    Dim r = CallRuntime(ctx, "axm_file_exists", IRType.I64, args(0))
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "rng"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_rng_new", IRType.Ptr, args(0))
                Case "next_int"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_rng_next_int", IRType.I64, args(0))
                Case "next_f64"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_rng_next_f64", IRType.Double, args(0))
                Case "shuffle!"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_rng_shuffle", args(0), args(1))
                    value = Nothing
                Case Else
                    Return False
            End Select
            Return True
        End Function

    End Class

End Namespace
