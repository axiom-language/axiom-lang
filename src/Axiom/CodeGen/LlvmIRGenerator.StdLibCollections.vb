Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>coll module builtins (Vec, List, Set, Map, Ref, HOFs, sorting, sequences).</summary>
    Friend Partial Class LlvmIRGenerator

        Private Function InferCollStdCall_ArgsSame(expr As CallExprNode, scope As InferScope, minArgs As Integer, maxArgs As Integer, ByRef elemType As AxType) As Boolean
            If expr.Arguments.Count < minArgs OrElse expr.Arguments.Count > maxArgs Then Return False
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                If elemType Is Nothing Then
                    elemType = at
                Else
                    EnsureAssignable(elemType, at, arg.Span, "collection element")
                End If
            Next
            Return True
        End Function

        Private Function TryInferCollStdCall(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Select Case name
                Case "vec"
                    If expr.Arguments.Count = 0 Then
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the element type of (vec) without context",
                             "annotate the binding as (Vec T), e.g. (let ((xs (Vec Int) (vec))) ...)")
                    ElseIf expr.Arguments.Count = 2 Then
                        Dim nT = InferExpr(expr.Arguments(0), scope)
                        RequireArrayIndex(nT, expr.Arguments(0).Span, "vec length")
                        Dim xT = InferExpr(expr.Arguments(1), scope)
                        If xT.IsVoid OrElse xT.IsVector Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "vec fill value must be a storable value type", Nothing)
                        result = AxType.VecOf(xT)
                    Else
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "vec expects 0 arguments (with type context) or 2 arguments (n x)", Nothing)
                    End If
                Case "arr"
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported, "the arr constructor is not supported by the LLVM backend (Arr is reserved for caller-provided buffers)", "use vec for dynamically allocated vectors")
                    result = AxType.BottomType
                Case "list"
                    If expr.Arguments.Count = 0 Then
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the element type of (list) without context", "annotate the binding as (List T)")
                    End If
                    Dim elem As AxType = Nothing
                    If Not InferCollStdCall_ArgsSame(expr, scope, 1, Integer.MaxValue, elem) Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "invalid list arguments", Nothing)
                    result = AxType.ListOf(elem)
                Case "set"
                    If expr.Arguments.Count = 0 Then
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the element type of (set) without context", "annotate the binding as (Set T)")
                    End If
                    Dim elem As AxType = Nothing
                    If Not InferCollStdCall_ArgsSame(expr, scope, 1, Integer.MaxValue, elem) Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "invalid set arguments", Nothing)
                    EnsureStdComparable(elem, expr.Span, "set element")
                    result = AxType.SetOf(elem)
                Case "tuple"
                    If expr.Arguments.Count < 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "tuple requires at least two arguments", Nothing)
                    Dim elems As New List(Of AxType)()
                    For Each arg In expr.Arguments
                        Dim at = InferExpr(arg, scope)
                        If at.IsVoid OrElse at.IsVector Then Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "tuple elements must be value types", Nothing)
                        elems.Add(at)
                    Next
                    result = AxType.TupleOf(elems)
                Case "ref"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If t.IsVoid OrElse t.IsVector Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "ref requires a storable value", Nothing)
                    result = AxType.RefOf(t)
                Case "len"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim t = InferExpr(expr.Arguments(0), scope)
                    If Not (t.IsStr OrElse t.IsVec OrElse t.IsList OrElse t.IsSet OrElse t.IsMap OrElse (t.IsHandle AndAlso (t.HandleName = "Heap" OrElse t.HandleName = "Deque"))) Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "len is not defined for " & t.Describe(), Nothing)
                    End If
                    result = AxType.IntegerType(IRType.I64)
                Case "get"
                    RequireStdArgCount(name, expr, 2, 2)
                    result = InferGetCall(expr, scope)
                Case "keys", "values"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim mt = InferExpr(expr.Arguments(0), scope)
                    If Not mt.IsMap Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Map argument, found " & mt.Describe(), Nothing)
                    result = AxType.VecOf(If(name = "keys", mt.ElementType, mt.ValueType))
                Case "push!"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "push! requires a Vec as first argument", Nothing)
                    InferExprExpected(expr.Arguments(1), vt.ElementType, scope, "push! element")
                    result = AxType.UnitType
                Case "pop!"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "pop! requires a Vec argument", Nothing)
                    result = AxType.OptOf(vt.ElementType)
                Case "insert!"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "insert! requires a Vec as first argument", Nothing)
                    Dim it = InferExpr(expr.Arguments(1), scope)
                    RequireArrayIndex(it, expr.Arguments(1).Span, "insert! index")
                    InferExprExpected(expr.Arguments(2), vt.ElementType, scope, "insert! element")
                    result = AxType.UnitType
                Case "erase!"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim ct = InferExpr(expr.Arguments(0), scope)
                    If ct.IsVec Then
                        Dim it = InferExpr(expr.Arguments(1), scope)
                        RequireArrayIndex(it, expr.Arguments(1).Span, "erase! index")
                    ElseIf ct.IsMap Then
                        InferExprExpected(expr.Arguments(1), ct.ElementType, scope, "erase! map key")
                    ElseIf ct.IsSet Then
                        InferExprExpected(expr.Arguments(1), ct.ElementType, scope, "erase! set element")
                    Else
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "erase! requires Vec, Map or Set, found " & ct.Describe(), Nothing)
                    End If
                    result = AxType.UnitType
                Case "clear!"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim ct = InferExpr(expr.Arguments(0), scope)
                    If Not (ct.IsVec OrElse ct.IsMap OrElse ct.IsSet OrElse (ct.IsHandle AndAlso (ct.HandleName = "Heap" OrElse ct.HandleName = "Deque"))) Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "clear! requires Vec, Map, Set, Heap or Deque, found " & ct.Describe(), Nothing)
                    End If
                    result = AxType.UnitType
                Case "sort!", "reverse!"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Vec argument", Nothing)
                    If name = "sort!" Then EnsureStdComparable(vt.ElementType, expr.Span, "sort!")
                    result = AxType.UnitType
                Case "sort"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "sort requires a Vec argument", Nothing)
                    EnsureStdComparable(vt.ElementType, expr.Span, "sort")
                    result = vt
                Case "sort_by"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "sort_by requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType, vt.ElementType}, scope, "sort_by comparator")
                    EnsureAssignable(AxType.OrderingType, fnT.FunctionReturn, expr.Arguments(0).Span, "sort_by comparator return")
                    result = vt
                Case "sort_by_key"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "sort_by_key requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "sort_by_key key function")
                    EnsureStdComparable(fnT.FunctionReturn, expr.Arguments(0).Span, "sort_by_key key")
                    result = vt
                Case "binary_search", "lower_bound", "upper_bound"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Vec as first argument", Nothing)
                    EnsureStdComparable(vt.ElementType, expr.Span, name)
                    InferExprExpected(expr.Arguments(1), vt.ElementType, scope, name & " key")
                    result = If(name = "binary_search", AxType.BoolType, AxType.IntegerType(IRType.I64))
                Case "map"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "map requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "map function")
                    result = AxType.VecOf(fnT.FunctionReturn)
                Case "filter"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "filter requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "filter predicate")
                    EnsureAssignable(AxType.BoolType, fnT.FunctionReturn, expr.Arguments(0).Span, "filter predicate return")
                    result = vt
                Case "count"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "count requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "count predicate")
                    EnsureAssignable(AxType.BoolType, fnT.FunctionReturn, expr.Arguments(0).Span, "count predicate return")
                    result = AxType.IntegerType(IRType.I64)
                Case "find"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "find requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "find predicate")
                    EnsureAssignable(AxType.BoolType, fnT.FunctionReturn, expr.Arguments(0).Span, "find predicate return")
                    result = AxType.OptOf(vt.ElementType)
                Case "fold"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim accT = InferExpr(expr.Arguments(1), scope)
                    Dim vt = InferExpr(expr.Arguments(2), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "fold requires a Vec as third argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {accT, vt.ElementType}, scope, "fold function")
                    EnsureAssignable(accT, fnT.FunctionReturn, expr.Arguments(0).Span, "fold function return")
                    result = accT
                Case "fold_right"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim accT = InferExpr(expr.Arguments(1), scope)
                    Dim vt = InferExpr(expr.Arguments(2), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "fold_right requires a Vec as third argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType, accT}, scope, "fold_right function")
                    EnsureAssignable(accT, fnT.FunctionReturn, expr.Arguments(0).Span, "fold_right function return")
                    result = accT
                Case "accumulate"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim accT = InferExpr(expr.Arguments(1), scope)
                    Dim vt = InferExpr(expr.Arguments(2), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "accumulate requires a Vec as third argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {accT, vt.ElementType}, scope, "accumulate function")
                    EnsureAssignable(accT, fnT.FunctionReturn, expr.Arguments(0).Span, "accumulate function return")
                    result = AxType.VecOf(accT)
                Case "flat"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "flat requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "flat function")
                    If Not fnT.FunctionReturn.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "flat function must return (Vec B)", Nothing)
                    result = AxType.VecOf(fnT.FunctionReturn.ElementType)
                Case "group_by"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(1), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "group_by requires a Vec as second argument", Nothing)
                    Dim fnT = InferFnArgWithParams(expr.Arguments(0), New AxType() {vt.ElementType}, scope, "group_by key function")
                    EnsureStdComparable(fnT.FunctionReturn, expr.Arguments(0).Span, "group_by key")
                    result = AxType.MapOf(fnT.FunctionReturn, vt)
                Case "zip"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    Dim b = InferExpr(expr.Arguments(1), scope)
                    If Not a.IsVec OrElse Not b.IsVec Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "zip requires two Vec arguments", Nothing)
                    result = AxType.VecOf(AxType.TupleOf(New AxType() {a.ElementType, b.ElementType}))
                Case "enumerate"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    If Not a.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "enumerate requires a Vec argument", Nothing)
                    result = AxType.VecOf(AxType.TupleOf(New AxType() {AxType.IntegerType(IRType.I64), a.ElementType}))
                Case "range"
                    If expr.Arguments.Count < 1 OrElse expr.Arguments.Count > 3 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "range expects 1 to 3 Int arguments", Nothing)
                    For Each arg In expr.Arguments
                        Dim at = InferExpr(arg, scope)
                        RequireArrayIndex(at, arg.Span, "range argument")
                    Next
                    result = AxType.VecOf(AxType.IntegerType(IRType.I64))
                Case "slice"
                    RequireStdArgCount(name, expr, 3, 3)
                    Dim ct = InferExpr(expr.Arguments(0), scope)
                    Dim st = InferExpr(expr.Arguments(1), scope)
                    Dim en = InferExpr(expr.Arguments(2), scope)
                    RequireArrayIndex(st, expr.Arguments(1).Span, "slice start")
                    RequireArrayIndex(en, expr.Arguments(2).Span, "slice end")
                    If ct.IsVec Then
                        result = ct
                    ElseIf ct.IsStr Then
                        result = AxType.StrType
                    Else
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "slice supports Vec and Str, found " & ct.Describe(), Nothing)
                    End If
                Case "append"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim a = InferExpr(expr.Arguments(0), scope)
                    Dim b = InferExprExpected(expr.Arguments(1), a, scope, "append argument")
                    If Not (a.IsVec OrElse a.IsStr) Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "append supports Vec and Str, found " & a.Describe(), Nothing)
                    result = a
                Case "concat"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec OrElse vt.ElementType Is Nothing OrElse Not vt.ElementType.IsVec Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "concat requires (Vec (Vec T))", Nothing)
                    End If
                    result = vt.ElementType
                Case "sum", "prod"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec OrElse vt.ElementType Is Nothing OrElse Not vt.ElementType.IsNumeric Then
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Vec of numeric scalars", Nothing)
                    End If
                    result = vt.ElementType
                Case "index_of"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "index_of requires a Vec as first argument", Nothing)
                    EnsureStdComparable(vt.ElementType, expr.Span, "index_of")
                    InferExprExpected(expr.Arguments(1), vt.ElementType, scope, "index_of value")
                    result = AxType.OptOf(AxType.IntegerType(IRType.I64))
                Case "contains?"
                    RequireStdArgCount(name, expr, 2, 2)
                    Dim ct = InferExpr(expr.Arguments(0), scope)
                    If ct.IsVec Then
                        DetermineElementCheck(ct.ElementType, expr, scope, "contains?")
                    ElseIf ct.IsSet Then
                        InferExprExpected(expr.Arguments(1), ct.ElementType, scope, "contains? element")
                    ElseIf ct.IsMap Then
                        InferExprExpected(expr.Arguments(1), ct.ElementType, scope, "contains? key")
                    Else
                        Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "contains? supports Vec, Set and Map, found " & ct.Describe(), Nothing)
                    End If
                    result = AxType.BoolType
                Case "min_of", "max_of"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a Vec argument", Nothing)
                    EnsureStdComparable(vt.ElementType, expr.Span, name)
                    result = AxType.OptOf(vt.ElementType)
                Case "prefix_sums"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec OrElse Not vt.ElementType.IsNumeric Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "prefix_sums requires a Vec of numeric scalars", Nothing)
                    result = vt
                Case "unique"
                    RequireStdArgCount(name, expr, 1, 1)
                    Dim vt = InferExpr(expr.Arguments(0), scope)
                    If Not vt.IsVec Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "unique requires a Vec argument", Nothing)
                    EnsureStdComparable(vt.ElementType, expr.Span, "unique")
                    result = vt
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Sub DetermineElementCheck(elem As AxType, expr As CallExprNode, scope As InferScope, context As String)
            EnsureStdComparable(elem, expr.Span, context)
            InferExprExpected(expr.Arguments(1), elem, scope, context & " value")
        End Sub

        Private Function InferGetCall(expr As CallExprNode, scope As InferScope) As AxType
            Dim ct = InferExpr(expr.Arguments(0), scope)
            If ct.IsVec Then
                Dim idx = InferExpr(expr.Arguments(1), scope)
                RequireArrayIndex(idx, expr.Arguments(1).Span, "get index")
                Return AxType.OptOf(ct.ElementType)
            ElseIf ct.IsStr Then
                Dim idx = InferExpr(expr.Arguments(1), scope)
                RequireArrayIndex(idx, expr.Arguments(1).Span, "get string index")
                Return AxType.OptOf(AxType.CharType)
            ElseIf ct.IsMap Then
                InferExprExpected(expr.Arguments(1), ct.ElementType, scope, "get map key")
                Return AxType.OptOf(ct.ValueType)
            ElseIf ct.IsTuple Then
                Dim lit = TryCast(expr.Arguments(1), IntegerLiteralExprNode)
                If lit Is Nothing Then Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "get on Tuple requires a compile-time integer literal index", Nothing)
                InferExpr(expr.Arguments(1), scope)
                If lit.Value < 0 OrElse lit.Value >= ct.TupleElements.Count Then
                    Fail(expr.Arguments(1).Span, DiagnosticCodes.IRTypeMismatch, "tuple index " & lit.RawText & " is out of range", Nothing)
                End If
                Return AxType.OptOf(ct.TupleElements(CInt(lit.Value)))
            End If
            Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "get supports Vec, Str, Map and Tuple, found " & ct.Describe(), Nothing)
            Return AxType.BottomType
        End Function

        ' -----------------------------------------------------------------
        ' Emission
        ' -----------------------------------------------------------------

        Private Function TryEmitCollStdCall(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Dim args As List(Of IRValue)
            Select Case name
                Case "vec"
                    args = EvalArgs(ctx, callExpr)
                    If args.Count = 0 Then
                        value = CallRuntime(ctx, "axm_vec_new", IRType.Ptr, IRConstant.Int(0, 64))
                    Else
                        Dim t = TypeOfExpr(callExpr.Arguments(1))
                        Dim w = EmitToWord(ctx, args(1), t)
                        value = CallRuntime(ctx, "axm_vec_fill", IRType.Ptr, args(0), w)
                    End If
                Case "list"
                    args = EvalArgs(ctx, callExpr)
                    If args.Count = 0 Then
                        value = IRConstant.NullPtr()
                    Else
                        Dim tail As IRValue = IRConstant.NullPtr()
                        For i As Integer = args.Count - 1 To 0 Step -1
                            Dim w = EmitToWord(ctx, args(i), TypeOfExpr(callExpr.Arguments(i)))
                            tail = CallRuntime(ctx, "axm_list_cons", IRType.Ptr, w, tail)
                        Next
                        value = tail
                    End If
                Case "set"
                    args = EvalArgs(ctx, callExpr)
                    Dim st = TypeOfExpr(callExpr)
                    Dim s = CallRuntime(ctx, "axm_set_new", IRType.Ptr, EmitComparatorClosure(ctx, st.ElementType))
                    For i As Integer = 0 To args.Count - 1
                        Dim w = EmitToWord(ctx, args(i), TypeOfExpr(callExpr.Arguments(i)))
                        CallRuntimeVoid(ctx, "axm_set_insert", s, w)
                    Next
                    value = s
                Case "tuple"
                    args = EvalArgs(ctx, callExpr)
                    Dim tup = CallRuntime(ctx, "axm_tuple_new", IRType.Ptr, IRConstant.Int(args.Count, 64))
                    For i As Integer = 0 To args.Count - 1
                        Dim w = EmitToWord(ctx, args(i), TypeOfExpr(callExpr.Arguments(i)))
                        CallRuntimeVoid(ctx, "axm_tuple_set", tup, IRConstant.Int(i, 64), w)
                    Next
                    value = tup
                Case "ref"
                    args = EvalArgs(ctx, callExpr)
                    Dim w = EmitToWord(ctx, args(0), TypeOfExpr(callExpr.Arguments(0)))
                    value = CallRuntime(ctx, "axm_ref_new", IRType.Ptr, w)
                Case "len"
                    args = EvalArgs(ctx, callExpr)
                    Dim t = TypeOfExpr(callExpr.Arguments(0))
                    Dim fnName As String
                    If t.IsStr Then
                        fnName = "axm_str_len"
                    ElseIf t.IsVec Then
                        fnName = "axm_vec_len"
                    ElseIf t.IsList Then
                        fnName = "axm_list_len"
                    ElseIf t.IsSet Then
                        fnName = "axm_set_len"
                    ElseIf t.IsMap Then
                        fnName = "axm_map_len"
                    ElseIf t.IsHandle AndAlso t.HandleName = "Heap" Then
                        fnName = "axm_heap_len"
                    ElseIf t.IsHandle AndAlso t.HandleName = "Deque" Then
                        fnName = "axm_deque_len"
                    Else
                        Fail(callExpr.Span, DiagnosticCodes.IRUnsupported, "len is not implemented for " & t.Describe(), Nothing)
                        fnName = "axm_vec_len"
                    End If
                    value = CallRuntime(ctx, fnName, IRType.I64, args(0))
                Case "get"
                    value = EmitGetCall(ctx, callExpr)
                Case "keys", "values"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, If(name = "keys", "axm_map_keys", "axm_map_values"), IRType.Ptr, args(0))
                Case "push!"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(1), vt.ElementType)
                    CallRuntimeVoid(ctx, "axm_vec_push", args(0), w)
                    value = Nothing
                Case "pop!"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_pop_opt", IRType.Ptr, args(0))
                Case "insert!"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(2), vt.ElementType)
                    CallRuntimeVoid(ctx, "axm_vec_insert", args(0), args(1), w)
                    value = Nothing
                Case "erase!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ct = TypeOfExpr(callExpr.Arguments(0))
                    If ct.IsVec Then
                        CallRuntimeVoid(ctx, "axm_vec_erase", args(0), args(1))
                    ElseIf ct.IsMap Then
                        Dim kw = EmitToWord(ctx, args(1), ct.ElementType)
                        CallRuntimeVoid(ctx, "axm_map_erase", args(0), kw)
                    ElseIf ct.IsSet Then
                        Dim ew = EmitToWord(ctx, args(1), ct.ElementType)
                        CallRuntimeVoid(ctx, "axm_set_erase", args(0), ew)
                    End If
                    value = Nothing
                Case "clear!"
                    args = EvalArgs(ctx, callExpr)
                    Dim ct = TypeOfExpr(callExpr.Arguments(0))
                    If ct.IsVec Then
                        CallRuntimeVoid(ctx, "axm_vec_clear", args(0))
                    ElseIf ct.IsMap Then
                        CallRuntimeVoid(ctx, "axm_map_clear", args(0))
                    ElseIf ct.IsSet Then
                        CallRuntimeVoid(ctx, "axm_set_clear", args(0))
                    ElseIf ct.IsHandle AndAlso ct.HandleName = "Heap" Then
                        CallRuntimeVoid(ctx, "axm_heap_clear", args(0))
                    ElseIf ct.IsHandle AndAlso ct.HandleName = "Deque" Then
                        CallRuntimeVoid(ctx, "axm_deque_clear", args(0))
                    End If
                    value = Nothing
                Case "sort!"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    CallRuntimeVoid(ctx, "axm_vec_sort", args(0), EmitComparatorClosure(ctx, vt.ElementType))
                    value = Nothing
                Case "reverse!"
                    args = EvalArgs(ctx, callExpr)
                    CallRuntimeVoid(ctx, "axm_vec_reverse", args(0))
                    value = Nothing
                Case "sort"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    value = CallRuntime(ctx, "axm_vec_sorted", IRType.Ptr, args(0), EmitComparatorClosure(ctx, vt.ElementType))
                Case "sort_by"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(1))
                    Dim copy = EmitCopyVec(ctx, args(1))
                    CallRuntimeVoid(ctx, "axm_vec_sort", copy, args(0))
                    value = copy
                Case "sort_by_key"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(1))
                    Dim fnT = TypeOfExpr(callExpr.Arguments(0))
                    Dim copy = EmitCopyVec(ctx, args(1))
                    CallRuntimeVoid(ctx, "axm_vec_sort_by_key", copy, args(0), EmitComparatorClosure(ctx, fnT.FunctionReturn))
                    value = copy
                Case "binary_search", "lower_bound", "upper_bound"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim kw = EmitToWord(ctx, args(1), vt.ElementType)
                    Dim cmp = EmitComparatorClosure(ctx, vt.ElementType)
                    If name = "lower_bound" Then
                        value = CallRuntime(ctx, "axm_vec_lower_bound", IRType.I64, args(0), kw, cmp)
                    ElseIf name = "upper_bound" Then
                        value = CallRuntime(ctx, "axm_vec_upper_bound", IRType.I64, args(0), kw, cmp)
                    Else
                        Dim r = CallRuntime(ctx, "axm_vec_binary_search", IRType.I64, args(0), kw, cmp)
                        value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                    End If
                Case "map"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_map", IRType.Ptr, args(1), args(0))
                Case "filter"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_filter", IRType.Ptr, args(1), args(0))
                Case "count"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_count", IRType.I64, args(1), args(0))
                Case "find"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_find_opt", IRType.Ptr, args(1), args(0))
                Case "fold"
                    args = EvalArgs(ctx, callExpr)
                    Dim accT = TypeOfExpr(callExpr.Arguments(1))
                    Dim iw = EmitToWord(ctx, args(1), accT)
                    Dim w = CallRuntime(ctx, "axm_vec_fold", IRType.I64, args(2), iw, args(0))
                    value = EmitFromWord(ctx, w, accT)
                Case "fold_right"
                    args = EvalArgs(ctx, callExpr)
                    Dim accT = TypeOfExpr(callExpr.Arguments(1))
                    Dim iw = EmitToWord(ctx, args(1), accT)
                    Dim w = CallRuntime(ctx, "axm_vec_fold_right", IRType.I64, args(2), iw, args(0))
                    value = EmitFromWord(ctx, w, accT)
                Case "accumulate"
                    args = EvalArgs(ctx, callExpr)
                    Dim accT = TypeOfExpr(callExpr.Arguments(1))
                    Dim iw = EmitToWord(ctx, args(1), accT)
                    value = CallRuntime(ctx, "axm_vec_accumulate", IRType.Ptr, args(2), iw, args(0))
                Case "flat"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_flat", IRType.Ptr, args(1), args(0))
                Case "group_by"
                    args = EvalArgs(ctx, callExpr)
                    Dim fnT = TypeOfExpr(callExpr.Arguments(0))
                    Dim keyCmp = EmitComparatorClosure(ctx, fnT.FunctionReturn)
                    value = CallRuntime(ctx, "axm_vec_group_by", IRType.Ptr, args(1), args(0), keyCmp)
                Case "zip"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_zip", IRType.Ptr, args(0), args(1))
                Case "enumerate"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_enumerate", IRType.Ptr, args(0))
                Case "range"
                    args = EvalArgs(ctx, callExpr)
                    Dim startVal As IRValue = IRConstant.Int(0, 64)
                    Dim endVal As IRValue
                    Dim stepVal As IRValue = IRConstant.Int(1, 64)
                    If args.Count = 1 Then
                        endVal = args(0)
                    ElseIf args.Count = 2 Then
                        startVal = args(0)
                        endVal = args(1)
                    Else
                        startVal = args(0)
                        endVal = args(1)
                        stepVal = args(2)
                    End If
                    value = CallRuntime(ctx, "axm_range", IRType.Ptr, startVal, endVal, stepVal)
                Case "slice"
                    args = EvalArgs(ctx, callExpr)
                    Dim ct = TypeOfExpr(callExpr.Arguments(0))
                    If ct.IsVec Then
                        value = CallRuntime(ctx, "axm_vec_slice", IRType.Ptr, args(0), args(1), args(2))
                    Else
                        value = CallRuntime(ctx, "axm_str_slice", IRType.Ptr, args(0), args(1), args(2))
                    End If
                Case "append"
                    args = EvalArgs(ctx, callExpr)
                    Dim ct = TypeOfExpr(callExpr.Arguments(0))
                    If ct.IsVec Then
                        value = CallRuntime(ctx, "axm_vec_append", IRType.Ptr, args(0), args(1))
                    Else
                        value = CallRuntime(ctx, "axm_str_concat", IRType.Ptr, args(0), args(1))
                    End If
                Case "concat"
                    args = EvalArgs(ctx, callExpr)
                    value = CallRuntime(ctx, "axm_vec_concat", IRType.Ptr, args(0))
                Case "sum", "prod"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim t = vt.ElementType
                    Dim fnT = AxType.FunctionOf(New AxType() {t, t}, t)
                    Dim clos = EmitOperatorClosure(ctx, If(name = "sum", "+", "*"), fnT)
                    Dim initTyped As IRValue = If(t.IsFloat, CType(FloatConstant(If(name = "sum", 0.0, 1.0), t.IRType), IRValue),
                                                    CType(IRConstant.Int(If(name = "sum", 0, 1), t.IRType.BitWidth), IRValue))
                    Dim iw = EmitToWord(ctx, initTyped, t)
                    Dim w = CallRuntime(ctx, "axm_vec_fold", IRType.I64, args(0), iw, clos)
                    value = EmitFromWord(ctx, w, t)
                Case "prefix_sums"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim t = vt.ElementType
                    Dim fnT = AxType.FunctionOf(New AxType() {t, t}, t)
                    Dim clos = EmitOperatorClosure(ctx, "+", fnT)
                    Dim zeroTyped As IRValue = If(t.IsFloat, CType(FloatConstant(0.0, t.IRType), IRValue), CType(IRConstant.Int(0, t.IRType.BitWidth), IRValue))
                    Dim iw = EmitToWord(ctx, zeroTyped, t)
                    value = CallRuntime(ctx, "axm_vec_accumulate", IRType.Ptr, args(0), iw, clos)
                Case "index_of"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim w = EmitToWord(ctx, args(1), vt.ElementType)
                    value = CallRuntime(ctx, "axm_vec_index_of_opt", IRType.Ptr, args(0), w, EmitEqualityClosure(ctx, vt.ElementType))
                Case "contains?"
                    args = EvalArgs(ctx, callExpr)
                    Dim ct = TypeOfExpr(callExpr.Arguments(0))
                    Dim r As IRValue
                    If ct.IsVec Then
                        Dim w = EmitToWord(ctx, args(1), ct.ElementType)
                        r = CallRuntime(ctx, "axm_vec_contains", IRType.I64, args(0), w, EmitEqualityClosure(ctx, ct.ElementType))
                    ElseIf ct.IsSet Then
                        Dim w = EmitToWord(ctx, args(1), ct.ElementType)
                        r = CallRuntime(ctx, "axm_set_contains", IRType.I64, args(0), w)
                    Else
                        Dim w = EmitToWord(ctx, args(1), ct.ElementType)
                        r = CallRuntime(ctx, "axm_map_contains", IRType.I64, args(0), w)
                    End If
                    value = EmitCompare(ctx, IRCompareOp.NE, r, IRConstant.Int(0, 64), IRType.I64)
                Case "min_of", "max_of"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    Dim fnName = If(name = "min_of", "axm_vec_min_opt", "axm_vec_max_opt")
                    value = CallRuntime(ctx, fnName, IRType.Ptr, args(0), EmitComparatorClosure(ctx, vt.ElementType))
                Case "unique"
                    args = EvalArgs(ctx, callExpr)
                    Dim vt = TypeOfExpr(callExpr.Arguments(0))
                    value = CallRuntime(ctx, "axm_vec_unique", IRType.Ptr, args(0), EmitComparatorClosure(ctx, vt.ElementType))
                Case Else
                    Return False
            End Select
            Return True
        End Function

        Private Function EmitCopyVec(ctx As FunctionContext, vec As IRValue) As IRValue
            Dim len = CallRuntime(ctx, "axm_vec_len", IRType.I64, vec)
            Return CallRuntime(ctx, "axm_vec_slice", IRType.Ptr, vec, IRConstant.Int(0, 64), len)
        End Function

        Private Function EmitGetCall(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim ct = TypeOfExpr(callExpr.Arguments(0))
            Dim args = EvalArgs(ctx, callExpr)
            If ct.IsVec Then
                Return CallRuntime(ctx, "axm_vec_get_opt", IRType.Ptr, args(0), args(1))
            ElseIf ct.IsStr Then
                Return CallRuntime(ctx, "axm_str_get_opt", IRType.Ptr, args(0), args(1))
            ElseIf ct.IsMap Then
                Dim kw = EmitToWord(ctx, args(1), ct.ElementType)
                Return CallRuntime(ctx, "axm_map_get_opt", IRType.Ptr, args(0), kw)
            ElseIf ct.IsTuple Then
                Dim lit = DirectCast(callExpr.Arguments(1), IntegerLiteralExprNode)
                If lit.Value < 0 OrElse lit.Value >= ct.TupleElements.Count Then
                    Return IRConstant.NullPtr()
                End If
                Dim fw = CallRuntime(ctx, "axm_tuple_get", IRType.I64, args(0), IRConstant.Int(CInt(lit.Value), 64))
                Return CallRuntime(ctx, "axm_opt_some", IRType.Ptr, fw)
            End If
            Fail(callExpr.Span, DiagnosticCodes.IRUnsupported, "get is not supported for " & ct.Describe(), Nothing)
            Return Nothing
        End Function

    End Class

End Namespace
