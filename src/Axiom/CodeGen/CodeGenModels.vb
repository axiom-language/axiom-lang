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
        ''' <summary>Fixed-width SIMD vector mapped to LLVM <c>&lt;N x T&gt;</c> (lane type may be Bool for masks).</summary>
        VectorValue
    End Enum

    ''' <summary>Semantic type used during LLVM IR type inference and emission.</summary>
    Friend NotInheritable Class AxType
        Public Shared ReadOnly UnitType As New AxType(AxKind.Unit, IRType.Void)
        Public Shared ReadOnly BottomType As New AxType(AxKind.Bottom, IRType.Void)
        Public Shared ReadOnly BoolType As New AxType(AxKind.Bool, IRType.I1)
        Public Shared ReadOnly StrType As New AxType(AxKind.Str, IRType.Ptr)

        Public ReadOnly Property Kind As AxKind
        Public ReadOnly Property IRType As IRType
        Public ReadOnly Property ElementType As AxType
        Public ReadOnly Property LaneType As AxType
        Public ReadOnly Property LaneCount As Integer

        Private Sub New(kind As AxKind, irType As IRType, Optional elementType As AxType = Nothing, Optional laneType As AxType = Nothing, Optional laneCount As Integer = 0)
            Me.Kind = kind
            Me.IRType = irType
            Me.ElementType = elementType
            Me.LaneType = laneType
            Me.LaneCount = laneCount
        End Sub

        Public Shared Function ArrayOf(elementType As AxType) As AxType
            Return New AxType(AxKind.ArrayValue, IRType.Ptr, elementType)
        End Function

        Public Shared Function VectorOf(laneType As AxType, count As Integer) As AxType
            If laneType Is Nothing Then Throw New ArgumentNullException(NameOf(laneType))
            Return New AxType(AxKind.VectorValue, IRType.Vector(laneType.IRType, count), Nothing, laneType, count)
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

        Public Function SameAs(other As AxType) As Boolean
            If other Is Nothing Then Return False
            If Kind <> other.Kind Then Return False
            Select Case Kind
                Case AxKind.IntValue, AxKind.Float
                    Return String.Equals(IRType.ToString(), other.IRType.ToString(), StringComparison.Ordinal)
                Case AxKind.ArrayValue
                    Return ElementType IsNot Nothing AndAlso other.ElementType IsNot Nothing AndAlso ElementType.SameAs(other.ElementType)
                Case AxKind.VectorValue
                    Return LaneCount = other.LaneCount AndAlso LaneType IsNot Nothing AndAlso other.LaneType IsNot Nothing AndAlso LaneType.SameAs(other.LaneType)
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
                Case AxKind.ArrayValue
                    Return "Arr " & If(ElementType Is Nothing, "?", ElementType.Describe())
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

        Public Sub New(name As String, type As AxiomApiType)
            Me.Name = name
            Me.Type = type
        End Sub
    End Class

    Public NotInheritable Class AxiomApiFunction
        Public ReadOnly Property Name As String
        Public ReadOnly Property SymbolName As String
        Public ReadOnly Property ReturnType As AxiomApiType
        Public ReadOnly Property Parameters As IReadOnlyList(Of AxiomApiParameter)

        Public Sub New(name As String, symbolName As String, returnType As AxiomApiType, parameters As IEnumerable(Of AxiomApiParameter))
            Me.Name = name
            Me.SymbolName = symbolName
            Me.ReturnType = returnType
            Me.Parameters = New List(Of AxiomApiParameter)(If(parameters, Enumerable.Empty(Of AxiomApiParameter)())).AsReadOnly()
        End Sub
    End Class

    Friend NotInheritable Class FunctionSignature
        Public Property Name As String
        Public Property IRName As String
        Public Property ReturnType As AxType
        Public Property ParameterTypes As New List(Of AxType)()
        Public Property Declaration As DefnDeclaration
        Public Property IsExported As Boolean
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
