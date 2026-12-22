Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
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
    End Enum

    ''' <summary>Semantic type used during LLVM IR type inference and emission.</summary>
    Friend NotInheritable Class AxType
        Public Shared ReadOnly UnitType As New AxType(AxKind.Unit, Nothing)
        Public Shared ReadOnly BottomType As New AxType(AxKind.Bottom, Nothing)
        Public Shared ReadOnly BoolType As New AxType(AxKind.Bool, IRType.I1)
        Public Shared ReadOnly StrType As New AxType(AxKind.Str, IRType.Ptr)

        Public ReadOnly Property Kind As AxKind
        Public ReadOnly Property IRType As IRType

        Private Sub New(kind As AxKind, irType As IRType)
            Me.Kind = kind
            Me.IRType = irType
        End Sub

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

        Public Sub New(code As String, span As SourceSpan, message As String, Optional hint As String = Nothing)
            MyBase.New(message)
            Me.Code = code
            Me.Span = span
            Me.Hint = hint
        End Sub
    End Class

    Friend NotInheritable Class FunctionSignature
        Public Property Name As String
        Public Property IRName As String
        Public Property ReturnType As AxType
        Public Property ParameterTypes As New List(Of AxType)()
        Public Property Declaration As DefnDeclaration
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

    ''' <summary>Result of parsing + LLVM IR object generation.</summary>
    Public NotInheritable Class AxiomIrResult
        Public ReadOnly Property Success As Boolean
        Public ReadOnly Property Program As ProgramNode
        Public ReadOnly Property Diagnostics As IReadOnlyList(Of AxiomDiagnostic)
        ''' <summary>The generated managed LLVM IR module object (Nothing on failure).</summary>
        Public ReadOnly Property IRModule As IRModule
        ''' <summary>Textual LLVM IR (Nothing on failure).</summary>
        Public ReadOnly Property IRText As String

        Friend Sub New(success As Boolean, program As ProgramNode, diagnostics As IReadOnlyList(Of AxiomDiagnostic), irModule As IRModule, irText As String)
            Me.Success = success
            Me.Program = program
            Me.Diagnostics = diagnostics
            Me.IRModule = irModule
            Me.IRText = irText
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
