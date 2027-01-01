Module ModulMain
    <STAThread>
    Sub Main()
        ' DPI farkindaligi (bulanik gorunumu onler) - pencere olusturmadan once.
        Try
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Catch
        End Try
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        ' Tum diyaloglar/kontroller icin varsayilan font (DPI ile tutarli).
        Try
            Application.SetDefaultFont(New Font("Segoe UI", 9.0F, FontStyle.Regular, GraphicsUnit.Point))
        Catch
        End Try
        Application.Run(New MainForm())
    End Sub
End Module
