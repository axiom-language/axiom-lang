Imports System
Imports System.IO
Imports Microsoft.VisualBasic
Imports Microsoft.VisualBasic.CommandLine

Module Program

    ''' <summary>
    ''' Entry point for the AXIOM compiler command line tool (axc).
    ''' </summary>
    ''' <param name="args">Raw command-line arguments (the framework uses App.CommandLine).</param>
    ''' <returns>Exit code returned by the CLI subcommand.</returns>
    Public Function Main(args As String()) As Integer
        EnsureWritableTemp()
        VBDebugger.Mute = True
        Return GetType(CLI).RunCLI(App.CommandLine)
    End Function

    ''' <summary>
    ''' The Core framework creates session/temp directories from TEMP on startup. If the
    ''' current process TEMP is not writable (common in restricted sandboxes), redirect it
    ''' to a writable directory next to the built executable before touching App.CommandLine.
    ''' </summary>
    Private Sub EnsureWritableTemp()
        Try
            Dim tempRoot = Environment.GetEnvironmentVariable("TEMP")
            If String.IsNullOrWhiteSpace(tempRoot) Then tempRoot = Path.GetTempPath()
            Dim probe = Path.Combine(tempRoot, "axc-probe-" & System.Diagnostics.Process.GetCurrentProcess().Id.ToString())
            Directory.CreateDirectory(probe)
            Directory.Delete(probe, True)
            Return
        Catch
            ' Fall back to a directory under the application base directory.
        End Try

        Try
            Dim fallback = Path.Combine(AppContext.BaseDirectory, ".axc-tmp")
            Directory.CreateDirectory(fallback)
            Environment.SetEnvironmentVariable("TEMP", fallback)
            Environment.SetEnvironmentVariable("TMP", fallback)
        Catch
            ' Let the framework report its own startup error if no writable directory exists.
        End Try
    End Sub

End Module
