Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Numerics
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    Friend NotInheritable Class InferScope
        Public ReadOnly Parent As InferScope
        Public ReadOnly Vars As New Dictionary(Of String, AxType)(StringComparer.Ordinal)

        Public Sub New(parent As InferScope)
            Me.Parent = parent
        End Sub

        Public Function TryLookup(name As String, ByRef found As AxType) As Boolean
            Dim current As InferScope = Me
            While current IsNot Nothing
                If current.Vars.TryGetValue(name, found) Then Return True
                current = current.Parent
            End While
            found = Nothing
            Return False
        End Function
    End Class

    Friend Partial Class LlvmIRGenerator

        Private ReadOnly _program As ProgramNode
        Private ReadOnly _unitList As IList(Of KeyValuePair(Of String, ProgramNode))
        Private ReadOnly _bag As DiagnosticBag
        Private ReadOnly _moduleName As String
        Private ReadOnly _sourceFileName As String
        Private ReadOnly _moduleKind As AxiomModuleKind
        Private ReadOnly _exportFilter As List(Of String)
        Private ReadOnly _externalFunctions As IReadOnlyList(Of AxiomExternalFunction)

        Private _module As IRModule
        Private ReadOnly _forms As New List(Of AstNode)()
        Private ReadOnly _formFiles As New Dictionary(Of AstNode, String)()
        Private _currentFileName As String = String.Empty
        Private ReadOnly _functions As New Dictionary(Of String, FunctionSignature)(StringComparer.Ordinal)
        Private ReadOnly _globals As New Dictionary(Of String, GlobalBinding)(StringComparer.Ordinal)
        Private ReadOnly _exports As New List(Of FunctionSignature)()
        Private ReadOnly _functionObjects As New Dictionary(Of String, IRFunction)(StringComparer.Ordinal)
        Private _libraryInitObject As IRFunction
        Public Property ExportedFunctions As IReadOnlyList(Of AxiomApiFunction)
        Private ReadOnly _exprTypes As New Dictionary(Of ExprNode, AxType)()
        Private ReadOnly _inferLoopStack As New Stack(Of List(Of AxType))()

        Private _stringGlobals As Dictionary(Of String, String)
        Private _stringCounter As Integer
        Private _runtimeReady As Boolean
        Private _libraryInitedGlobal As String = "axm_library_inited"

        Private Const RtPrintStr As String = "axm_rt_print_str"
        Private Const RtPrintU64 As String = "axm_rt_print_u64"
        Private Const RtPrintI64 As String = "axm_rt_print_i64"
        Private Const RtPrintBool As String = "axm_rt_print_bool"
        Private Const RtReadInt As String = "axm_rt_read_int"
        Private Const LibraryInitFunction As String = "axm_library_init"

        Public Sub New(program As ProgramNode, bag As DiagnosticBag, Optional moduleName As String = "axiom_module", Optional sourceFileName As String = Nothing)
            Me.New(New List(Of KeyValuePair(Of String, ProgramNode)) From {
                New KeyValuePair(Of String, ProgramNode)(If(String.IsNullOrWhiteSpace(sourceFileName), moduleName, sourceFileName), program)
            }, bag, moduleName, AxiomModuleKind.Executable, Nothing)
        End Sub

        Public Sub New(units As IList(Of KeyValuePair(Of String, ProgramNode)), bag As DiagnosticBag, moduleName As String, moduleKind As AxiomModuleKind, Optional exportNames As IEnumerable(Of String) = Nothing, Optional externalFunctions As IEnumerable(Of AxiomExternalFunction) = Nothing)
            Me._unitList = units
            Me._program = If(units IsNot Nothing AndAlso units.Count > 0, units(0).Value, Nothing)
            Me._bag = bag
            Me._moduleName = If(String.IsNullOrWhiteSpace(moduleName), "axiom_module", moduleName)
            Me._sourceFileName = If(units IsNot Nothing AndAlso units.Count > 0, units(0).Key, Me._moduleName)
            Me._moduleKind = moduleKind
            Me._currentFileName = Me._sourceFileName
            If exportNames IsNot Nothing Then
                Me._exportFilter = exportNames.ToList()
            End If
            If externalFunctions IsNot Nothing Then
                Me._externalFunctions = externalFunctions.ToList()
            End If
        End Sub

        Friend Function Generate() As IRModule
            FlattenUnits()
            CollectDefinitions()
            InferAll()
            EmitModule()
            Return _module
        End Function

        Private Sub FlattenUnits()
            If _unitList Is Nothing Then Return
            For Each unit In _unitList
                Dim fileName = If(String.IsNullOrWhiteSpace(unit.Key), _moduleName, unit.Key)
                _currentFileName = fileName
                FlattenForms(unit.Value.Forms, fileName)
            Next
        End Sub

        Private Sub FlattenForms(forms As IEnumerable(Of AstNode), fileName As String)
            For Each form In forms
                Dim modDecl = TryCast(form, ModuleDeclaration)
                If modDecl IsNot Nothing Then
                    FlattenForms(modDecl.Forms, fileName)
                Else
                    _forms.Add(form)
                    _formFiles(form) = fileName
                End If
            Next
        End Sub

        Private Function FormFile(form As AstNode) As String
            Dim fileName As String = Nothing
            If form IsNot Nothing AndAlso _formFiles.TryGetValue(form, fileName) Then Return fileName
            Return _currentFileName
        End Function

        Private Sub CollectDefinitions()
            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defn = TryCast(form, DefnDeclaration)
                If defn IsNot Nothing Then
                    If _functions.ContainsKey(defn.Name) Then
                        Fail(defn.Span, DiagnosticCodes.IRUnsupported, "duplicate function definition '" & defn.Name & "'", "top-level names must be unique")
                    End If
                    Dim sig As New FunctionSignature With {
                        .Name = defn.Name,
                        .IRName = MangleGlobal("axm_fn_", defn.Name),
                        .ReturnType = ResolveType(defn.ReturnType, defn.ReturnType.Span, "return type of '" & defn.Name & "'"),
                        .Declaration = defn
                    }
                    For Each p In defn.Parameters
                        Dim pt = ResolveType(p.TypeAnnotation, p.Span, "parameter '" & p.Name & "' of '" & defn.Name & "'")
                        If pt.IsVoid Then
                            Fail(p.Span, DiagnosticCodes.IRUnsupported, "Unit is not a valid function parameter type", "use a value type such as Int, Bool, F64 or Str")
                        End If
                        sig.ParameterTypes.Add(pt)
                    Next
                    _functions(defn.Name) = sig
                End If
            Next

            If _externalFunctions IsNot Nothing Then
                For Each ext In _externalFunctions
                    _currentFileName = If(String.IsNullOrWhiteSpace(ext.SourceFile), _sourceFileName, ext.SourceFile)
                    If _functions.ContainsKey(ext.Name) Then
                        Fail(ext.Declaration.Span, DiagnosticCodes.IRUnsupported,
                             "name '" & ext.Name & "' is defined both locally and by a referenced AXIOM library",
                             "rename the local defn or avoid referencing the conflicting library")
                    End If
                    Dim extSig As New FunctionSignature With {
                        .Name = ext.Name,
                        .IRName = MangleGlobal("axm_fn_", ext.Name),
                        .ReturnType = ResolveType(ext.Declaration.ReturnType, ext.Declaration.ReturnType.Span, "return type of referenced function '" & ext.Name & "'"),
                        .Declaration = ext.Declaration,
                        .IsExternal = True
                    }
                    For Each p In ext.Declaration.Parameters
                        Dim pt = ResolveType(p.TypeAnnotation, p.Span, "parameter '" & p.Name & "' of referenced function '" & ext.Name & "'")
                        If pt.IsVoid Then
                            Fail(p.Span, DiagnosticCodes.IRUnsupported, "Unit is not a valid function parameter type", Nothing)
                        End If
                        extSig.ParameterTypes.Add(pt)
                    Next
                    _functions(ext.Name) = extSig
                Next
                _currentFileName = _sourceFileName
            End If

            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defDecl = TryCast(form, DefDeclaration)
                If defDecl IsNot Nothing Then
                    If _globals.ContainsKey(defDecl.Name) OrElse _functions.ContainsKey(defDecl.Name) Then
                        Fail(defDecl.Span, DiagnosticCodes.IRUnsupported, "duplicate top-level name '" & defDecl.Name & "'", "top-level names must be unique")
                    End If
                    Dim t = ResolveType(defDecl.TypeAnnotation, defDecl.TypeAnnotation.Span, "type of '" & defDecl.Name & "'")
                    If t.IsVoid Then Fail(defDecl.Span, DiagnosticCodes.IRUnsupported, "def value must have a value type", "Unit is not a valid global value type")
                    _globals(defDecl.Name) = New GlobalBinding With {
                        .Name = defDecl.Name,
                        .IRName = MangleGlobal("axm_g_", defDecl.Name),
                        .ValueType = t,
                        .Declaration = defDecl
                    }
                End If
            Next

            For Each form In _forms
                _currentFileName = FormFile(form)
                If TypeOf form Is DataDeclaration Then
                    Fail(form.Span, DiagnosticCodes.IRUnsupported,
                         "data declarations (algebraic data types) are not supported by the LLVM backend yet",
                         "the current LLVM backend supports Int, Bool, F64, Str, functions, def, let, if/when/cond, and/or, loop/recur, while, for over range, println/print, read_int and arithmetic")
                End If
            Next

            If _moduleKind = AxiomModuleKind.Library OrElse _moduleKind = AxiomModuleKind.StaticLibrary Then
                _exports.Clear()
                If _exportFilter Is Nothing OrElse _exportFilter.Count = 0 Then
                    For Each form In _forms
                        _currentFileName = FormFile(form)
                        Dim d = TryCast(form, DefnDeclaration)
                        If d IsNot Nothing Then _exports.Add(_functions(d.Name))
                    Next
                Else
                    Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
                    For Each exportName In _exportFilter
                        If Not seen.Add(exportName) Then Continue For
                        Dim sig As FunctionSignature = Nothing
                        If Not _functions.TryGetValue(exportName, sig) Then
                            Dim span As SourceSpan = DummySpan()
                            If _forms.Count > 0 Then
                                span = _forms(0).Span
                                _currentFileName = FormFile(_forms(0))
                            End If
                            Fail(span, DiagnosticCodes.IRUndefinedName,
                                 "exported API function '" & exportName & "' is not defined by a top-level defn",
                                 "list top-level AXIOM defn names in the axproj 'exports' array, or omit exports to export all functions")
                        End If
                        _exports.Add(sig)
                    Next
                End If
                For Each sig In _exports
                    sig.IsExported = True
                Next
                If _moduleKind = AxiomModuleKind.Library OrElse _moduleKind = AxiomModuleKind.StaticLibrary Then
                    BuildExportedFunctions()
                End If
            End If
        End Sub

        Private Function DummySpan() As SourceSpan
            Dim pos As New SourcePosition(1, 1, 0)
            Return New SourceSpan(pos, pos)
        End Function

        Private Sub BuildExportedFunctions()
            Dim list As New List(Of AxiomApiFunction)()
            For Each sig In _exports
                If sig.ReturnType.IsArray Then
                    Fail(sig.Declaration.Span, DiagnosticCodes.IRUnsupported,
                         "exported API function '" & sig.Name & "' cannot return an Arr/Vec value directly",
                         "write into a caller-provided (Arr F64) output parameter instead and return Unit or Int")
                End If
                If sig.ReturnType.IsVector Then
                    Fail(sig.Declaration.Span, DiagnosticCodes.IRUnsupported,
                         "exported API function '" & sig.Name & "' cannot return a SIMD vector directly",
                         "write results into a caller-provided (Arr F64) output parameter with v4_store, or reduce the vector with hsum/hmax/hmin")
                End If
                Dim pars As New List(Of AxiomApiParameter)()
                For i As Integer = 0 To sig.ParameterTypes.Count - 1
                    If sig.ParameterTypes(i).IsVector Then
                        Fail(sig.Declaration.Span, DiagnosticCodes.IRUnsupported,
                             "exported API function '" & sig.Name & "' cannot expose SIMD vector parameter '" & If(i < sig.Declaration.Parameters.Count, sig.Declaration.Parameters(i).Name, "arg" & i.ToString()) & "' across the C ABI",
                             "pass (Arr F64)/(Arr F32) buffers across the ABI and construct vectors inside the function with v4_load/v4_splat")
                    End If
                    Dim pName = If(i < sig.Declaration.Parameters.Count, sig.Declaration.Parameters(i).Name, "arg" & i.ToString())
                    pars.Add(New AxiomApiParameter(pName, ToApiType(sig.ParameterTypes(i)), ToCApiType(sig.ParameterTypes(i))))
                Next
                list.Add(New AxiomApiFunction(sig.Name, sig.IRName, ToApiType(sig.ReturnType), pars, ToCApiType(sig.ReturnType)))
            Next
            Me.ExportedFunctions = list.AsReadOnly()
        End Sub

        Private Function ToApiType(t As AxType) As AxiomApiType
            If t.IsUnit Then Return AxiomApiType.Void
            Select Case t.Kind
                Case AxKind.Bool
                    Return AxiomApiType.Boolean
                Case AxKind.Str
                    Return AxiomApiType.Utf8String
                Case AxKind.VectorValue
                    Fail(If(_forms.Count > 0, _forms(0).Span, DummySpan()), DiagnosticCodes.IRUnsupported,
                         "SIMD vectors cannot cross the exported C ABI directly", "use (Arr F64) buffers and v4_load/v4_store inside exported functions")
                Case AxKind.ArrayValue
                    If t.ElementType IsNot Nothing AndAlso t.ElementType.IsFloat AndAlso t.ElementType.IRType.Kind = IRTypeKind.Float64 Then
                        Return AxiomApiType.F64Array
                    End If
                    Fail(If(_forms.Count > 0, _forms(0).Span, DummySpan()), DiagnosticCodes.IRUnsupported,
                         "interop arrays currently support only (Arr F64)", "use (Arr F64) for native array parameters")
                Case AxKind.IntValue
                    Select Case t.IRType.BitWidth
                        Case 64 : Return AxiomApiType.Int64
                        Case 32 : Return AxiomApiType.Int32
                        Case 16 : Return AxiomApiType.Int16
                        Case 8 : Return AxiomApiType.Int8
                    End Select
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then Return AxiomApiType.Float32
                    Return AxiomApiType.Float64
            End Select
            Return AxiomApiType.Int64
        End Function

        ''' <summary>Maps an AXIOM type to the exact C/C++ ABI type used by exported function signatures.</summary>
        Private Function ToCApiType(t As AxType) As String
            If t Is Nothing OrElse t.IsUnit OrElse t.IsBottom Then Return "void"
            Select Case t.Kind
                Case AxKind.Bool
                    Return "bool"
                Case AxKind.IntValue
                    Select Case t.IRType.BitWidth
                        Case 64 : Return "int64_t"
                        Case 32 : Return "int32_t"
                        Case 16 : Return "int16_t"
                        Case 8 : Return "int8_t"
                    End Select
                    Return "int64_t"
                Case AxKind.Float
                    If t.IRType.Kind = IRTypeKind.Float32 Then Return "float"
                    Return "double"
                Case AxKind.Str
                    Return "const char*"
                Case AxKind.CharValue, AxKind.Ordering
                    Return "int32_t"
                Case AxKind.ArrayValue
                    If t.ElementType IsNot Nothing AndAlso t.ElementType.IsFloat AndAlso t.ElementType.IRType.Kind = IRTypeKind.Float64 Then
                        Return "double*"
                    End If
                    Return "void*"
                Case AxKind.VectorValue
                    Return "void*"
                Case Else
                    Return "void*"
            End Select
        End Function

        Private Function MangleGlobal(prefix As String, name As String) As String
            Dim sb As New System.Text.StringBuilder(prefix)
            For Each ch In name
                Dim code = AscW(ch)
                Dim isLetter = (code >= 48 AndAlso code <= 57) OrElse (code >= 65 AndAlso code <= 90) OrElse (code >= 97 AndAlso code <= 122) OrElse code = 95
                If isLetter Then
                    sb.Append(ch)
                Else
                    sb.Append("_x").Append(code.ToString("X4"))
                End If
            Next
            Return sb.ToString()
        End Function

        Private Function ResolveType(node As TypeNode, span As SourceSpan, context As String) As AxType
            Dim unitType = TryCast(node, UnitTypeNode)
            If unitType IsNot Nothing Then Return AxType.UnitType

            Dim named = TryCast(node, NamedTypeNode)
            If named IsNot Nothing Then
                If named.IsTypeVariable Then
                    Fail(span, DiagnosticCodes.IRUnsupported, "generic type variable '" & named.Name & "' is not supported by the LLVM backend", "use a concrete type such as Int, Bool, F64 or Str")
                End If
                Select Case named.Name
                    Case "Unit"
                        Return AxType.UnitType
                    Case "Bool"
                        Return AxType.BoolType
                    Case "Str"
                        Return AxType.StrType
                    Case "Char"
                        Return AxType.CharType
                    Case "Ordering"
                        Return AxType.OrderingType
                    Case "Bytes"
                        Return AxType.BytesType
                    Case "Dsu"
                        Return AxType.HandleOf("Dsu")
                    Case "Graph"
                        Return AxType.HandleOf("Graph")
                    Case "Rng"
                        Return AxType.HandleOf("Rng")
                    Case "F64"
                        Return AxType.FloatType(IRType.Double)
                    Case "F32"
                        Return AxType.FloatType(IRType.Float)
                    Case "Int"
                        Return AxType.IntegerType(IRType.I64)
                    Case "I8", "U8"
                        Return AxType.IntegerType(IRType.I8)
                    Case "I16", "U16"
                        Return AxType.IntegerType(IRType.I16)
                    Case "I32", "U32"
                        Return AxType.IntegerType(IRType.I32)
                    Case "I64", "U64"
                        Return AxType.IntegerType(IRType.I64)
                    Case Else
                        Fail(span, DiagnosticCodes.IRUnsupported, "type '" & named.Name & "' is not supported by the LLVM backend for " & context,
                             "supported types: Int, I8/I16/I32/I64, U8/U16/U32/U64, F32, F64, Bool, Char, Str, Bytes, Ordering, Unit, (Opt T), (Res T E), (Vec T), (List T), (Set T), (Map K V), (Ref T), (Tuple ...), (-> ...)")
                End Select
            End If

            Dim tupleNode = TryCast(node, TupleTypeNode)
            If tupleNode IsNot Nothing Then
                If tupleNode.Elements.Count < 2 Then
                    Fail(span, DiagnosticCodes.IRUnsupported, "Tuple requires at least two element types", "example: (Tuple Int Int)")
                End If
                Dim elems As New List(Of AxType)()
                For Each e In tupleNode.Elements
                    elems.Add(ResolveType(e, e.Span, "element type of Tuple for " & context))
                Next
                Return AxType.TupleOf(elems)
            End If

            Dim fnType = TryCast(node, FunctionTypeNode)
            If fnType IsNot Nothing Then
                Dim ptypes As New List(Of AxType)()
                For Each p In fnType.ParameterTypes
                    ptypes.Add(ResolveType(p, p.Span, "parameter type of function type for " & context))
                Next
                Dim ret = ResolveType(fnType.ReturnType, fnType.ReturnType.Span, "return type of function type for " & context)
                Return AxType.FunctionOf(ptypes, ret)
            End If

            Dim app = TryCast(node, TypeApplicationNode)
            If app IsNot Nothing Then
                Select Case app.Name
                    Case "Arr"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, app.Name & " requires exactly one element type argument", "example: (Arr F64)")
                        End If
                        Dim elem = ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of " & app.Name & " for " & context)
                        If elem.IsArray OrElse elem.IsVector OrElse elem.IsVoid Then
                            Fail(span, DiagnosticCodes.IRUnsupported, app.Name & " element type must be a scalar value type", "supported element types: Int/fixed integers, F32, F64, Bool, Str")
                        End If
                        Return AxType.ArrayOf(elem)
                    Case "Vec"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Vec requires exactly one element type argument", "example: (Vec Int)")
                        End If
                        Dim elem = ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of Vec for " & context)
                        If elem.IsVoid OrElse elem.IsBottom OrElse elem.IsVector Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Vec element type must be a value type", Nothing)
                        End If
                        Return AxType.VecOf(elem)
                    Case "Opt"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Opt requires exactly one element type argument", "example: (Opt Int)")
                        End If
                        Dim elem = ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of Opt for " & context)
                        If elem.IsVoid OrElse elem.IsBottom Then Fail(span, DiagnosticCodes.IRUnsupported, "Opt element type must be a value type", Nothing)
                        Return AxType.OptOf(elem)
                    Case "Res"
                        If app.Arguments.Count <> 2 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Res requires exactly two type arguments", "example: (Res Int Str)")
                        End If
                        Dim okT = ResolveType(app.Arguments(0), app.Arguments(0).Span, "Ok type of Res for " & context)
                        Dim errT = ResolveType(app.Arguments(1), app.Arguments(1).Span, "Err type of Res for " & context)
                        Return AxType.ResOf(okT, errT)
                    Case "List"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "List requires exactly one element type argument", "example: (List Int)")
                        End If
                        Return AxType.ListOf(ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of List for " & context))
                    Case "Set"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Set requires exactly one element type argument", "example: (Set Int)")
                        End If
                        Return AxType.SetOf(ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of Set for " & context))
                    Case "Map"
                        If app.Arguments.Count <> 2 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Map requires exactly two type arguments", "example: (Map Int Str)")
                        End If
                        Dim kt = ResolveType(app.Arguments(0), app.Arguments(0).Span, "key type of Map for " & context)
                        Dim vt = ResolveType(app.Arguments(1), app.Arguments(1).Span, "value type of Map for " & context)
                        Return AxType.MapOf(kt, vt)
                    Case "Ref"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Ref requires exactly one element type argument", "example: (Ref Int)")
                        End If
                        Return AxType.RefOf(ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of Ref for " & context))
                    Case "Tuple"
                        If app.Arguments.Count < 2 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, "Tuple requires at least two element types", "example: (Tuple Int Int)")
                        End If
                        Dim elems As New List(Of AxType)()
                        For Each a In app.Arguments
                            elems.Add(ResolveType(a, a.Span, "element type of Tuple for " & context))
                        Next
                        Return AxType.TupleOf(elems)
                    Case "Heap", "Deque", "SegTree", "Fenwick"
                        If app.Arguments.Count <> 1 Then
                            Fail(span, DiagnosticCodes.IRUnsupported, app.Name & " requires exactly one element type argument", "example: (" & app.Name & " Int)")
                        End If
                        Dim elem = ResolveType(app.Arguments(0), app.Arguments(0).Span, "element type of " & app.Name & " for " & context)
                        Return AxType.HandleOf(app.Name, elem)
                End Select
            End If

            If app IsNot Nothing Then
                Dim laneCount As Integer = 0
                Dim simdSuffix As String = Nothing
                If TryParseSimdVectorHead(app.Name, laneCount, simdSuffix) AndAlso simdSuffix Is Nothing Then
                    If app.Arguments.Count <> 1 Then
                        Fail(span, DiagnosticCodes.IRUnsupported, app.Name & " requires exactly one lane type argument", "examples: (V4 F64), (V8 F32), (V4 I32), (V4 Bool)")
                    End If
                    Dim lane = ResolveType(app.Arguments(0), app.Arguments(0).Span, "lane type of " & app.Name & " for " & context)
                    If Not (lane.IsNumeric OrElse lane.IsBool) Then
                        Fail(span, DiagnosticCodes.IRUnsupported, app.Name & " lane type must be Bool or a scalar numeric type, found " & lane.Describe(),
                             "supported SIMD lane types: F64, F32, I64/U64, I32/U32, I16/U16, I8/U8, Bool (mask)")
                    End If
                    Return AxType.VectorOf(lane, laneCount)
                End If
            End If

            Fail(span, DiagnosticCodes.IRUnsupported, "this type form is not supported by the LLVM backend for " & context,
                 "supported types: Int, I8/I16/I32/I64, U8/U16/U32/U64, F32, F64, Bool, Char, Str, Bytes, Ordering, Unit, (Arr T), (Vec T), (Opt T), (Res T E), (List T), (Set T), (Map K V), (Ref T), (Tuple ...), (-> ...), (V2/V4/V8/V16 T), Dsu, Heap, Deque, SegTree, Fenwick, Graph, Rng")
            Return AxType.BottomType
        End Function

        Private Sub InferAll()
            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defn = TryCast(form, DefnDeclaration)
                If defn IsNot Nothing Then InferFunctionBody(defn)
            Next

            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defDecl = TryCast(form, DefDeclaration)
                If defDecl IsNot Nothing Then
                    Dim g = _globals(defDecl.Name)
                    Dim valueType = InferExpr(defDecl.Value, New InferScope(Nothing))
                    EnsureAssignable(g.ValueType, valueType, defDecl.Value.Span, "value of def '" & defDecl.Name & "'")
                End If
            Next
            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim expr = TryCast(form, ExprNode)
                If expr IsNot Nothing Then
                    InferExpr(expr, New InferScope(Nothing))
                End If
            Next
        End Sub

        Private Sub InferFunctionBody(defn As DefnDeclaration)
            Dim sig = _functions(defn.Name)
            Dim scope As New InferScope(Nothing)
            For i As Integer = 0 To defn.Parameters.Count - 1
                Dim p = defn.Parameters(i)
                If scope.Vars.ContainsKey(p.Name) Then
                    Fail(p.Span, DiagnosticCodes.IRUnsupported, "duplicate parameter name '" & p.Name & "'", "parameter names must be unique")
                End If
                scope.Vars(p.Name) = sig.ParameterTypes(i)
            Next
            Dim bodyType = InferExprList(defn.Body, scope)
            Dim lastSpan = If(defn.Body.Count > 0, defn.Body(defn.Body.Count - 1).Span, defn.Span)
            EnsureAssignable(sig.ReturnType, bodyType, lastSpan, "return value of '" & defn.Name & "'")
        End Sub

        Private Function InferExprList(list As List(Of ExprNode), scope As InferScope) As AxType
            Dim last As AxType = AxType.UnitType
            For Each expr In list
                last = InferExpr(expr, scope)
            Next
            Return last
        End Function

        Private Function TypeOfExpr(expr As ExprNode) As AxType
            Dim t As AxType = Nothing
            If _exprTypes.TryGetValue(expr, t) Then Return t
            Throw New InvalidOperationException("internal error: expression has no inferred type: " & expr.GetType().Name)
        End Function

        Private Function InferExpr(expr As ExprNode, scope As InferScope) As AxType
            Dim result As AxType = AxType.BottomType

            If TypeOf expr Is ErrorExprNode Then
                Fail(expr.Span, DiagnosticCodes.IRCompileFailure, "cannot compile an error expression", "fix parse errors first")
            ElseIf TypeOf expr Is UnitLiteralExprNode Then
                result = AxType.UnitType
            ElseIf TypeOf expr Is IntegerLiteralExprNode Then
                result = InferIntegerLiteral(DirectCast(expr, IntegerLiteralExprNode))
            ElseIf TypeOf expr Is DecimalLiteralExprNode Then
                result = InferDecimalLiteral(DirectCast(expr, DecimalLiteralExprNode))
            ElseIf TypeOf expr Is StringLiteralExprNode Then
                result = AxType.StrType
            ElseIf TypeOf expr Is CharLiteralExprNode Then
                result = AxType.CharType
            ElseIf TypeOf expr Is BoolLiteralExprNode Then
                result = AxType.BoolType
            ElseIf TypeOf expr Is NameExprNode Then
                result = InferName(DirectCast(expr, NameExprNode), scope)
            ElseIf TypeOf expr Is CallExprNode Then
                result = InferCall(DirectCast(expr, CallExprNode), scope)
            ElseIf TypeOf expr Is IfExprNode Then
                result = InferIf(DirectCast(expr, IfExprNode), scope)
            ElseIf TypeOf expr Is WhenExprNode Then
                result = InferWhen(DirectCast(expr, WhenExprNode), scope)
            ElseIf TypeOf expr Is LetExprNode Then
                result = InferLet(DirectCast(expr, LetExprNode), scope)
            ElseIf TypeOf expr Is FnExprNode Then
                result = InferFnExpr(DirectCast(expr, FnExprNode), scope)
            ElseIf TypeOf expr Is LoopExprNode Then
                result = InferLoop(DirectCast(expr, LoopExprNode), scope)
            ElseIf TypeOf expr Is RecurExprNode Then
                result = InferRecur(DirectCast(expr, RecurExprNode), scope)
            ElseIf TypeOf expr Is ForExprNode Then
                result = InferFor(DirectCast(expr, ForExprNode), scope)
            ElseIf TypeOf expr Is ForCollectExprNode Then
                result = InferForCollect(DirectCast(expr, ForCollectExprNode), scope)
            ElseIf TypeOf expr Is WhileExprNode Then
                result = InferWhile(DirectCast(expr, WhileExprNode), scope)
            ElseIf TypeOf expr Is MatchExprNode Then
                result = InferMatchExpr(DirectCast(expr, MatchExprNode), scope)
            ElseIf TypeOf expr Is CondExprNode Then
                result = InferCond(DirectCast(expr, CondExprNode), scope)
            ElseIf TypeOf expr Is LogicalExprNode Then
                result = InferLogical(DirectCast(expr, LogicalExprNode), scope)
            ElseIf TypeOf expr Is AtExprNode Then
                result = InferAt(DirectCast(expr, AtExprNode), scope)
            ElseIf TypeOf expr Is SetExprNode Then
                result = InferSet(DirectCast(expr, SetExprNode), scope)
            ElseIf TypeOf expr Is VecLiteralExprNode Then
                result = InferVecLiteral(DirectCast(expr, VecLiteralExprNode), Nothing, scope)
            ElseIf TypeOf expr Is MapLiteralExprNode Then
                result = InferMapLiteral(DirectCast(expr, MapLiteralExprNode), Nothing, scope)
            ElseIf TypeOf expr Is SetLiteralExprNode Then
                result = InferSetLiteral(DirectCast(expr, SetLiteralExprNode), Nothing, scope)
            Else
                Fail(expr.Span, DiagnosticCodes.IRUnsupported, "unsupported expression '" & expr.GetType().Name & "' in LLVM backend", Nothing)
            End If

            _exprTypes(expr) = result
            Return result
        End Function

        Private Function InferIntegerLiteral(expr As IntegerLiteralExprNode) As AxType
            Dim suffix = If(expr.Suffix, String.Empty).ToLowerInvariant()
            Dim irType As IRType
            Select Case suffix
                Case "", "i64", "u64"
                    irType = IRType.I64
                Case "i8", "u8"
                    irType = IRType.I8
                Case "i16", "u16"
                    irType = IRType.I16
                Case "i32", "u32"
                    irType = IRType.I32
                Case Else
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported, "integer suffix '" & suffix & "' is not supported by the LLVM backend", Nothing)
                    irType = IRType.I64
            End Select

            Dim bits = irType.BitWidth
            Dim minValue As BigInteger
            Dim maxValue As BigInteger
            If bits = 64 Then
                minValue = BigInteger.Parse("-9223372036854775808")
                maxValue = BigInteger.Parse("9223372036854775807")
            Else
                minValue = -(BigInteger.One << (bits - 1))
                maxValue = (BigInteger.One << (bits - 1)) - 1
            End If
            If expr.Value < minValue OrElse expr.Value > maxValue Then
                Fail(expr.Span, DiagnosticCodes.IRUnsupported,
                     "integer literal " & expr.RawText & " is outside the signed 64-bit range supported by the LLVM backend",
                     "arbitrary-precision Int is planned for a later backend stage; keep constants within [-9223372036854775808, 9223372036854775807]")
            End If
            Return AxType.IntegerType(irType)
        End Function

        Private Function InferDecimalLiteral(expr As DecimalLiteralExprNode) As AxType
            Dim suffix = If(expr.Suffix, String.Empty).ToLowerInvariant()
            If suffix = "f32" Then Return AxType.FloatType(IRType.Float)
            Return AxType.FloatType(IRType.Double)
        End Function

        Private Function InferName(expr As NameExprNode, scope As InferScope) As AxType
            Dim lookupName = expr.Text
            If expr.Kind = IdentifierKind.Qualified AndAlso Not String.IsNullOrEmpty(expr.MemberName) Then
                lookupName = expr.MemberName
            End If
            If expr.Kind = IdentifierKind.ValueIdentifier OrElse expr.Kind = IdentifierKind.Qualified Then
                Dim localType As AxType = Nothing
                If scope.TryLookup(lookupName, localType) Then Return localType
                Dim g As GlobalBinding = Nothing
                If _globals.TryGetValue(lookupName, g) Then Return g.ValueType
                Dim sig As FunctionSignature = Nothing
                If _functions.TryGetValue(lookupName, sig) Then
                    Dim ft = AxType.FunctionOf(sig.ParameterTypes, sig.ReturnType)
                    _exprFunctionTargets(expr) = "top:" & sig.Name
                    Return ft
                End If
                Select Case lookupName
                    Case "pi" : Return AxType.FloatType(IRType.Double)
                    Case "inf" : Return AxType.FloatType(IRType.Double)
                    Case "nan" : Return AxType.FloatType(IRType.Double)
                End Select
                Fail(expr.Span, DiagnosticCodes.IRUndefinedName, "undefined variable '" & expr.Text & "'", "bind it with let/loop/defn parameters or declare a top-level def")
                Return AxType.BottomType
            End If
            If expr.Kind = IdentifierKind.TypeOrConstructor Then
                Select Case expr.Text
                    Case "Lt", "Eq", "Gt"
                        Return AxType.OrderingType
                    Case "None"
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the type of None without an expected (Opt T) type",
                             "annotate the binding or pass None where (Opt T) is expected")
                    Case "Nil"
                        Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "cannot infer the type of Nil without an expected (List T) type",
                             "annotate the binding or pass Nil where (List T) is expected")
                    Case Else
                        If IsBuiltinConstructorName(expr.Text) Then
                            Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "constructor '" & expr.Text & "' must be applied to its field arguments", Nothing)
                        End If
                End Select
            End If
            Fail(expr.Span, DiagnosticCodes.IRUnsupported,
                 "only value identifiers, constructors and function names are supported as value expressions (found " & expr.Kind.ToString() & " '" & expr.Text & "')",
                 "symbolic operators can be used as values only where a concrete function type is expected")
            Return AxType.BottomType
        End Function

        Friend Shared Function IsBuiltinConstructorName(name As String) As Boolean
            Select Case name
                Case "Some", "None", "Ok", "Err", "Nil", "Cons"
                    Return True
            End Select
            Return False
        End Function

        Private Function InferCall(expr As CallExprNode, scope As InferScope) As AxType
            Dim name = DirectCastName(expr.Callee)
            If name Is Nothing Then
                Dim ctorName = ConstructorCallName(expr.Callee)
                If ctorName IsNot Nothing Then
                    Return InferBuiltinConstructorCall(ctorName, expr, scope)
                End If
                Dim calleeType = InferExpr(expr.Callee, scope)
                If Not calleeType.IsFunction Then
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported,
                         "call target is not a function (found " & calleeType.Describe() & ")",
                         "functions are called directly by name or through a value of function type (-> ...)")
                End If
                If expr.Arguments.Count <> calleeType.FunctionParameters.Count Then
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                         "function value expects " & calleeType.FunctionParameters.Count.ToString() & " argument(s), found " & expr.Arguments.Count.ToString(), Nothing)
                End If
                For i As Integer = 0 To expr.Arguments.Count - 1
                    InferExprExpected(expr.Arguments(i), calleeType.FunctionParameters(i), scope, "argument " & (i + 1).ToString() & " of function value")
                Next
                Return calleeType.FunctionReturn
            End If

            Dim varFnType As AxType = Nothing
            If scope.TryLookup(name, varFnType) AndAlso varFnType.IsFunction Then
                Return InferClosureCallExpr(expr, varFnType, scope)
            End If
            Dim globalFn As GlobalBinding = Nothing
            If _globals.TryGetValue(name, globalFn) AndAlso globalFn.ValueType.IsFunction Then
                InferExpr(expr.Callee, scope)
                Return InferClosureCallExpr(expr, globalFn.ValueType, scope)
            End If

            Dim stdResult As AxType = Nothing
            If TryInferStdCall(name, expr, scope, stdResult) Then Return stdResult

            Dim simdResult As AxType = Nothing
            If TryInferSimdCall(name, expr, scope, simdResult) Then Return simdResult

            Select Case name
                Case "+", "-", "*"
                    Return InferArithmetic(name, expr, scope)
                Case "/"
                    Return InferFloatDivision(expr, scope)
                Case "div", "mod"
                    Return InferIntegerDivMod(name, expr, scope)
                Case "min", "max"
                    Return InferMinMax(name, expr, scope)
                Case "abs", "neg"
                    Return InferUnaryNumeric(name, expr, scope)
                Case "=", "!=", "<", "<=", ">", ">="
                    Return InferComparison(name, expr, scope)
                Case "not", "xor"
                    Return InferBooleanBuiltin(name, expr, scope)
                Case "toF64"
                    Return InferToF64(expr, scope)
                Case "toInt"
                    Return InferToInt(expr, scope)
                Case "toRat"
                    Fail(expr.Span, DiagnosticCodes.IRUnsupported, "Rat values are not supported by the LLVM backend yet", "use F64 with toF64 or Int arithmetic")
                Case "even?", "odd?"
                    Return InferParity(name, expr, scope)
                Case "println", "print"
                    Return InferPrint(name, expr, scope)
                Case "read_int"
                    If expr.Arguments.Count <> 0 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "read_int takes no arguments", Nothing)
                    Return AxType.IntegerType(IRType.I64)
                Case "panic"
                    If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "panic takes exactly one Str argument", Nothing)
                    Dim argT = InferExpr(expr.Arguments(0), scope)
                    EnsureAssignable(AxType.StrType, argT, expr.Arguments(0).Span, "panic argument")
                    Return AxType.BottomType
                Case "assert!"
                    If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "assert! takes exactly one Bool argument", Nothing)
                    Dim argT = InferExpr(expr.Arguments(0), scope)
                    EnsureAssignable(AxType.BoolType, argT, expr.Arguments(0).Span, "assert! condition")
                    Return AxType.UnitType
            End Select

            Dim sig As FunctionSignature = Nothing
            If Not _functions.TryGetValue(name, sig) Then
                Fail(expr.Span, DiagnosticCodes.IRUndefinedName, "undefined function '" & name & "'", "define it with defn or use a supported prelude builtin")
            End If
            If expr.Arguments.Count <> sig.ParameterTypes.Count Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                     "function '" & name & "' expects " & sig.ParameterTypes.Count & " argument(s), found " & expr.Arguments.Count,
                     "check the defn signature")
            End If
            For i As Integer = 0 To expr.Arguments.Count - 1
                InferExprExpected(expr.Arguments(i), sig.ParameterTypes(i), scope, "argument " & (i + 1).ToString() & " of '" & name & "'")
            Next
            Return sig.ReturnType
        End Function

        Private Function InferClosureCallExpr(expr As CallExprNode, fnType As AxType, scope As InferScope) As AxType
            If expr.Arguments.Count <> fnType.FunctionParameters.Count Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                     "function value expects " & fnType.FunctionParameters.Count.ToString() & " argument(s), found " & expr.Arguments.Count.ToString(), Nothing)
            End If
            For i As Integer = 0 To expr.Arguments.Count - 1
                InferExprExpected(expr.Arguments(i), fnType.FunctionParameters(i), scope, "argument " & (i + 1).ToString() & " of function value")
            Next
            Return fnType.FunctionReturn
        End Function

        Private Shared Function ConstructorCallName(node As ExprNode) As String
            Dim n = TryCast(node, NameExprNode)
            If n IsNot Nothing AndAlso n.Kind = IdentifierKind.TypeOrConstructor Then Return n.Text
            Return Nothing
        End Function

        Private Function DirectCastName(node As ExprNode) As String
            Dim n = TryCast(node, NameExprNode)
            If n IsNot Nothing AndAlso (n.Kind = IdentifierKind.ValueIdentifier OrElse n.Kind = IdentifierKind.Symbolic) Then Return n.Text
            Return Nothing
        End Function

        Private Function InferArithmetic(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If name = "-" Then
                If expr.Arguments.Count < 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "- requires at least one argument", Nothing)
            Else
                If expr.Arguments.Count < 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires at least two arguments", Nothing)
            End If
            Dim t As AxType = Nothing
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                If Not IsSimdScalarOrVector(at) Then
                    Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "argument of '" & name & "' must be numeric or a numeric SIMD vector, found " & at.Describe(), Nothing)
                End If
                If t Is Nothing Then
                    t = at
                ElseIf Not t.SameAs(at) Then
                    Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "mixed numeric types in '" & name & "': " & t.Describe() & " and " & at.Describe(), "the LLVM backend requires all operands to have the same type; use a splat builtin to broadcast scalars")
                End If
            Next
            Return t
        End Function

        Private Function InferFloatDivision(expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "/ requires exactly two arguments", Nothing)
            Dim a = InferExpr(expr.Arguments(0), scope)
            Dim b = InferExpr(expr.Arguments(1), scope)
            Dim aFloat = a.IsFloat OrElse (a.IsVector AndAlso a.LaneType IsNot Nothing AndAlso a.LaneType.IsFloat)
            Dim bFloat = b.IsFloat OrElse (b.IsVector AndAlso b.LaneType IsNot Nothing AndAlso b.LaneType.IsFloat)
            If Not (aFloat AndAlso bFloat) Then
                Fail(expr.Span, DiagnosticCodes.IRUnsupported,
                     "exact rational division '/' is only supported for F32/F64 (scalar or SIMD float vector) by the LLVM backend",
                     "write (toF64 a) / (toF64 b) for floating point, or use (div a b) / (mod a b) for integer Euclidean division")
            End If
            EnsureAssignable(a, b, expr.Arguments(1).Span, "right operand of '/'")
            Return a
        End Function

        Private Function InferIntegerDivMod(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires exactly two arguments", Nothing)
            Dim a = InferExpr(expr.Arguments(0), scope)
            Dim b = InferExpr(expr.Arguments(1), scope)
            If a.IsVector OrElse b.IsVector Then
                Fail(expr.Span, DiagnosticCodes.IRUnsupported, name & " on SIMD vectors is not supported by the LLVM backend",
                     "use F32/F64 SIMD vector arithmetic with '/', or extract lanes with at and use scalar " & name)
            End If
            If Not a.IsInteger OrElse Not b.IsInteger Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires integer operands", Nothing)
            End If
            EnsureAssignable(a, b, expr.Arguments(1).Span, "right operand of '" & name & "'")
            Return a
        End Function

        Private Function InferMinMax(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count < 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires at least two arguments", Nothing)
            Dim t As AxType = Nothing
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                If Not IsSimdScalarOrVector(at) Then Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, name & " requires numeric or numeric SIMD vector arguments, found " & at.Describe(), Nothing)
                If t Is Nothing Then
                    t = at
                Else
                    EnsureAssignable(t, at, arg.Span, "argument of '" & name & "'")
                End If
            Next
            Return t
        End Function

        Private Function InferUnaryNumeric(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires exactly one argument", Nothing)
            Dim t = InferExpr(expr.Arguments(0), scope)
            If Not IsSimdScalarOrVector(t) Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires a numeric or numeric SIMD vector argument, found " & t.Describe(), Nothing)
            Return t
        End Function

        Private Function InferComparison(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If name = "!=" Then
                If expr.Arguments.Count <> 2 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "!= accepts exactly two arguments", "use (not (= a b)) for equality")
            ElseIf expr.Arguments.Count < 2 Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires at least two arguments", Nothing)
            End If

            Dim t As AxType = Nothing
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                If t Is Nothing Then
                    t = at
                Else
                    EnsureAssignable(t, at, arg.Span, "chained comparison '" & name & "'")
                End If
            Next

            If t.IsVector Then
                If expr.Arguments.Count <> 2 Then
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "SIMD comparison '" & name & "' requires exactly two operands",
                         "SIMD comparisons return a mask vector; combine masks with vsel instead of chaining")
                End If
                If Not t.IsVectorNumeric Then
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "comparison '" & name & "' requires numeric SIMD lanes, found " & t.Describe(),
                         "extract mask lanes with (at mask index) to inspect them")
                End If
                Return AxType.VectorOf(AxType.BoolType, t.LaneCount)
            End If

            If t.IsBool AndAlso name <> "=" AndAlso name <> "!=" Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "Bool supports only = and != comparisons", Nothing)
            End If
            EnsureStdComparable(t, expr.Span, "comparison '" & name & "'")
            Return AxType.BoolType
        End Function

        Private Function InferBooleanBuiltin(name As String, expr As CallExprNode, scope As InferScope) As AxType
            Dim expected = If(name = "not", 1, 2)
            If expr.Arguments.Count <> expected Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires exactly " & expected & " argument(s)", Nothing)
            For Each arg In expr.Arguments
                Dim at = InferExpr(arg, scope)
                EnsureAssignable(AxType.BoolType, at, arg.Span, "argument of '" & name & "'")
            Next
            Return AxType.BoolType
        End Function

        Private Function InferToF64(expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "toF64 requires exactly one argument", Nothing)
            Dim t = InferExpr(expr.Arguments(0), scope)
            If t.IsVector Then
                If Not t.IsVectorNumeric Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "toF64 requires a numeric argument, found " & t.Describe(), Nothing)
                Return AxType.VectorOf(AxType.FloatType(IRType.Double), t.LaneCount)
            End If
            If Not t.IsNumeric Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "toF64 requires a numeric argument, found " & t.Describe(), Nothing)
            Return AxType.FloatType(IRType.Double)
        End Function

        Private Function InferToInt(expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "toInt requires exactly one argument", Nothing)
            Dim t = InferExpr(expr.Arguments(0), scope)
            If t.IsVector Then
                Fail(expr.Arguments(0).Span, DiagnosticCodes.IRUnsupported, "toInt on SIMD vectors is not supported by the LLVM backend",
                     "convert scalar lanes with (at v i), or use toF64/toF32 for vector conversions")
            End If
            If Not t.IsNumeric Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, "toInt requires a numeric argument", Nothing)
            Return AxType.IntegerType(IRType.I64)
        End Function

        Private Function InferParity(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count <> 1 Then Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " requires exactly one argument", Nothing)
            Dim t = InferExpr(expr.Arguments(0), scope)
            If Not t.IsInteger Then Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires an integer argument", Nothing)
            Return AxType.BoolType
        End Function

        Private Function InferPrint(name As String, expr As CallExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count > 1 Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, name & " currently accepts at most one argument in the LLVM backend", Nothing)
            End If
            If expr.Arguments.Count = 1 Then
                Dim at = InferExpr(expr.Arguments(0), scope)
                If at.IsFloat Then
                    Fail(expr.Arguments(0).Span, DiagnosticCodes.IRUnsupported, name & " of F64/F32 values is not supported by the LLVM backend yet", "print Int, Bool or Str values")
                End If
                If Not (at.IsInteger OrElse at.IsBool OrElse at.IsStr) Then
                    Fail(expr.Arguments(0).Span, DiagnosticCodes.IRTypeMismatch, name & " requires an Int, Bool or Str argument, found " & at.Describe(), Nothing)
                End If
            End If
            Return AxType.UnitType
        End Function

        Private Function InferIf(expr As IfExprNode, scope As InferScope) As AxType
            Dim ct = InferExpr(expr.Condition, scope)
            EnsureAssignable(AxType.BoolType, ct, expr.Condition.Span, "if condition")
            Dim t1 = InferExpr(expr.ThenBranch, scope)
            Dim t2 = InferExpr(expr.ElseBranch, scope)
            Return JoinTypes(t1, t2, expr.Span, "if branches")
        End Function

        Private Function InferWhen(expr As WhenExprNode, scope As InferScope) As AxType
            Dim ct = InferExpr(expr.Condition, scope)
            EnsureAssignable(AxType.BoolType, ct, expr.Condition.Span, "when condition")
            InferExprList(expr.Body, scope)
            Return AxType.UnitType
        End Function

        Private Function InferWhile(expr As WhileExprNode, scope As InferScope) As AxType
            Dim ct = InferExpr(expr.Condition, scope)
            EnsureAssignable(AxType.BoolType, ct, expr.Condition.Span, "while condition")
            InferExprList(expr.Body, scope)
            Return AxType.UnitType
        End Function

        Private Function InferCond(expr As CondExprNode, scope As InferScope) As AxType
            Dim resultType As AxType = Nothing
            For Each clause In expr.Clauses
                Dim ct = InferExpr(clause.Condition, scope)
                EnsureAssignable(AxType.BoolType, ct, clause.Condition.Span, "cond condition")
                Dim rt = InferExpr(clause.Result, scope)
                If resultType Is Nothing Then
                    resultType = rt
                Else
                    resultType = JoinTypes(resultType, rt, clause.Result.Span, "cond branches")
                End If
            Next
            Dim elseT = InferExpr(expr.ElseBody, scope)
            If resultType Is Nothing Then Return elseT
            Return JoinTypes(resultType, elseT, expr.ElseBody.Span, "cond branches")
        End Function

        Private Function InferLogical(expr As LogicalExprNode, scope As InferScope) As AxType
            For Each operand In expr.Operands
                Dim ot = InferExpr(operand, scope)
                EnsureAssignable(AxType.BoolType, ot, operand.Span, "logical operand")
            Next
            Return AxType.BoolType
        End Function

        Private Function InferAt(expr As AtExprNode, scope As InferScope) As AxType
            If expr.Arguments.Count < 1 Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "at requires at least one argument", "examples: (at arr i), (at str i), (at map key), (at ref)")
            End If
            Dim current = InferExpr(expr.Arguments(0), scope)
            If expr.Arguments.Count = 1 Then
                If current.IsRef Then Return current.ElementType
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "at requires an index for " & current.Describe() & " (only Ref allows (at r))", Nothing)
            End If
            For k As Integer = 1 To expr.Arguments.Count - 1
                current = InferIndexStep(current, expr.Arguments(k), expr.Span, scope)
            Next
            Return current
        End Function

        Private Function InferIndexStep(baseType As AxType, indexExpr As ExprNode, exprSpan As SourceSpan, scope As InferScope) As AxType
            If baseType.IsVector Then
                Dim laneLiteral = TryCast(indexExpr, IntegerLiteralExprNode)
                If laneLiteral Is Nothing Then
                    Fail(indexExpr.Span, DiagnosticCodes.IRTypeMismatch,
                         "at on a SIMD vector requires a compile-time integer literal lane index",
                         "use a constant lane index in [0, " & (baseType.LaneCount - 1).ToString() & "]")
                End If
                Dim laneType = InferExpr(indexExpr, scope)
                If Not laneType.IsInteger Then
                    Fail(indexExpr.Span, DiagnosticCodes.IRTypeMismatch, "SIMD lane index must be an integer literal, found " & laneType.Describe(), Nothing)
                End If
                If laneLiteral.Value < 0 OrElse laneLiteral.Value > baseType.LaneCount - 1 Then
                    Fail(indexExpr.Span, DiagnosticCodes.IRTypeMismatch,
                         "SIMD lane index " & laneLiteral.RawText & " is out of range for a " & baseType.LaneCount.ToString() & "-lane vector",
                         "use a constant lane index in [0, " & (baseType.LaneCount - 1).ToString() & "]")
                End If
                Return baseType.LaneType
            End If
            If baseType.IsVec OrElse baseType.IsArray Then
                Dim idxType = InferExpr(indexExpr, scope)
                RequireArrayIndex(idxType, indexExpr.Span, "at index")
                Return baseType.ElementType
            End If
            If baseType.IsStr Then
                Dim idxType = InferExpr(indexExpr, scope)
                RequireArrayIndex(idxType, indexExpr.Span, "at string index")
                Return AxType.CharType
            End If
            If baseType.IsBytes Then
                Dim idxType = InferExpr(indexExpr, scope)
                RequireArrayIndex(idxType, indexExpr.Span, "at bytes index")
                Return AxType.IntegerType(IRType.I8)
            End If
            If baseType.IsMap Then
                Dim keyType = InferExprExpected(indexExpr, baseType.ElementType, scope, "map key lookup")
                Return baseType.ValueType
            End If
            If baseType.IsTuple Then
                Dim lit = TryCast(indexExpr, IntegerLiteralExprNode)
                If lit Is Nothing Then
                    Fail(indexExpr.Span, DiagnosticCodes.IRTypeMismatch, "at on a Tuple requires a compile-time integer literal index", Nothing)
                End If
                InferExpr(indexExpr, scope)
                If lit.Value < 0 OrElse lit.Value >= baseType.TupleElements.Count Then
                    Fail(indexExpr.Span, DiagnosticCodes.IRTypeMismatch, "tuple index " & lit.RawText & " is out of range", Nothing)
                End If
                Return baseType.TupleElements(CInt(lit.Value))
            End If
            If baseType.IsOpt Then
                Fail(exprSpan, DiagnosticCodes.IRTypeMismatch, "Opt values are not indexable; use match or at on the contained value", Nothing)
            End If
            Fail(exprSpan, DiagnosticCodes.IRTypeMismatch, "type " & baseType.Describe() & " is not indexable with at", "at supports Vec, Arr, Str, Bytes, Map, Tuple, Ref and SIMD vectors")
            Return AxType.BottomType
        End Function

        Private Function InferSet(expr As SetExprNode, scope As InferScope) As AxType
            Dim place = TryCast(expr.Target, AtPlaceNode)
            If place Is Nothing OrElse place.Arguments.Count < 1 Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "set! requires a place of the form (at ...)", "example: (set! (at v i) value)")
            End If
            Dim containerType = InferExpr(place.Arguments(0), scope)
            If containerType.IsRef Then
                If place.Arguments.Count <> 1 Then
                    Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "Ref place must be (at r) with no index", Nothing)
                End If
                InferExprExpected(expr.Value, containerType.ElementType, scope, "Ref assignment")
                Return AxType.UnitType
            End If
            If place.Arguments.Count < 2 Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "set! requires an index for " & containerType.Describe(), Nothing)
            End If
            Dim finalContainer = containerType
            For k As Integer = 1 To place.Arguments.Count - 2
                finalContainer = InferIndexStep(finalContainer, place.Arguments(k), expr.Span, scope)
            Next
            Dim indexExpr = place.Arguments(place.Arguments.Count - 1)
            If finalContainer.IsArray OrElse finalContainer.IsVec Then
                Dim idxType = InferExpr(indexExpr, scope)
                RequireArrayIndex(idxType, indexExpr.Span, "set! index")
                InferExprExpected(expr.Value, finalContainer.ElementType, scope, "element assignment")
                Return AxType.UnitType
            End If
            If finalContainer.IsMap Then
                InferExprExpected(indexExpr, finalContainer.ElementType, scope, "set! map key")
                InferExprExpected(expr.Value, finalContainer.ValueType, scope, "set! map value")
                Return AxType.UnitType
            End If
            If containerType.IsStr OrElse containerType.IsList OrElse containerType.IsTuple OrElse containerType.IsSet OrElse containerType.IsOpt OrElse containerType.IsRes Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "type " & containerType.Describe() & " is immutable or not assignable with set!", Nothing)
            End If
            Fail(place.Arguments(0).Span, DiagnosticCodes.IRUnsupported, "set! does not support " & containerType.Describe(), Nothing)
            Return AxType.UnitType
        End Function

        Private Sub RequireArrayIndex(t As AxType, span As SourceSpan, what As String)
            If Not t.IsInteger OrElse t.IRType.BitWidth <> 64 Then
                Fail(span, DiagnosticCodes.IRTypeMismatch, what & " must be an Int (64-bit) value, found " & t.Describe(), "use an Int index expression")
            End If
        End Sub

        Private Function InferLet(expr As LetExprNode, scope As InferScope) As AxType
            Dim child As New InferScope(scope)
            For Each binding In expr.Bindings
                If child.Vars.ContainsKey(binding.Name) Then
                    Fail(binding.Span, DiagnosticCodes.IRUnsupported, "duplicate let binding '" & binding.Name & "'", "binding names must be unique (no shadowing)")
                End If
                Dim vt As AxType
                Dim varType As AxType
                If binding.TypeAnnotation IsNot Nothing Then
                    Dim expected = ResolveType(binding.TypeAnnotation, binding.TypeAnnotation.Span, "let binding '" & binding.Name & "'")
                    vt = InferExprExpected(binding.Value, expected, child, "let binding '" & binding.Name & "'")
                    EnsureAssignable(expected, vt, binding.Value.Span, "let binding '" & binding.Name & "'")
                    varType = expected
                Else
                    vt = InferExpr(binding.Value, child)
                    varType = vt
                End If
                If varType.IsVoid Then
                    Fail(binding.Span, DiagnosticCodes.IRUnsupported, "let binding '" & binding.Name & "' must have a value type", "Unit/unreachable values cannot be bound to variables")
                End If
                child.Vars(binding.Name) = varType
            Next
            Return InferExprList(expr.Body, child)
        End Function

        Private Function InferLoop(expr As LoopExprNode, scope As InferScope) As AxType
            Dim child As New InferScope(scope)
            Dim loopTypes As New List(Of AxType)()
            For Each binding In expr.Bindings
                If child.Vars.ContainsKey(binding.Name) Then
                    Fail(binding.Span, DiagnosticCodes.IRUnsupported, "duplicate loop binding '" & binding.Name & "'", "binding names must be unique (no shadowing)")
                End If
                Dim vt As AxType
                Dim varType As AxType
                If binding.TypeAnnotation IsNot Nothing Then
                    Dim expected = ResolveType(binding.TypeAnnotation, binding.TypeAnnotation.Span, "loop binding '" & binding.Name & "'")
                    vt = InferExprExpected(binding.Value, expected, child, "loop binding '" & binding.Name & "'")
                    EnsureAssignable(expected, vt, binding.Value.Span, "loop binding '" & binding.Name & "'")
                    varType = expected
                Else
                    vt = InferExpr(binding.Value, child)
                    varType = vt
                End If
                If varType.IsVoid Then
                    Fail(binding.Span, DiagnosticCodes.IRUnsupported, "loop binding '" & binding.Name & "' must have a value type", "Unit/unreachable values cannot be bound to variables")
                End If
                child.Vars(binding.Name) = varType
                loopTypes.Add(varType)
            Next
            _inferLoopStack.Push(loopTypes)
            Try
                Return InferExprList(expr.Body, child)
            Finally
                _inferLoopStack.Pop()
            End Try
        End Function

        Private Function InferRecur(expr As RecurExprNode, scope As InferScope) As AxType
            If _inferLoopStack.Count = 0 Then
                Fail(expr.Span, DiagnosticCodes.IRUnsupported, "recur is only valid inside loop", Nothing)
            End If
            Dim types = _inferLoopStack.Peek()
            If expr.Arguments.Count <> types.Count Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch,
                     "recur expects " & types.Count & " argument(s), found " & expr.Arguments.Count,
                     "the argument count must match the enclosing loop bindings")
            End If
            For i As Integer = 0 To expr.Arguments.Count - 1
                Dim at = InferExpr(expr.Arguments(i), scope)
                EnsureAssignable(types(i), at, expr.Arguments(i).Span, "recur argument " & (i + 1).ToString())
            Next
            Return AxType.BottomType
        End Function

        Private Function InferFor(expr As ForExprNode, scope As InferScope) As AxType
            Dim elemType = InferIterableElementType(expr.Collection, scope)
            Dim child As New InferScope(scope)
            BindIterationPattern(expr.Pattern, elemType, child)
            InferExprList(expr.Body, child)
            Return AxType.UnitType
        End Function

        Private Function InferForCollect(expr As ForCollectExprNode, scope As InferScope) As AxType
            Dim elemType = InferIterableElementType(expr.Collection, scope)
            Dim child As New InferScope(scope)
            BindIterationPattern(expr.Pattern, elemType, child)
            Dim bodyType = InferExpr(expr.Body, child)
            If bodyType.IsVoid Then
                Fail(expr.Body.Span, DiagnosticCodes.IRTypeMismatch, "for_collect body must produce a value", Nothing)
            End If
            Return AxType.VecOf(bodyType)
        End Function

        Private Function InferIterableElementType(collection As ExprNode, scope As InferScope) As AxType
            Dim ct = InferExpr(collection, scope)
            If ct.IsVec OrElse ct.IsList OrElse ct.IsSet Then Return ct.ElementType
            If ct.IsMap Then Return AxType.TupleOf({ct.ElementType, ct.ValueType})
            If ct.IsStr OrElse ct.IsBytes Then
                Fail(collection.Span, DiagnosticCodes.IRTypeMismatch, ct.Describe() & " is not iterated directly",
                     "use (for (x (chars s)) ...) for character iteration")
            End If
            Fail(collection.Span, DiagnosticCodes.IRTypeMismatch, "for/for_collect cannot iterate over " & ct.Describe(),
                 "iterable collections are Vec, List, Set, Map and (range ...)")
            Return AxType.BottomType
        End Function

        Private Sub BindIterationPattern(pattern As PatternNode, elemType As AxType, scope As InferScope)
            Dim vp = TryCast(pattern, VariablePatternNode)
            If vp IsNot Nothing Then
                scope.Vars(vp.Name) = elemType
                Return
            End If
            If TypeOf pattern Is WildcardPatternNode Then Return
            Dim tup = TryCast(pattern, TuplePatternNode)
            If tup IsNot Nothing Then
                If Not elemType.IsTuple OrElse elemType.TupleElements.Count <> tup.Elements.Count Then
                    Fail(pattern.Span, DiagnosticCodes.IRTypeMismatch, "tuple pattern does not match iterable element type " & elemType.Describe(), Nothing)
                End If
                For i As Integer = 0 To tup.Elements.Count - 1
                    BindIterationPattern(tup.Elements(i), elemType.TupleElements(i), scope)
                Next
                Return
            End If
            Dim asPat = TryCast(pattern, AsPatternNode)
            If asPat IsNot Nothing Then
                scope.Vars(asPat.Name) = elemType
                BindIterationPattern(asPat.Pattern, elemType, scope)
                Return
            End If
            Fail(pattern.Span, DiagnosticCodes.IRUnsupported, "for binder must be an irrefutable variable, _, (as x p) or tuple pattern", Nothing)
        End Sub

        Private Sub InferRangeCollection(collection As ExprNode, scope As InferScope)
            Dim callExpr = TryCast(collection, CallExprNode)
            If callExpr Is Nothing OrElse DirectCastName(callExpr.Callee) <> "range" Then
                Fail(collection.Span, DiagnosticCodes.IRUnsupported, "for/for_collect currently support only (range ...) collections in the LLVM backend", "use (range n), (range a b), or (range a b step)")
            End If
            If callExpr.Arguments.Count < 1 OrElse callExpr.Arguments.Count > 3 Then
                Fail(callExpr.Span, DiagnosticCodes.IRTypeMismatch, "range expects 1 to 3 arguments", Nothing)
            End If
            For Each arg In callExpr.Arguments
                Dim at = InferExpr(arg, scope)
                If Not at.IsInteger OrElse at.IRType.BitWidth <> 64 Then
                    Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "range arguments must be 64-bit Int values in the LLVM backend, found " & at.Describe(), Nothing)
                End If
            Next
            If callExpr.Arguments.Count = 3 Then
                Dim stepLit = TryCast(callExpr.Arguments(2), IntegerLiteralExprNode)
                If stepLit Is Nothing Then
                    Fail(callExpr.Arguments(2).Span, DiagnosticCodes.IRUnsupported, "range step must be a compile-time integer literal in the LLVM backend", "use a literal such as 1 or -1 for the step")
                End If
                If stepLit.Value = BigInteger.Zero Then
                    Fail(callExpr.Arguments(2).Span, DiagnosticCodes.IRTypeMismatch, "range step must not be zero", "use a non-zero literal for the step")
                End If
            End If
        End Sub

        Private Function JoinTypes(a As AxType, b As AxType, span As SourceSpan, context As String) As AxType
            If a.IsBottom AndAlso b.IsBottom Then Return AxType.BottomType
            If a.IsBottom Then Return b
            If b.IsBottom Then Return a
            If a.SameAs(b) Then Return a
            Fail(span, DiagnosticCodes.IRTypeMismatch,
                 "type mismatch in " & context & ": " & a.Describe() & " vs " & b.Describe(),
                 "both branches must have the same type")
            Return AxType.BottomType
        End Function

        Private Sub EnsureAssignable(expected As AxType, actual As AxType, span As SourceSpan, context As String)
            If actual.IsBottom Then Return
            If expected.SameAs(actual) Then Return
            Fail(span, DiagnosticCodes.IRTypeMismatch,
                 "type mismatch in " & context & ": expected " & expected.Describe() & ", found " & actual.Describe(),
                 "AXIOM does not perform implicit numeric conversions; use toF64/toInt or matching literals")
        End Sub

        Private Sub Fail(span As SourceSpan, code As String, message As String, Optional hint As String = Nothing)
            Throw New AxiomCompileException(code, span, message, hint, _currentFileName)
        End Sub

    End Class

End Namespace
