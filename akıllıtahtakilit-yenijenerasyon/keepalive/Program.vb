Imports System.Threading
Imports System.Diagnostics
Imports System.IO
Imports System.Runtime.InteropServices

Module Module1
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function FindWindowW(ByVal cls As String, ByVal title As String) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Function IsWindowVisible(ByVal h As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Function ShowWindow(ByVal h As IntPtr, ByVal cmd As Integer) As Boolean
    End Function

    ' Ana program yokken gorev cubugu gizli kalmissa geri acar.
    ' (Kilitliyken cubuk GIZLI OLMALIDIR; bu yuzden yalnizca ana program
    ' calismiyorsa mudahale edilir, yoksa kilit delinir.)
    Private Sub GorevCubugunuKoru(hedefAd As String)
        Try
            If Process.GetProcessesByName(hedefAd).Length > 0 Then Exit Sub
            Dim h As IntPtr = FindWindowW("Shell_TrayWnd", Nothing)
            If h <> IntPtr.Zero AndAlso Not IsWindowVisible(h) Then ShowWindow(h, 9)
            Dim h2 As IntPtr = FindWindowW("Shell_SecondaryTrayWnd", Nothing)
            If h2 <> IntPtr.Zero AndAlso Not IsWindowVisible(h2) Then ShowWindow(h2, 9)
        Catch
        End Try
    End Sub
    Sub Main()
        ' 1. TEK�LL�K KONTROL� (Ayn� anda sadece bir keepalive �al��s�n)
        Dim mutex As New Mutex(False, "Global\AkilliTahtaKeepAliveMutex")
        If Not mutex.WaitOne(0, False) Then
            Return
        End If

        ' 2. HEDEF PROGRAM AYARLARI
        ' D�KKAT: G�rev Y�neticisinde "Ayr�nt�lar" sekmesinde g�r�nen ad neyse o olmal�.
        ' Genellikle .exe uzant�s� olmayan halidir.
        Dim HedefProcessAdi As String = "Security-BackgroundService"

        ' �al��t�r�lacak dosya ad�
        Dim HedefDosyaAdi As String = "Security-BackgroundService.exe"
        Dim HedefYolu As String = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HedefDosyaAdi)

        ' 3. SONSUZ BEK�� D�NG�S�
        Do
            Try
                ' Hedef program �al���yor mu kontrol et
                Dim calisanlar() As Process = Process.GetProcessesByName(HedefProcessAdi)

                If calisanlar.Length = 0 Then
                    ' �ALI�MIYOR! -> BA�LATMA MANTI�I
                    If File.Exists(HedefYolu) Then

                        Dim psi As New ProcessStartInfo()
                        psi.FileName = HedefYolu

                        ' --- �MLE� G�ZLEME S�HR� ---
                        ' Shell (Kabuk) kullanma, do�rudan �ekirdekten ba�lat.
                        ' Bu, d�nen mavi halkay� engeller.
                        psi.UseShellExecute = False

                        ' �al��ma dizinini ayarla (�nemli)
                        psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory

                        ' Pencere stili Normal olmal� (Kilit ekran� oldu�u i�in g�r�nmeli)
                        psi.WindowStyle = ProcessWindowStyle.Normal

                        Process.Start(psi)

                        ' Program a��l�rken biraz bekle ki d�ng� �st �ste binmesin
                        Thread.Sleep(3000)
                    End If
                End If

                ' Kurtarma ajani da yasatilir (oldurulurse recover + otomatik
                ' onarim + guncelleme devralma olur). Yoksa kurulmamis sayilir.
                Try
                    If Process.GetProcessesByName("TahtaAgent").Length = 0 Then
                        Dim kok As String = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)
                        Dim parentDir As String = Path.GetDirectoryName(kok)
                        If parentDir Is Nothing Then parentDir = kok
                        Dim agentYol As String = Path.Combine(parentDir, "TahtaKilitAgent", "TahtaAgent.exe")
                        If File.Exists(agentYol) Then
                            Dim psiA As New ProcessStartInfo()
                            psiA.FileName = agentYol
                            psiA.WorkingDirectory = Path.GetDirectoryName(agentYol)
                            psiA.UseShellExecute = False
                            psiA.WindowStyle = ProcessWindowStyle.Hidden
                            Process.Start(psiA)
                        End If
                    End If
                Catch
                End Try

            Catch ex As Exception
                ' Hata olursa sessiz kal
            End Try

            ' Kontrol s�kl��� (2 saniye)
            Thread.Sleep(2000)

            ' Ana program yoksa ortada kalmis gizli gorev cubugunu geri getir
            GorevCubugunuKoru(HedefProcessAdi)
        Loop
    End Sub
End Module