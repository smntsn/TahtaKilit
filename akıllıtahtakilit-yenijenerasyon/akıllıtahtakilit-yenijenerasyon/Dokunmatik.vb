' =========================================================================
' Dokunmatik.vb - Hancer/HNC dokunmatik sagligi.
'  - Tespit: Hancer kurulumu + TouchServer sureci + WMI dokunmatik HID.
'    Saglik kodlari: OK / TSYOK (TouchServer calismiyor) / HIDYOK / YOK (Hancer yok).
'  - Bekci: TouchServer olu ise RunServer/TouchServer yeniden baslatilir (E425).
'  - Cozunurluk baseline: ilk saglikli deger registry TouchCalRes'e yazilir;
'    degisirse kalibrasyon gecersiz olabilecegi E425 ile loglanir.
'  - Kalibrasyon araci: servertool\Cal2.exe (yoksa Cal.exe) - kilit ekranindan
'    kilit acilmadan baslatilmak icin Form1 kullanir.
' =========================================================================
Imports System.IO
Imports System.Management
Imports Microsoft.Win32

Friend Module Dokunmatik
    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"
    Private _touchWmiCache As Integer = -1
    Private _sonResUyari As String = ""

    Public Function HancerDir() As String
        For Each kok As String In {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                   Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}
            If kok = "" Then Continue For
            Dim d As String = Path.Combine(kok, "Hancer BoardV1.0")
            If Directory.Exists(d) Then Return d
        Next
        Return ""
    End Function

    Public Function HancerKurulu() As Boolean
        Return HancerDir() <> ""
    End Function

    Public Function TouchServerYolu() As String
        Dim d As String = HancerDir()
        If d = "" Then Return ""
        Dim p As String = Path.Combine(d, "TouchServer.exe")
        Return If(File.Exists(p), p, "")
    End Function

    Public Function RunServerYolu() As String
        Dim d As String = HancerDir()
        If d = "" Then Return ""
        Dim p As String = Path.Combine(d, "RunServer.exe")
        Return If(File.Exists(p), p, "")
    End Function

    Public Function KalibrasyonAdaylari() As List(Of String)
        Dim liste As New List(Of String)()
        Dim d As String = HancerDir()
        If d = "" Then Return liste
        For Each ad As String In {"servertool\Cal2.exe", "servertool\Cal.exe"}
            Dim p As String = Path.Combine(d, ad)
            If File.Exists(p) Then liste.Add(p)
        Next
        Return liste
    End Function

    Public Function KalibrasyonYolu() As String
        Dim d As String = HancerDir()
        If d = "" Then Return ""
        For Each ad As String In {"servertool\Cal2.exe", "servertool\Cal.exe"}
            Dim p As String = Path.Combine(d, ad)
            If File.Exists(p) Then Return p
        Next
        Return ""
    End Function

    Private Function SurecVar(ad As String) As Boolean
        Dim ps As Process() = Nothing
        Try
            ps = Process.GetProcessesByName(ad)
            Return ps IsNot Nothing AndAlso ps.Length > 0
        Catch
            Return False
        Finally
            If ps IsNot Nothing Then
                For Each p As Process In ps
                    Try : p.Dispose() : Catch : End Try
                Next
            End If
        End Try
    End Function

    Private Function WmiTouchVar() As Boolean
        If _touchWmiCache >= 0 Then Return _touchWmiCache = 1
        Dim varMi As Boolean = False
        Try
            Using q As New ManagementObjectSearcher("SELECT Name, DeviceID FROM Win32_PnPEntity")
                Using col As ManagementObjectCollection = q.Get()
                    For Each mo As ManagementObject In col
                        Try
                            Dim ad As String = If(Convert.ToString(mo("Name")), "").ToLowerInvariant()
                            Dim did As String = If(Convert.ToString(mo("DeviceID")), "")
                            If (ad.Contains("dokunmatik") OrElse ad.Contains("touch")) AndAlso
                               did.StartsWith("HID\", StringComparison.OrdinalIgnoreCase) Then
                                varMi = True
                                Exit For
                            End If
                        Catch
                        Finally
                            Try : mo.Dispose() : Catch : End Try
                        End Try
                    Next
                End Using
            End Using
        Catch
        End Try
        _touchWmiCache = If(varMi, 1, 0)
        Return varMi
    End Function

    Public Function Saglik() As String
        Try
            If HancerDir() = "" Then Return "YOK"
            If Not SurecVar("TouchServer") Then Return "TSYOK"
            If Not WmiTouchVar() Then Return "HIDYOK"
            Return "OK"
        Catch
            Return "?"
        End Try
    End Function

    Private Function ConfigDeger(ad As String) As String
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey(CONFIG_PATH, False)
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue(ad)
                    If v IsNot Nothing Then Return Convert.ToString(v)
                End If
            End Using
        Catch
        End Try
        Return ""
    End Function

    Private Sub ConfigYaz(ad As String, deger As String)
        Try
            Using k As RegistryKey = Registry.LocalMachine.CreateSubKey(CONFIG_PATH)
                If k IsNot Nothing Then k.SetValue(ad, deger) : Return
            End Using
        Catch
        End Try
        Try
            Using k As RegistryKey = Registry.CurrentUser.CreateSubKey(CONFIG_PATH)
                If k IsNot Nothing Then k.SetValue(ad, deger)
            End Using
        Catch
        End Try
    End Sub

    Public Sub BaslangicKaydi()
        Try
            If ConfigDeger("TouchCalRes") = "" Then
                Dim b As Rectangle = Screen.PrimaryScreen.Bounds
                ConfigYaz("TouchCalRes", b.Width & "x" & b.Height)
            End If
        Catch
        End Try
    End Sub

    Public Sub BekciKontrol()
        Try
            Dim d As String = HancerDir()
            If d = "" Then Return
            If Not SurecVar("TouchServer") Then
                AgGuncelleme.HataKaydet("E425", "TouchServer calismiyor, yeniden baslatiliyor")
                Dim baslat As String = RunServerYolu()
                If baslat = "" Then baslat = TouchServerYolu()
                If baslat <> "" Then
                    Try
                        Process.Start(baslat)
                    Catch ex As Exception
                        AgGuncelleme.HataKaydet("E425", "TouchServer baslatilamadi: " & ex.Message)
                    End Try
                End If
            End If
            Dim b As Rectangle = Screen.PrimaryScreen.Bounds
            Dim cur As String = b.Width & "x" & b.Height
            Dim kayit As String = ConfigDeger("TouchCalRes")
            If kayit <> "" AndAlso kayit <> cur AndAlso _sonResUyari <> cur Then
                _sonResUyari = cur
                AgGuncelleme.HataKaydet("E425", "cozunurluk degisti (kayitli " & kayit & ", su an " & cur & ") kalibrasyon gecersiz olabilir")
            End If
        Catch
        End Try
    End Sub
End Module
