Imports Microsoft.VisualBasic.ApplicationServices

Namespace My
    ' The following events are available for MyApplication:
    ' Startup: Raised when the application starts, before the startup form is created.
    ' Shutdown: Raised after all application forms are closed.  This event is not raised if the application terminates abnormally.
    ' UnhandledException: Raised if the application encounters an unhandled exception.
    ' StartupNextInstance: Raised when launching a single-instance application and the application is already active. 
    ' NetworkAvailabilityChanged: Raised when the network connection is connected or disconnected.

    ' **NEW** ApplyApplicationDefaults: Raised when the application queries default values to be set for the application.

    ' Example:
    ' Private Sub MyApplication_ApplyApplicationDefaults(sender As Object, e As ApplyApplicationDefaultsEventArgs) Handles Me.ApplyApplicationDefaults
    '
    '   ' Setting the application-wide default Font:
    '   e.Font = New Font(FontFamily.GenericSansSerif, 12, FontStyle.Regular)
    '
    '   ' Setting the HighDpiMode for the Application:
    '   e.HighDpiMode = HighDpiMode.PerMonitorV2
    '
    '   ' If a splash dialog is used, this sets the minimum display time:
    '   e.MinimumSplashScreenDisplayTime = 4000
    ' End Sub

    Partial Friend Class MyApplication
        ' Yakalanmayan hata = kiosk olumu. Logla, ayakta kal.
        Private Sub MyApplication_UnhandledException(sender As Object, e As UnhandledExceptionEventArgs) Handles Me.UnhandledException
            Try
                Dim logYol As String = System.IO.Path.Combine(My.Application.Info.DirectoryPath, "kilit.log")
                Dim ex As Exception = e.Exception
                Dim ic As String = ""
                Try
                    If ex.InnerException IsNot Nothing Then ic = " | IC:" & ex.InnerException.GetType().Name & ":" & ex.InnerException.Message & vbCrLf & ex.InnerException.StackTrace
                Catch
                End Try
                System.IO.File.AppendAllText(logYol, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") &
                    "|E300|beklenmeyen-hata|" & ex.GetType().Name & ":" & ex.Message & ic & vbCrLf & ex.StackTrace & vbCrLf)
            Catch
            End Try
            e.ExitApplication = False
        End Sub
    End Class
End Namespace
