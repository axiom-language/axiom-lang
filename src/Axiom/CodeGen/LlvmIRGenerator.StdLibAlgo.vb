Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>algo module builtins (Dsu, Heap, Deque, SegTree, Fenwick, Graph).</summary>
    Friend Partial Class LlvmIRGenerator

        Private Function TryInferAlgoStdCallImpl(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "dsu"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "dsu size")
                    result = AxType.HandleOf("Dsu")
                Case "dsu_find"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Dsu"), scope, "dsu_find set")
                    RequireIntArg(expr, 1, scope, "dsu_find index")
                    result = AxType.IntegerType(IRType.I64)
                Case "dsu_union"
                    RequireStdArgCount(name, expr, 3, 3)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Dsu"), scope, "dsu_union set")
                    RequireIntArg(expr, 1, scope, "dsu_union index")
                    RequireIntArg(expr, 2, scope, "dsu_union index")
                    result = AxType.BoolType
                Case "heap"
                    RequireStdArgCount(name, expr, 0, 0)
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the element type of (heap) without context",
                         "annotate the binding with its element type, e.g. (let ((h (Heap Int) (heap))) ...)")
                    result = AxType.BottomType
                Case "heap_push!"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim ht = InferExpr(expr.Arguments(0), scope)
                    If Not (ht.IsHandle AndAlso ht.HandleName = "Heap") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "heap_push! requires a Heap as first argument", Nothing)
                    InferExprExpected(expr.Arguments(1), ht.ElementType, scope, "heap_push! element")
                    result = AxType.UnitType
                Case "heap_pop!", "heap_peek"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim ht = InferExpr(expr.Arguments(0), scope)
                    If Not (ht.IsHandle AndAlso ht.HandleName = "Heap") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Heap argument", Nothing)
                    result = ht.ElementType
                Case "heap_len"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim ht = InferExpr(expr.Arguments(0), scope)
                    If Not (ht.IsHandle AndAlso ht.HandleName = "Heap") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "heap_len requires a Heap argument", Nothing)
                    result = AxType.IntegerType(IRType.I64)
                Case "deque"
                    RequireStdArgCount(name, expr, 0, 0)
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the element type of (deque) without context",
                         "annotate the binding with its element type, e.g. (let ((d (Deque Int) (deque))) ...)")
                    result = AxType.BottomType
                Case "push_front!", "push_back!"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim dt = InferExpr(expr.Arguments(0), scope)
                    If Not (dt.IsHandle AndAlso dt.HandleName = "Deque") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Deque as first argument", Nothing)
                    InferExprExpected(expr.Arguments(1), dt.ElementType, scope, name & " element")
                    result = AxType.UnitType
                Case "pop_front!", "pop_back!"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim dt = InferExpr(expr.Arguments(0), scope)
                    If Not (dt.IsHandle AndAlso dt.HandleName = "Deque") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Deque argument", Nothing)
                    result = AxType.OptOf(dt.ElementType)
                Case "segtree"
                    RequireStdArgCount(name, expr, 3, 3)
                    RequireIntArg(expr, 0, scope, "segtree size")
                    Dim idT = InferExpr(expr.Arguments(2), scope)
                    If idT.IsVoid OrElse idT.IsVector Then Fail(expr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "segtree identity must be a value type", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(1), New AxType() {idT, idT}, scope, "segtree operation")
                    EnsureAssignable(idT, fnT.FunctionReturn, expr.Arguments(1).Span, "segtree operation return")
                    result = AxType.HandleOf("SegTree", idT)
                Case "segtree_set!"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim st = InferExpr(expr.Arguments(0), scope)
                    If Not (st.IsHandle AndAlso st.HandleName = "SegTree") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "segtree_set! requires a SegTree as first argument", Nothing)
                    RequireIntArg(expr, 1, scope, "segtree_set! index")
                    InferExprExpected(expr.Arguments(2), st.ElementType, scope, "segtree_set! value")
                    result = AxType.UnitType
                Case "segtree_fold"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim st = InferExpr(expr.Arguments(0), scope)
                    If Not (st.IsHandle AndAlso st.HandleName = "SegTree") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "segtree_fold requires a SegTree as first argument", Nothing)
                    RequireIntArg(expr, 1, scope, "segtree_fold left")
                    RequireIntArg(expr, 2, scope, "segtree_fold right")
                    result = st.ElementType
                Case "fenwick"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "fenwick size")
                    result = AxType.HandleOf("Fenwick", AxType.IntegerType(IRType.I64))
                Case "bit_add!", "bit_sum"
                    RequireStdArgCount(name, expr, 2, If(name = "bit_add!", 3, 2))
                    Dim ft = InferExpr(expr.Arguments(0), scope)
                    If Not (ft.IsHandle AndAlso ft.HandleName = "Fenwick") Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Fenwick as first argument", Nothing)
                    RequireIntArg(expr, 1, scope, name & " index")
                    Dim elemT = ft.ElementType
                    If Not (elemT.IsInteger OrElse (elemT.IsFloat AndAlso elemT.IRType.Kind = IRTypeKind.Float64)) Then
                        Fail(expr.Span, DiagnosticCodes.IRUnsupported, "Fenwick tree supports Int or F64 elements in the LLVM backend", Nothing)
                    End If
                    If name = "bit_add!" Then
                        InferExprExpected(expr.Arguments(2), elemT, scope, "bit_add! delta")
                        result = AxType.UnitType
                    Else
                        result = elemT
                    End If
                Case "graph"
                    RequireStdArgCount(name, expr, 1, 1)
                    RequireIntArg(expr, 0, scope, "graph vertex count")
                    result = AxType.HandleOf("Graph")
                Case "add_edge!"
                    RequireStdArgCount(name, expr, 4, 4)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "add_edge! graph")
                    RequireIntArg(expr, 1, scope, "add_edge! source")
                    RequireIntArg(expr, 2, scope, "add_edge! target")
                    RequireIntArg(expr, 3, scope, "add_edge! weight")
                    result = AxType.UnitType
                Case "bfs", "dfs"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, name & " graph")
                    RequireIntArg(expr, 1, scope, name & " source")
                    result = AxType.VecOf(AxType.IntegerType(IRType.I64))
                Case "dijkstra"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "dijkstra graph")
                    RequireIntArg(expr, 1, scope, "dijkstra source")
                    result = AxType.VecOf(AxType.OptOf(AxType.IntegerType(IRType.I64)))
                Case "bellman_ford"
                    RequireStdArgCount(name, expr, 2, 2)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "bellman_ford graph")
                    RequireIntArg(expr, 1, scope, "bellman_ford source")
                    result = AxType.OptOf(AxType.VecOf(AxType.OptOf(AxType.IntegerType(IRType.I64))))
                Case "floyd"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "floyd graph")
                    result = AxType.OptOf(AxType.VecOf(AxType.VecOf(AxType.OptOf(AxType.IntegerType(IRType.I64)))))
                Case "topo_sort"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "topo_sort graph")
                    result = AxType.OptOf(AxType.VecOf(AxType.IntegerType(IRType.I64)))
                Case "scc"
                    RequireStdArgCount(name, expr, 1, 1)
                    InferExprExpected(expr.Arguments(0), AxType.HandleOf("Graph"), scope, "scc graph")
                    result = AxType.VecOf(AxType.VecOf(AxType.IntegerType(IRType.I64)))
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Function TryEmitAlgoStdCallImpl(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Dim args As List(Of IRValue)
            Select Case name
                Case "dsu"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_dsu_new", IRType.Ptr, args(0))
                Case "dsu_find"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_dsu_find", IRType.I64, args(0), args(1))
                Case "dsu_union"
                    args = EvalArgs(ctx, callExpr)
                    Dim r = CallRuntime(ctx, "axm_dsu_union", IRType.I64, args(0), args(1), args(2))
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "heap"
                    Dim ht = TypeOfExpr(callExpr)
                    value = CallRuntime(ctx, "axm_heap_new", IRType.Ptr, EmitComparatorClosure(ctx, ht.ElementType))
                Case "heap_push!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(1), ht.ElementType)
                    CallRuntimeVoid(ctx, "axm_heap_push", args(0), w)
                    value = Nothing
                Case "heap_pop!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = CallRuntime(ctx, "axm_heap_pop", IRType.I64, args(0))
                    value = EmitFromWord(ctx, w, ht.ElementType)
                Case "heap_peek"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = CallRuntime(ctx, "axm_heap_peek", IRType.I64, args(0))
                    value = EmitFromWord(ctx, w, ht.ElementType)
                Case "heap_len"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_heap_len", IRType.I64, args(0))
                Case "deque"
                    value = CallRuntime(ctx, "axm_deque_new", IRType.Ptr)
                Case "push_front!", "push_back!"
                    args = EvalArgs(ctx, callExpr)
                    Dim dt = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(1), dt.ElementType)
                    Dim fnName = If(name = "push_front!", "axm_deque_push_front", "axm_deque_push_back")
                    CallRuntimeVoid(ctx, fnName, args(0), w)
                    value = Nothing
                Case "pop_front!", "pop_back!"
                    args = EvalArgs(ctx, callExpr)
                    Dim fnName = If(name = "pop_front!", "axm_deque_pop_front", "axm_deque_pop_back")
                    value = CallRuntime(ctx, fnName, IRType.Ptr, args(0))
                Case "segtree"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr)
                    Dim idWord = EmitToWord(ctx, args(2), ht.ElementType)
                    value = CallRuntime(ctx, "axm_segtree_new", IRType.Ptr, args(0), args(1), idWord)
                Case "segtree_set!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(2), ht.ElementType)
                    CallRuntimeVoid(ctx, "axm_segtree_set", args(0), args(1), w)
                    value = Nothing
                Case "segtree_fold"
                    args = EvalArgs(ctx, callExpr)
                    Dim ht = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = CallRuntime(ctx, "axm_segtree_fold", IRType.I64, args(0), args(1), args(2))
                    value = EmitFromWord(ctx, w, ht.ElementType)
                Case "fenwick"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_fenwick_new", IRType.Ptr, args(0))
                Case "bit_add!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ft = TypeOfExpr(callExpr.Arguments(0))
                    Dim elemT = ft.ElementType
                    Dim w = EmitToWord(ctx, args(2), elemT)
                    If elemT.IsFloat Then
                        CallRuntimeVoid(ctx, "axm_bit_add_f64", args(0), args(1), w)
                    Else
                        CallRuntimeVoid(ctx, "axm_bit_add_i64", args(0), args(1), w)
                    End If
                    value = Nothing
                Case "bit_sum"
                    args = EvalArgs(ctx, callExpr)
                    Dim ft = TypeOfExpr(callExpr.Arguments(0))
                    Dim elemT = ft.ElementType
                    Dim w = CallRuntime(ctx, If(elemT.IsFloat, "axm_bit_sum_f64", "axm_bit_sum_i64"), IRType.I64, args(0), args(1))
                    value = EmitFromWord(ctx, w, elemT)
                Case "graph"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_graph_new", IRType.Ptr, args(0))
                Case "add_edge!"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_graph_set_edge", args(0), args(1), args(2), args(3))
                    value = Nothing
                Case "bfs"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_bfs", IRType.Ptr, args(0), args(1))
                Case "dfs"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_dfs", IRType.Ptr, args(0), args(1))
                Case "dijkstra"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_dijkstra", IRType.Ptr, args(0), args(1))
                Case "bellman_ford"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_bellman_ford", IRType.Ptr, args(0), args(1))
                Case "floyd"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_floyd", IRType.Ptr, args(0))
                Case "topo_sort"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_topo_sort", IRType.Ptr, args(0))
                Case "scc"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_scc", IRType.Ptr, args(0))
                Case Else
                    Return False
            End Select
            Return True
        End Function

    End Class

End Namespace
