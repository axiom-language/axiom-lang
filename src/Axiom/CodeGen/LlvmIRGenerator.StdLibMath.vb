Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>math module builtins (number theory, combinatorics, matrices).</summary>
    Friend Partial Class LlvmIRGenerator

        Private Function TryInferMathStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "isqrt"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "isqrt")
                    result = AxType.IntegerType(IRType.I64)
                Case "powmod"
                    RequireStdArgCount(name, expr, 3, 3)
                    For i As Integer = 0 To 2
                        RequireIntArg(expr, i, scope, "powmod")
                    Next
                    result = AxType.IntegerType(IRType.I64)
                Case "invmod"
                    RequireStdArgCount(name, expr, 2, 2)
                    RequireIntArg(expr, 0, scope, "invmod")
                    RequireIntArg(expr, 1, scope, "invmod")
                    result = AxType.OptOf(AxType.IntegerType(IRType.I64))
                Case "is_prime"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "is_prime")
                    result = AxType.BoolType
                Case "factorize"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "factorize")
                    result = AxType.MapOf(AxType.IntegerType(IRType.I64), AxType.IntegerType(IRType.I64))
                Case "sieve"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "sieve")
                    result = AxType.VecOf(AxType.IntegerType(IRType.I64))
                Case "ncr", "npr"
                    RequireStdArgCount(name, expr, 2, 2)
                    RequireIntArg(expr, 0, scope, name)
                    RequireIntArg(expr, 1, scope, name)
                    result = AxType.IntegerType(IRType.I64)
                Case "catalan", "fib"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, name)
                    result = AxType.IntegerType(IRType.I64)
                Case "mat"
                    RequireStdArgCount(name, expr, 3, 3)
                    RequireIntArg(expr, 0, scope, "mat")
                    RequireIntArg(expr, 1, scope, "mat")
                    Dim xT = InferExpr(expr.Arguments(2), scope)
                    If xT.IsVoid OrElse xT.IsVector Then Fail(expr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "mat fill value must be a storable value type", Nothing)
                    result = AxType.VecOf(AxType.VecOf(xT))
                Case "matmul"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    Dim b = InferExpr(expr.Arguments(1), scope)
                    If Not a.IsVec OrElse a.ElementType Is Nothing OrElse Not a.ElementType.IsVec Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "matmul requires (Vec (Vec T)) matrices", Nothing)
                    End If
                    EnsureAssignable(a, b, expr.Arguments(1).Span, "matmul argument")
                    RequireMatElemNumeric(a.ElementType.ElementType, expr.Span, "matmul")
                    result = a
                Case "matpow"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    If Not a.IsVec OrElse a.ElementType Is Nothing OrElse Not a.ElementType.IsVec Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "matpow requires a (Vec (Vec T)) matrix", Nothing)
                    End If
                    RequireMatElemNumeric(a.ElementType.ElementType, expr.Span, "matpow")
                    RequireIntArg(expr, 1, scope, "matpow exponent")
                    result = a
                Case "transpose"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    If Not a.IsVec OrElse a.ElementType Is Nothing OrElse Not a.ElementType.IsVec Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "transpose requires a (Vec (Vec T)) matrix", Nothing)
                    End If
                    result = a
                Case "identity"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "identity")
                    result = AxType.VecOf(AxType.VecOf(AxType.IntegerType(IRType.I64)))
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Friend Function TryInferStdCallWithExpectedMathAlgo(name As String, expr As CallExprNode, expected As AxType, scope As InferScope) As AxType
            If name = "identity" AndAlso expected.IsVec AndAlso expected.ElementType IsNot Nothing AndAlso expected.ElementType.IsVec Then
                RequireStdArgCount(name, expr, 1, 1)
                RequireIntArg(expr, 0, scope, "identity")
                _exprTypes(expr) = expected
                Return expected
            End If
            If name = "mat" AndAlso expected.IsVec AndAlso expected.ElementType IsNot Nothing AndAlso expected.ElementType.IsVec Then
                RequireStdArgCount(name, expr, 3, 3)
                RequireIntArg(expr, 0, scope, "mat")
                RequireIntArg(expr, 1, scope, "mat")
                InferExprExpected(expr.Arguments(2), expected.ElementType.ElementType, scope, "mat fill value")
                _exprTypes(expr) = expected
                Return expected
            End If
            If (name = "fenwick" OrElse name = "heap" OrElse name = "deque" OrElse name = "segtree") AndAlso expected.IsHandle Then
                Return TryInferHandleWithExpected(name, expr, expected, scope)
            End If
            Return Nothing
        End Function

        Private Function TryInferHandleWithExpected(name As String, expr As CallExprNode, expected As AxType, scope As InferScope) As AxType
            Select Case name
                Case "fenwick"
                    If expected.HandleName = "Fenwick" Then
                        RequireStdArgCount(name, expr, 1, 1)
                        RequireIntArg(expr, 0, scope, "fenwick")
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "heap"
                    If expected.HandleName = "Heap" AndAlso expr.Arguments.Count = 0 Then
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "deque"
                    If expected.HandleName = "Deque" AndAlso expr.Arguments.Count = 0 Then
                        _exprTypes(expr) = expected
                        Return expected
                    End If
                Case "segtree"
                    If expected.HandleName = "SegTree" Then
                        RequireStdArgCount(name, expr, 3, 3)
                        RequireIntArg(expr, 0, scope, "segtree size")
                        Dim opT = InferFnArgWithParams(expr.Arguments(1), New AxType() {expected.ElementType, expected.ElementType, expected.ElementType}, scope, "segtree operation")
                        EnsureAssignable(expected.ElementType, opT.FunctionReturn, expr.Arguments(1).Span, "segtree operation return")
                        InferExprExpected(expr.Arguments(2), expected.ElementType, scope, "segtree identity")
                        _exprTypes(expr) = expected
                        Return expected
                    End If
            End Select
            Return Nothing
        End Function

        Private Sub RequireIntArg(expr As CallExprNode, index As Integer, scope As InferScope, context As String)
            Dim t = InferExpr(expr.Arguments(index), scope)
            RequireArrayIndex(t, expr.Arguments(index).Span, context & " argument")
        End Sub

        Private Sub RequireMatElemNumeric(t As AxType, span As SourceSpan, context As String)
            If t Is Nothing OrElse Not t.IsNumeric Then
                Fail(span, DiagnosticCodes.IRTypeMismatch, context & " requires numeric matrix elements", Nothing)
            End If
            If t.IsInteger AndAlso t.IRType.BitWidth <> 64 Then
                Fail(span, DiagnosticCodes.IRUnsupported, context & " supports matrix elements of type Int or F64 in the LLVM backend", Nothing)
            End If
        End Sub

        Private Function TryEmitMathStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Dim args As List(Of IRValue)
            Select Case name
                Case "isqrt"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_isqrt", IRType.I64, args(0))
                Case "powmod"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_powmod", IRType.I64, args(0), args(1), args(2))
                Case "invmod"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_invmod_opt", IRType.Ptr, args(0), args(1))
                Case "is_prime"
                    args = EvalArgs(ctx, callExpr)
                    Dim r = CallRuntime(ctx, "axm_is_prime", IRType.I64, args(0))
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "factorize"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_factorize", IRType.Ptr, args(0), EmitComparatorClosure(ctx, AxType.IntegerType(IRType.I64)))
                Case "sieve"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_sieve", IRType.Ptr, args(0))
                Case "ncr"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_ncr", IRType.I64, args(0), args(1))
                Case "npr"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_npr", IRType.I64, args(0), args(1))
                Case "catalan"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_catalan", IRType.I64, args(0))
                Case "fib"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_fib", IRType.I64, args(0))
                Case "mat"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(2))
                    Dim w = EmitToWord(ctx, args(2), t)
                    value = CallRuntime(ctx, "axm_mat_new", IRType.Ptr, args(0), args(1), w)
                Case "matmul", "matpow"
                    args = EvalArgs(ctx, callExpr)
                    Dim matT = TypeOfExpr(callExpr.Arguments(0))
                    Dim elemT = matT.ElementType.ElementType
                    Dim isF64 = elemT.IsFloat
                    If name = "matmul" Then
                        value = CallRuntime(ctx, If(isF64, "axm_matmul_f64", "axm_matmul_i64"), IRType.Ptr, args(0), args(1))
                    Else
                        value = CallRuntime(ctx, If(isF64, "axm_matpow_f64", "axm_matpow_i64"), IRType.Ptr, args(0), args(1))
                    End If
                Case "transpose"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_mat_transpose", IRType.Ptr, args(0))
                Case "identity"
                    args = EvalArgs(ctx, callExpr)
                    Dim resT = TypeOfExpr(callExpr)
                    Dim elemT = resT.ElementType.ElementType
                    Dim zeroTyped As IRValue = If(elemT.IsFloat, CType(FloatConstant(0.0, elemT.IRType), IRValue), CType(IRConstant.Int(0, elemT.IRType.BitWidth), IRValue))
                    Dim oneTyped As IRValue = If(elemT.IsFloat, CType(FloatConstant(1.0, elemT.IRType), IRValue), CType(IRConstant.Int(1, elemT.IRType.BitWidth), IRValue))
                    Dim zw = EmitToWord(ctx, zeroTyped, elemT)
                    Dim ow = EmitToWord(ctx, oneTyped, elemT)
                    value = CallRuntime(ctx, "axm_mat_identity", IRType.Ptr, args(0), zw, ow)
                Case Else
                    Return False
            End Select
            Return True
        End Function

        ' Algo stubs (implemented in LlvmIRGenerator.StdLibAlgo.vb)
        Friend Function TryInferAlgoStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Return TryInferAlgoStdCallImpl(name, expr, scope, result)
        End Function

        Friend Function TryEmitAlgoStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Return TryEmitAlgoStdCallImpl(ctx, name, callExpr, value)
        End Function

    End Class

End Namespace
