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

    ''' <summary>
    ''' Core helpers shared by the AXIOM standard-library lowering:
    ''' runtime declaration/calls, uniform 64-bit word encoding, structural
    ''' equality/ordering/formatting helpers and closure utilities.
    ''' </summary>
    Friend Partial Class LlvmIRGenerator

        Private ReadOnly _stdCmpFuncs As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly _stdEqFuncs As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly _stdFmtFuncs As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly _stdThunks As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private _stdHelperCounter As Integer
        Private _stdLambdaCounter As Integer
        Private ReadOnly _exprFunctionTargets As New Dictionary(Of ExprNode, String)()

        ' -----------------------------------------------------------------
        ' Runtime function declaration / call helpers
        ' -----------------------------------------------------------------

        Friend Function DeclareRuntime(name As String, returnType As IRType, ParamArray parameterTypes As IRType()) As IRGlobalRef
            If _module.GetFunction(name) Is Nothing Then
                _module.DeclareFunction(name, returnType, parameterTypes)
            End If
            Return New IRGlobalRef(name, IRType.Ptr)
        End Function

        Friend Function CallRuntime(ctx As FunctionContext, name As String, returnType As IRType, ParamArray args As IRValue()) As IRRegister
            Dim ptypes = args.Select(Function(a) a.Type).ToArray()
            Dim callee = DeclareRuntime(name, returnType, ptypes)
            Return EmitCall(ctx, returnType, callee, args)
        End Function

        Friend Sub CallRuntimeVoid(ctx As FunctionContext, name As String, ParamArray args As IRValue())
            Dim ptypes = args.Select(Function(a) a.Type).ToArray()
            Dim callee = DeclareRuntime(name, IRType.Void, ptypes)
            EmitCall(ctx, IRType.Void, callee, args)
        End Sub

        Private Function NextStdHelperName(prefix As String) As String
            _stdHelperCounter += 1
            Return prefix & _stdHelperCounter.ToString(CultureInfo.InvariantCulture)
        End Function

        ' -----------------------------------------------------------------
        ' Uniform word encoding
        ' -----------------------------------------------------------------

        Friend Function StdTypeKey(t As AxType) As String
            Return t.Kind.ToString() & ":" & t.Describe()
        End Function

        Friend Function EmitToWord(ctx As FunctionContext, value As IRValue, t As AxType) As IRValue
            If value Is Nothing Then
                Fail(DummySpan(), DiagnosticCodes.IRCompileFailure, "internal error: cannot encode an empty value as a word", Nothing)
            End If
            Select Case t.Kind
                Case AxKind.IntValue
                    If t.IRType.BitWidth = 64 Then Return value
                    Return EmitCast(ctx, IRCastOp.SExt, value, t.IRType, IRType.I64)
                Case AxKind.Bool
                    Return EmitCast(ctx, IRCastOp.ZExt, value, IRType.I1, IRType.I64)
                Case AxKind.CharValue, AxKind.Ordering
                    Return EmitCast(ctx, IRCastOp.ZExt, value, IRType.I32, IRType.I64)
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then
                        Dim bits32 = EmitCast(ctx, IRCastOp.BitCast, value, t.IRType, IRType.I32)
                        Return EmitCast(ctx, IRCastOp.ZExt, bits32, IRType.I32, IRType.I64)
                    End If
                    Return EmitCast(ctx, IRCastOp.BitCast, value, t.IRType, IRType.I64)
                Case AxKind.Str, AxKind.ArrayValue, AxKind.VecValue, AxKind.OptValue, AxKind.ResValue,
                     AxKind.ListValue, AxKind.SetValue, AxKind.MapValue, AxKind.RefValue, AxKind.TupleValue,
                     AxKind.FunctionValue, AxKind.HandleValue, AxKind.BytesValue
                    Return EmitCast(ctx, IRCastOp.PtrToInt, value, IRType.Ptr, IRType.I64)
                Case Else
                    Fail(DummySpan(), DiagnosticCodes.IRTypeMismatch, "type " & t.Describe() & " cannot be stored in a container or closure", Nothing)
                    Return value
            End Select
        End Function

        Friend Function EmitFromWord(ctx As FunctionContext, word As IRValue, t As AxType) As IRValue
            Select Case t.Kind
                Case AxKind.IntValue
                    If t.IRType.BitWidth = 64 Then Return word
                    Return EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, t.IRType)
                Case AxKind.Bool
                    Return EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, IRType.I1)
                Case AxKind.CharValue, AxKind.Ordering
                    Return EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, IRType.I32)
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then
                        Dim bits32 = EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, IRType.I32)
                        Return EmitCast(ctx, IRCastOp.BitCast, bits32, IRType.I32, t.IRType)
                    End If
                    Return EmitCast(ctx, IRCastOp.BitCast, word, IRType.I64, t.IRType)
                Case AxKind.Str, AxKind.ArrayValue, AxKind.VecValue, AxKind.OptValue, AxKind.ResValue,
                     AxKind.ListValue, AxKind.SetValue, AxKind.MapValue, AxKind.RefValue, AxKind.TupleValue,
                     AxKind.FunctionValue, AxKind.HandleValue, AxKind.BytesValue
                    Return EmitCast(ctx, IRCastOp.IntToPtr, word, IRType.I64, IRType.Ptr)
                Case Else
                    Fail(DummySpan(), DiagnosticCodes.IRTypeMismatch, "type " & t.Describe() & " cannot be loaded from a word slot", Nothing)
                    Return word
            End Select
        End Function

        Friend Function EmitToPtr(ctx As FunctionContext, word As IRValue) As IRValue
            Return EmitCast(ctx, IRCastOp.IntToPtr, word, IRType.I64, IRType.Ptr)
        End Function

        Friend Function EmitPtrWord(ctx As FunctionContext, ptr As IRValue) As IRValue
            Return EmitCast(ctx, IRCastOp.PtrToInt, ptr, IRType.Ptr, IRType.I64)
        End Function

        ' -----------------------------------------------------------------
        ' Comparability / printability checks
        ' -----------------------------------------------------------------

        Friend Sub EnsureStdComparable(t As AxType, span As SourceSpan, context As String)
            If t Is Nothing Then Return
            Select Case t.Kind
                Case AxKind.FunctionValue, AxKind.HandleValue
                    Fail(span, DiagnosticCodes.IRTypeMismatch, "type " & t.Describe() & " is not comparable (" & context & ")", "functions and opaque handles cannot be compared, hashed or used as Map/Set keys")
                Case AxKind.ArrayValue, AxKind.VectorValue, AxKind.BytesValue
                    Fail(span, DiagnosticCodes.IRUnsupported, "comparison of " & t.Describe() & " is not supported by the LLVM backend (" & context & ")", Nothing)
                Case AxKind.OptValue, AxKind.ListValue, AxKind.VecValue, AxKind.SetValue, AxKind.RefValue
                    EnsureStdComparable(t.ElementType, span, context)
                Case AxKind.ResValue, AxKind.MapValue
                    EnsureStdComparable(t.ElementType, span, context)
                    EnsureStdComparable(t.ValueType, span, context)
                Case AxKind.TupleValue
                    For Each et In t.TupleElements
                        EnsureStdComparable(et, span, context)
                    Next
            End Select
        End Sub

        Friend Sub EnsureStdPrintable(t As AxType, span As SourceSpan, context As String)
            If t Is Nothing Then Return
            Select Case t.Kind
                Case AxKind.FunctionValue, AxKind.ArrayValue, AxKind.VectorValue, AxKind.RefValue, AxKind.BytesValue
                    Fail(span, DiagnosticCodes.IRUnsupported, "type " & t.Describe() & " is not printable (" & context & ")", Nothing)
                Case AxKind.OptValue, AxKind.ListValue, AxKind.VecValue, AxKind.SetValue
                    EnsureStdPrintable(t.ElementType, span, context)
                Case AxKind.ResValue, AxKind.MapValue
                    EnsureStdPrintable(t.ElementType, span, context)
                    EnsureStdPrintable(t.ValueType, span, context)
                Case AxKind.TupleValue
                    For Each et In t.TupleElements
                        EnsureStdPrintable(et, span, context)
                    Next
            End Select
        End Sub

        ' -----------------------------------------------------------------
        ' Comparator closure (Ordering tag 0/1/2)
        ' -----------------------------------------------------------------

        Friend Function EmitComparatorClosure(ctx As FunctionContext, t As AxType) As IRValue
            Dim fnName = GetCompareFunction(t)
            Dim codeRef = New IRGlobalRef(fnName, IRType.Ptr)
            Return CallRuntime(ctx, "axm_closure_new", IRType.Ptr, IRConstant.Int(0, 64), codeRef)
        End Function

        Friend Function EmitEqualityClosure(ctx As FunctionContext, t As AxType) As IRValue
            Dim fnName = GetEqualityFunction(t)
            Dim codeRef = New IRGlobalRef(fnName, IRType.Ptr)
            Return CallRuntime(ctx, "axm_closure_new", IRType.Ptr, IRConstant.Int(0, 64), codeRef)
        End Function

        Friend Function GetCompareFunction(t As AxType) As String
            EnsureStdComparable(t, DummySpan(), "cmp")
            Dim key = StdTypeKey(t)
            Dim existing As String = Nothing
            If _stdCmpFuncs.TryGetValue(key, existing) Then Return existing
            Dim name = NextStdHelperName("axm_tc_")
            _stdCmpFuncs(key) = name
            Dim ctx = NewHelperFunction(name, IRType.I64,
                                        New IRParameter("clos", IRType.Ptr),
                                        New IRParameter("a", IRType.I64),
                                        New IRParameter("b", IRType.I64))
            Dim ord = EmitCompareWords(ctx, New IRRegister("a", IRType.I64), New IRRegister("b", IRType.I64), t)
            Dim widened = EmitCast(ctx, IRCastOp.ZExt, ord, IRType.I32, IRType.I64)
            EmitRet(ctx, widened)
            Return name
        End Function

        Friend Function GetEqualityFunction(t As AxType) As String
            EnsureStdComparable(t, DummySpan(), "=")
            Dim key = StdTypeKey(t)
            Dim existing As String = Nothing
            If _stdEqFuncs.TryGetValue(key, existing) Then Return existing
            Dim name = NextStdHelperName("axm_te_")
            _stdEqFuncs(key) = name
            Dim ctx = NewHelperFunction(name, IRType.I64,
                                        New IRParameter("clos", IRType.Ptr),
                                        New IRParameter("a", IRType.I64),
                                        New IRParameter("b", IRType.I64))
            Dim eq = EmitEqWords(ctx, New IRRegister("a", IRType.I64), New IRRegister("b", IRType.I64), t)
            Dim widened = EmitCast(ctx, IRCastOp.ZExt, eq, IRType.I1, IRType.I64)
            EmitRet(ctx, widened)
            Return name
        End Function

        Friend Function EmitCompareValues(ctx As FunctionContext, a As IRValue, b As IRValue, t As AxType) As IRValue
            EnsureStdComparable(t, DummySpan(), "cmp")
            Dim wa = EmitToWord(ctx, a, t)
            Dim wb = EmitToWord(ctx, b, t)
            Return EmitCompareWords(ctx, wa, wb, t)
        End Function

        Private Function EmitCompareWords(ctx As FunctionContext, wa As IRValue, wb As IRValue, t As AxType) As IRValue
            Select Case t.Kind
                Case AxKind.IntValue, AxKind.Ordering
                    Return CallRuntime(ctx, "axm_cmp_i64", IRType.I32, wa, wb)
                Case AxKind.Bool
                    Return CallRuntime(ctx, "axm_cmp_bool", IRType.I32, wa, wb)
                Case AxKind.CharValue
                    Dim ca = EmitCast(ctx, IRCastOp.Trunc, wa, IRType.I64, IRType.I32)
                    Dim cb = EmitCast(ctx, IRCastOp.Trunc, wb, IRType.I64, IRType.I32)
                    Return CallRuntime(ctx, "axm_cmp_char", IRType.I32, ca, cb)
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then
                        Return CallRuntime(ctx, "axm_cmp_f32_bits", IRType.I32, wa, wb)
                    End If
                    Return CallRuntime(ctx, "axm_cmp_f64_bits", IRType.I32, wa, wb)
                Case AxKind.Str
                    Dim pa = EmitToPtr(ctx, wa)
                    Dim pb = EmitToPtr(ctx, wb)
                    Return CallRuntime(ctx, "axm_cmp_str", IRType.I32, pa, pb)
                Case AxKind.Unit
                    Return IRConstant.Int(1, 32)
                Case AxKind.OptValue
                    Dim cmp = EmitComparatorClosure(ctx, t.ElementType)
                    Return CallRuntime(ctx, "axm_cmp_opt", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), cmp)
                Case AxKind.ResValue
                    Dim okCmp = EmitComparatorClosure(ctx, t.ElementType)
                    Dim errCmp = EmitComparatorClosure(ctx, t.ValueType)
                    Return CallRuntime(ctx, "axm_cmp_res", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), okCmp, errCmp)
                Case AxKind.VecValue
                    Dim cmp = EmitComparatorClosure(ctx, t.ElementType)
                    Return CallRuntime(ctx, "axm_cmp_vec", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), cmp)
                Case AxKind.ListValue
                    Dim cmp = EmitComparatorClosure(ctx, t.ElementType)
                    Return CallRuntime(ctx, "axm_cmp_list", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), cmp)
                Case AxKind.SetValue
                    Dim cmp = EmitComparatorClosure(ctx, t.ElementType)
                    Return CallRuntime(ctx, "axm_cmp_set", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), cmp)
                Case AxKind.MapValue
                    Dim kcmp = EmitComparatorClosure(ctx, t.ElementType)
                    Dim vcmp = EmitComparatorClosure(ctx, t.ValueType)
                    Return CallRuntime(ctx, "axm_cmp_map", IRType.I32, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), kcmp, vcmp)
                Case AxKind.TupleValue
                    Dim pa = EmitToPtr(ctx, wa)
                    Dim pb = EmitToPtr(ctx, wb)
                    Dim acc As IRValue = IRConstant.Int(1, 32)
                    For i As Integer = t.TupleElements.Count - 1 To 0 Step -1
                        Dim ai = CallRuntime(ctx, "axm_tuple_get", IRType.I64, pa, IRConstant.Int(i, 64))
                        Dim bi = CallRuntime(ctx, "axm_tuple_get", IRType.I64, pb, IRConstant.Int(i, 64))
                        Dim ci = EmitCompareWords(ctx, ai, bi, t.TupleElements(i))
                        Dim differs = EmitCompare(ctx, IRCompareOp.NE, ci, IRConstant.Int(1, 32), IRType.I32)
                        acc = EmitSelect(ctx, differs, ci, acc, IRType.I32)
                    Next
                    Return acc
                Case Else
                    Fail(DummySpan(), DiagnosticCodes.IRUnsupported, "cmp for type " & t.Describe() & " is not supported by the LLVM backend", Nothing)
                    Return IRConstant.Int(1, 32)
            End Select
        End Function

        Friend Function EmitEqualValues(ctx As FunctionContext, a As IRValue, b As IRValue, t As AxType) As IRValue
            EnsureStdComparable(t, DummySpan(), "=")
            Dim wa = EmitToWord(ctx, a, t)
            Dim wb = EmitToWord(ctx, b, t)
            Return EmitEqWords(ctx, wa, wb, t)
        End Function

        Private Function EmitEqWords(ctx As FunctionContext, wa As IRValue, wb As IRValue, t As AxType) As IRValue
            Select Case t.Kind
                Case AxKind.IntValue, AxKind.Bool, AxKind.CharValue, AxKind.Ordering
                    Return EmitCompare(ctx, IRCompareOp.EQ, wa, wb, IRType.I64)
                Case AxKind.Float
                    Dim fa = EmitFromWord(ctx, wa, t)
                    Dim fb = EmitFromWord(ctx, wb, t)
                    Return EmitCompare(ctx, IRCompareOp.OEQ, fa, fb, t.IRType)
                Case AxKind.Str
                    Dim pa = EmitToPtr(ctx, wa)
                    Dim pb = EmitToPtr(ctx, wb)
                    Dim r = CallRuntime(ctx, "axm_str_eq", IRType.I64, pa, pb)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.Unit
                    Return IRConstant.Bool(True)
                Case AxKind.OptValue
                    Dim eq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim r = CallRuntime(ctx, "axm_eq_opt", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), eq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.ResValue
                    Dim okEq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim errEq = EmitEqualityClosure(ctx, t.ValueType)
                    Dim r = CallRuntime(ctx, "axm_eq_res", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), okEq, errEq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.VecValue
                    Dim eq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim r = CallRuntime(ctx, "axm_vec_eq", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), eq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.ListValue
                    Dim eq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim r = CallRuntime(ctx, "axm_list_eq", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), eq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.SetValue
                    Dim eq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim r = CallRuntime(ctx, "axm_set_eq", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), eq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.MapValue
                    Dim keyEq = EmitEqualityClosure(ctx, t.ElementType)
                    Dim valEq = EmitEqualityClosure(ctx, t.ValueType)
                    Dim r = CallRuntime(ctx, "axm_map_eq", IRType.I64, EmitToPtr(ctx, wa), EmitToPtr(ctx, wb), keyEq, valEq)
                    Return EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case AxKind.TupleValue
                    Dim pa = EmitToPtr(ctx, wa)
                    Dim pb = EmitToPtr(ctx, wb)
                    Dim acc As IRValue = IRConstant.Bool(True)
                    For i As Integer = 0 To t.TupleElements.Count - 1
                        Dim ai = CallRuntime(ctx, "axm_tuple_get", IRType.I64, pa, IRConstant.Int(i, 64))
                        Dim bi = CallRuntime(ctx, "axm_tuple_get", IRType.I64, pb, IRConstant.Int(i, 64))
                        Dim ei = EmitEqWords(ctx, ai, bi, t.TupleElements(i))
                        acc = EmitBinary(ctx, IRBinaryOp.And, acc, ei, IRType.I1)
                    Next
                    Return acc
                Case Else
                    Fail(DummySpan(), DiagnosticCodes.IRUnsupported, "equality for type " & t.Describe() & " is not supported by the LLVM backend", Nothing)
                    Return IRConstant.Bool(False)
            End Select
        End Function

        ' -----------------------------------------------------------------
        ' Canonical formatting (str / print / fmt)
        ' -----------------------------------------------------------------

        Friend Function GetFormatterFunction(t As AxType) As String
            EnsureStdPrintable(t, DummySpan(), "print/str")
            Dim key = StdTypeKey(t)
            Dim existing As String = Nothing
            If _stdFmtFuncs.TryGetValue(key, existing) Then Return existing
            Dim name = NextStdHelperName("axm_tf_")
            _stdFmtFuncs(key) = name
            Dim ctx = NewHelperFunction(name, IRType.Void,
                                        New IRParameter("sb", IRType.Ptr),
                                        New IRParameter("w", IRType.I64))
            EmitAppendFormattedWord(ctx, New IRRegister("sb", IRType.Ptr), New IRRegister("w", IRType.I64), t)
            EmitRetVoid(ctx)
            Return name
        End Function

        Private Sub EmitAppendFormattedWord(ctx As FunctionContext, sb As IRValue, word As IRValue, t As AxType)
            Select Case t.Kind
                Case AxKind.IntValue
                    CallRuntimeVoid(ctx, "axm_sb_add_i64", sb, word)
                Case AxKind.Bool
                    Dim cond = EmitCompare(ctx, IRCompareOp.NE, word, IRConstant.Int(0, 64), IRType.I64)
                    Dim trueStr = New IRGlobalRef(GetStringGlobal("true"), IRType.Ptr)
                    Dim falseStr = New IRGlobalRef(GetStringGlobal("false"), IRType.Ptr)
                    Dim chosen = EmitSelect(ctx, cond, trueStr, falseStr, IRType.Ptr)
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, chosen)
                Case AxKind.CharValue
                    Dim cp = EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, IRType.I32)
                    CallRuntimeVoid(ctx, "axm_sb_add_char", sb, cp)
                Case AxKind.Ordering
                    Dim tag = EmitCast(ctx, IRCastOp.Trunc, word, IRType.I64, IRType.I32)
                    Dim s = CallRuntime(ctx, "axm_str_ordering", IRType.Ptr, tag)
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, s)
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then
                        Dim f32 = EmitFromWord(ctx, word, t)
                        Dim s32 = CallRuntime(ctx, "axm_str_f32", IRType.Ptr, f32)
                        CallRuntimeVoid(ctx, "axm_sb_add_str", sb, s32)
                    Else
                        Dim d = EmitFromWord(ctx, word, t)
                        Dim s64 = CallRuntime(ctx, "axm_str_f64", IRType.Ptr, d)
                        CallRuntimeVoid(ctx, "axm_sb_add_str", sb, s64)
                    End If
                Case AxKind.Str
                    Dim p = EmitToPtr(ctx, word)
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, p)
                Case AxKind.Unit
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal("()"), IRType.Ptr))
                Case AxKind.OptValue
                    Dim fnName = GetFormatterFunction(t.ElementType)
                    CallRuntimeVoid(ctx, "axm_fmt_opt", sb, EmitToPtr(ctx, word), New IRGlobalRef(fnName, IRType.Ptr))
                Case AxKind.ResValue
                    Dim okFn = GetFormatterFunction(t.ElementType)
                    Dim errFn = GetFormatterFunction(t.ValueType)
                    CallRuntimeVoid(ctx, "axm_fmt_res", sb, EmitToPtr(ctx, word), New IRGlobalRef(okFn, IRType.Ptr), New IRGlobalRef(errFn, IRType.Ptr))
                Case AxKind.VecValue
                    Dim fnName = GetFormatterFunction(t.ElementType)
                    CallRuntimeVoid(ctx, "axm_fmt_vec", sb, EmitToPtr(ctx, word), New IRGlobalRef(fnName, IRType.Ptr))
                Case AxKind.ListValue
                    Dim fnName = GetFormatterFunction(t.ElementType)
                    CallRuntimeVoid(ctx, "axm_fmt_list", sb, EmitToPtr(ctx, word), New IRGlobalRef(fnName, IRType.Ptr))
                Case AxKind.SetValue
                    Dim fnName = GetFormatterFunction(t.ElementType)
                    CallRuntimeVoid(ctx, "axm_fmt_set", sb, EmitToPtr(ctx, word), New IRGlobalRef(fnName, IRType.Ptr))
                Case AxKind.MapValue
                    Dim kFn = GetFormatterFunction(t.ElementType)
                    Dim vFn = GetFormatterFunction(t.ValueType)
                    CallRuntimeVoid(ctx, "axm_fmt_map", sb, EmitToPtr(ctx, word), New IRGlobalRef(kFn, IRType.Ptr), New IRGlobalRef(vFn, IRType.Ptr))
                Case AxKind.TupleValue
                    Dim tup = EmitToPtr(ctx, word)
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal("("), IRType.Ptr))
                    For i As Integer = 0 To t.TupleElements.Count - 1
                        If i > 0 Then CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal(" "), IRType.Ptr))
                        Dim elemWord = CallRuntime(ctx, "axm_tuple_get", IRType.I64, tup, IRConstant.Int(i, 64))
                        EmitAppendFormattedWord(ctx, sb, elemWord, t.TupleElements(i))
                    Next
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal(")"), IRType.Ptr))
                Case AxKind.HandleValue
                    CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal("#<" & t.HandleName & ">"), IRType.Ptr))
                Case Else
                    Fail(DummySpan(), DiagnosticCodes.IRUnsupported, "printing type " & t.Describe() & " is not supported by the LLVM backend", Nothing)
            End Select
        End Sub

        ''' <summary>Append canonical text of a typed value to a string builder.</summary>
        Friend Sub EmitAppendFormattedValue(ctx As FunctionContext, sb As IRValue, value As IRValue, t As AxType)
            If t.IsUnit Then
                CallRuntimeVoid(ctx, "axm_sb_add_str", sb, New IRGlobalRef(GetStringGlobal("()"), IRType.Ptr))
                Return
            End If
            Dim word = EmitToWord(ctx, value, t)
            If t.IsStr Then
                CallRuntimeVoid(ctx, "axm_sb_add_str", sb, value)
                Return
            End If
            Dim fnName = GetFormatterFunction(t)
            Dim callee = New IRGlobalRef(fnName, IRType.Ptr)
            EmitCall(ctx, IRType.Void, callee, New List(Of IRValue) From {sb, word})
        End Sub

        Friend Function EmitValueToStr(ctx As FunctionContext, value As IRValue, t As AxType) As IRValue
            If t.IsStr Then Return value
            EnsureStdPrintable(t, DummySpan(), "str")
            Dim sb = CallRuntime(ctx, "axm_sb_new", IRType.Ptr)
            EmitAppendFormattedValue(ctx, sb, value, t)
            Return CallRuntime(ctx, "axm_sb_finish", IRType.Ptr, sb)
        End Function

        ' -----------------------------------------------------------------
        ' Closure creation / indirect call utilities
        ' -----------------------------------------------------------------

        Friend Function EmitCreateClosure(ctx As FunctionContext, codeName As String, captured As IEnumerable(Of KeyValuePair(Of IRValue, AxType))) As IRValue
            Dim list = New List(Of KeyValuePair(Of IRValue, AxType))(captured).ToList()
            Dim codeRef = New IRGlobalRef(codeName, IRType.Ptr)
            Dim clos = CallRuntime(ctx, "axm_closure_new", IRType.Ptr, IRConstant.Int(list.Count, 64), codeRef)
            For i As Integer = 0 To list.Count - 1
                Dim w = EmitToWord(ctx, list(i).Key, list(i).Value)
                CallRuntimeVoid(ctx, "axm_closure_set", clos, IRConstant.Int(i, 64), w)
            Next
            Return clos
        End Function

        Friend Function EmitClosureCall(ctx As FunctionContext, closure As IRValue, fnType As AxType, args As IList(Of IRValue)) As IRValue
            Dim code = CallRuntime(ctx, "axm_closure_code", IRType.Ptr, closure)
            Dim callArgs As New List(Of IRValue) From {closure}
            For i As Integer = 0 To args.Count - 1
                callArgs.Add(EmitToWord(ctx, args(i), fnType.FunctionParameters(i)))
            Next
            Dim retWord = EmitCall(ctx, IRType.I64, code, callArgs)
            If fnType.FunctionReturn Is Nothing OrElse fnType.FunctionReturn.IsVoid Then Return Nothing
            Return EmitFromWord(ctx, retWord, fnType.FunctionReturn)
        End Function

        ''' <summary>Create/return a closure value for a top-level function or symbolic builtin operator.</summary>
        Friend Function GetValueClosure(ctx As FunctionContext, target As String) As IRValue
            Dim codeName As String = Nothing
            If Not _stdThunks.TryGetValue(target, codeName) Then
                If target.StartsWith("op:", StringComparison.Ordinal) Then
                    codeName = EmitOperatorThunk(target)
                ElseIf target.StartsWith("top:", StringComparison.Ordinal) Then
                    codeName = EmitTopLevelThunk(target.Substring(4))
                Else
                    Fail(DummySpan(), DiagnosticCodes.IRCompileFailure, "internal error: unknown function value target '" & target & "'", Nothing)
                End If
                _stdThunks(target) = codeName
            End If
            Return CallRuntime(ctx, "axm_closure_new", IRType.Ptr, IRConstant.Int(0, 64), New IRGlobalRef(codeName, IRType.Ptr))
        End Function

    End Class

End Namespace
