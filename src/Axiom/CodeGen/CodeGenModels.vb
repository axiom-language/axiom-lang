Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    ''' <summary>Internal AXIOM type kinds supported by the LLVM backend.</summary>
    Friend Enum AxKind
        Unit
        Bottom
        IntValue
        Bool
        Float
        Str
        ArrayValue
        ' Fixed-width SIMD vector mapped to LLVM <c>&lt;N x T&gt;</c> (lane type may be Bool for masks). 
        VectorValue
        ' Unicode scalar value (32-bit code point). 
        CharValue
        ' Ordering result Lt=0 / Eq=1 / Gt=2 (32-bit tag). 
        Ordering
        ' Dynamic mutable vector (runtime AxVec*), used by the standard library (Vec T). 
        VecValue
        ' Boxed optional value (runtime AxOpt*; None is a null pointer). 
        OptValue
        ' Boxed result value Ok/Err (runtime AxRes*). 
        ResValue
        ' Immutable singly linked list (runtime AxCons*; Nil is a null pointer). 
        ListValue
        ' Ordered mutable set (runtime AxSet*). 
        SetValue
        ' Ordered mutable map (runtime AxMap*). 
        MapValue
        ' Mutable single-cell reference (runtime AxRef*). 
        RefValue
        ' Heap allocated tuple (runtime AxTuple*). 
        TupleValue
        ' First-class function / closure pointer (uniform word ABI). 
        FunctionValue
        ' Opaque standard-library handle (Dsu, Heap, Deque, SegTree, Fenwick, Graph, Rng). 
        HandleValue
        ' Immutable byte string handle. 
        BytesValue
    End Enum

    ''' <summary>Semantic type used during LLVM IR type inference and emission.</summary>
    Friend NotInheritable Class AxType
        Public Shared ReadOnly UnitType As New AxType(AxKind.Unit, IRType.Void)
        Public Shared ReadOnly BottomType As New AxType(AxKind.Bottom, IRType.Void)
        Public Shared ReadOnly BoolType As New AxType(AxKind.Bool, IRType.I1)
        Public Shared ReadOnly StrType As New AxType(AxKind.Str, IRType.Ptr)
        Public Shared ReadOnly CharType As New AxType(AxKind.CharValue, IRType.I32)
        Public Shared ReadOnly OrderingType As New AxType(AxKind.Ordering, IRType.I32)
        Public Shared ReadOnly BytesType As New AxType(AxKind.BytesValue, IRType.Ptr)

        Public ReadOnly Property Kind As AxKind
        Public ReadOnly Property IRType As IRType
        Public ReadOnly Property ElementType As AxType
        Public ReadOnly Property ValueType As AxType
        Public ReadOnly Property LaneType As AxType
        Public ReadOnly Property LaneCount As Integer
        Public ReadOnly Property TupleElements As IReadOnlyList(Of AxType)
        Public ReadOnly Property FunctionParameters As IReadOnlyList(Of AxType)
        Public ReadOnly Property FunctionReturn As AxType
        Public ReadOnly Property HandleName As String

        Private Sub New(kind As AxKind, irType As IRType,
                        Optional elementType As AxType = Nothing,
                        Optional laneType As AxType = Nothing,
                        Optional laneCount As Integer = 0,
                        Optional valueType As AxType = Nothing,
                        Optional tupleElements As IReadOnlyList(Of AxType) = Nothing,
                        Optional functionParameters As IReadOnlyList(Of AxType) = Nothing,
                        Optional functionReturn As AxType = Nothing,
                        Optional handleName As String = Nothing)
            Me.Kind = kind
            Me.IRType = irType
            Me.ElementType = elementType
            Me.LaneType = laneType
            Me.LaneCount = laneCount
            Me.ValueType = valueType
            Me.TupleElements = tupleElements
            Me.FunctionParameters = functionParameters
            Me.FunctionReturn = functionReturn
            Me.HandleName = handleName
        End Sub

        Public Shared Function ArrayOf(elementType As AxType) As AxType
            Return New AxType(AxKind.ArrayValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function VectorOf(laneType As AxType, count As Integer) As AxType
            If laneType Is Nothing Then Throw New ArgumentNullException(NameOf(laneType))
            Return New AxType(AxKind.VectorValue, IRType.Vector(laneType.IRType, count), Nothing, laneType, count)
        End Function

        Public Shared Function VecOf(elementType As AxType) As AxType
            Return New AxType(AxKind.VecValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function OptOf(elementType As AxType) As AxType
            Return New AxType(AxKind.OptValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function ResOf(okType As AxType, errType As AxType) As AxType
            Return New AxType(AxKind.ResValue, IRType.Ptr, okType, valueType:=errType)
        End Function

        Public Shared Function ListOf(elementType As AxType) As AxType
            Return New AxType(AxKind.ListValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function SetOf(elementType As AxType) As AxType
            Return New AxType(AxKind.SetValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function MapOf(keyType As AxType, valueType As AxType) As AxType
            Return New AxType(AxKind.MapValue, IRType.Ptr, keyType, valueType:=valueType)
        End Function

        Public Shared Function RefOf(elementType As AxType) As AxType
            Return New AxType(AxKind.RefValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function TupleOf(elements As IEnumerable(Of AxType)) As AxType
            Dim list = New List(Of AxType)(elements).AsReadOnly()
            Return New AxType(AxKind.TupleValue, IRType.Ptr, tupleElements:=list)
        End Function

        Public Shared Function FunctionOf(parameterTypes As IEnumerable(Of AxType), returnType As AxType) As AxType
            Dim list = New List(Of AxType)(parameterTypes).AsReadOnly()
            Return New AxType(AxKind.FunctionValue, IRType.Ptr, functionParameters:=list, functionReturn:=returnType)
        End Function

        Public Shared Function HandleOf(name As String, Optional elementType As AxType = Nothing, Optional valueType As AxType = Nothing) As AxType
            Return New AxType(AxKind.HandleValue, IRType.Ptr, elementType, valueType:=valueType, handleName:=name)
        End Function

        Public Shared Function IntegerType(irType As IRType) As AxType
            Return New AxType(AxKind.IntValue, irType)
        End Function

        Public Shared Function FloatType(irType As IRType) As AxType
            Return New AxType(AxKind.Float, irType)
        End Function

        Public ReadOnly Property IsBottom As Boolean
            Get
                Return Kind = AxKind.Bottom
            End Get
        End Property

        Public ReadOnly Property IsUnit As Boolean
            Get
                Return Kind = AxKind.Unit
            End Get
        End Property

        Public ReadOnly Property IsVoid As Boolean
            Get
                Return Kind = AxKind.Unit OrElse Kind = AxKind.Bottom
            End Get
        End Property

        Public ReadOnly Property IsInteger As Boolean
            Get
                Return Kind = AxKind.IntValue
            End Get
        End Property

        Public ReadOnly Property IsBool As Boolean
            Get
                Return Kind = AxKind.Bool
            End Get
        End Property

        Public ReadOnly Property IsFloat As Boolean
            Get
                Return Kind = AxKind.Float
            End Get
        End Property

        Public ReadOnly Property IsStr As Boolean
            Get
                Return Kind = AxKind.Str
            End Get
        End Property

        Public ReadOnly Property IsArray As Boolean
            Get
                Return Kind = AxKind.ArrayValue
            End Get
        End Property

        ''' <summary>True for fixed-width SIMD vector values (including Bool-lane masks).</summary>
        Public ReadOnly Property IsVector As Boolean
            Get
                Return Kind = AxKind.VectorValue
            End Get
        End Property

        ''' <summary>True for a SIMD vector whose lanes are Bool (LLVM <c>&lt;N x i1&gt;</c>), i.e. the result of a vector comparison.</summary>
        Public ReadOnly Property IsMask As Boolean
            Get
                Return Kind = AxKind.VectorValue AndAlso LaneType IsNot Nothing AndAlso LaneType.IsBool
            End Get
        End Property

        ''' <summary>True for a SIMD vector whose lanes are numeric (IntValue or Float).</summary>
        Public ReadOnly Property IsVectorNumeric As Boolean
            Get
                Return Kind = AxKind.VectorValue AndAlso LaneType IsNot Nothing AndAlso LaneType.IsNumeric
            End Get
        End Property

        ''' <summary>True when this is either a scalar float or a float-lane SIMD vector.</summary>
        Public ReadOnly Property IsFloatLane As Boolean
            Get
                Return IsFloat OrElse (IsVector AndAlso LaneType IsNot Nothing AndAlso LaneType.IsFloat)
            End Get
        End Property

        Public ReadOnly Property IsNumeric As Boolean
            Get
                Return Kind = AxKind.IntValue OrElse Kind = AxKind.Float
            End Get
        End Property

        Public ReadOnly Property IsChar As Boolean
            Get
                Return Kind = AxKind.CharValue
            End Get
        End Property

        Public ReadOnly Property IsOrdering As Boolean
            Get
                Return Kind = AxKind.Ordering
            End Get
        End Property

        Public ReadOnly Property IsVec As Boolean
            Get
                Return Kind = AxKind.VecValue
            End Get
        End Property

        Public ReadOnly Property IsOpt As Boolean
            Get
                Return Kind = AxKind.OptValue
            End Get
        End Property

        Public ReadOnly Property IsRes As Boolean
            Get
                Return Kind = AxKind.ResValue
            End Get
        End Property

        Public ReadOnly Property IsList As Boolean
            Get
                Return Kind = AxKind.ListValue
            End Get
        End Property

        Public ReadOnly Property IsSet As Boolean
            Get
                Return Kind = AxKind.SetValue
            End Get
        End Property

        Public ReadOnly Property IsMap As Boolean
            Get
                Return Kind = AxKind.MapValue
            End Get
        End Property

        Public ReadOnly Property IsRef As Boolean
            Get
                Return Kind = AxKind.RefValue
            End Get
        End Property

        Public ReadOnly Property IsTuple As Boolean
            Get
                Return Kind = AxKind.TupleValue
            End Get
        End Property

        Public ReadOnly Property IsFunction As Boolean
            Get
                Return Kind = AxKind.FunctionValue
            End Get
        End Property

        Public ReadOnly Property IsHandle As Boolean
            Get
                Return Kind = AxKind.HandleValue
            End Get
        End Property

        Public ReadOnly Property IsBytes As Boolean
            Get
                Return Kind = AxKind.BytesValue
            End Get
        End Property

        ''' <summary>True for heap/runtime handle pointer values.</summary>
        Public ReadOnly Property IsRuntimePointer As Boolean
            Get
                Return Kind = AxKind.VecValue OrElse Kind = AxKind.OptValue OrElse Kind = AxKind.ResValue OrElse
                       Kind = AxKind.ListValue OrElse Kind = AxKind.SetValue OrElse Kind = AxKind.MapValue OrElse
                       Kind = AxKind.RefValue OrElse Kind = AxKind.TupleValue OrElse Kind = AxKind.FunctionValue OrElse
                       Kind = AxKind.HandleValue OrElse Kind = AxKind.BytesValue
            End Get
        End Property

        Public Function SameAs(other As AxType) As Boolean
            If other Is Nothing Then Return False
            If Kind <> other.Kind Then Return False
            Select Case Kind
                Case AxKind.IntValue, AxKind.Float
                    Return String.Equals(IRType.ToString(), other.IRType.ToString(), StringComparison.Ordinal)
                Case AxKind.ArrayValue, AxKind.VecValue, AxKind.OptValue, AxKind.ListValue, AxKind.SetValue, AxKind.RefValue
                    Return ElementType IsNot Nothing AndAlso other.ElementType IsNot Nothing AndAlso ElementType.SameAs(other.ElementType)
                Case AxKind.VectorValue
                    Return LaneCount = other.LaneCount AndAlso LaneType IsNot Nothing AndAlso other.LaneType IsNot Nothing AndAlso LaneType.SameAs(other.LaneType)
                Case AxKind.ResValue, AxKind.MapValue
                    Return ElementType IsNot Nothing AndAlso other.ElementType IsNot Nothing AndAlso ElementType.SameAs(other.ElementType) AndAlso
                           ValueType IsNot Nothing AndAlso other.ValueType IsNot Nothing AndAlso ValueType.SameAs(other.ValueType)
                Case AxKind.TupleValue
                    If TupleElements Is Nothing OrElse other.TupleElements Is Nothing Then Return False
                    If TupleElements.Count <> other.TupleElements.Count Then Return False
                    For i As Integer = 0 To TupleElements.Count - 1
                        If Not TupleElements(i).SameAs(other.TupleElements(i)) Then Return False
                    Next
                    Return True
                Case AxKind.FunctionValue
                    If FunctionParameters Is Nothing OrElse other.FunctionParameters Is Nothing Then Return False
                    If FunctionParameters.Count <> other.FunctionParameters.Count Then Return False
                    For i As Integer = 0 To FunctionParameters.Count - 1
                        If Not FunctionParameters(i).SameAs(other.FunctionParameters(i)) Then Return False
                    Next
                    If FunctionReturn Is Nothing OrElse other.FunctionReturn Is Nothing Then Return False
                    Return FunctionReturn.SameAs(other.FunctionReturn)
                Case AxKind.HandleValue
                    If Not String.Equals(HandleName, other.HandleName, StringComparison.Ordinal) Then Return False
                    If (ElementType Is Nothing) <> (other.ElementType Is Nothing) Then Return False
                    If ElementType IsNot Nothing AndAlso Not ElementType.SameAs(other.ElementType) Then Return False
                    Return True
                Case Else
                    Return True
            End Select
        End Function

        Public Function Describe() As String
            Select Case Kind
                Case AxKind.Unit
                    Return "Unit"
                Case AxKind.Bottom
                    Return "<unreachable>"
                Case AxKind.Bool
                    Return "Bool"
                Case AxKind.Str
                    Return "Str"
                Case AxKind.CharValue
                    Return "Char"
                Case AxKind.Ordering
                    Return "Ordering"
                Case AxKind.BytesValue
                    Return "Bytes"
                Case AxKind.ArrayValue
                    Return "Arr " & If(ElementType Is Nothing, "?", ElementType.Describe())
                Case AxKind.VecValue
                    Return "Vec " & If(ElementType Is Nothing, "?", ElementType.Describe())
                Case AxKind.OptValue
                    Return "(Opt " & If(ElementType Is Nothing, "?", ElementType.Describe()) & ")"
                Case AxKind.ResValue
                    Return "(Res " & If(ElementType Is Nothing, "?", ElementType.Describe()) & " " & If(ValueType Is Nothing, "?", ValueType.Describe()) & ")"
                Case AxKind.ListValue
                    Return "(List " & If(ElementType Is Nothing, "?", ElementType.Describe()) & ")"
                Case AxKind.SetValue
                    Return "(Set " & If(ElementType Is Nothing, "?", ElementType.Describe()) & ")"
                Case AxKind.MapValue
                    Return "(Map " & If(ElementType Is Nothing, "?", ElementType.Describe()) & " " & If(ValueType Is Nothing, "?", ValueType.Describe()) & ")"
                Case AxKind.RefValue
                    Return "(Ref " & If(ElementType Is Nothing, "?", ElementType.Describe()) & ")"
                Case AxKind.TupleValue
                    Dim parts = TupleElements.Select(Function(t) t.Describe())
                    Return "(Tuple " & String.Join(" ", parts) & ")"
                Case AxKind.FunctionValue
                    Dim ps = If(FunctionParameters Is Nothing, Enumerable.Empty(Of String)(), FunctionParameters.Select(Function(t) t.Describe()))
                    Return "(-> " & String.Join(" ", ps) & " " & If(FunctionReturn Is Nothing, "?", FunctionReturn.Describe()) & ")"
                Case AxKind.HandleValue
                    If ElementType IsNot Nothing Then Return "(" & If(HandleName, "Handle") & " " & ElementType.Describe() & ")"
                    Return If(HandleName, "Handle")
                Case AxKind.VectorValue
                    Return "V" & LaneCount.ToString() & " " & If(LaneType Is Nothing, "?", LaneType.Describe())
                Case AxKind.Float
                    Return If(IRType.Kind = IRTypeKind.Float32, "F32", "F64")
                Case AxKind.IntValue
                    Return "Int" & IRType.BitWidth.ToString()
                Case Else
                    Return Kind.ToString()
            End Select
        End Function
    End Class

    Friend NotInheritable Class AxiomCompileException
        Inherits Exception

        Public ReadOnly Property Code As String
        Public ReadOnly Property Span As SourceSpan
        Public ReadOnly Property Hint As String
        Public ReadOnly Property FileName As String

        Public Sub New(code As String, span As SourceSpan, message As String, Optional hint As String = Nothing, Optional fileName As String = Nothing)
            MyBase.New(message)
            Me.Code = code
            Me.Span = span
            Me.Hint = hint
            Me.FileName = fileName
        End Sub
    End Class

    ''' <summary>Output kind produced by the AXIOM LLVM backend.</summary>
    Public Enum AxiomModuleKind
        Executable = 0
        ''' <summary>Build a native library (DLL + static .lib) exposing top-level defn functions as C ABI APIs.</summary>
        Library = 1
        ''' <summary>Build a static AXIOM library (.lib) whose exported defn functions are linked into other AXIOM projects (no VB interop).</summary>
        StaticLibrary = 2
    End Enum

    ''' <summary>ABI-level marshaling type used by generated VB.NET interop modules.</summary>
    Public Enum AxiomApiType
        Int64
        Int32
        Int16
        Int8
        Float64
        Float32
        [Boolean]
        Utf8String
        F64Array
        Void
    End Enum

    Public NotInheritable Class AxiomApiParameter
        Public ReadOnly Property Name As String
        Public ReadOnly Property Type As AxiomApiType
        ''' <summary>C/C++ ABI type used in generated headers (e.g. int64_t, double*, void*, const char*).</summary>
        Public ReadOnly Property CAbiType As String

        Public Sub New(name As String, type As AxiomApiType)
            Me.New(name, type, Nothing)
        End Sub

        Public Sub New(name As String, type As AxiomApiType, cAbiType As String)
            Me.Name = name
            Me.Type = type
            Me.CAbiType = If(cAbiType, String.Empty)
        End Sub
    End Class

    Public NotInheritable Class AxiomApiFunction
        Public ReadOnly Property Name As String
        Public ReadOnly Property SymbolName As String
        Public ReadOnly Property ReturnType As AxiomApiType
        Public ReadOnly Property Parameters As IReadOnlyList(Of AxiomApiParameter)
        ''' <summary>C/C++ ABI return type used in generated headers (e.g. void, double, void*, const char*).</summary>
        Public ReadOnly Property CReturnType As String

        Public Sub New(name As String, symbolName As String, returnType As AxiomApiType, parameters As IEnumerable(Of AxiomApiParameter))
            Me.New(name, symbolName, returnType, parameters, Nothing)
        End Sub

        Public Sub New(name As String, symbolName As String, returnType As AxiomApiType, parameters As IEnumerable(Of AxiomApiParameter), cReturnType As String)
            Me.Name = name
            Me.SymbolName = symbolName
            Me.ReturnType = returnType
            Me.Parameters = New List(Of AxiomApiParameter)(If(parameters, Enumerable.Empty(Of AxiomApiParameter)())).AsReadOnly()
            Me.CReturnType = If(cReturnType, String.Empty)
        End Sub
    End Class

    Friend NotInheritable Class FunctionSignature
        Public Property Name As String
        Public Property IRName As String
        Public Property ReturnType As AxType
        Public Property ParameterTypes As New List(Of AxType)()
        Public Property Declaration As DefnDeclaration
        Public Property IsExported As Boolean
        ''' <summary>True for functions imported from a referenced static AXIOM library (declared, not defined here).</summary>
        Public Property IsExternal As Boolean
    End Class

    ''' <summary>An exported AXIOM defn imported from a referenced static AXIOM library project.</summary>
    Public NotInheritable Class AxiomExternalFunction
        Public ReadOnly Property Name As String
        Public ReadOnly Property SourceFile As String
        Public ReadOnly Property Declaration As DefnDeclaration

        Public Sub New(name As String, sourceFile As String, declaration As DefnDeclaration)
            Me.Name = name
            Me.SourceFile = sourceFile
            Me.Declaration = declaration
        End Sub
    End Class

    Friend NotInheritable Class GlobalBinding
        Public Property Name As String
        Public Property IRName As String
        Public Property ValueType As AxType
        Public Property Declaration As DefDeclaration
    End Class

    Friend NotInheritable Class VariableSlot
        Public Property Name As String
        Public Property ValueType As AxType
        ''' <summary>Register holding the pointer returned by alloca (ptrs are opaque in LLVM 15+).</summary>
        Public Property Slot As IRRegister
    End Class

    Friend NotInheritable Class LoopContext
        Public Property HeaderLabel As String
        Public Property Slots As New List(Of VariableSlot)()
    End Class

    ''' <summary>State for one LLVM IR function being emitted.</summary>
    Friend NotInheritable Class FunctionContext
        Public Property Fn As IRFunction
        Public Property EntryBlock As IRBasicBlock
        Public Property CurrentBlock As IRBasicBlock
        Public Property BlockTerminated As Boolean
        Public Property RegCounter As Integer
        Public ReadOnly Property Scopes As New List(Of Dictionary(Of String, VariableSlot))()
        Public ReadOnly Property LoopStack As New Stack(Of LoopContext)()

        Public Sub New(fn As IRFunction, entryBlock As IRBasicBlock)
            Me.Fn = fn
            Me.EntryBlock = entryBlock
            Me.CurrentBlock = entryBlock
            Me.BlockTerminated = False
        End Sub

        Public Sub PushScope()
            Scopes.Add(New Dictionary(Of String, VariableSlot)(StringComparer.Ordinal))
        End Sub

        Public Sub PopScope()
            If Scopes.Count > 0 Then Scopes.RemoveAt(Scopes.Count - 1)
        End Sub

        Public Function CurrentScope() As Dictionary(Of String, VariableSlot)
            If Scopes.Count = 0 Then PushScope()
            Return Scopes(Scopes.Count - 1)
        End Function

        Public Sub AddVariable(name As String, type As AxType, slot As IRRegister)
            CurrentScope()(name) = New VariableSlot With {.Name = name, .ValueType = type, .Slot = slot}
        End Sub

        Public Function LookupVariable(name As String) As VariableSlot
            For i As Integer = Scopes.Count - 1 To 0 Step -1
                Dim found As VariableSlot = Nothing
                If Scopes(i).TryGetValue(name, found) Then Return found
            Next
            Return Nothing
        End Function
    End Class

    ''' <summary>One AXIOM source file supplied to the multi-file LLVM backend.</summary>
    Public NotInheritable Class AxiomSourceUnit
        Public ReadOnly Property FileName As String
        Public ReadOnly Property SourceText As String

        Public Sub New(fileName As String, sourceText As String)
            Me.FileName = fileName
            Me.SourceText = sourceText
        End Sub
    End Class

    ''' <summary>Result of parsing + LLVM IR object generation.</summary>
    Public NotInheritable Class AxiomIrResult
        Public ReadOnly Property Success As Boolean
        Public ReadOnly Property Program As ProgramNode
        Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)
        ''' <summary>The generated managed LLVM IR module object (Nothing on failure).</summary>
        Public ReadOnly Property IRModule As IRModule
        ''' <summary>Textual LLVM IR (Nothing on failure).</summary>
        Public ReadOnly Property IRText As String
        ''' <summary>Functions exported as C ABI APIs (library mode).</summary>
        Public ReadOnly Property ExportedFunctions As IReadOnlyList(Of AxiomApiFunction)

        Friend Sub New(success As Boolean, program As ProgramNode, diagnostics As IReadOnlyList(Of AxiomDiagnostic), irModule As IRModule, irText As String, Optional exportedFunctions As IEnumerable(Of AxiomApiFunction) = Nothing)
            Me.Success = success
            Me.Program = program
            Me.Diagnostics = diagnostics
            Me.IRModule = irModule
            Me.IRText = irText
            Me.ExportedFunctions = If(exportedFunctions Is Nothing, CType(New List(Of AxiomApiFunction)(), IReadOnlyList(Of AxiomApiFunction)), New List(Of AxiomApiFunction)(exportedFunctions).AsReadOnly())
        End Sub
    End Class

    ''' <summary>Result of compiling AXIOM source through LLVM to a native x64 program.</summary>
    Public NotInheritable Class AxiomBuildResult
        Public ReadOnly Property IRResult As AxiomIrResult
        Public ReadOnly Property Success As Boolean
        Public ReadOnly Property OutputFile As String
        Public ReadOnly Property IrFile As String
        Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)
        Public ReadOnly Property LlvmExitCode As Integer
        Public ReadOnly Property LlvmErrorText As String

        Friend Sub New(irResult As AxiomIrResult, success As Boolean, outputFile As String, irFile As String,
                       diagnostics As IReadOnlyList(Of AxiomDiagnostic), llvmExitCode As Integer, llvmErrorText As String)
            Me.IRResult = irResult
            Me.Success = success
            Me.OutputFile = outputFile
            Me.IrFile = irFile
            Me.Diagnostics = diagnostics
            Me.LlvmExitCode = llvmExitCode
            Me.LlvmErrorText = llvmErrorText
        End Sub
    End Class

End Namespace
