' kur.exe - Akilli Tahta Kilit kurulum/guncelleme programi
' USB'den calistirilir: kur.exe [hedef-klasor]
' Varsayilan hedef: C:\AkilliTahtaKilit
' Beklenen USB duzeni:
'   kur.exe
'   payload\Security-BackgroundService.exe (+ dll, keepalive.*, yedek.dat, ...)
' NOT: yedek-dagitim/*.txt dosyalari payload'a KONULMAZ (duz metin kodlar tahtada durmaz).
Imports System.IO
Imports System.IO.Compression
Imports System.Diagnostics
Imports System.Net.Http
Imports System.Security.Principal
Imports System.Security.AccessControl
Imports Microsoft.Win32
Imports System.Windows.Forms
Imports System.Text.RegularExpressions

Module Program
    Private Const APP_NAME As String = "Security-BackgroundService"
    Private Const WATCHDOG_NAME As String = "keepalive"
    Private Const MAIN_EXE As String = "Security-BackgroundService.exe"
    Private Const WATCHDOG_EXE As String = "keepalive.exe"
    Private Const RUN_VALUE As String = "AkilliTahtaKilit"
    Private Const RUN_WATCHDOG As String = "AkilliTahtaKeepAlive"
    Private Const RUN_AGENT As String = "AkilliTahtaAgent"
    Private Const AGENT_EXE As String = "TahtaAgent.exe"
    Private Const AGENT_DIR_NAME As String = "TahtaKilitAgent"
    Private Const SECRET_FILE As String = "totp-secret.txt"
    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"
    Private Const RUN_KEY As String = "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
    Private Const DESKTOP_RUNTIME_URL As String = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
    Private Const WEBVIEW2_URL As String = "https://go.microsoft.com/fwlink/p/?LinkId=2124704"
    Private Const WEBVIEW2_CLIENT_KEY As String = "SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"

    Private Function WebView2Ok() As Boolean
        Try
            Using base As RegistryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                Using k As RegistryKey = base.OpenSubKey("SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}")
                    If k IsNot Nothing AndAlso k.GetValue("pv") IsNot Nothing Then Return True
                End Using
            End Using
        Catch
        End Try
        Try
            Using base As RegistryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                Using k As RegistryKey = base.OpenSubKey(WEBVIEW2_CLIENT_KEY)
                    If k IsNot Nothing AndAlso k.GetValue("pv") IsNot Nothing Then Return True
                End Using
            End Using
        Catch
        End Try
        Return False
    End Function

    Private Sub EnsureWebView2()
        Log("WebView2 Runtime YOK, indiriliyor (PDF goruntuleme icin)...")
        Dim tmp As String = Path.Combine(Path.GetTempPath(), "MicrosoftEdgeWebview2Setup.exe")
        Try
            Using cli As New HttpClient()
                cli.Timeout = TimeSpan.FromMinutes(15)
                Using resp = cli.GetAsync(WEBVIEW2_URL).Result
                    resp.EnsureSuccessStatusCode()
                    Using fs As New FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)
                        resp.Content.CopyToAsync(fs).Wait()
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Log($"UYARI: WebView2 indirilemedi ({ex.Message}). PDF kilit ekraninda gosterilemez, kaydetme calisir.")
            Return
        End Try
        Log("WebView2 kuruluyor (sessiz)...")
        Try
            Using p As Process = Process.Start(tmp, "/silent /install")
                p.WaitForExit(180000)
            End Using
        Catch ex As Exception
            Log($"UYARI: WebView2 kurulamadi ({ex.Message}).")
            Return
        End Try
        For i As Integer = 1 To 12
            If WebView2Ok() Then
                Log("WebView2 Runtime kuruldu.")
                Return
            End If
            Threading.Thread.Sleep(5000)
        Next
        Log("UYARI: WebView2 dogrulanamadi (yeniden baslatma gerekebilir).")
    End Sub

    Private LogFile As String = ""

    ' GUI (KurForm) tarafindan atanir: her log satiri pencereye de yansir.
    Public LogEkle As Action(Of String) = Nothing
    Public SonucKodu As Integer = 0
    ' KurForm'daki metin kutusundan gelen secret (USB dosyasindan oncelikli).
    Public TotpOverride As String = ""

    Friend Function Log(msg As String) As Boolean
        Dim line As String = $"[{DateTime.Now:HH:mm:ss}] {msg}"
        Try
            If LogEkle IsNot Nothing Then LogEkle(line)
        Catch
        End Try
        Try
            If LogFile <> "" Then File.AppendAllText(LogFile, line & vbCrLf)
        Catch
        End Try
        Return True
    End Function

    Private Function IsAdmin() As Boolean
        Try
            Dim id As WindowsIdentity = WindowsIdentity.GetCurrent()
            Dim pr As New WindowsPrincipal(id)
            Return pr.IsInRole(WindowsBuiltInRole.Administrator)
        Catch
            Return False
        End Try
    End Function

    Private Function KillProc(name As String, timeoutSec As Integer) As Boolean
        Try
            Dim sw As Stopwatch = Stopwatch.StartNew()
            Do
                Dim ps As Process() = Process.GetProcessesByName(name)
                If ps.Length = 0 Then Return True
                For Each p As Process In ps
                    Try
                        p.Kill()
                    Catch
                    End Try
                Next
                Threading.Thread.Sleep(500)
                If sw.Elapsed.TotalSeconds > timeoutSec Then
                    Log($"UYARI: {name} kapanmadi, devam ediliyor.")
                    Return False
                End If
            Loop
        Catch ex As Exception
            Log($"UYARI: {name} durdurulurken hata: {ex.Message}")
            Return False
        End Try
    End Function

    Private Function DesktopRuntimeOk() As Boolean
        ' 1) Registry (HKLM): kurucu buraya yazar; 64-bit gorunumde ara
        Try
            Using base As RegistryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                Using k As RegistryKey = base.OpenSubKey("SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App")
                    If k IsNot Nothing Then
                        For Each vn As String In k.GetValueNames()
                            Dim v As String = Convert.ToString(k.GetValue(vn))
                            If v.StartsWith("10.", StringComparison.Ordinal) Then Return True
                        Next
                    End If
                End Using
            End Using
        Catch
        End Try
        ' 2) Kurulum klasoru: dotnet zaten PATH'te olmayabilir
        Try
            For Each kok As String In {"C:\Program Files\dotnet", "C:\Program Files (x86)\dotnet"}
                Dim dnr As String = Path.Combine(kok, "dotnet.exe")
                If File.Exists(dnr) Then
                    Dim psi2 As New ProcessStartInfo(dnr, "--list-runtimes")
                    psi2.RedirectStandardOutput = True
                    psi2.UseShellExecute = False
                    psi2.CreateNoWindow = True
                    Using p2 As Process = Process.Start(psi2)
                        Dim out2 As String = p2.StandardOutput.ReadToEnd()
                        p2.WaitForExit(10000)
                        For Each line As String In out2.Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                            If line.Contains("Microsoft.WindowsDesktop.App 10.") Then Return True
                        Next
                    End Using
                End If
            Next
        Catch
        End Try
        ' 3) PATH uzerinden dotnet
        Try
            Dim psi As New ProcessStartInfo("dotnet", "--list-runtimes")
            psi.RedirectStandardOutput = True
            psi.UseShellExecute = False
            psi.CreateNoWindow = True
            Using p As Process = Process.Start(psi)
                Dim out As String = p.StandardOutput.ReadToEnd()
                p.WaitForExit(10000)
                For Each line As String In out.Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                    If line.Contains("Microsoft.WindowsDesktop.App 10.") Then Return True
                Next
            End Using
        Catch
        End Try
        Return False
    End Function

    Private Function RuntimeBekleVeDogrula() As Boolean
        ' Kurucu ciktiktan sonra registry/dosya hemen tazelenmeyebilir:
        ' 2 dakikaya kadar 5sn araliklarla tekrar dene.
        For i As Integer = 1 To 24
            If DesktopRuntimeOk() Then Return True
            If i = 1 OrElse i Mod 6 = 0 Then Log($"Runtime dogrulanamadi, tekrar deneniyor ({i * 5}sn)...")
            Threading.Thread.Sleep(5000)
        Next
        Return DesktopRuntimeOk()
    End Function

    Private Function EnsureRuntime() As Boolean
        If DesktopRuntimeOk() Then
            Log(".NET 10 Desktop Runtime bulundu.")
            Return True
        End If
        Log(".NET 10 Desktop Runtime YOK, indiriliyor...")
        Dim tmp As String = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-10.exe")
        Try
            Using cli As New HttpClient()
                cli.Timeout = TimeSpan.FromMinutes(10)
                Using resp = cli.GetAsync(DESKTOP_RUNTIME_URL).Result
                    resp.EnsureSuccessStatusCode()
                    Using fs As New FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)
                        resp.Content.CopyToAsync(fs).Wait()
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Log($"HATA: Runtime indirilemedi ({ex.Message}). Internet yoksa offline kurun, sonra tekrar deneyin.")
            Return False
        End Try
        Log("Runtime kuruluyor (sessiz, birkaç dakika sürebilir)...")
        Try
            Using p As Process = Process.Start(tmp, "/install /quiet /norestart")
                p.WaitForExit()
                If p.ExitCode = 3010 Then Log("Kurulum tamamlandi, yeniden baslatma gerekiyor (simdi degil).")
                If p.ExitCode <> 0 AndAlso p.ExitCode <> 3010 Then
                    Log($"HATA: Runtime kurucusu cikis kodu {p.ExitCode}.")
                    Return False
                End If
            End Using
        Catch ex As Exception
            Log($"HATA: Runtime kurulamadi: {ex.Message}")
            Return False
        End Try
        Log("Kurucu cikti, dogrulama bekleniyor (registry/dosya gecikebilir)...")
        If Not RuntimeBekleVeDogrula() Then
            Log("HATA: Kurulum sonrasi Runtime bulunamadi. Bilgisayari yeniden baslatip tekrar deneyin.")
            Return False
        End If
        Log(".NET 10 Desktop Runtime kuruldu.")
        Return True
    End Function

    Friend Function Base32Ok(s As String) As Boolean
        Const ALPH As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        If s Is Nothing Then Return False
        Dim clean As String = s.TrimEnd("="c)
        If clean.Length < 16 Then Return False
        For Each ch As Char In clean
            If ALPH.IndexOf(ch) < 0 Then Return False
        Next
        Return (clean.Length * 5 \ 8) >= 10
    End Function

    Friend Function RegistryTotpOku() As String
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey(CONFIG_PATH, False)
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue("TotpSecret")
                    If v IsNot Nothing AndAlso Convert.ToString(v).Trim() <> "" Then Return Convert.ToString(v).Trim()
                End If
            End Using
        Catch
        End Try
        Try
            Using k As RegistryKey = Registry.CurrentUser.OpenSubKey(CONFIG_PATH, False)
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue("TotpSecret")
                    If v IsNot Nothing Then Return Convert.ToString(v).Trim()
                End If
            End Using
        Catch
        End Try
        Return ""
    End Function

    Friend Function TotpSecretOku(usbDir As String) As String
        Dim p As String = Path.Combine(usbDir, "payload", SECRET_FILE)
        If Not File.Exists(p) Then p = Path.Combine(usbDir, SECRET_FILE)
        If Not File.Exists(p) Then Return ""
        Try
            Return File.ReadAllText(p).Trim().Replace(" ", "").Replace(vbCrLf, "").Replace(vbLf, "").ToUpperInvariant()
        Catch
            Return ""
        End Try
    End Function

    ' Dokunmatik USB aygitinin uyku/guc tasarrufuyla dusmesini engelle:
    ' HID touch aygitlarinin VID&PID token'inden USB anahtarini bul, Device Parameters
    ' altina SelectiveSuspendEnabled=0 yaz. Bulunamazsa sessizce atlar.
    Private Function TouchSuspendKapat() As Integer
        Dim sayac As Integer = 0
        Try
            Using kok As RegistryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Enum\HID")
                If kok Is Nothing Then Return 0
                For Each devKey As String In kok.GetSubKeyNames()
                    Dim m As Match = Regex.Match(devKey, "VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}")
                    If Not m.Success Then Continue For
                    Dim dokunmatik As Boolean = False
                    Using dk As RegistryKey = kok.OpenSubKey(devKey)
                        If dk IsNot Nothing Then
                            For Each inst As String In dk.GetSubKeyNames()
                                Using ik As RegistryKey = dk.OpenSubKey(inst)
                                    If ik Is Nothing Then Continue For
                                    Dim dd As String = Convert.ToString(ik.GetValue("DeviceDesc")).ToLowerInvariant()
                                    If dd.Contains("dokunmatik") OrElse dd.Contains("touch") Then dokunmatik = True
                                End Using
                            Next
                        End If
                    End Using
                    If Not dokunmatik Then Continue For
                    Using usb As RegistryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Enum\USB")
                        If usb Is Nothing Then Continue For
                        For Each uk As String In usb.GetSubKeyNames()
                            If Not uk.StartsWith(m.Value, StringComparison.OrdinalIgnoreCase) Then Continue For
                            Try
                                Using dp As RegistryKey = usb.CreateSubKey(uk & "\Device Parameters")
                                    dp.SetValue("SelectiveSuspendEnabled", 0, RegistryValueKind.DWord)
                                End Using
                                sayac += 1
                            Catch
                            End Try
                        Next
                    End Using
                Next
            End Using
        Catch ex As Exception
            Log($"UYARI: Dokunmatik USB uyku korumasi uygulanamadi: {ex.Message}")
        End Try
        Return sayac
    End Function

    Private Function TryInstallSecret(usbDir As String) As Boolean
        If TotpOverride <> "" Then
            Dim so As String = TotpOverride.Trim().Replace(" ", "").Replace(vbCrLf, "").Replace(vbLf, "").ToUpperInvariant()
            If Base32Ok(so) Then
                Using k As RegistryKey = ConfigAnahtari()
                    k.SetValue("TotpSecret", so)
                End Using
                Log("TOTP secret sihirbazdan kuruldu.")
                Return True
            End If
            Log("UYARI: Sihirbazdaki TOTP secret gecersiz (Base32, en az 16 karakter); USB dosyasina donuluyor.")
        End If
        Dim p As String = Path.Combine(usbDir, "payload", SECRET_FILE)
        If Not File.Exists(p) Then p = Path.Combine(usbDir, SECRET_FILE)
        If Not File.Exists(p) Then
            Log("TOTP secret dosyasi yok, secret manuel girilecek (kilit ekrani -> TOTP KURULUMU).")
            Return False
        End If
        Try
            Dim s As String = File.ReadAllText(p).Trim().Replace(" ", "").Replace(vbCrLf, "").Replace(vbLf, "").ToUpperInvariant()
            If Not Base32Ok(s) Then
                Log($"HATA: {SECRET_FILE} gecersiz (Base32, en az 16 karakter). Manuel kurulum gerekli.")
                Return False
            End If
            Using k As RegistryKey = ConfigAnahtari()
                k.SetValue("TotpSecret", s)
            End Using
            Log("TOTP secret USB'den kuruldu.")
            Return True
        Catch ex As Exception
            Log($"HATA: Secret yazilamadi: {ex.Message}")
            Return False
        End Try
    End Function

    Private Sub CopyDir(src As String, dst As String)
        Directory.CreateDirectory(dst)
        For Each f As String In Directory.GetFiles(src)
            Dim name As String = Path.GetFileName(f)
            ' Secret duz metin olarak tahtaya KOPYALANMAZ (registry'e yazilir, is bitince silinir).
            If name.Equals(SECRET_FILE, StringComparison.OrdinalIgnoreCase) Then Continue For
            File.Copy(f, Path.Combine(dst, name), True)
        Next
        For Each d As String In Directory.GetDirectories(src)
            Dim name As String = Path.GetFileName(d)
            If name.Equals("yedek-dagitim", StringComparison.OrdinalIgnoreCase) Then Continue For
            CopyDir(d, Path.Combine(dst, name))
        Next
    End Sub

    ' Config HKLM'dedir: kur'u hangi admin calistirirsa calistirsin, tahta
    ' kullanicisi (ogrenci) ayni ayari okur. kur admin oldugu icin anahtari
    ' acar + Users'a yazma izni verir (updater/recover reg yazilari icin).
    Private Function ConfigAnahtari() As RegistryKey
        Dim k As RegistryKey = Registry.LocalMachine.CreateSubKey(CONFIG_PATH)
        Try
            Dim rs As RegistrySecurity = k.GetAccessControl()
            rs.AddAccessRule(New RegistryAccessRule(New SecurityIdentifier("S-1-5-32-545"),
                RegistryRights.ReadKey Or RegistryRights.SetValue Or RegistryRights.CreateSubKey,
                InheritanceFlags.ContainerInherit Or InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow))
            k.SetAccessControl(rs)
        Catch
        End Try
        Return k
    End Function

    ' Politika degisikligini Explorer'a duyur (oturum kapatmadan etkinlessin).
    Private Declare Auto Function SendMessageTimeout Lib "user32.dll" (
        ByVal hWnd As IntPtr, ByVal msg As UInteger, ByVal wParam As IntPtr,
        ByVal lParam As String, ByVal fuFlags As UInteger, ByVal uTimeout As UInteger,
        ByRef lpdwResult As IntPtr) As IntPtr

    Private Sub NotifyPolicyChange()
        Try
            Dim r As IntPtr = IntPtr.Zero
            SendMessageTimeout(New IntPtr(&HFFFF), &H1A, IntPtr.Zero, "Policy", &H2, 3000, r)
        Catch
        End Try
    End Sub

    Function Main(args As String()) As Integer
        Try
            LogFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kur-log.txt")
        Catch
        End Try
        If Not IsAdmin() Then
            Log("Yonetici yetkisi gerekli, yukseltilmis olarak yeniden baslatiliyor...")
            Try
                Dim psi As New ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName)
                psi.UseShellExecute = True
                psi.Verb = "runas"
                If args.Length > 0 Then psi.Arguments = """" & args(0) & """"
                Process.Start(psi)
            Catch
                Log("HATA: Yonetici onayi verilmedi. kur.exe'ye sag tik -> Yonetici olarak calistir.")
            End Try
            Return 1
        End If
        Dim varsayilanHedef As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AkilliTahtaKilit")
        If args.Length > 0 AndAlso Not String.IsNullOrWhiteSpace(args(0)) Then varsayilanHedef = args(0).Trim().Trim(""""c)
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        Application.Run(New KurForm(varsayilanHedef))
        Return SonucKodu
    End Function

    Friend Function KurulumuCalistir(target As String) As Integer
        Dim usbDir As String = AppDomain.CurrentDomain.BaseDirectory
        Dim payload As String = Path.Combine(usbDir, "payload")
        If Not File.Exists(Path.Combine(payload, MAIN_EXE)) Then
            Log($"HATA: payload bulunamadi: {payload}\{MAIN_EXE}")
            Log("USB duzeni: kur.exe yaninda 'payload' klasoru olmali.")
            Return 1
        End If

        Log("1/5 Eski surum durduruluyor...")
        KillProc("TahtaAgent", 15)
        KillProc(WATCHDOG_NAME, 15)
        KillProc(APP_NAME, 15)
        Threading.Thread.Sleep(1000)
        KillProc("TahtaAgent", 5)
        KillProc(WATCHDOG_NAME, 5)
        KillProc(APP_NAME, 5)

        Log("2/5 Bagimlilik kontrolu...")
        If Not EnsureRuntime() Then
            Return 1
        End If
        ' PDF goruntuleyici (WebView2) yoksa kur (Evergreen Standalone).
        ' Yoklugu olumcul degil: PDF yine alinir/kaydedilir, sadece kilit
        ' ekraninda gosterilemez.
        Try
            If Not WebView2Ok() Then EnsureWebView2()
        Catch ex As Exception
            Log($"UYARI: WebView2 kontrolu atlandi ({ex.Message}).")
        End Try

        Log("3/5 Dosyalar kopyalaniyor...")
        Try
            If Not File.Exists(Path.Combine(payload, "QRCoder.dll")) Then
                Log("UYARI: payload\QRCoder.dll yok. QR/kod olusturma calismayabilir, USB'yi yeniden hazirlayin.")
            End If
            If Not File.Exists(Path.Combine(payload, "LibVLCSharp.dll")) OrElse Not File.Exists(Path.Combine(payload, "LibVLCSharp.WinForms.dll")) Then
                Log("UYARI: payload\LibVLCSharp*.dll yok. Video oynatma devre disi kalacak.")
            End If
            If Not File.Exists(Path.Combine(payload, "Microsoft.Web.WebView2.Core.dll")) Then
                Log("UYARI: payload\Microsoft.Web.WebView2*.dll yok. PDF goruntuleme devre disi kalacak.")
            End If
            Dim backupYedek As String = Nothing
            If Directory.Exists(target) Then
                Dim bak As String = target & "-eski-" & DateTime.Now.ToString("yyyyMMdd-HHmmss")
                Directory.Move(target, bak)
                Log($"Eski surum yedeklendi: {bak}")
                Dim oldYedek As String = Path.Combine(bak, "yedek.dat")
                If File.Exists(oldYedek) Then backupYedek = oldYedek
            End If
            CopyDir(payload, target)
            If backupYedek IsNot Nothing Then
                ' Tahtada tuketilmis kodlar varsa sifirlanmasin: mevcut yedek.dat korunur.
                File.Copy(backupYedek, Path.Combine(target, "yedek.dat"), True)
                Log("Mevcut yedek.dat korundu (tuketilen kodlar sifirlanmadi).")
            End If
            ' Kurtarma ajani kullanici baglaminda calisir: klasore Users yazma
            ' izni ver ki klasor silinse bile ajan geri yazabilsin. (Kilitliyken
            ' ogrenci erisemez; silinirse recover geri getirir.)
            ' Ajan klasorune de ayni izin (stash.zip yazabilsin).
            For Each klasor In {target, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AGENT_DIR_NAME)}
                Try
                    Directory.CreateDirectory(klasor)
                    Dim psiAcl As New ProcessStartInfo("icacls", """" & klasor & """ /grant *S-1-5-32-545:(OI)(CI)M")
                    psiAcl.CreateNoWindow = True
                    psiAcl.UseShellExecute = False
                    Using pa As Process = Process.Start(psiAcl)
                        pa.WaitForExit(15000)
                    End Using
                Catch exAcl As Exception
                    Log($"UYARI: Klasor izni verilemedi ({klasor}): {exAcl.Message}")
                End Try
            Next
            Log("Klasor yazma izinleri (Users:Modify) verildi.")
        Catch ex As Exception
            Log($"HATA: Kopyalama basarisiz: {ex.Message}")
            Return 1
        End Try

        Log("4/5 Otomatik baslatma yaziliyor (uygulama + watchdog)...")
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey(RUN_KEY, True)
                k.SetValue(RUN_VALUE, Path.Combine(target, MAIN_EXE))
                k.SetValue(RUN_WATCHDOG, Path.Combine(target, WATCHDOG_EXE))
            End Using
        Catch ex As Exception
            Log($"UYARI: Otomatik baslatma yazilamadi: {ex.Message}")
        End Try

        ' NOT: Logon zamanlanmis gorevi DENENDI ve KALDIRILDI. Uygulama run anahtarindan
        ' ve logon'da cok erken (masaustu hazir olmadan) baslatilinca siyah ekranda
        ' kilitli kalma sorunu olusturdu. Acilis hizi bunun yerine StartupDelayInMSec=0
        ' ve uygulama ici optimizasyonlarla saglanir.
        Try
            Dim psiD As New ProcessStartInfo("schtasks", "/delete /tn ""AkilliTahtaKilitLogon"" /f")
            psiD.CreateNoWindow = True
            psiD.UseShellExecute = False
            Process.Start(psiD)
        Catch
        End Try

        Log("4a/5 Kurtarma ajani kuruluyor (ayri klasor, silinmeye dayanikli)...")
        Try
            Dim agentSrc As String = Path.Combine(usbDir, AGENT_EXE)
            If File.Exists(agentSrc) Then
                Dim agentDir As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AGENT_DIR_NAME)
                Directory.CreateDirectory(agentDir)
                File.Copy(agentSrc, Path.Combine(agentDir, AGENT_EXE), True)
                Using k As RegistryKey = Registry.LocalMachine.OpenSubKey(RUN_KEY, True)
                    k.SetValue(RUN_AGENT, Path.Combine(agentDir, AGENT_EXE))
                End Using
                Try
                    Process.Start(Path.Combine(agentDir, AGENT_EXE))
                Catch ex2 As Exception
                    Log($"UYARI: Ajan baslatilamadi: {ex2.Message}")
                End Try
                ' Ilk stash: payload ziplenip ajan klasorune konur + hash yazilir.
                ' Sonraki her guncelleme/recover stash'i tazeler.
                ' (Tekrar kurulumda eski stash silinip tazesi yazilir.)
                Try
                    Dim stashYolu As String = Path.Combine(agentDir, "stash.zip")
                    If File.Exists(stashYolu) Then File.Delete(stashYolu)
                    Using z As IO.Compression.ZipArchive = IO.Compression.ZipFile.Open(stashYolu, IO.Compression.ZipArchiveMode.Create)
                        For Each f As String In Directory.GetFiles(payload, "*", SearchOption.AllDirectories)
                            Dim rel As String = f.Substring(payload.Length).TrimStart(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, "/"c)
                            z.CreateEntryFromFile(f, rel)
                        Next
                    End Using
                    Using fs As FileStream = File.OpenRead(Path.Combine(agentDir, "stash.zip"))
                        Using sha As Security.Cryptography.SHA256 = Security.Cryptography.SHA256.Create()
                            Dim h As String = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                            Using k As RegistryKey = ConfigAnahtari()
                                k.SetValue("StashSha256", h)
                            End Using
                        End Using
                    End Using
                    Log("Ilk stash yazildi.")
                Catch ex3 As Exception
                    Log($"UYARI: Ilk stash yazilamadi: {ex3.Message}")
                End Try
                Log("Kurtarma ajani kuruldu.")
            Else
                Log("UYARI: USB'de " & AGENT_EXE & " yok, ajan kurulamadi (recover calismaz).")
            End If
        Catch ex As Exception
            Log($"UYARI: Ajan kurulumu basarisiz: {ex.Message}")
        End Try

        Log("4b/5 Surum ve guvenlik duvari kaydi...")
        Try
            Dim vf As String = Path.Combine(target, "version.txt")
            If File.Exists(vf) Then
                Using k As RegistryKey = ConfigAnahtari()
                    k.SetValue("AppVersion", File.ReadAllText(vf).Trim())
                End Using
                Log("Surum kaydedildi.")
            End If
        Catch ex As Exception
            Log($"UYARI: Surum yazilamadi: {ex.Message}")
        End Try
        Try
            Dim nTouch As Integer = TouchSuspendKapat()
            If nTouch > 0 Then
                Log($"Dokunmatik USB uyku korumasi uygulandi ({nTouch} aygit).")
            Else
                Log("Dokunmatik USB aygiti bulunamadi, uyku korumasi atlandi.")
            End If
        Catch ex As Exception
            Log($"UYARI: Dokunmatik uyku korumasi: {ex.Message}")
        End Try
        ' Bayat ACL'li update.log kalmissa sil (yeni log ogrenci yazabilsin).
        Try
            Dim eskiLog As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "update", "update.log")
            If File.Exists(eskiLog) Then File.Delete(eskiLog)
        Catch ex As Exception
            Log($"UYARI: Eski update.log silinemedi: {ex.Message}")
        End Try
        Try
            Dim psi As New ProcessStartInfo("netsh",
                "advfirewall firewall add rule name=""TahtaKilit Guncelleme"" dir=in action=allow protocol=TCP localport=47820")
            psi.CreateNoWindow = True
            psi.UseShellExecute = False
            Using p As Process = Process.Start(psi)
                p.WaitForExit(15000)
            End Using
            Log("Guvenlik duvari kuralı (47820/TCP gelen) eklendi.")
        Catch ex As Exception
            Log($"UYARI: Guvenlik duvari kurali eklenemedi ({ex.Message}). Uzaktan guncelleme icin 47820/TCP gelen izni elle acin.")
        End Try
        ' Dosya alma (telefon -> tahta, TCP 47822/HTTP): urlacl + firewall.
        ' HttpListener yukseltmesiz dinleyebilsin diye rezervasyon sart.
        Try
            Dim psiU As New ProcessStartInfo("netsh",
                "http add urlacl url=http://+:47822/u/ sddl=""D:(A;;GX;;;S-1-5-32-545)""")
            psiU.CreateNoWindow = True
            psiU.UseShellExecute = False
            Using pU As Process = Process.Start(psiU)
                pU.WaitForExit(15000)
            End Using
            Log("Dosya alma URL rezervasyonu eklendi (47822/u).")
        Catch ex As Exception
            Log($"UYARI: URL rezervasyonu eklenemedi ({ex.Message}). Telefonla dosya alma calismayabilir.")
        End Try
        Try
            Dim psiF As New ProcessStartInfo("netsh",
                "advfirewall firewall add rule name=""TahtaKilit Dosya Alma"" dir=in action=allow protocol=TCP localport=47822")
            psiF.CreateNoWindow = True
            psiF.UseShellExecute = False
            Using pF As Process = Process.Start(psiF)
                pF.WaitForExit(15000)
            End Using
            Log("Guvenlik duvari kuralı (47822/TCP gelen) eklendi.")
        Catch ex As Exception
            Log($"UYARI: Dosya alma guvenlik duvari kurali eklenemedi ({ex.Message}).")
        End Try
        Try
            Dim psi2 As New ProcessStartInfo("netsh",
                "advfirewall firewall add rule name=""TahtaKilit Kurtarma"" dir=in action=allow protocol=TCP localport=47821")
            psi2.CreateNoWindow = True
            psi2.UseShellExecute = False
            Using p2 As Process = Process.Start(psi2)
                p2.WaitForExit(15000)
            End Using
            Log("Guvenlik duvari kuralı (47821/TCP gelen) eklendi.")
        Catch ex As Exception
            Log($"UYARI: Kurtarma kurali eklenemedi ({ex.Message}).")
        End Try
        ' Defender dislamalari: imzasiz exe + updater bat kalibi karantinaya
        ' takilmisti (VM'de paket.zip + apply-update.bat sessizce silindi).
        ' kur yukseltilmis calisir, kendisi ekler; ucuncu-parti AV'ya elle verilir.
        Log("4a3/5 Defender dislamalari ekleniyor...")
        For Each dp As String In New String() {
            target,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AGENT_DIR_NAME),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit")}
            Try
                Dim psiD As New ProcessStartInfo("powershell",
                    "-NoProfile -Command ""Add-MpPreference -ExclusionPath '" & dp & "'""")
                psiD.CreateNoWindow = True
                psiD.UseShellExecute = False
                Using pD As Process = Process.Start(psiD)
                    pD.WaitForExit(30000)
                    If pD.ExitCode = 0 Then
                        Log("Dislama eklendi: " & dp)
                    Else
                        Log($"UYARI: Dislama eklenemedi ({dp}, exit {pD.ExitCode}). Defender'a elle dislama verin.")
                    End If
                End Using
            Catch ex As Exception
                Log($"UYARI: Dislama eklenemedi ({dp}): {ex.Message}")
            End Try
        Next
        ' Sanal masa kilidi (makine geneli; ClassroomClient VirtualDesktopPolicy
        ' ile ayni degerler). kur yukseltilmis oldugu icin HKLM'e yazabilir;
        ' kullanici kovalarini uygulama acilista kendi yazar.
        Log("4a4/5 Sanal masa kilidi yaziliyor (makine geneli)...")
        Try
            Using k As RegistryKey = Registry.LocalMachine.CreateSubKey("SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer")
                k.SetValue("NoDesktopCreation", 1, RegistryValueKind.DWord)
            End Using
            Using k As RegistryKey = Registry.LocalMachine.CreateSubKey("SOFTWARE\Policies\Microsoft\Windows\System")
                k.SetValue("EnableActivityFeed", 0, RegistryValueKind.DWord)
                k.SetValue("PublishUserActivities", 0, RegistryValueKind.DWord)
                k.SetValue("UploadUserActivities", 0, RegistryValueKind.DWord)
            End Using
            NotifyPolicyChange()
            Log("Sanal masa kilidi yazildi (makine).")
        Catch ex As Exception
            Log($"UYARI: Sanal masa kilidi yazilamadi: {ex.Message}")
        End Try

        Log("4b/5 TOTP secret kontrolu...")
        TryInstallSecret(usbDir)

        Log("5/5 Program otomatik baslatilmadi; sihirbazdan secim yapilacak (simdi baslat ve kilitle / sonraki acilista kilitle).")

        Log("Kurulum tamamlandi.")
        Return 0
    End Function
End Module
