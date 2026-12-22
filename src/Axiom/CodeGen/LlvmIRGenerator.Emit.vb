Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Numerics
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Development.VisualStudio.LLVM.IR
Imports Axiom.Syntax

Namespace CodeGen

    Friend Partial Class LlvmIRGenerator

        ' -----------------------------------------------------------------
        ' Module / function emission
        ' -----------------------------------------------------------------

        Private Sub EmitModule()
            _module = New IRModule(_moduleName) With {
                .TargetTriple = "x86_64-pc-windows-msvc",
                .SourceFileName = _sourceFileName
            }
            _stringGlobals = New Dictionary(Of String, String)(StringComparer.Ordinal)

            EnsureRuntime()

            If IsLibraryModuleKind() Then
                _module.AddGlobal(New IRGlobalVariable(_libraryInitedGlobal, IRType.I1, IRConstant.Bool(False), isConstant:=False, linkage:=IRLinkage.Internal))
            End If

            For Each g In _globals.Values
                Dim init = ZeroConstant(g.ValueType.IRType)
                _module.AddGlobal(New IRGlobalVariable(g.IRName, g.ValueType.IRType, init, isConstant:=False, linkage:=IRLinkage.Internal))
            Next

            If IsLibraryModuleKind() Then
                _libraryInitObject = New IRFunction(LibraryInitFunction, IRType.Void, New List(Of IRParameter)(), isDeclaration:=True) With {
                    .Linkage = IRLinkage.Internal
                }
                _module.AddFunction(_libraryInitObject)
            End If

            ' Declare functions imported from referenced static AXIOM libraries.
            If _externalFunctions IsNot Nothing Then
                For Each sig In _functions.Values
                    If sig.IsExternal Then
                        Dim extParams As New List(Of IRParameter)()
                        For i As Integer = 0 To sig.ParameterTypes.Count - 1
                            extParams.Add(New IRParameter("p" & i.ToString(CultureInfo.InvariantCulture), sig.ParameterTypes(i).IRType))
                        Next
                        _module.AddFunction(New IRFunction(sig.IRName, sig.ReturnType.IRType, extParams, isDeclaration:=True))
                    End If
                Next
            End If

            ' Add all user function symbols up front so forward/mutual recursion resolves in one module.
            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defn = TryCast(form, DefnDeclaration)
                If defn IsNot Nothing Then CreateFunctionObject(defn)
            Next

            For Each form In _forms
                _currentFileName = FormFile(form)
                Dim defn = TryCast(form, DefnDeclaration)
                If defn IsNot Nothing Then PopulateFunction(defn)
            Next

            If IsLibraryModuleKind() Then
                EmitLibraryInitFunction()
            Else
                EmitEntryFunction()
            End If
        End Sub

        Private Function ZeroConstant(t As IRType) As IRConstant
            If t.Kind = IRTypeKind.Pointer Then Return IRConstant.NullPtr()
            If t.Kind = IRTypeKind.[Integer] AndAlso t.BitWidth = 1 Then Return IRConstant.Bool(False)
            Return IRConstant.Zero(t)
        End Function

        Private Shared Function FloatConstant(value As Double, t As IRType) As IRConstant
            Dim text = value.ToString("R", CultureInfo.InvariantCulture)
            If Not text.Contains(".") Then
                Dim e = text.IndexOfAny(New Char() {"E"c, "e"c})
                If e >= 0 Then
                    text = text.Substring(0, e) & ".0" & text.Substring(e)
                Else
                    text &= ".0"
                End If
            End If
            Return New IRConstant(t, text)
        End Function

        Private Shared Function AxiomStringConstant(text As String) As IRConstant
            Dim bytes As New List(Of Byte)(Encoding.UTF8.GetBytes(If(text, String.Empty)))
            bytes.Add(0)
            Dim sb As New StringBuilder("c""")
            For Each b As Byte In bytes
                If b >= 32 AndAlso b <= 126 AndAlso b <> 34 AndAlso b <> 92 Then
                    sb.Append(ChrW(b))
                Else
                    sb.Append("\").Append(b.ToString("X2", CultureInfo.InvariantCulture))
                End If
            Next
            sb.Append("""")
            Return New IRConstant(IRType.Array(IRType.I8, bytes.Count), sb.ToString())
        End Function

        Private Function GetStringGlobal(text As String) As String
            Dim value = If(text, String.Empty)
            Dim existing As String = Nothing
            If _stringGlobals.TryGetValue(value, existing) Then Return existing
            _stringCounter += 1
            Dim name = "axm_str_" & _stringCounter.ToString(CultureInfo.InvariantCulture)
            Dim constant = AxiomStringConstant(value)
            _module.AddGlobal(New IRGlobalVariable(name, constant.Type, constant, isConstant:=True, linkage:=IRLinkage.Internal, isUnnamedAddr:=True))
            _stringGlobals(value) = name
            Return name
        End Function

        Private Function NewHelperFunction(name As String, returnType As IRType, ParamArray parameters As IRParameter()) As FunctionContext
            Dim fn As New IRFunction(name, returnType, parameters, isDeclaration:=False) With {
                .Linkage = IRLinkage.Internal
            }
            _module.AddFunction(fn)
            Dim entry = fn.AddBlock("entry")
            Dim ctx As New FunctionContext(fn, entry)
            ctx.CurrentBlock = entry
            ctx.BlockTerminated = False
            Return ctx
        End Function

        Private Function IsLibraryModuleKind() As Boolean
            Return _moduleKind = AxiomModuleKind.Library OrElse _moduleKind = AxiomModuleKind.StaticLibrary
        End Function

        Private Sub CreateFunctionObject(defn As DefnDeclaration)
            Dim sig = _functions(defn.Name)
            Dim params As New List(Of IRParameter)()
            For i As Integer = 0 To sig.ParameterTypes.Count - 1
                params.Add(New IRParameter("p" & i.ToString(CultureInfo.InvariantCulture), sig.ParameterTypes(i).IRType))
            Next
            Dim linkage As IRLinkage = IRLinkage.Internal
            If sig.IsExported AndAlso IsLibraryModuleKind() Then
                linkage = If(_moduleKind = AxiomModuleKind.Library, IRLinkage.DLLExport, IRLinkage.Public)
            End If
            Dim fn As New IRFunction(sig.IRName, sig.ReturnType.IRType, params, isDeclaration:=True) With {
                .Linkage = linkage
            }
            _module.AddFunction(fn)
            _functionObjects(sig.Name) = fn
        End Sub

        Private Sub PopulateFunction(defn As DefnDeclaration)
            Dim sig = _functions(defn.Name)
            Dim fn = _functionObjects(sig.Name)
            fn.IsDeclaration = False
            Dim entry = fn.AddBlock("entry")
            Dim ctx As New FunctionContext(fn, entry)
            ctx.CurrentBlock = entry
            ctx.BlockTerminated = False
            ctx.PushScope()

            For i As Integer = 0 To defn.Parameters.Count - 1
                Dim pt = sig.ParameterTypes(i)
                Dim slot = EmitAlloca(ctx, pt.IRType, "param")
                EmitStore(ctx, slot, pt.IRType, New IRRegister("p" & i.ToString(CultureInfo.InvariantCulture), pt.IRType))
                ctx.AddVariable(defn.Parameters(i).Name, pt, slot)
            Next

            If IsLibraryModuleKind() AndAlso sig.IsExported Then
                EmitCall(ctx, IRType.Void, New IRGlobalRef(LibraryInitFunction), New List(Of IRValue)())
            End If

            Dim bodyValue = EmitExprList(ctx, defn.Body)
            If Not ctx.BlockTerminated Then
                If sig.ReturnType.IsUnit Then
                    EmitRetVoid(ctx)
                ElseIf bodyValue IsNot Nothing Then
                    EmitRet(ctx, bodyValue)
                Else
                    EmitRawUnreachable(ctx)
                End If
            End If
            ctx.PopScope()
        End Sub

        Private Sub EmitLibraryInitFunction()
            Dim fn = _libraryInitObject
            fn.IsDeclaration = False
            Dim entry = fn.AddBlock("entry")
            Dim ctx As New FunctionContext(fn, entry)
            ctx.CurrentBlock = entry
            ctx.BlockTerminated = False

            Dim runBlock = NewBlock(ctx, "init_run")
            Dim doneBlock = NewBlock(ctx, "init_done")
            Dim inited = EmitLoad(ctx, New IRGlobalRef(_libraryInitedGlobal), IRType.I1)
            EmitCondBr(ctx, inited, doneBlock.Label, runBlock.Label)

            SwitchBlock(ctx, runBlock)
            EmitStore(ctx, New IRGlobalRef(_libraryInitedGlobal), IRType.I1, IRConstant.Bool(True))
            For Each form In _forms
                If ctx.BlockTerminated Then Exit For
                _currentFileName = FormFile(form)
                Dim defDecl = TryCast(form, DefDeclaration)
                If defDecl IsNot Nothing Then
                    Dim g = _globals(defDecl.Name)
                    Dim value = EmitExpr(ctx, defDecl.Value)
                    If Not ctx.BlockTerminated Then
                        EmitStore(ctx, New IRGlobalRef(g.IRName), g.ValueType.IRType, value)
                    End If
                Else
                    Dim expr = TryCast(form, ExprNode)
                    If expr IsNot Nothing Then EmitExpr(ctx, expr)
                End If
            Next
            If Not ctx.BlockTerminated Then EmitBr(ctx, doneBlock.Label)

            SwitchBlock(ctx, doneBlock)
            EmitRetVoid(ctx)
        End Sub

        Private Sub EmitEntryFunction()
            Dim fn As New IRFunction("main", IRType.I32, New List(Of IRParameter)(), isDeclaration:=False)
            _module.AddFunction(fn)
            Dim entry = fn.AddBlock("entry")
            Dim ctx As New FunctionContext(fn, entry)
            ctx.CurrentBlock = entry
            ctx.BlockTerminated = False

            For Each form In _forms
                If ctx.BlockTerminated Then Exit For
                _currentFileName = FormFile(form)
                Dim defDecl = TryCast(form, DefDeclaration)
                If defDecl IsNot Nothing Then
                    Dim g = _globals(defDecl.Name)
                    Dim value = EmitExpr(ctx, defDecl.Value)
                    If Not ctx.BlockTerminated Then
                        EmitStore(ctx, New IRGlobalRef(g.IRName), g.ValueType.IRType, value)
                    End If
                Else
                    Dim expr = TryCast(form, ExprNode)
                    If expr IsNot Nothing Then
                        EmitExpr(ctx, expr)
                    End If
                End If
            Next

            If Not ctx.BlockTerminated Then
                Dim mainSig As FunctionSignature = Nothing
                If _functions.TryGetValue("main", mainSig) AndAlso mainSig.ParameterTypes.Count = 0 Then
                    Dim result As IRValue = Nothing
                    If Not mainSig.ReturnType.IsUnit Then
                        result = EmitCall(ctx, mainSig.ReturnType.IRType, New IRGlobalRef(mainSig.IRName), New List(Of IRValue)())
                    Else
                        EmitCall(ctx, IRType.Void, New IRGlobalRef(mainSig.IRName), New List(Of IRValue)())
                    End If
                    If Not ctx.BlockTerminated AndAlso mainSig.ReturnType.IsInteger AndAlso result IsNot Nothing Then
                        Dim retVal As IRValue = result
                        If mainSig.ReturnType.IRType.BitWidth > 32 Then
                            retVal = EmitCast(ctx, IRCastOp.Trunc, result, mainSig.ReturnType.IRType, IRType.I32)
                        ElseIf mainSig.ReturnType.IRType.BitWidth < 32 Then
                            retVal = EmitCast(ctx, IRCastOp.SExt, result, mainSig.ReturnType.IRType, IRType.I32)
                        End If
                        EmitRet(ctx, retVal)
                        Return
                    End If
                End If
                EmitRet(ctx, IRConstant.Int(0, 32))
            End If
        End Sub

        ' -----------------------------------------------------------------
        ' Runtime helpers (putchar/getchar based, no varargs needed)
        ' -----------------------------------------------------------------

        Private Sub EnsureRuntime()
            If _runtimeReady Then Return
            _runtimeReady = True

            _module.DeclareFunction("putchar", IRType.I32, IRType.I32)
            _module.DeclareFunction("getchar", IRType.I32)
            _module.DeclareFunction("abort", IRType.Void)

            GetStringGlobal("true")
            GetStringGlobal("false")

            BuildRuntimePrintStr()
            BuildRuntimePrintU64()
            BuildRuntimePrintI64()
            BuildRuntimePrintBool()
            BuildRuntimeReadInt()
        End Sub

        Private Sub BuildRuntimePrintStr()
            Dim ctx = NewHelperFunction(RtPrintStr, IRType.Void, New IRParameter("s", IRType.Ptr))
            Dim pSlot = EmitAlloca(ctx, IRType.Ptr, "p")
            EmitStore(ctx, pSlot, IRType.Ptr, New IRRegister("s", IRType.Ptr))

            Dim loopBlock = NewBlock(ctx, "loop")
            Dim bodyBlock = NewBlock(ctx, "body")
            Dim exitBlock = NewBlock(ctx, "exit")
            EmitBr(ctx, loopBlock.Label)

            SwitchBlock(ctx, loopBlock)
            Dim pVal = EmitLoad(ctx, pSlot, IRType.Ptr)
            Dim ch = EmitLoad(ctx, pVal, IRType.I8)
            Dim isZero = EmitCompare(ctx, IRCompareOp.EQ, ch, IRConstant.Int(0, 8), IRType.I8)
            EmitCondBr(ctx, isZero, exitBlock.Label, bodyBlock.Label)

            SwitchBlock(ctx, bodyBlock)
            Dim ch32 = EmitCast(ctx, IRCastOp.ZExt, ch, IRType.I8, IRType.I32)
            EmitRuntimeCall(ctx, "putchar", IRType.I32, ch32)
            Dim p2 = EmitLoad(ctx, pSlot, IRType.Ptr)
            Dim nextP = EmitGep(ctx, IRType.I8, p2, IRConstant.Int(1, 64))
            EmitStore(ctx, pSlot, IRType.Ptr, nextP)
            EmitBr(ctx, loopBlock.Label)

            SwitchBlock(ctx, exitBlock)
            EmitRetVoid(ctx)
        End Sub

        Private Sub BuildRuntimePrintU64()
            Dim ctx = NewHelperFunction(RtPrintU64, IRType.Void, New IRParameter("x", IRType.I64))
            Dim x = New IRRegister("x", IRType.I64)

            Dim printBlock = NewBlock(ctx, "print")
            Dim recurBlock = NewBlock(ctx, "recur")
            Dim isSmall = EmitCompare(ctx, IRCompareOp.ULT, x, IRConstant.Int(10, 64), IRType.I64)
            EmitCondBr(ctx, isSmall, printBlock.Label, recurBlock.Label)

            SwitchBlock(ctx, recurBlock)
            Dim q = EmitBinary(ctx, IRBinaryOp.UDiv, x, IRConstant.Int(10, 64), IRType.I64)
            EmitRuntimeCall(ctx, RtPrintU64, IRType.Void, q)
            Dim r = EmitBinary(ctx, IRBinaryOp.URem, x, IRConstant.Int(10, 64), IRType.I64)
            EmitBr(ctx, printBlock.Label)

            SwitchBlock(ctx, printBlock)
            Dim incoming As New List(Of (IRValue, String))()
            incoming.Add((CType(x, IRValue), ctx.EntryBlock.Label))
            incoming.Add((CType(r, IRValue), recurBlock.Label))
            Dim digitReg = NewRegister(ctx, IRType.I64, "d")
            Dim phi As New IRPHIInstruction(IRType.I64, incoming) With {.Result = digitReg}
            ctx.CurrentBlock.Add(phi)
            Dim digit32 = EmitCast(ctx, IRCastOp.Trunc, digitReg, IRType.I64, IRType.I32)
            Dim ch = EmitBinary(ctx, IRBinaryOp.[Add], digit32, IRConstant.Int(48, 32), IRType.I32)
            EmitRuntimeCall(ctx, "putchar", IRType.I32, ch)
            EmitRetVoid(ctx)
        End Sub

        Private Sub BuildRuntimePrintI64()
            Dim ctx = NewHelperFunction(RtPrintI64, IRType.Void, New IRParameter("x", IRType.I64))
            Dim x = New IRRegister("x", IRType.I64)

            Dim zeroBlock = NewBlock(ctx, "zero")
            Dim nonZeroBlock = NewBlock(ctx, "nonzero")
            Dim negBlock = NewBlock(ctx, "neg")
            Dim posBlock = NewBlock(ctx, "pos")

            Dim isZero = EmitCompare(ctx, IRCompareOp.EQ, x, IRConstant.Int(0, 64), IRType.I64)
            EmitCondBr(ctx, isZero, zeroBlock.Label, nonZeroBlock.Label)

            SwitchBlock(ctx, zeroBlock)
            EmitRuntimeCall(ctx, "putchar", IRType.I32, IRConstant.Int(48, 32))
            EmitRetVoid(ctx)

            SwitchBlock(ctx, nonZeroBlock)
            Dim isNeg = EmitCompare(ctx, IRCompareOp.SLT, x, IRConstant.Int(0, 64), IRType.I64)
            EmitCondBr(ctx, isNeg, negBlock.Label, posBlock.Label)

            SwitchBlock(ctx, negBlock)
            EmitRuntimeCall(ctx, "putchar", IRType.I32, IRConstant.Int(45, 32))
            Dim absVal = EmitBinary(ctx, IRBinaryOp.[Sub], IRConstant.Int(0, 64), x, IRType.I64)
            EmitRuntimeCall(ctx, RtPrintU64, IRType.Void, absVal)
            EmitRetVoid(ctx)

            SwitchBlock(ctx, posBlock)
            EmitRuntimeCall(ctx, RtPrintU64, IRType.Void, x)
            EmitRetVoid(ctx)
        End Sub

        Private Sub BuildRuntimePrintBool()
            Dim ctx = NewHelperFunction(RtPrintBool, IRType.Void, New IRParameter("b", IRType.I1))
            Dim b = New IRRegister("b", IRType.I1)
            Dim trueBlock = NewBlock(ctx, "true")
            Dim falseBlock = NewBlock(ctx, "false")
            EmitCondBr(ctx, b, trueBlock.Label, falseBlock.Label)

            SwitchBlock(ctx, trueBlock)
            EmitRuntimeCall(ctx, RtPrintStr, IRType.Void, New IRGlobalRef(GetStringGlobal("true"), IRType.Ptr))
            EmitRetVoid(ctx)

            SwitchBlock(ctx, falseBlock)
            EmitRuntimeCall(ctx, RtPrintStr, IRType.Void, New IRGlobalRef(GetStringGlobal("false"), IRType.Ptr))
            EmitRetVoid(ctx)
        End Sub

        Private Sub BuildRuntimeReadInt()
            Dim ctx = NewHelperFunction(RtReadInt, IRType.I64)
            Dim cSlot = EmitAlloca(ctx, IRType.I32, "c")
            Dim accSlot = EmitAlloca(ctx, IRType.I64, "acc")
            Dim negSlot = EmitAlloca(ctx, IRType.I1, "neg")
            EmitStore(ctx, accSlot, IRType.I64, IRConstant.Int(0, 64))
            EmitStore(ctx, negSlot, IRType.I1, IRConstant.Bool(False))

            Dim skipBlock = NewBlock(ctx, "skip")
            Dim signBlock = NewBlock(ctx, "sign")
            Dim readBlock = NewBlock(ctx, "read")
            Dim digitsBlock = NewBlock(ctx, "digits")
            Dim bodyBlock = NewBlock(ctx, "body")
            Dim doneBlock = NewBlock(ctx, "done")
            EmitBr(ctx, skipBlock.Label)

            SwitchBlock(ctx, skipBlock)
            Dim ch = EmitRuntimeCall(ctx, "getchar", IRType.I32)
            EmitStore(ctx, cSlot, IRType.I32, ch)
            Dim leSpace = EmitCompare(ctx, IRCompareOp.SLE, ch, IRConstant.Int(32, 32), IRType.I32)
            Dim isEof = EmitCompare(ctx, IRCompareOp.SLT, ch, IRConstant.Int(0, 32), IRType.I32)
            Dim notEof = EmitBinary(ctx, IRBinaryOp.[Xor], isEof, IRConstant.Bool(True), IRType.I1)
            Dim keepSkip = EmitBinary(ctx, IRBinaryOp.[And], leSpace, notEof, IRType.I1)
            EmitCondBr(ctx, keepSkip, skipBlock.Label, signBlock.Label)

            SwitchBlock(ctx, signBlock)
            Dim c1 = EmitLoad(ctx, cSlot, IRType.I32)
            Dim isMinus = EmitCompare(ctx, IRCompareOp.EQ, c1, IRConstant.Int(45, 32), IRType.I32)
            EmitStore(ctx, negSlot, IRType.I1, isMinus)
            EmitCondBr(ctx, isMinus, readBlock.Label, digitsBlock.Label)

            SwitchBlock(ctx, readBlock)
            Dim ch2 = EmitRuntimeCall(ctx, "getchar", IRType.I32)
            EmitStore(ctx, cSlot, IRType.I32, ch2)
            EmitBr(ctx, digitsBlock.Label)

            SwitchBlock(ctx, digitsBlock)
            Dim cd = EmitLoad(ctx, cSlot, IRType.I32)
            Dim ge = EmitCompare(ctx, IRCompareOp.SGE, cd, IRConstant.Int(48, 32), IRType.I32)
            Dim le = EmitCompare(ctx, IRCompareOp.SLE, cd, IRConstant.Int(57, 32), IRType.I32)
            Dim isDigit = EmitBinary(ctx, IRBinaryOp.[And], ge, le, IRType.I1)
            EmitCondBr(ctx, isDigit, bodyBlock.Label, doneBlock.Label)

            SwitchBlock(ctx, bodyBlock)
            Dim acc = EmitLoad(ctx, accSlot, IRType.I64)
            Dim ccur = EmitLoad(ctx, cSlot, IRType.I32)
            Dim d32 = EmitBinary(ctx, IRBinaryOp.[Sub], ccur, IRConstant.Int(48, 32), IRType.I32)
            Dim d64 = EmitCast(ctx, IRCastOp.SExt, d32, IRType.I32, IRType.I64)
            Dim a10 = EmitBinary(ctx, IRBinaryOp.Mul, acc, IRConstant.Int(10, 64), IRType.I64)
            Dim sum = EmitBinary(ctx, IRBinaryOp.[Add], a10, d64, IRType.I64)
            EmitStore(ctx, accSlot, IRType.I64, sum)
            Dim ch3 = EmitRuntimeCall(ctx, "getchar", IRType.I32)
            EmitStore(ctx, cSlot, IRType.I32, ch3)
            EmitBr(ctx, digitsBlock.Label)

            SwitchBlock(ctx, doneBlock)
            Dim accVal = EmitLoad(ctx, accSlot, IRType.I64)
            Dim negVal = EmitLoad(ctx, negSlot, IRType.I1)
            Dim negAcc = EmitBinary(ctx, IRBinaryOp.[Sub], IRConstant.Int(0, 64), accVal, IRType.I64)
            Dim result = EmitSelect(ctx, negVal, negAcc, accVal, IRType.I64)
            EmitRet(ctx, result)
        End Sub

        ' -----------------------------------------------------------------
        ' Low-level IR emission helpers
        ' -----------------------------------------------------------------

        Private Function NewRegister(ctx As FunctionContext, t As IRType, prefix As String) As IRRegister
            ctx.RegCounter += 1
            Return New IRRegister(prefix & ctx.RegCounter.ToString(CultureInfo.InvariantCulture), t)
        End Function

        Private Function NewBlock(ctx As FunctionContext, hint As String) As IRBasicBlock
            ctx.RegCounter += 1
            Return ctx.Fn.AddBlock(hint & ctx.RegCounter.ToString(CultureInfo.InvariantCulture))
        End Function

        Private Sub SwitchBlock(ctx As FunctionContext, block As IRBasicBlock)
            ctx.CurrentBlock = block
            ctx.BlockTerminated = False
        End Sub

        Private Function EmitAlloca(ctx As FunctionContext, valueType As IRType, Optional hint As String = "a") As IRRegister
            Dim reg = NewRegister(ctx, IRType.Ptr, "a")
            Dim inst As New IRAllocaInstruction(valueType) With {.Result = reg}
            ctx.EntryBlock.Instructions.Insert(0, inst)
            Return reg
        End Function

        Private Function EmitLoad(ctx As FunctionContext, pointer As IRValue, valueType As IRType) As IRRegister
            Dim reg = NewRegister(ctx, valueType, "ld")
            Dim inst As New IRLoadInstruction(valueType, pointer) With {.Result = reg}
            ctx.CurrentBlock.Add(inst)
            Return reg
        End Function

        Private Sub EmitStore(ctx As FunctionContext, pointer As IRValue, valueType As IRType, value As IRValue)
            If value Is Nothing Then
                Fail(New SourceSpan(New SourcePosition(1, 1, 0), New SourcePosition(1, 1, 0)), DiagnosticCodes.IRCompileFailure, "internal error: store of an empty value", Nothing)
            End If
            ctx.CurrentBlock.Add(New IRStoreInstruction(valueType, value, pointer))
        End Sub

        Private Function EmitBinary(ctx As FunctionContext, op As IRBinaryOp, left As IRValue, right As IRValue, operandType As IRType) As IRRegister
            Dim reg = NewRegister(ctx, operandType, "bin")
            Dim inst As New IRBinaryInstruction(op, left, right, operandType) With {.Result = reg}
            ctx.CurrentBlock.Add(inst)
            Return reg
        End Function

        Private Function EmitCompare(ctx As FunctionContext, op As IRCompareOp, left As IRValue, right As IRValue, operandType As IRType) As IRRegister
            Dim resultType = If(operandType.Kind = IRTypeKind.Vector, IRType.Vector(IRType.I1, operandType.Count), IRType.I1)
            Dim reg = NewRegister(ctx, resultType, "cmp")
            Dim inst As New IRCompareInstruction(op, left, right, operandType) With {.Result = reg}
            ctx.CurrentBlock.Add(inst)
            Return reg
        End Function

        Private Function EmitCast(ctx As FunctionContext, op As IRCastOp, value As IRValue, sourceType As IRType, targetType As IRType) As IRRegister
            Dim reg = NewRegister(ctx, targetType, "cast")
            Dim inst As New IRCastInstruction(op, value, targetType) With {.Result = reg}
            ctx.CurrentBlock.Add(inst)
            Return reg
        End Function

        Private Function EmitCall(ctx As FunctionContext, returnType As IRType, callee As IRValue, args As IEnumerable(Of IRValue)) As IRRegister
            Dim result As IRRegister = Nothing
            If returnType.Kind <> IRTypeKind.Void Then
                result = NewRegister(ctx, returnType, "call")
            End If
            Dim inst As New IRCallInstruction(returnType, callee, args) With {.Result = result}
            ctx.CurrentBlock.Add(inst)
            Return result
        End Function

        Private Function EmitRuntimeCall(ctx As FunctionContext, name As String, returnType As IRType, ParamArray args As IRValue()) As IRRegister
            Return EmitCall(ctx, returnType, New IRGlobalRef(name), args)
        End Function

        Private Function EmitGep(ctx As FunctionContext, sourceElementType As IRType, basePointer As IRValue, index As IRValue) As IRRegister
            Dim reg = NewRegister(ctx, IRType.Ptr, "gep")
            Dim indices As New List(Of IRValue) From {index}
            Dim inst As New IRGetElementPtrInstruction(sourceElementType, basePointer, indices) With {.Result = reg}
            ctx.CurrentBlock.Add(inst)
            Return reg
        End Function

        Private Function EmitSelect(ctx As FunctionContext, condition As IRValue, trueValue As IRValue, falseValue As IRValue, valueType As IRType) As IRRegister
            Dim reg = NewRegister(ctx, valueType, "sel")
            Dim condTypeName = If(condition.Type, IRType.I1).ToString()
            Dim typeName = valueType.ToString()
            Dim text = "%" & reg.Name & " = select " & condTypeName & " " & condition.ToString() &
                       ", " & typeName & " " & trueValue.ToString() &
                       ", " & typeName & " " & falseValue.ToString()
            ctx.CurrentBlock.Add(New IRRawInstruction(text))
            Return reg
        End Function

        Private Sub EmitRaw(ctx As FunctionContext, text As String)
            ctx.CurrentBlock.Add(New IRRawInstruction(text))
        End Sub

        Private Sub EmitRawUnreachable(ctx As FunctionContext)
            EmitRaw(ctx, "unreachable")
            ctx.BlockTerminated = True
        End Sub

        Private Sub EmitBr(ctx As FunctionContext, label As String)
            ctx.CurrentBlock.Add(New IRBranchInstruction(label))
            ctx.BlockTerminated = True
        End Sub

        Private Sub EmitCondBr(ctx As FunctionContext, condition As IRValue, trueLabel As String, falseLabel As String)
            ctx.CurrentBlock.Add(New IRConditionalBranchInstruction(condition, trueLabel, falseLabel))
            ctx.BlockTerminated = True
        End Sub

        Private Sub EmitRet(ctx As FunctionContext, value As IRValue)
            ctx.CurrentBlock.Add(New IRReturnInstruction(value))
            ctx.BlockTerminated = True
        End Sub

        Private Sub EmitRetVoid(ctx As FunctionContext)
            ctx.CurrentBlock.Add(New IRReturnInstruction(Nothing))
            ctx.BlockTerminated = True
        End Sub

        ' -----------------------------------------------------------------
        ' Expression emission
        ' -----------------------------------------------------------------

        Private Function EmitExprList(ctx As FunctionContext, list As List(Of ExprNode)) As IRValue
            Dim last As IRValue = Nothing
            For Each expr In list
                If ctx.BlockTerminated Then Exit For
                last = EmitExpr(ctx, expr)
            Next
            Return last
        End Function

        Private Function EmitExpr(ctx As FunctionContext, expr As ExprNode) As IRValue
            Dim t = TypeOfExpr(expr)

            Dim il = TryCast(expr, IntegerLiteralExprNode)
            If il IsNot Nothing Then
                Return New IRConstant(t.IRType, il.Value.ToString(CultureInfo.InvariantCulture))
            End If

            Dim dl = TryCast(expr, DecimalLiteralExprNode)
            If dl IsNot Nothing Then
                Return FloatConstant(dl.Value, t.IRType)
            End If

            Dim sl = TryCast(expr, StringLiteralExprNode)
            If sl IsNot Nothing Then
                Return New IRGlobalRef(GetStringGlobal(sl.Value), IRType.Ptr)
            End If

            Dim bl = TryCast(expr, BoolLiteralExprNode)
            If bl IsNot Nothing Then
                Return IRConstant.Bool(bl.Value)
            End If

            Dim cl = TryCast(expr, CharLiteralExprNode)
            If cl IsNot Nothing Then
                Return IRConstant.Int(cl.CodePoint, 32)
            End If

            If TypeOf expr Is UnitLiteralExprNode Then Return Nothing

            Dim name = TryCast(expr, NameExprNode)
            If name IsNot Nothing Then Return EmitStdNameExpr(ctx, name)

            Dim fnExpr = TryCast(expr, FnExprNode)
            If fnExpr IsNot Nothing Then Return EmitFnExpr(ctx, fnExpr)

            Dim vecLit = TryCast(expr, VecLiteralExprNode)
            If vecLit IsNot Nothing Then Return EmitVecLiteral(ctx, vecLit)

            Dim mapLit = TryCast(expr, MapLiteralExprNode)
            If mapLit IsNot Nothing Then Return EmitMapLiteral(ctx, mapLit)

            Dim setLit = TryCast(expr, SetLiteralExprNode)
            If setLit IsNot Nothing Then Return EmitSetLiteral(ctx, setLit)

            Dim callExpr = TryCast(expr, CallExprNode)
            If callExpr IsNot Nothing Then Return EmitCallExpr(ctx, callExpr)

            Dim ifExpr = TryCast(expr, IfExprNode)
            If ifExpr IsNot Nothing Then Return EmitIf(ctx, ifExpr)

            Dim whenExpr = TryCast(expr, WhenExprNode)
            If whenExpr IsNot Nothing Then Return EmitWhen(ctx, whenExpr)

            Dim letExpr = TryCast(expr, LetExprNode)
            If letExpr IsNot Nothing Then Return EmitLet(ctx, letExpr)

            Dim loopExpr = TryCast(expr, LoopExprNode)
            If loopExpr IsNot Nothing Then Return EmitLoop(ctx, loopExpr)

            Dim recurExpr = TryCast(expr, RecurExprNode)
            If recurExpr IsNot Nothing Then Return EmitRecur(ctx, recurExpr)

            Dim forExpr = TryCast(expr, ForExprNode)
            If forExpr IsNot Nothing Then Return EmitFor(ctx, forExpr)

            Dim forCollect = TryCast(expr, ForCollectExprNode)
            If forCollect IsNot Nothing Then Return EmitForCollect(ctx, forCollect)

            Dim whileExpr = TryCast(expr, WhileExprNode)
            If whileExpr IsNot Nothing Then Return EmitWhile(ctx, whileExpr)

            Dim matchExpr = TryCast(expr, MatchExprNode)
            If matchExpr IsNot Nothing Then Return EmitMatchExpr(ctx, matchExpr)

            Dim condExpr = TryCast(expr, CondExprNode)
            If condExpr IsNot Nothing Then Return EmitCond(ctx, condExpr)

            Dim logical = TryCast(expr, LogicalExprNode)
            If logical IsNot Nothing Then Return EmitLogical(ctx, logical)

            Dim atExpr = TryCast(expr, AtExprNode)
            If atExpr IsNot Nothing Then Return EmitAtExpression(ctx, atExpr)

            Dim setExpr = TryCast(expr, SetExprNode)
            If setExpr IsNot Nothing Then Return EmitSetExpression(ctx, setExpr)

            Fail(expr.Span, DiagnosticCodes.IRUnsupported, "expression '" & expr.GetType().Name & "' is not supported by the LLVM backend", Nothing)
            Return Nothing
        End Function

        Private Function EmitNameExpr(ctx As FunctionContext, expr As NameExprNode) As IRValue
            Dim slot = ctx.LookupVariable(expr.Text)
            If slot IsNot Nothing Then
                Return EmitLoad(ctx, slot.Slot, slot.ValueType.IRType)
            End If
            Dim g As GlobalBinding = Nothing
            If _globals.TryGetValue(expr.Text, g) Then
                Return EmitLoad(ctx, New IRGlobalRef(g.IRName), g.ValueType.IRType)
            End If
            Fail(expr.Span, DiagnosticCodes.IRUndefinedName, "undefined variable '" & expr.Text & "'", Nothing)
            Return Nothing
        End Function

        Private Function EvalArgs(ctx As FunctionContext, callExpr As CallExprNode) As List(Of IRValue)
            Return EvalArgs(ctx, CType(callExpr.Arguments, IEnumerable(Of ExprNode)))
        End Function

        Private Function EvalArgs(ctx As FunctionContext, argNodes As IEnumerable(Of ExprNode)) As List(Of IRValue)
            Dim values As New List(Of IRValue)()
            For Each arg In argNodes
                Dim v = EmitExpr(ctx, arg)
                If v Is Nothing Then
                    Fail(arg.Span, DiagnosticCodes.IRTypeMismatch, "argument expression produced no value", "Unit values cannot be passed as arguments")
                End If
                values.Add(v)
            Next
            Return values
        End Function

        Private Function EmitCallExpr(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim name = DirectCastName(callExpr.Callee)
            If name Is Nothing Then
                Dim ctorName = ConstructorCallName(callExpr.Callee)
                If ctorName IsNot Nothing Then
                    Return EmitStdConstructorCall(ctx, ctorName, callExpr)
                End If
                Dim fnType = TypeOfExpr(callExpr.Callee)
                If Not fnType.IsFunction Then
                    Fail(callExpr.Span, DiagnosticCodes.IRUnsupported, "call target is not a function", Nothing)
                End If
                Dim closure = EmitExpr(ctx, callExpr.Callee)
                Dim argVals = EvalArgs(ctx, callExpr)
                Return EmitClosureCall(ctx, closure, fnType, argVals)
            End If

            Dim localFnSlot = ctx.LookupVariable(name)
            If localFnSlot IsNot Nothing AndAlso localFnSlot.ValueType.IsFunction Then
                Dim closure = EmitLoad(ctx, localFnSlot.Slot, IRType.Ptr)
                Dim argVals = EvalArgs(ctx, callExpr)
                Return EmitClosureCall(ctx, closure, localFnSlot.ValueType, argVals)
            End If
            Dim globalFn As GlobalBinding = Nothing
            If _globals.TryGetValue(name, globalFn) AndAlso globalFn.ValueType.IsFunction Then
                Dim closure = EmitLoad(ctx, New IRGlobalRef(globalFn.IRName), IRType.Ptr)
                Dim argVals = EvalArgs(ctx, callExpr)
                Return EmitClosureCall(ctx, closure, globalFn.ValueType, argVals)
            End If

            Dim stdHandled As Boolean = False
            Dim stdValue As IRValue = Nothing
            If TryEmitStdCall(ctx, name, callExpr, stdValue, stdHandled) Then Return stdValue
            If stdHandled Then Return Nothing

            Select Case name
                Case "+", "-", "*"
                    Return EmitArithmetic(ctx, name, callExpr)
                Case "/"
                    Return EmitFloatDivision(ctx, callExpr)
                Case "div", "mod"
                    Return EmitDivMod(ctx, name, callExpr)
                Case "min", "max"
                    Return EmitMinMax(ctx, name, callExpr)
                Case "abs", "neg"
                    Return EmitUnaryNumeric(ctx, name, callExpr)
                Case "=", "!=", "<", "<=", ">", ">="
                    Return EmitComparison(ctx, name, callExpr)
                Case "not", "xor"
                    Return EmitBooleanBuiltin(ctx, name, callExpr)
                Case "toF64"
                    Return EmitToF64(ctx, callExpr)
                Case "toInt"
                    Return EmitToInt(ctx, callExpr)
                Case "even?", "odd?"
                    Return EmitParity(ctx, name, callExpr)
                Case "println", "print"
                    Return EmitPrintCall(ctx, name, callExpr)
                Case "read_int"
                    Return EmitRuntimeCall(ctx, RtReadInt, IRType.I64)
                Case "panic"
                    EmitExpr(ctx, callExpr.Arguments(0))
                    EmitRuntimeCall(ctx, "abort", IRType.Void)
                    EmitRawUnreachable(ctx)
                    Return Nothing
                Case "assert!"
                    Return EmitAssert(ctx, callExpr)
            End Select

            Dim simdValue As IRValue = Nothing
            If TryEmitSimdCall(ctx, name, callExpr, simdValue) Then Return simdValue

            Dim sig As FunctionSignature = Nothing
            If Not _functions.TryGetValue(name, sig) Then
                Fail(callExpr.Span, DiagnosticCodes.IRUndefinedName, "undefined function '" & name & "'", Nothing)
            End If
            Dim args = EvalArgs(ctx, callExpr)
            Dim result = EmitCall(ctx, sig.ReturnType.IRType, New IRGlobalRef(sig.IRName), args)
            If sig.ReturnType.IsVoid Then Return Nothing
            Return result
        End Function

        Private Function EmitArithmetic(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim argType = TypeOfExpr(callExpr.Arguments(0))
            Dim irType = argType.IRType
            Dim isFloat = argType.IsFloatLane

            If name = "-" AndAlso args.Count = 1 Then
                If argType.IsVector Then
                    Return EmitBinary(ctx, If(isFloat, IRBinaryOp.FSub, IRBinaryOp.[Sub]), IRConstant.Zero(irType), args(0), irType)
                End If
                If isFloat Then
                    Return EmitBinary(ctx, IRBinaryOp.FSub, FloatConstant(0.0, irType), args(0), irType)
                Else
                    Return EmitBinary(ctx, IRBinaryOp.[Sub], IRConstant.Int(0, irType.BitWidth), args(0), irType)
                End If
            End If

            Dim acc As IRValue = args(0)
            For i As Integer = 1 To args.Count - 1
                Dim op As IRBinaryOp
                Select Case name
                    Case "+"
                        op = If(isFloat, IRBinaryOp.FAdd, IRBinaryOp.[Add])
                    Case "-"
                        op = If(isFloat, IRBinaryOp.FSub, IRBinaryOp.[Sub])
                    Case Else
                        op = If(isFloat, IRBinaryOp.FMul, IRBinaryOp.Mul)
                End Select
                acc = EmitBinary(ctx, op, acc, args(i), irType)
            Next
            Return acc
        End Function

        Private Function EmitFloatDivision(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim argType = TypeOfExpr(callExpr.Arguments(0))
            Return EmitBinary(ctx, IRBinaryOp.FDiv, args(0), args(1), argType.IRType)
        End Function

        Private Function EmitDivMod(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim irType = TypeOfExpr(callExpr.Arguments(0)).IRType
            Return EmitEuclidean(ctx, args(0), args(1), irType, String.Equals(name, "div", StringComparison.Ordinal))
        End Function

        Private Function EmitEuclidean(ctx As FunctionContext, a As IRValue, b As IRValue, irType As IRType, wantDiv As Boolean) As IRValue
            Dim zero = IRConstant.Int(0, irType.BitWidth)
            Dim remVal = EmitBinary(ctx, IRBinaryOp.SRem, a, b, irType)
            Dim bNeg = EmitCompare(ctx, IRCompareOp.SLT, b, zero, irType)
            Dim negB = EmitBinary(ctx, IRBinaryOp.[Sub], zero, b, irType)
            Dim absB = EmitSelect(ctx, bNeg, negB, b, irType)
            Dim remNeg = EmitCompare(ctx, IRCompareOp.SLT, remVal, zero, irType)
            Dim remPlus = EmitBinary(ctx, IRBinaryOp.[Add], remVal, absB, irType)
            Dim modVal = EmitSelect(ctx, remNeg, remPlus, remVal, irType)
            If Not wantDiv Then Return modVal
            Dim diff = EmitBinary(ctx, IRBinaryOp.[Sub], a, modVal, irType)
            Return EmitBinary(ctx, IRBinaryOp.SDiv, diff, b, irType)
        End Function

        Private Function EmitMinMax(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim argType = TypeOfExpr(callExpr.Arguments(0))
            Dim irType = argType.IRType
            Dim acc As IRValue = args(0)
            For i As Integer = 1 To args.Count - 1
                If argType.IsVector Then
                    Dim op As IRCompareOp
                    If argType.IsFloatLane Then
                        op = If(name = "min", IRCompareOp.OLT, IRCompareOp.OGT)
                    Else
                        op = If(name = "min", IRCompareOp.SLT, IRCompareOp.SGT)
                    End If
                    Dim cmp = EmitCompare(ctx, op, acc, args(i), irType)
                    acc = EmitSelect(ctx, cmp, acc, args(i), irType)
                ElseIf argType.IsFloat Then
                    ' prelude min/max use cmp (total_cmp for F64), deterministic for NaN
                    Dim ord = EmitCompareValues(ctx, acc, args(i), argType)
                    Dim targetTag = If(name = "min", 0, 2)
                    Dim pickAcc = EmitCompare(ctx, IRCompareOp.EQ, ord, IRConstant.Int(targetTag, 32), IRType.I32)
                    acc = EmitSelect(ctx, pickAcc, acc, args(i), irType)
                Else
                    Dim op = If(name = "min", IRCompareOp.SLT, IRCompareOp.SGT)
                    Dim cmp = EmitCompare(ctx, op, acc, args(i), irType)
                    acc = EmitSelect(ctx, cmp, acc, args(i), irType)
                End If
            Next
            Return acc
        End Function

        Private Function EmitUnaryNumeric(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim argType = TypeOfExpr(callExpr.Arguments(0))
            Dim irType = argType.IRType
            Dim x = args(0)
            Dim isFloat = argType.IsFloatLane
            Dim zero As IRValue
            If argType.IsVector Then
                zero = IRConstant.Zero(irType)
            ElseIf isFloat Then
                zero = FloatConstant(0.0, irType)
            Else
                zero = IRConstant.Int(0, irType.BitWidth)
            End If
            Dim isNeg As IRCompareOp = If(isFloat, IRCompareOp.OLT, IRCompareOp.SLT)
            If name = "neg" Then
                Return EmitBinary(ctx, If(isFloat, IRBinaryOp.FSub, IRBinaryOp.[Sub]), zero, x, irType)
            End If
            Dim cmp = EmitCompare(ctx, isNeg, x, zero, irType)
            Dim negX = EmitBinary(ctx, If(isFloat, IRBinaryOp.FSub, IRBinaryOp.[Sub]), zero, x, irType)
            Return EmitSelect(ctx, cmp, negX, x, irType)
        End Function

        Private Function EmitComparison(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim argType = TypeOfExpr(callExpr.Arguments(0))
            Dim irType = argType.IRType
            If argType.IsVector Then
                Dim op = MapCompareOp(name, argType)
                Return EmitCompare(ctx, op, args(0), args(1), irType)
            End If
            Dim result As IRValue = Nothing
            For i As Integer = 0 To args.Count - 2
                Dim cmp As IRValue
                If name = "=" Then
                    cmp = EmitEqualValues(ctx, args(i), args(i + 1), argType)
                ElseIf name = "!=" Then
                    Dim eq = EmitEqualValues(ctx, args(i), args(i + 1), argType)
                    cmp = EmitBinary(ctx, IRBinaryOp.Xor, eq, IRConstant.Bool(True), IRType.I1)
                Else
                    cmp = EmitOrderComparison(ctx, name, args(i), args(i + 1), argType)
                End If
                If result Is Nothing Then
                    result = cmp
                Else
                    result = EmitBinary(ctx, IRBinaryOp.[And], result, cmp, IRType.I1)
                End If
            Next
            Return result
        End Function

        Private Function MapCompareOp(name As String, argType As AxType) As IRCompareOp
            If argType.IsFloatLane Then
                Select Case name
                    Case "=" : Return IRCompareOp.OEQ
                    Case "!=" : Return IRCompareOp.UNE
                    Case "<" : Return IRCompareOp.OLT
                    Case "<=" : Return IRCompareOp.OLE
                    Case ">" : Return IRCompareOp.OGT
                    Case Else : Return IRCompareOp.OGE
                End Select
            End If
            Select Case name
                Case "=" : Return IRCompareOp.EQ
                Case "!=" : Return IRCompareOp.NE
                Case "<" : Return IRCompareOp.SLT
                Case "<=" : Return IRCompareOp.SLE
                Case ">" : Return IRCompareOp.SGT
                Case Else : Return IRCompareOp.SGE
            End Select
        End Function

        Private Function EmitBooleanBuiltin(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            If name = "not" Then
                Return EmitBinary(ctx, IRBinaryOp.[Xor], args(0), IRConstant.Bool(True), IRType.I1)
            End If
            Return EmitBinary(ctx, IRBinaryOp.[Xor], args(0), args(1), IRType.I1)
        End Function

        Private Function EmitToF64(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim src = TypeOfExpr(callExpr.Arguments(0))
            If src.IsVector Then
                Return EmitSimdToFloat64(ctx, src, args(0))
            End If
            If src.IsInteger Then
                Return EmitCast(ctx, IRCastOp.SIToFP, args(0), src.IRType, IRType.Double)
            End If
            If src.IsFloat AndAlso src.IRType.Kind = IRTypeKind.Float32 Then
                Return EmitCast(ctx, IRCastOp.FPExt, args(0), src.IRType, IRType.Double)
            End If
            Return args(0)
        End Function

        Private Function EmitToInt(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim src = TypeOfExpr(callExpr.Arguments(0))
            If src.IsFloat Then
                Dim d = args(0)
                If src.IRType.Kind = IRTypeKind.Float32 Then
                    d = EmitCast(ctx, IRCastOp.FPExt, args(0), IRType.Float, IRType.Double)
                End If
                Return CallRuntime(ctx, "axm_f64_to_i64", IRType.I64, d)
            End If
            If src.IsInteger AndAlso src.IRType.BitWidth <> 64 Then
                Dim op = If(src.IRType.BitWidth < 64, IRCastOp.SExt, IRCastOp.Trunc)
                Return EmitCast(ctx, op, args(0), src.IRType, IRType.I64)
            End If
            Return args(0)
        End Function

        Private Function EmitParity(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            Dim args = EvalArgs(ctx, callExpr)
            Dim irType = TypeOfExpr(callExpr.Arguments(0)).IRType
            Dim low = EmitBinary(ctx, IRBinaryOp.[And], args(0), IRConstant.Int(1, irType.BitWidth), irType)
            Dim op = If(name = "even?", IRCompareOp.EQ, IRCompareOp.NE)
            Return EmitCompare(ctx, op, low, IRConstant.Int(0, irType.BitWidth), irType)
        End Function

        Private Function EmitPrintCall(ctx As FunctionContext, name As String, callExpr As CallExprNode) As IRValue
            If callExpr.Arguments.Count = 1 Then
                Dim v = EmitExpr(ctx, callExpr.Arguments(0))
                Dim argType = TypeOfExpr(callExpr.Arguments(0))
                EmitPrintValue(ctx, v, argType)
            End If
            If String.Equals(name, "println", StringComparison.Ordinal) Then
                EmitRuntimeCall(ctx, "putchar", IRType.I32, IRConstant.Int(10, 32))
            End If
            Return Nothing
        End Function

        Private Sub EmitPrintValue(ctx As FunctionContext, value As IRValue, argType As AxType)
            If argType.IsInteger Then
                Dim asI64 As IRValue = value
                If argType.IRType.BitWidth < 64 Then
                    asI64 = EmitCast(ctx, IRCastOp.SExt, value, argType.IRType, IRType.I64)
                ElseIf argType.IRType.BitWidth > 64 Then
                    asI64 = EmitCast(ctx, IRCastOp.Trunc, value, argType.IRType, IRType.I64)
                End If
                EmitRuntimeCall(ctx, RtPrintI64, IRType.Void, asI64)
            ElseIf argType.IsBool Then
                EmitRuntimeCall(ctx, RtPrintBool, IRType.Void, value)
            ElseIf argType.IsStr Then
                EmitRuntimeCall(ctx, RtPrintStr, IRType.Void, value)
            Else
                Fail(New SourceSpan(New SourcePosition(1, 1, 0), New SourcePosition(1, 1, 0)), DiagnosticCodes.IRUnsupported, "printing this value type is not supported by the LLVM backend", Nothing)
            End If
        End Sub

        Private Function EmitAssert(ctx As FunctionContext, callExpr As CallExprNode) As IRValue
            Dim cond = EmitExpr(ctx, callExpr.Arguments(0))
            Dim contBlock = NewBlock(ctx, "assert_ok")
            Dim failBlock = NewBlock(ctx, "assert_fail")
            EmitCondBr(ctx, cond, contBlock.Label, failBlock.Label)
            SwitchBlock(ctx, failBlock)
            EmitRuntimeCall(ctx, "abort", IRType.Void)
            EmitRawUnreachable(ctx)
            SwitchBlock(ctx, contBlock)
            Return Nothing
        End Function

        Private Function EmitIf(ctx As FunctionContext, expr As IfExprNode) As IRValue
            Dim condVal = EmitExpr(ctx, expr.Condition)
            Dim resType = TypeOfExpr(expr)
            Dim resultSlot As IRRegister = Nothing
            If Not resType.IsVoid Then resultSlot = EmitAlloca(ctx, resType.IRType, "ifr")

            Dim thenBlock = NewBlock(ctx, "then")
            Dim elseBlock = NewBlock(ctx, "else")
            Dim mergeBlock = NewBlock(ctx, "ifend")
            EmitCondBr(ctx, condVal, thenBlock.Label, elseBlock.Label)

            SwitchBlock(ctx, thenBlock)
            Dim thenValue = EmitExpr(ctx, expr.ThenBranch)
            If Not ctx.BlockTerminated Then
                If resultSlot IsNot Nothing Then EmitStore(ctx, resultSlot, resType.IRType, thenValue)
                EmitBr(ctx, mergeBlock.Label)
            End If

            SwitchBlock(ctx, elseBlock)
            Dim elseValue = EmitExpr(ctx, expr.ElseBranch)
            If Not ctx.BlockTerminated Then
                If resultSlot IsNot Nothing Then EmitStore(ctx, resultSlot, resType.IRType, elseValue)
                EmitBr(ctx, mergeBlock.Label)
            End If

            SwitchBlock(ctx, mergeBlock)
            If resType.IsBottom Then
                EmitRawUnreachable(ctx)
                Return Nothing
            End If
            If resultSlot IsNot Nothing Then Return EmitLoad(ctx, resultSlot, resType.IRType)
            Return Nothing
        End Function

        Private Function EmitWhen(ctx As FunctionContext, expr As WhenExprNode) As IRValue
            Dim condVal = EmitExpr(ctx, expr.Condition)
            Dim thenBlock = NewBlock(ctx, "when_then")
            Dim mergeBlock = NewBlock(ctx, "when_end")
            EmitCondBr(ctx, condVal, thenBlock.Label, mergeBlock.Label)
            SwitchBlock(ctx, thenBlock)
            EmitExprList(ctx, expr.Body)
            If Not ctx.BlockTerminated Then EmitBr(ctx, mergeBlock.Label)
            SwitchBlock(ctx, mergeBlock)
            Return Nothing
        End Function

        Private Function EmitWhile(ctx As FunctionContext, expr As WhileExprNode) As IRValue
            Dim condBlock = NewBlock(ctx, "while_cond")
            Dim bodyBlock = NewBlock(ctx, "while_body")
            Dim exitBlock = NewBlock(ctx, "while_exit")
            EmitBr(ctx, condBlock.Label)

            SwitchBlock(ctx, condBlock)
            Dim condVal = EmitExpr(ctx, expr.Condition)
            EmitCondBr(ctx, condVal, bodyBlock.Label, exitBlock.Label)

            SwitchBlock(ctx, bodyBlock)
            EmitExprList(ctx, expr.Body)
            If Not ctx.BlockTerminated Then EmitBr(ctx, condBlock.Label)

            SwitchBlock(ctx, exitBlock)
            Return Nothing
        End Function

        Private Function EmitLet(ctx As FunctionContext, expr As LetExprNode) As IRValue
            ctx.PushScope()
            For Each binding In expr.Bindings
                Dim value = EmitExpr(ctx, binding.Value)
                Dim bt = TypeOfExpr(binding.Value)
                Dim slot = EmitAlloca(ctx, bt.IRType, "let")
                EmitStore(ctx, slot, bt.IRType, value)
                ctx.AddVariable(binding.Name, bt, slot)
            Next
            Dim result = EmitExprList(ctx, expr.Body)
            ctx.PopScope()
            Return result
        End Function

        Private Function EmitLoop(ctx As FunctionContext, expr As LoopExprNode) As IRValue
            ctx.PushScope()
            Dim slots As New List(Of VariableSlot)()
            For Each binding In expr.Bindings
                Dim value = EmitExpr(ctx, binding.Value)
                Dim bt = TypeOfExpr(binding.Value)
                Dim slot = EmitAlloca(ctx, bt.IRType, "loopvar")
                EmitStore(ctx, slot, bt.IRType, value)
                ctx.AddVariable(binding.Name, bt, slot)
                slots.Add(New VariableSlot With {.Name = binding.Name, .ValueType = bt, .Slot = slot})
            Next

            Dim headerBlock = NewBlock(ctx, "loop_header")
            Dim loopCtx As New LoopContext With {
                .HeaderLabel = headerBlock.Label,
                .Slots = slots
            }
            ctx.LoopStack.Push(loopCtx)
            EmitBr(ctx, headerBlock.Label)
            SwitchBlock(ctx, headerBlock)

            Dim bodyValue = EmitExprList(ctx, expr.Body)
            ctx.LoopStack.Pop()
            ctx.PopScope()

            Dim resType = TypeOfExpr(expr)
            Dim resultSlot As IRRegister = Nothing
            If Not resType.IsVoid Then resultSlot = EmitAlloca(ctx, resType.IRType, "loopres")

            Dim exitBlock = NewBlock(ctx, "loop_exit")
            If Not ctx.BlockTerminated Then
                If resultSlot IsNot Nothing Then EmitStore(ctx, resultSlot, resType.IRType, bodyValue)
                EmitBr(ctx, exitBlock.Label)
            End If

            SwitchBlock(ctx, exitBlock)
            If resType.IsBottom Then
                EmitRawUnreachable(ctx)
                Return Nothing
            End If
            If resultSlot IsNot Nothing Then Return EmitLoad(ctx, resultSlot, resType.IRType)
            Return Nothing
        End Function

        Private Function EmitRecur(ctx As FunctionContext, expr As RecurExprNode) As IRValue
            If ctx.LoopStack.Count = 0 Then
                Fail(expr.Span, DiagnosticCodes.IRUnsupported, "recur is only valid inside loop", Nothing)
            End If
            Dim loopCtx = ctx.LoopStack.Peek()
            Dim args = EvalArgs(ctx, CType(expr.Arguments, IEnumerable(Of ExprNode)))
            If args.Count <> loopCtx.Slots.Count Then
                Fail(expr.Span, DiagnosticCodes.IRTypeMismatch, "recur argument count mismatch", Nothing)
            End If
            For i As Integer = 0 To args.Count - 1
                Dim slot = loopCtx.Slots(i)
                EmitStore(ctx, slot.Slot, slot.ValueType.IRType, args(i))
            Next
            EmitBr(ctx, loopCtx.HeaderLabel)
            Return Nothing
        End Function

        Private Function EmitFor(ctx As FunctionContext, expr As ForExprNode) As IRValue
            EmitIterableLoop(ctx, expr.Collection, expr.Pattern,
                             Sub()
                                 EmitExprList(ctx, expr.Body)
                             End Sub)
            Return Nothing
        End Function

        Private Function EmitForCollect(ctx As FunctionContext, expr As ForCollectExprNode) As IRValue
            Dim bodyType = TypeOfExpr(expr.Body)
            Dim result = CallRuntime(ctx, "axm_vec_new", IRType.Ptr, IRConstant.Int(0, 64))
            Dim resSlot = EmitAlloca(ctx, IRType.Ptr, "fc")
            EmitStore(ctx, resSlot, IRType.Ptr, result)
            EmitIterableLoop(ctx, expr.Collection, expr.Pattern,
                             Sub()
                                 Dim val = EmitExpr(ctx, expr.Body)
                                 If val Is Nothing Then Return
                                 Dim w = EmitToWord(ctx, val, bodyType)
                                 Dim vec = EmitLoad(ctx, resSlot, IRType.Ptr)
                                 CallRuntimeVoid(ctx, "axm_vec_push", vec, w)
                             End Sub)
            Return EmitLoad(ctx, resSlot, IRType.Ptr)
        End Function

        Private Function EmitCond(ctx As FunctionContext, expr As CondExprNode) As IRValue
            Dim resType = TypeOfExpr(expr)
            Dim resultSlot As IRRegister = Nothing
            If Not resType.IsVoid Then resultSlot = EmitAlloca(ctx, resType.IRType, "condr")
            Dim mergeBlock = NewBlock(ctx, "cond_end")

            For Each clause In expr.Clauses
                If ctx.BlockTerminated Then Exit For
                Dim condVal = EmitExpr(ctx, clause.Condition)
                Dim thenBlock = NewBlock(ctx, "cond_then")
                Dim nextBlock = NewBlock(ctx, "cond_next")
                EmitCondBr(ctx, condVal, thenBlock.Label, nextBlock.Label)

                SwitchBlock(ctx, thenBlock)
                Dim val = EmitExpr(ctx, clause.Result)
                If Not ctx.BlockTerminated Then
                    If resultSlot IsNot Nothing Then EmitStore(ctx, resultSlot, resType.IRType, val)
                    EmitBr(ctx, mergeBlock.Label)
                End If
                SwitchBlock(ctx, nextBlock)
            Next

            If Not ctx.BlockTerminated Then
                Dim elseVal = EmitExpr(ctx, expr.ElseBody)
                If Not ctx.BlockTerminated Then
                    If resultSlot IsNot Nothing Then EmitStore(ctx, resultSlot, resType.IRType, elseVal)
                    EmitBr(ctx, mergeBlock.Label)
                End If
            End If

            SwitchBlock(ctx, mergeBlock)
            If resType.IsBottom Then
                EmitRawUnreachable(ctx)
                Return Nothing
            End If
            If resultSlot IsNot Nothing Then Return EmitLoad(ctx, resultSlot, resType.IRType)
            Return Nothing
        End Function

        Private Function EmitAt(ctx As FunctionContext, expr As AtExprNode) As IRValue
            Return EmitAtExpression(ctx, expr)
        End Function

        Private Function EmitSet(ctx As FunctionContext, expr As SetExprNode) As IRValue
            Return EmitSetExpression(ctx, expr)
        End Function

        Private Function EmitLogical(ctx As FunctionContext, expr As LogicalExprNode) As IRValue
            If expr.Operands.Count = 0 Then
                Return IRConstant.Bool(expr.LogicalOperator = LogicalOperatorKind.LogicalAnd)
            End If
            If expr.Operands.Count = 1 Then
                Return EmitExpr(ctx, expr.Operands(0))
            End If

            Dim isAnd = expr.LogicalOperator = LogicalOperatorKind.LogicalAnd
            Dim resultSlot = EmitAlloca(ctx, IRType.I1, "logic")
            Dim mergeBlock = NewBlock(ctx, "logic_end")

            For i As Integer = 0 To expr.Operands.Count - 2
                If ctx.BlockTerminated Then Exit For
                Dim val = EmitExpr(ctx, expr.Operands(i))
                Dim nextBlock = NewBlock(ctx, "logic_next")
                Dim shortBlock = NewBlock(ctx, "logic_short")
                If isAnd Then
                    EmitCondBr(ctx, val, nextBlock.Label, shortBlock.Label)
                Else
                    EmitCondBr(ctx, val, shortBlock.Label, nextBlock.Label)
                End If

                SwitchBlock(ctx, shortBlock)
                EmitStore(ctx, resultSlot, IRType.I1, IRConstant.Bool(Not isAnd))
                EmitBr(ctx, mergeBlock.Label)
                SwitchBlock(ctx, nextBlock)
            Next

            If Not ctx.BlockTerminated Then
                Dim lastVal = EmitExpr(ctx, expr.Operands(expr.Operands.Count - 1))
                If Not ctx.BlockTerminated Then
                    EmitStore(ctx, resultSlot, IRType.I1, lastVal)
                    EmitBr(ctx, mergeBlock.Label)
                End If
            End If

            SwitchBlock(ctx, mergeBlock)
            Return EmitLoad(ctx, resultSlot, IRType.I1)
        End Function

    End Class

End Namespace
