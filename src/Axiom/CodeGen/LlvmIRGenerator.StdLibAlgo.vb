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

        Friend Function TryInferAlgoStdCallImpl(name As String, expr As CallExprNode, scope As InferScope, ByRef result As AxType) As Boolean
            Return False
        End Function

        Friend Function TryEmitAlgoStdCallImpl(ctx As FunctionContext, name As String, callExpr As CallExprNode, ByRef value As IRValue) As Boolean
            Return False
        End Function

    End Class

End Namespace
