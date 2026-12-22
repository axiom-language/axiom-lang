Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Numerics
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>
    ''' SIMD (fixed-width vector) support for the AXIOM LLVM backend.
    '''
    ''' Type syntax: (V2 T), (V4 T), (V8 T), (V16 T) where T is a scalar numeric type
    ''' (F64, F32, I64/U64, I32/U32, I16/U16, I8/U8) or Bool for comparison masks.
    ''' Builtins (prelude, no import required):
    '''   constructors : v2 v4 v8 v16
    '''   splat        : v2_splat v4_splat v8_splat v16_splat
    '''   memory       : vN_load arr index , vN_store arr index vector
    '''   elementwise  : + - * / neg abs min max (same operator names as scalar arithmetic)
    '''   compare      : = != < <= > >= (two vector operands -> (VN Bool) mask)
    '''   select       : (vsel mask a b)
    '''   fma / sqrt   : (fma a b c), (sqrt x) on scalar or vector floats
    '''   reductions   : (hsum v), (hmax v), (hmin v) in lane order 0..N-1
    '''   lane access  : (at v constant-index)
    '''   conversions  : (toF64 x), (toF32 x) on scalar or vector numeric values
    ''' </summary>
    Friend Partial Class LlvmIRGenerator

        Private Shared Function TryParseSimdVectorHead(name As String, ByRef count As Integer, ByRef suffix As String) As Boolean
            suffix = Nothing
            If String.IsNullOrEmpty(name) Then Return False
            Dim first = name(0)
            If first <> "v"c AndAlso first <> "V"c Then Return False
            Dim underscore = name.IndexOf("_"c)
            Dim head = If(underscore >= 0, name.Substring(0, underscore), name)
            Select Case head.ToLowerInvariant()
                Case "v2" : count = 2
                Case "v4" : count = 4
                Case "v8" : count = 8
                Case "v16" : count = 16
                Case Else : Return False
            End Select
            If underscore >= 0 Then suffix = name.Substring(underscore + 1)
            Return True
        End Function

        Private Sub RequireSimdArgCount(expr As CallExprNode, expected As Integer, name As String)
            If expr.Arguments.Count <> expected Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                     name & " requires exactly " & expected.ToString(CultureInfo.InvariantCulture) & " argument(s), found " & expr.Arguments.Count.ToString(CultureInfo.InvariantCulture),
                     Nothing)
            End If
        End Sub

        Private Function IsSimdScalarOrVector(t As AxType) As Boolean
            Return t IsNot Nothing AndAlso (t.IsNumeric OrElse t.IsVectorNumeric)
        End Function

        ' -----------------------------------------------------------------
        ' Type inference
        ' -----------------------------------------------------------------

        Private Function TryInferSimdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "fma"
                    result = InferSimdFma(expr, scope)
                    Return True
                Case "sqrt"
                    result = InferSimdSqrt(expr, scope)
                    Return True
                Case "vsel"
                    result = InferSimdSelect(expr, scope)
                    Return True
                Case "hsum", "hmax", "hmin"
                    result = InferSimdReduce(name, expr, scope)
                    Return True
                Case "toF32"
                    result = InferSimdToFloat32(expr, scope)
                    Return True
            End Select

            Dim count As Integer
            Dim suffix As String = String.Empty
            If Not TryParseSimdVectorHead(name, count, suffix) Then Return False

            If suffix Is Nothing Then
                ' (v4 a b c d): construct a vector from scalar lanes.
                If expr.Arguments.Count <> count Then
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                         name & " requires exactly " & count.ToString(CultureInfo.InvariantCulture) & " lane argument(s), found " & expr.Arguments.Count.ToString(CultureInfo.InvariantCulture),
                         "example: (v4 a b c d)")
                End If
                Dim lane As AxType = Nothing
                For Each arg In expr.Arguments
                    Dim at = InferExpr(arg, scope)
                    If Not (at.IsNumeric OrElse at.IsBool) Then
                        Fail(arg.Span, DiagnosticCodes.IRTypeMismatch,
                             name & " lane arguments must be scalar numeric or Bool values, found " & at.Describe(),
                             "use a splat builtin such as " & name & "_splat for a single scalar value")
                    End If
                    If lane Is Nothing Then
                        lane = at
                    Else
                        EnsureAssignable(lane, at, arg.Span, name & " lane argument")
                    End If
                Next
                result = AxType.VectorOf(lane, count)
                Return True
            End If

            Select Case suffix
                Case "splat"
                    RequireSimdArgCount(expr, 1, name)
                    Dim laneType = InferExpr(expr.Arguments(0), scope)
                    If Not (laneType.IsNumeric OrElse laneType.IsBool) Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                             name & " requires a scalar numeric or Bool argument, found " & laneType.Describe(), Nothing)
                    End If
                    result = AxType.VectorOf(laneType, count)
                    Return True

                Case "load"
                    RequireSimdArgCount(expr, 2, name)
                    Dim arrType = InferExpr(expr.Arguments(0), scope)
                    If Not arrType.IsArray Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                             name & " requires an (Arr T) or (Vec T) buffer as first argument, found " & arrType.Describe(),
                             "example: (" & name & " buf offset)")
                    End If
                    Dim lane = arrType.ElementType
                    If lane Is Nothing OrElse Not lane.IsNumeric Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                             name & " requires an array with numeric elements, found " & arrType.Describe(), Nothing)
                    End If
                    Dim idxType = InferExpr(expr.Arguments(1), scope)
                    RequireArrayIndex(idxType, expr.Arguments(1).Span, name & " index")
                    result = AxType.VectorOf(lane, count)
                    Return True

                Case "store"
                    RequireSimdArgCount(expr, 3, name)
                    Dim arrType = InferExpr(expr.Arguments(0), scope)
                    If Not arrType.IsArray Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                             name & " requires an (Arr T) or (Vec T) buffer as first argument, found " & arrType.Describe(),
                             "example: (" & name & " buf offset value)")
                    End If
                    Dim lane = arrType.ElementType
                    If lane Is Nothing OrElse Not lane.IsNumeric Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                             name & " requires an array with numeric elements, found " & arrType.Describe(), Nothing)
                    End If
                    Dim idxType = InferExpr(expr.Arguments(1), scope)
                    RequireArrayIndex(idxType, expr.Arguments(1).Span, name & " index")
                    Dim vecType = InferExpr(expr.Arguments(2), scope)
                    EnsureAssignable(AxType.VectorOf(lane, count), vecType, expr.Arguments(2).Span, name & " value")
                    result = AxType.UnitType
                    Return True

                Case Else
                    Return False
            End Select
        End Function

        Private Function InferSimdFma(expr As CallExprNode, scope As InferScope) As AxType
            RequireSimdArgCount(expr, 3, "fma")
            Dim t As AxType = Nothing
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                Dim ok = at.IsFloat OrElse (at.IsVector AndAlso at.LaneType.IsFloat)
                If Not ok Then
                    Fail(arg.Span, DiagnosticCodes.IRTypeMismatch,
                         "fma requires F32/F64 scalar or SIMD float vector operands, found " & at.Describe(), Nothing)
                End If
                If t Is Nothing Then
                    t = at
                Else
                    EnsureAssignable(t, at, arg.Span, "fma argument")
                End If
            Next
            Return t
        End Function

        Private Function InferSimdSqrt(expr As CallExprNode, scope As InferScope) As AxType
            RequireSimdArgCount(expr, 1, "sqrt")
            Dim t = InferExpr(expr.Arguments(0), scope)
            Dim ok = t.IsFloat OrElse (t.IsVector AndAlso t.LaneType.IsFloat)
            If Not ok Then
                Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                     "sqrt requires an F32/F64 scalar or SIMD float vector argument, found " & t.Describe(), Nothing)
            End If
            Return t
        End Function

        Private Function InferSimdSelect(expr As CallExprNode, scope As InferScope) As AxType
            RequireSimdArgCount(expr, 3, "vsel")
            Dim maskType = InferExpr(expr.Arguments(0), scope)
            If Not maskType.IsMask Then
                Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                     "vsel requires a SIMD comparison mask as first argument, found " & maskType.Describe(),
                     "the mask is produced by a SIMD comparison such as (< a b)")
            End If
            Dim aType = InferExpr(expr.Arguments(1), scope)
            If Not aType.IsVector Then
                Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch,
                     "vsel requires SIMD vector branch values, found " & aType.Describe(), Nothing)
            End If
            EnsureAssignable(AxType.VectorOf(AxType.BoolType, aType.LaneCount), maskType, expr.Arguments(0).Span, "vsel mask width")
            Dim bType = InferExpr(expr.Arguments(2), scope)
            EnsureAssignable(aType, bType, expr.Arguments(2).Span, "vsel branches")
            Return aType
        End Function

        Private Function InferSimdReduce(name As String, expr As CallExprNode, scope As InferScope) As AxType
            RequireSimdArgCount(expr, 1, name)
            Dim t = InferExpr(expr.Arguments(0), scope)
            If Not t.IsVectorNumeric Then
                Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                     name & " requires a numeric SIMD vector argument, found " & t.Describe(), Nothing)
            End If
            Return t.LaneType
        End Function

        Private Function InferSimdToFloat32(expr As CallExprNode, scope As InferScope) As AxType
            RequireSimdArgCount(expr, 1, "toF32")
            Dim t = InferExpr(expr.Arguments(0), scope)
            If t.IsVector Then
                If Not t.IsVectorNumeric Then
                    Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                         "toF32 requires a numeric value, found " & t.Describe(), Nothing)
                End If
                Return AxType.VectorOf(AxType.FloatType(IRType.Float), t.LaneCount)
            End If
            If Not t.IsNumeric Then
                Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch,
                     "toF32 requires a numeric value, found " & t.Describe(), Nothing)
            End If
            Return AxType.FloatType(IRType.Float)
        End Function

        ' -----------------------------------------------------------------
        ' Emission
        ' -----------------------------------------------------------------

        Private Function TryEmitSimdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef result As IRValue) As Boolean
            result = Nothing
            Select Case name
                Case "fma"
                    result = EmitSimdFma(ctx, callExpr)
                    Return True
                Case "sqrt"
                    result = EmitSimdSqrt(ctx, callExpr)
                    Return True
                Case "vsel"
                    result = EmitSimdSelect(ctx, callExpr)
                    Return True
                Case "hsum", "hmax", "hmin"
                    result = EmitSimdReduce(ctx, name, callExpr)
                    Return True
                Case "toF32"
                    result = EmitSimdToFloat32(ctx, callExpr)
                    Return True
            End Select

            Dim count As Integer
            Dim suffix As String = String.Empty
            If Not TryParseSimdVectorHead(name, count, suffix) Then Return False

            If suffix Is Nothing Then
                result = EmitSimdConstruct(ctx, callExpr)
                Return True
            End If

            Select Case suffix
                Case "splat"
                    result = EmitSimdSplat(ctx, callExpr)
                    Return True
                Case "load"
                    result = EmitSimdLoad(ctx, callExpr)
                    Return True
                Case "store"
                    EmitSimdStore(ctx, callExpr)
                    result = Nothing
                    Return True
                Case Else
                    Return False
            End Select
        End Function

        Private Function EmitVectorLaneExtract(ctx As FunctionContext, vecValue As IRValue, vecIr As IRType, laneIr As IRType, laneIndex As Integer) As IRRegister
            Dim reg = NewRegister(ctx, laneIr, "lane")
            EmitRaw(ctx, "%" & reg.Name & " = extractelement " & vecIr.ToString() & " " & vecValue.ToString() & ", i32 " & laneIndex.ToString(CultureInfo.InvariantCulture))
            Return reg
        End Function

        Private Function EmitVectorInsert(ctx As FunctionContext, baseVec As IRValue, vecIr As IRType, laneIr As IRType, laneValue As IRValue, laneIndex As Integer) As IRRegister
            Dim reg = NewRegister(ctx, vecIr, "ins")
            EmitRaw(ctx, "%" & reg.Name & " = insertelement " & vecIr.ToString() & " " & baseVec.ToString() & ", " & laneIr.ToString() & " " & laneValue.ToString() & ", i32 " & laneIndex.ToString(CultureInfo.InvariantCulture))
            Return reg
        End Function

        Private Function EmitVectorSplatValue(ctx As FunctionContext, scalarValue As IRValue, vecIr As IRType, laneIr As IRType) As IRRegister
            Dim first = EmitVectorInsert(ctx, IRConstant.Poison(vecIr), vecIr, laneIr, scalarValue, 0)
            Dim reg = NewRegister(ctx, vecIr, "splat")
            Dim maskIr = IRType.Vector(IRType.I32, vecIr.Count)
            EmitRaw(ctx, "%" & reg.Name & " = shufflevector " & vecIr.ToString() & " " & first.ToString() & ", " & vecIr.ToString() & " poison, " & maskIr.ToString() & " zeroinitializer")
            Return reg
        End Function

        Private Function EmitSimdConstruct(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim vecType = TypeOfExpr(callExpr)
            Dim laneIr = vecType.LaneType.IRType
            Dim args = EvalArgs(ctx, callExpr)
            Dim acc As IRValue = IRConstant.Poison(vecType.IRType)
            For i As Integer = 0 To args.Count - 1
                acc = EmitVectorInsert(ctx, acc, vecType.IRType, laneIr, args(i), i)
            Next
            Return acc
        End Function

        Private Function EmitSimdSplat(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim vecType = TypeOfExpr(callExpr)
            Dim args = EvalArgs(ctx, callExpr)
            Return EmitVectorSplatValue(ctx, args(0), vecType.IRType, vecType.LaneType.IRType)
        End Function

        Private Function EmitSimdLoad(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim vecType = TypeOfExpr(callExpr)
            Dim lane = vecType.LaneType
            Dim args = EvalArgs(ctx, callExpr)
            Dim ptr = EmitGep(ctx, lane.IRType, args(0), args(1))
            Dim reg = NewRegister(ctx, vecType.IRType, "vload")
            ctx.CurrentBlock.Add(New IRLoadInstruction(vecType.IRType, ptr, SimdLaneAlignment(lane.IRType)) With {.Result = reg})
            Return reg
        End Function

        Private Sub EmitSimdStore(ctx As FunctionContext, callExpr As CallExprNode)
            Dim vecType = TypeOfExpr(callExpr.Arguments(2))
            Dim lane = vecType.LaneType
            Dim args = EvalArgs(ctx, callExpr)
            Dim ptr = EmitGep(ctx, lane.IRType, args(0), args(1))
            ctx.CurrentBlock.Add(New IRStoreInstruction(vecType.IRType, args(2), ptr, SimdLaneAlignment(lane.IRType)))
        End Sub

        Private Function EmitSimdSelect(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim maskType = TypeOfExpr(callExpr.Arguments(0))
            Dim valueType = TypeOfExpr(callExpr.Arguments(1))
            Dim args = EvalArgs(ctx, callExpr)
            Dim reg = NewRegister(ctx, valueType.IRType, "vsel")
            EmitRaw(ctx, "%" & reg.Name & " = select " & maskType.IRType.ToString() & " " & args(0).ToString() &
                         ", " & valueType.IRType.ToString() & " " & args(1).ToString() &
                         ", " & valueType.IRType.ToString() & " " & args(2).ToString())
            Return reg
        End Function

        Private Function EmitSimdFma(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim t = TypeOfExpr(callExpr)
            Dim args = EvalArgs(ctx, callExpr)
            Dim intrinsicName = "llvm.fma." & FloatIntrinsicSuffix(t)
            Dim callee = EnsureIntrinsic(intrinsicName, t.IRType, t.IRType, t.IRType, t.IRType)
            Return EmitCall(ctx, t.IRType, callee, args)
        End Function

        Private Function EmitSimdSqrt(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim t = TypeOfExpr(callExpr)
            Dim args = EvalArgs(ctx, callExpr)
            Dim intrinsicName = "llvm.sqrt." & FloatIntrinsicSuffix(t)
            Dim callee = EnsureIntrinsic(intrinsicName, t.IRType, t.IRType)
            Return EmitCall(ctx, t.IRType, callee, args)
        End Function

        Private Function EmitSimdReduce(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim vecType = TypeOfExpr(callExpr.Arguments(0))
            Dim lane = vecType.LaneType
            Dim args = EvalArgs(ctx, callExpr)
            Dim acc As IRValue = EmitVectorLaneExtract(ctx, args(0), vecType.IRType, lane.IRType, 0)
            For i As Integer = 1 To vecType.LaneCount - 1
                Dim nextLane = EmitVectorLaneExtract(ctx, args(0), vecType.IRType, lane.IRType, i)
                If String.Equals(name, "hsum", StringComparison.Ordinal) Then
                    acc = EmitBinary(ctx, If(lane.IsFloat, IRBinaryOp.FAdd, IRBinaryOp.[Add]), acc, nextLane, lane.IRType)
                Else
                    Dim isMax = String.Equals(name, "hmax", StringComparison.Ordinal)
                    Dim op As IRCompareOp
                    If lane.IsFloat Then
                        op = If(isMax, IRCompareOp.OGT, IRCompareOp.OLT)
                    Else
                        op = If(isMax, IRCompareOp.SGT, IRCompareOp.SLT)
                    End If
                    Dim cmp = EmitCompare(ctx, op, acc, nextLane, lane.IRType)
                    acc = EmitSelect(ctx, cmp, acc, nextLane, lane.IRType)
                End If
            Next
            Return acc
        End Function

        Private Function EmitSimdToFloat32(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim src = TypeOfExpr(callExpr.Arguments(0))
            If src.IsVector Then
                Dim lane = src.LaneType
                Dim dstType = AxType.VectorOf(AxType.FloatType(IRType.Float), src.LaneCount).IRType
                If lane.IsFloat Then
                    If lane.IRType.Kind = IRTypeKind.Float64 Then
                        Return EmitCast(ctx, IRCastOp.FPTrunc, args(0), src.IRType, dstType)
                    End If
                    Return args(0)
                End If
                Return EmitCast(ctx, IRCastOp.SIToFP, args(0), src.IRType, dstType)
            End If
            If src.IsFloat Then
                If src.IRType.Kind = IRTypeKind.Float64 Then
                    Return EmitCast(ctx, IRCastOp.FPTrunc, args(0), src.IRType, IRType.Float)
                End If
                Return args(0)
            End If
            Return EmitCast(ctx, IRCastOp.SIToFP, args(0), src.IRType, IRType.Float)
        End Function

        Private Function EmitSimdToFloat64(ctx As FunctionContext, src As AxType, value As IRValue) As IRValue
            If src.IsVector Then
                Dim lane = src.LaneType
                Dim dstType = AxType.VectorOf(AxType.FloatType(IRType.Double), src.LaneCount).IRType
                If lane.IsFloat Then
                    If lane.IRType.Kind = IRTypeKind.Float32 Then
                        Return EmitCast(ctx, IRCastOp.FPExt, value, src.IRType, dstType)
                    End If
                    Return value
                End If
                Return EmitCast(ctx, IRCastOp.SIToFP, value, src.IRType, dstType)
            End If
            If src.IsInteger Then
                Return EmitCast(ctx, IRCastOp.SIToFP, value, src.IRType, IRType.Double)
            End If
            If src.IsFloat AndAlso src.IRType.Kind = IRTypeKind.Float32 Then
                Return EmitCast(ctx, IRCastOp.FPExt, value, src.IRType, IRType.Double)
            End If
            Return value
        End Function

        Private Function SimdLaneAlignment(t As IRType) As Integer
            Select Case t.Kind
                Case IRTypeKind.Float64
                    Return 8
                Case IRTypeKind.Float32
                    Return 4
                Case IRTypeKind.Integer
                    If t.BitWidth <= 8 Then Return 1
                    Return CInt(t.BitWidth \ 8)
                Case Else
                    Return 1
            End Select
        End Function

        Private Shared Function FloatIntrinsicSuffix(t As AxType) As String
            Dim isVector = t.IsVector
            Dim lane = If(isVector, t.LaneType, t)
            Dim core = If(lane IsNot Nothing AndAlso lane.IRType.Kind = IRTypeKind.Float32, "f32", "f64")
            If isVector Then Return "v" & t.LaneCount.ToString(CultureInfo.InvariantCulture) & core
            Return core
        End Function

        Private Function EnsureIntrinsic(name As String, returnType As IRType, ParamArray parameterTypes As IRType()) As IRGlobalRef
            If _module.GetFunction(name) Is Nothing Then
                _module.DeclareFunction(name, returnType, parameterTypes)
            End If
            Return New IRGlobalRef(name, IRType.Ptr)
        End Function

    End Class

End Namespace
