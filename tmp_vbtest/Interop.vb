Option Strict On
Imports System
Imports System.Runtime.InteropServices

Public Module TestInterop
    Public Const LibraryFile As String = "Sample.dll"

    <DllImport(LibraryFile, EntryPoint:="axm_fn_add", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)>
    Public Shared Function add(a As Long, b As Long) As Long
    End Function

    <DllImport(LibraryFile, EntryPoint:="axm_fn_flag", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)>
    <return: MarshalAs(UnmanagedType.U1)>
    Public Shared Function flag(<MarshalAs(UnmanagedType.U1)> b As Boolean) As Boolean
    End Function

    <DllImport(LibraryFile, EntryPoint:="axm_fn_greet", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)>
    <return: MarshalAs(UnmanagedType.LPUTF8Str)>
    Public Shared Function greet(<MarshalAs(UnmanagedType.LPUTF8Str)> name As String) As String
    End Function

    <DllImport(LibraryFile, EntryPoint:="axm_fn_echo", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)>
    Public Shared Sub echo(<MarshalAs(UnmanagedType.LPUTF8Str)> s As String)
    End Sub
End Module
