' =========================================================================
' TahtaAgent - Kurtarma ajani (recover + otomatik onarim).
' %ProgramFiles%\TahtaKilitAgent altinda yasar; ana program klasoru
' (AkilliTahtaKilit) silinse bile ayakta kalir.
' Iki gorevi var:
'  1) Controller'dan gelen komple kurulum paketini hedefe geri yukler (HIBIT:
'     taze dosya, surum kontrolsuz).
'  2) 30sn'de bir kritik dosyalari denetler; eksikse yerel stash.zip'ten
'     otomatik onarir (yedek.dat varsa ezilmez). Stash'i taze tutma kurali:
'     taze paketi kim alirsa stash'i o yeniler (app updater + ajan recover +
'     kur ilk kurulum). Stash hash'i registry'de, onarim oncesi dogrulanir.
' Protokol: tahta dinleyiciyle ayni JSON satir semasi, port 47821.
'   ping -> "agent vX + app:yok|vY + stash:yok|vZ" (imzasiz)
'   begin/chunk/end/abort -> imzali (HMAC-SHA256(TotpSecret), 120sn pencere)
' Kimlik: ayni okul secret'i (registry silinmedikce gecerli).
' =========================================================================
Imports System.IO
Imports System.IO.Compression
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports Microsoft.Win32

Module AgentMain
    Private Const PORT As Integer = 47821
    Private Const AGENT_VER As String = "1.1"
    Private Const APP_DIR_NAME As String = "AkilliTahtaKilit"
    Private Const MAIN_EXE As String = "Security-BackgroundService.exe"
    Private Const MAIN_DLL As String = "Security-BackgroundService.dll"
    Private Const WATCH_EXE As String = "keepalive.exe"
    Private Const WATCH_DLL As String = "keepalive.dll"
    Private Const STASH_ZIP As String = "stash.zip"
    ' Guncelleme bayragi: updater.bat basinda kurar, sonunda kaldirir.
    ' 10dk'dan eski bayrak olu sayilir (coken updater kilidi).
    Private Const FLAG_SURUYOR As String = "GuncellemeSuruyor"
    Private Const FLAG_BASLANGIC As String = "GuncellemeBaslangic"
    Private Const STASH_HASH As String = "StashSha256"
    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"

    ' Config HKLM'dedir (okuma HKLM -> HKCU yedeklidir).
    Private Function ConfigOku() As RegistryKey
        Try
            Dim k As RegistryKey = Registry.LocalMachine.OpenSubKey(CONFIG_PATH, False)
            If k IsNot Nothing Then Return k
        Catch
        End Try
        Try
            Return Registry.CurrentUser.OpenSubKey(CONFIG_PATH, False)
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ConfigYaz() As RegistryKey
        Try
            Return Registry.LocalMachine.CreateSubKey(CONFIG_PATH)
        Catch
        End Try
        Try
            Return Registry.CurrentUser.CreateSubKey(CONFIG_PATH)
        Catch
            Return Nothing
        End Try
    End Function

    Private _calisiyor As Boolean = True
    Private _dinleyici As TcpListener = Nothing
    Private _mesgul As Boolean = False
    Private ReadOnly _kapi As New Object()
    ' Yonnetimli kurulum surerken Denetle mudahale etmesin (SurecYasat diriltmesin).
    Private _uygulaniyor As Boolean = False

    Private _stgZip As String = ""
    Private _stgVer As String = ""
    Private _stgTotal As Long = 0
    Private _stgAlinan As Long = 0
    Private _stgSha As String = ""
    Private _stgIdx As Integer = 0
    Private _stgStream As FileStream = Nothing
    Private _stgBasladi As Boolean = False

    ' Tek-ornek kilidi: kur + Run + elle tiklama cift ajan birakmasin
    ' (cift dinleyici/repair yarisir). Moduk duzeyinde tutulur (GC toplamasin).
    Private _tekMutex As Threading.Mutex = Nothing

    Function Main() As Integer
        Try
            Dim sahip As Boolean = False
            _tekMutex = New Threading.Mutex(True, "Global\TahtaKilitAgentTek", sahip)
            If Not sahip Then Return 0
        Catch
            Return 0
        End Try
        AddHandler Console.CancelKeyPress, Sub() _calisiyor = False
        ' Varlik kaniti: agent.log her baslatmada satir alir (controller AGENT bolumu).
        AgentLog("E400", "ajan baslatildi v" & AGENT_VER)
        Dim t As New Threading.Thread(AddressOf DinleDongu)
        t.IsBackground = True
        t.Start()
        IzleDongu()
        Return 0
    End Function

    Private Function AgentKlasoru() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TahtaKilitAgent")
    End Function

    Private Function StashYolu() As String
        Return Path.Combine(AgentKlasoru(), STASH_ZIP)
    End Function

    Private Function AgentLogYolu() As String
        Return Path.Combine(AgentKlasoru(), "agent.log")
    End Function

    Private Sub AgentLog(kod As String, detay As String)
        Try
            File.AppendAllText(AgentLogYolu(),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|" & kod & "|" & detay & vbCrLf)
        Catch
        End Try
    End Sub

    ' 30sn izleme: eksik kritik dosya varsa stash'ten onar, olu surecleri kaldir.
    Private Sub IzleDongu()
        While _calisiyor
            Try
                Threading.Thread.Sleep(30000)
                If _calisiyor Then Denetle()
            Catch
            End Try
        End While
    End Sub

    Private Function GuncellemeSuruyorMu() As Boolean
        Try
            If _stgBasladi Then Return True
            Using k As RegistryKey = ConfigOku()
                If k Is Nothing Then Return False
                If Convert.ToInt32(k.GetValue(FLAG_SURUYOR, 0)) <> 1 Then Return False
                Dim bas As Long = 0
                Try
                    bas = Convert.ToInt64(k.GetValue(FLAG_BASLANGIC, 0))
                Catch
                End Try
                If DateTimeOffset.UtcNow.ToUnixTimeSeconds() - bas > 600 Then
                    ' Olu bayrak: coken updater kilidi; temizle, onarima devam et.
                    Try
                        Using w As RegistryKey = ConfigYaz()
                            If w IsNot Nothing Then
                                w.DeleteValue(FLAG_SURUYOR, False)
                                w.DeleteValue(FLAG_BASLANGIC, False)
                            End If
                        End Using
                    Catch
                    End Try
                    Return False
                End If
                Return True
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function StashDogrula() As Boolean
        Try
            Dim zp As String = StashYolu()
            If Not File.Exists(zp) Then Return False
            Dim beklenen As String = ""
            Using k As RegistryKey = ConfigOku()
                If k Is Nothing Then Return False
                Dim v As Object = k.GetValue(STASH_HASH)
                If v Is Nothing OrElse v.ToString() = "" Then Return False
                beklenen = v.ToString()
            End Using
            Using fs As FileStream = File.OpenRead(zp)
                Using sha As SHA256 = SHA256.Create()
                    Dim h As String = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                    Return h.Equals(beklenen, StringComparison.OrdinalIgnoreCase)
                End Using
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Sub StashYenile(zipYolu As String)
        Try
            Directory.CreateDirectory(AgentKlasoru())
            File.Copy(zipYolu, StashYolu(), True)
            Using fs As FileStream = File.OpenRead(StashYolu())
                Using sha As SHA256 = SHA256.Create()
                    Dim h As String = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                    Using k As RegistryKey = ConfigYaz()
                        If k IsNot Nothing Then k.SetValue(STASH_HASH, h)
                    End Using
                End Using
            End Using
        Catch
        End Try
    End Sub

    Private Function DosyaSaglam(yol As String) As Boolean
        Try
            Dim i As New FileInfo(yol)
            Return i.Exists AndAlso i.Length > 0
        Catch
            Return False
        End Try
    End Function

    Private Sub SurecYasat(ad As String, exeYolu As String)
        Try
            If Process.GetProcessesByName(ad).Length > 0 Then Exit Sub
            If Not DosyaSaglam(exeYolu) Then Exit Sub
            Dim psi As New ProcessStartInfo(exeYolu)
            psi.WorkingDirectory = Path.GetDirectoryName(exeYolu)
            psi.UseShellExecute = False
            Process.Start(psi)
        Catch
        End Try
    End Sub

    Private Sub Denetle()
        Try
            If _uygulaniyor Then Exit Sub
            If GuncellemeSuruyorMu() Then Exit Sub
            Dim hedef As String = HedefKlasor()
            Dim kritik As String() = {MAIN_EXE, MAIN_DLL, WATCH_EXE, WATCH_DLL, "version.txt"}
            Dim eksik As New List(Of String)()
            For Each ad As String In kritik
                If Not DosyaSaglam(Path.Combine(hedef, ad)) Then eksik.Add(ad)
            Next
            Dim yedekYok As Boolean = Not DosyaSaglam(Path.Combine(hedef, "yedek.dat"))
            If eksik.Count = 0 AndAlso Not yedekYok Then
                ' Dosyalar tamamsa sadece olu surecleri kaldir (calisani oldurme).
                SurecYasat("keepalive", Path.Combine(hedef, WATCH_EXE))
                SurecYasat("Security-BackgroundService", Path.Combine(hedef, MAIN_EXE))
                Exit Sub
            End If
            If Not StashDogrula() Then
                AgentLog("E415", "stash bozuk/eksik, otomatik onarim yok (controller recover gerekli)")
                Exit Sub
            End If
            Try
                Using z As IO.Compression.ZipArchive = IO.Compression.ZipFile.OpenRead(StashYolu())
                    For Each e As IO.Compression.ZipArchiveEntry In z.Entries
                        Dim ad As String = Path.GetFileName(e.FullName)
                        If ad = "" Then Continue For
                        If ad.Equals("yedek.dat", StringComparison.OrdinalIgnoreCase) AndAlso Not yedekYok Then Continue For
                        Dim dst As String = Path.Combine(hedef, ad)
                        Try
                            Directory.CreateDirectory(Path.GetDirectoryName(dst))
                            If Not DosyaSaglam(dst) Then e.ExtractToFile(dst, True)
                        Catch
                        End Try
                    Next
                End Using
            Catch ex As Exception
                AgentLog("E415", "stash acilamadi: " & ex.Message)
                Exit Sub
            End Try
            ' Surumu tazele (geri yuklenen version.txt neyse o gecerli).
            Try
                Dim vf As String = Path.Combine(hedef, "version.txt")
                If File.Exists(vf) Then
                    Using k As RegistryKey = ConfigYaz()
                        If k IsNot Nothing Then k.SetValue("AppVersion", File.ReadAllText(vf).Trim())
                    End Using
                End If
            Catch
            End Try
            AgentLog("E413", "otomatik onarim: " & String.Join(",", eksik) & If(yedekYok, "+yedek.dat", ""))
            SurecYasat("keepalive", Path.Combine(hedef, WATCH_EXE))
            SurecYasat("Security-BackgroundService", Path.Combine(hedef, MAIN_EXE))
        Catch
        End Try
    End Sub

    Private Function HedefKlasor() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), APP_DIR_NAME)
    End Function

    Private Function StagingDir() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "agent-update")
    End Function

    Private Sub DinleDongu()
        Try
            _dinleyici = New TcpListener(IPAddress.Any, PORT)
            _dinleyici.Start()
        Catch
            Exit Sub
        End Try
        While _calisiyor
            Try
                Dim c As TcpClient = _dinleyici.AcceptTcpClient()
                Try
                    IstemciIsle(c)
                Catch
                Finally
                    Try
                        c.Close()
                    Catch
                    End Try
                End Try
            Catch
                Threading.Thread.Sleep(500)
            End Try
        End While
        Try
            _dinleyici.Stop()
        Catch
        End Try
    End Sub

    Private Sub IstemciIsle(c As TcpClient)
        Try
            Using s As NetworkStream = c.GetStream()
                s.ReadTimeout = 60000
                s.WriteTimeout = 10000
                Using rd As New StreamReader(s, Encoding.UTF8),
                      wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True}
                    While True
                        Dim satir As String = Nothing
                        Try
                            satir = rd.ReadLine()
                        Catch
                            Exit While
                        End Try
                        If satir Is Nothing Then Exit While
                        wr.WriteLine(KomutIsle(satir.Trim()))
                    End While
                End Using
            End Using
        Finally
            ' "end" gondermeden kopan istemcide yarim transfer kilidi birakma.
            If _stgBasladi Then
                Try
                    Iptal()
                Catch
                End Try
                Acik(False)
            End If
        End Try
    End Sub

    Private Function Yanit(ok As Boolean, msg As String) As String
        Return JsonSerializer.Serialize(New Dictionary(Of String, Object) From {{"ok", ok}, {"msg", msg}})
    End Function

    Private Function KomutIsle(satir As String) As String
        Dim doc As JsonDocument = Nothing
        Try
            doc = JsonDocument.Parse(satir)
        Catch
            Return Yanit(False, "Bozuk JSON")
        End Try
        Using doc
            Dim root As JsonElement = doc.RootElement
            Dim cmd As String = ""
            Try
                cmd = root.GetProperty("cmd").GetString()
            Catch
                Return Yanit(False, "cmd yok")
            End Try
            Select Case cmd.ToLowerInvariant()
                Case "ping"
                    Return Yanit(True, "agent v" & AGENT_VER & " + app:" & KuruluSurum() & " + stash:" & StashSurumu())
                Case "begin"
                    Return Basla(root)
                Case "chunk"
                    Return Parca(root)
                Case "end"
                    Return Bitir()
                Case "abort"
                    Iptal()
                    SyncLock _kapi
                        _mesgul = False
                    End SyncLock
                    Return Yanit(True, "Iptal")
                Case "applyupdate"
                    Return DevralUygula(root, False)
                Case Else
                    Return Yanit(False, "Bilinmeyen komut")
            End Select
        End Using
    End Function

    Private Function StashSurumu() As String
        Try
            Dim zp As String = StashYolu()
            If Not File.Exists(zp) Then Return "yok"
            Using z As IO.Compression.ZipArchive = IO.Compression.ZipFile.OpenRead(zp)
                For Each e As IO.Compression.ZipArchiveEntry In z.Entries
                    If e.Name.Equals("version.txt", StringComparison.OrdinalIgnoreCase) Then
                        Using sr As New StreamReader(e.Open())
                            Dim v As String = sr.ReadToEnd().Trim()
                            If v <> "" Then Return "v" & v
                        End Using
                    End If
                Next
            End Using
        Catch
        End Try
        Return "yok"
    End Function

    Private Function KuruluSurum() As String
        Try
            Using k As RegistryKey = ConfigOku()
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue("AppVersion")
                    Dim exe As String = Path.Combine(HedefKlasor(), MAIN_EXE)
                    If v IsNot Nothing AndAlso v.ToString() <> "" AndAlso File.Exists(exe) Then Return "v" & v.ToString()
                End If
            End Using
        Catch
        End Try
        Return "yok"
    End Function

    Private Function StrEl(e As JsonElement, ad As String) As String
        Try
            Return e.GetProperty(ad).GetString()
        Catch
            Return ""
        End Try
    End Function

    Private Function SecretBytes() As Byte()
        Try
            Using k As RegistryKey = ConfigOku()
                If k Is Nothing Then Return Nothing
                Dim v As Object = k.GetValue("TotpSecret")
                If v Is Nothing OrElse v.ToString() = "" Then Return Nothing
                Return Base32Coz(v.ToString().Trim().Replace(" ", "").ToUpperInvariant())
            End Using
        Catch
            Return Nothing
        End Try
    End Function

    Private Function Base32Coz(s As String) As Byte()
        Const ALPH As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        Dim clean As String = s.TrimEnd("="c)
        Dim out As New List(Of Byte)()
        Dim bits As Integer = 0, val As Integer = 0
        For Each ch As Char In clean
            Dim idx As Integer = ALPH.IndexOf(ch)
            If idx < 0 Then Throw New FormatException("Base32")
            val = (val << 5) Or idx
            bits += 5
            If bits >= 8 Then
                bits -= 8
                out.Add(CByte((val >> bits) And &HFF))
            End If
        Next
        Return out.ToArray()
    End Function

    Private Function ImzaDogrula(mesaj As String, ts As Long, auth As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(auth) Then Return False
            If Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts) > 120 Then Return False
            Dim sec As Byte() = SecretBytes()
            If sec Is Nothing OrElse sec.Length = 0 Then Return False
            Using h As New HMACSHA1(sec)
                Dim beklenen As String = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(mesaj))).Replace("-", "")
                Return beklenen.Equals(auth, StringComparison.OrdinalIgnoreCase)
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function Basla(root As JsonElement) As String
        SyncLock _kapi
            If _mesgul Then Return Yanit(False, "Baska islem suruyor")
            _mesgul = True
        End SyncLock
        Try
            Dim ver As String = StrEl(root, "version")
            Dim total As Long = 0
            Try
                total = root.GetProperty("total").GetInt64()
            Catch
            End Try
            Dim sha As String = StrEl(root, "sha")
            Dim ts As Long = 0
            Try
                ts = root.GetProperty("ts").GetInt64()
            Catch
            End Try
            Dim auth As String = StrEl(root, "auth")
            If String.IsNullOrWhiteSpace(ver) OrElse total <= 0 OrElse total > 256L * 1024 * 1024 Then
                Acik(False)
                Return Yanit(False, "Gecersiz baslangic")
            End If
            If Not ImzaDogrula(ver & "|" & total & "|" & sha & "|" & ts, ts, auth) Then
                Acik(False)
                Return Yanit(False, "Imza gecersiz veya secret yok")
            End If
            Dim dir As String = StagingDir()
            Directory.CreateDirectory(dir)
            Iptal()
            _stgZip = Path.Combine(dir, "paket.zip")
            For i As Integer = 1 To 4
                Try
                    If File.Exists(_stgZip) Then File.Delete(_stgZip)
                    Exit For
                Catch
                    Threading.Thread.Sleep(1000)
                End Try
            Next
            Try
                _stgStream = New FileStream(_stgZip, FileMode.Create, FileAccess.Write, FileShare.None)
            Catch ex2 As Exception
                AgentLog("E410", "staging acilamadi: " & ex2.Message)
                Acik(False)
                Return Yanit(False, "Staging acilamadi")
            End Try
            _stgVer = ver
            _stgTotal = total
            _stgSha = sha
            _stgAlinan = 0
            _stgIdx = 0
            _stgBasladi = True
            Return Yanit(True, "Hazir (" & (total \ 1024) & " KB)")
        Catch ex As Exception
            Iptal()
            Acik(False)
            Return Yanit(False, "Hazirlanamadi: " & ex.Message)
        End Try
    End Function

    Private Sub Acik(b As Boolean)
        SyncLock _kapi
            _mesgul = b
        End SyncLock
    End Sub

    Private Function Parca(root As JsonElement) As String
        If Not _stgBasladi OrElse _stgStream Is Nothing Then Return Yanit(False, "Once begin gonderilmeli")
        Dim idx As Integer = -1
        Try
            idx = root.GetProperty("index").GetInt32()
        Catch
        End Try
        If idx <> _stgIdx Then Return Yanit(False, "Sira hatasi (beklenen " & _stgIdx & ")")
        Try
            Dim b As Byte() = Convert.FromBase64String(StrEl(root, "base64"))
            _stgStream.Write(b, 0, b.Length)
            _stgAlinan += b.Length
            _stgIdx += 1
            If _stgAlinan > _stgTotal Then
                Iptal()
                Acik(False)
                Return Yanit(False, "Boyut asimi")
            End If
            Return Yanit(True, (_stgAlinan * 100 \ _stgTotal) & "%")
        Catch ex As Exception
            Iptal()
            Acik(False)
            Return Yanit(False, "Parca yazilamadi: " & ex.Message)
        End Try
    End Function

    Private Function Bitir() As String
        If Not _stgBasladi OrElse _stgStream Is Nothing OrElse _stgZip = "" Then Return Yanit(False, "Aktif islem yok")
        Try
            _stgStream.Flush(True)
            _stgStream.Dispose()
            _stgStream = Nothing
            Dim info As New FileInfo(_stgZip)
            If info.Length <> _stgTotal Then
                Iptal()
                Acik(False)
                Return Yanit(False, "Boyut uyusmadi (" & info.Length & "/" & _stgTotal & ")")
            End If
            Dim hash As String
            Using fs As FileStream = File.OpenRead(_stgZip)
                Using sha As SHA256 = SHA256.Create()
                    hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                End Using
            End Using
            If Not String.IsNullOrWhiteSpace(_stgSha) AndAlso Not hash.Equals(_stgSha, StringComparison.OrdinalIgnoreCase) Then
                Iptal()
                Acik(False)
                Return Yanit(False, "Hash uyusmadi, iptal")
            End If
            Dim ver As String = _stgVer
            Dim yol As String = _stgZip
            _stgBasladi = False
            _stgZip = ""
            ' Taze paket stash'i de yeniler (otomatik onarim bayatlamasin).
            StashYenile(yol)
            AgentLog("E412", "recover/kurtarma devralindi v" & ver)
            ' Basla _mesgul koymustu; devralma kendi kilidini alir, once bosalt.
            Acik(False)
            Dim r As String = DevralUygulaVer(ver, yol, _stgSha, True, HedefKlasor())
            Return r
        Catch ex As Exception
            Iptal()
            Acik(False)
            Return Yanit(False, "Tamamlanamadi: " & ex.Message)
        End Try
    End Function

    Private Sub Iptal()
        Try
            If _stgStream IsNot Nothing Then _stgStream.Dispose()
        Catch
        End Try
        _stgStream = Nothing
        Try
            If _stgZip <> "" AndAlso File.Exists(_stgZip) Then File.Delete(_stgZip)
        Catch
        End Try
        _stgBasladi = False
        _stgZip = ""
        _stgVer = ""
        _stgTotal = 0
        _stgAlinan = 0
        _stgSha = ""
        _stgIdx = 0
    End Sub

    ' --- YONETIMLI KURULUM (cmd/bat YOK) ---
    ' Uygulama (47820 push -> applyupdate) veya controller (47821 recover -> end)
    ' paketi buraya devreder. Istek hemen "devralindi" diye yanitlanir; kurulum
    ' arka plan isinde surer (oldur -> yedekle -> cikart -> yedek.dat koru ->
    ' surum/stash/Run -> baslat). Payload'daki taze ajan .yeni olarak bekler
    ' (kur etkinlestirir); calisan exe kilitli oldugu icin yerinde degismez.
    Private Function DevralUygula(root As JsonElement, tamir As Boolean) As String
        Try
            Dim ver As String = StrEl(root, "version")
            Dim zip As String = StrEl(root, "zip")
            Dim sha As String = StrEl(root, "sha")
            Dim ts As Long = 0
            Try
                ts = root.GetProperty("ts").GetInt64()
            Catch
            End Try
            Dim auth As String = StrEl(root, "auth")
            If String.IsNullOrWhiteSpace(ver) OrElse String.IsNullOrWhiteSpace(zip) Then Return Yanit(False, "Gecersiz istek")
            If Not ImzaDogrula("applyupdate|" & ver & "|" & sha & "|" & ts, ts, auth) Then
                AgentLog("E401", "applyupdate imza red v" & ver)
                Return Yanit(False, "Imza gecersiz veya secret yok")
            End If
            Dim hedef As String = StrEl(root, "hedef")
            If String.IsNullOrWhiteSpace(hedef) Then hedef = HedefKlasor()
            Return DevralUygulaVer(ver, zip, sha, tamir, hedef)
        Catch ex As Exception
            Return Yanit(False, "Islenemedi: " & ex.Message)
        End Try
    End Function

    Private Function DevralUygulaVer(ver As String, zipYolu As String, sha As String, tamir As Boolean, hedef As String) As String
        SyncLock _kapi
            If _mesgul OrElse _uygulaniyor Then Return Yanit(False, "Ajan mesgul, sonra tekrar deneyin")
            _mesgul = True
            _uygulaniyor = True
        End SyncLock
        If String.IsNullOrWhiteSpace(ver) OrElse String.IsNullOrWhiteSpace(zipYolu) OrElse Not File.Exists(zipYolu) Then
            _uygulaniyor = False
            Acik(False)
            Return Yanit(False, "Gecersiz paket")
        End If
        ' Hedefi guncelleyen soyluyor (uygulama kendi klasoru; recover standart kurulum).
        If String.IsNullOrWhiteSpace(hedef) OrElse Not Directory.Exists(hedef) Then
            _uygulaniyor = False
            Acik(False)
            Return Yanit(False, "Gecersiz hedef")
        End If
        Dim etiket As String = If(tamir, "E412", "E411")
        AgentLog(etiket, If(tamir, "recover", "guncelleme") & " devralindi v" & ver)
        ' Staging alanlari bosaltilir; DIKKAT Iptal cagirilamaz (zip'i siler).
        _stgBasladi = False
        _stgZip = ""
        _stgVer = ""
        _stgTotal = 0
        _stgAlinan = 0
        _stgSha = ""
        _stgIdx = 0
        Try
            If _stgStream IsNot Nothing Then _stgStream.Dispose()
        Catch
        End Try
        _stgStream = Nothing
        Dim t As New Threading.Thread(Sub() ArkaPlandaKur(zipYolu, ver, sha, tamir, hedef))
        t.IsBackground = True
        t.Start()
        Return Yanit(True, If(tamir, "Kurtarma", "Guncelleme") & " v" & ver & " devralindi, uygulaniyor (~1 dk)")
    End Function

    Private Sub ArkaPlandaKur(zipYolu As String, ver As String, sha As String, tamir As Boolean, hedef As String)
        Dim etiket As String = If(tamir, "E412", "E411")
        Try
            AgentLog(etiket, "yonetimli kur basladi v" & ver)
            UpdateLog("[" & DateTime.Now.ToString("ddd dd.MM.yyyy HH:mm:ss") & "] yonetimli kur basladi v" & ver)
            Try
                Using k As RegistryKey = ConfigYaz()
                    If k IsNot Nothing Then
                        k.SetValue(FLAG_SURUYOR, 1)
                        k.SetValue(FLAG_BASLANGIC, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    End If
                End Using
            Catch
            End Try
            Try
                Using fs As FileStream = File.OpenRead(zipYolu)
                    Using sh As SHA256 = SHA256.Create()
                        Dim h As String = BitConverter.ToString(sh.ComputeHash(fs)).Replace("-", "")
                        If Not String.IsNullOrWhiteSpace(sha) AndAlso Not h.Equals(sha, StringComparison.OrdinalIgnoreCase) Then
                            AgentLog("E410", "zip hash uyusmadi, vazgecildi")
                            BayrakTemizle()
                            _uygulaniyor = False
                            Acik(False)
                            Exit Sub
                        End If
                    End Using
                End Using
            Catch ex As Exception
                AgentLog("E410", "zip okunamadi: " & ex.Message)
                BayrakTemizle()
                _uygulaniyor = False
                Acik(False)
                Exit Sub
            End Try
            SurecOldur("keepalive")
            SurecOldur("Security-BackgroundService")
            ' Yedek, yazilabilir alana alinir: C:\Program Files kokune standart
            ' kullanici yazamaz (eski bat'ta YEDEK exit:4 ayni sebepti).
            Dim bak As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "backup-" & DateTime.Now.ToString("yyyyMMdd-HHmmss"))
            Try
                DizinKopyala(hedef, bak)
                AgentLog(etiket, "yedek alindi")
            Catch ex As Exception
                AgentLog(etiket, "UYARI yedek alinamadi: " & ex.Message)
            End Try
            Try
                Directory.CreateDirectory(hedef)
                IO.Compression.ZipFile.ExtractToDirectory(zipYolu, hedef, True)
                UpdateLog("EXTRACT tamam v" & ver)
            Catch ex As Exception
                AgentLog("E410", "EXTRACT basarisiz: " & ex.Message)
                BayrakTemizle()
                _uygulaniyor = False
                Acik(False)
                SurecYasat("keepalive", Path.Combine(hedef, WATCH_EXE))
                SurecYasat("Security-BackgroundService", Path.Combine(hedef, MAIN_EXE))
                Exit Sub
            End Try
            Try
                Dim yb As String = Path.Combine(bak, "yedek.dat")
                If File.Exists(yb) Then File.Copy(yb, Path.Combine(hedef, "yedek.dat"), True)
            Catch
            End Try
            ' Payload'daki taze ajani app klasorunde birakma; kur etkinlestirir.
            Try
                Dim pa As String = Path.Combine(hedef, "TahtaAgent.exe")
                If File.Exists(pa) Then
                    File.Copy(pa, Path.Combine(AgentKlasoru(), "TahtaAgent.yeni"), True)
                    File.Delete(pa)
                End If
            Catch
            End Try
            Try
                Using k As RegistryKey = ConfigYaz()
                    If k IsNot Nothing Then k.SetValue("AppVersion", ver)
                End Using
            Catch
            End Try
            StashYenile(zipYolu)
            RunEnsure(hedef)
            BayrakTemizle()
            Try
                If File.Exists(zipYolu) Then File.Delete(zipYolu)
            Catch
            End Try
            AgentLog(etiket, "kur tamam v" & ver & ", baslatiliyor")
            UpdateLog("RESTART v" & ver)
            YedekBudala()
            SurecYasat("keepalive", Path.Combine(hedef, WATCH_EXE))
            SurecYasat("Security-BackgroundService", Path.Combine(hedef, MAIN_EXE))
            _uygulaniyor = False
            Acik(False)
        Catch ex As Exception
            AgentLog("E410", "yonetimli kur hata: " & ex.Message)
            Try
                _uygulaniyor = False
                Acik(False)
            Catch
            End Try
        End Try
    End Sub

    Private Sub SurecOldur(ad As String)
        Try
            For Each p As Process In Process.GetProcessesByName(ad)
                Try
                    p.Kill()
                Catch
                End Try
            Next
            Dim bas As DateTime = DateTime.Now
            While DateTime.Now.Subtract(bas).TotalSeconds < 15
                If Process.GetProcessesByName(ad).Length = 0 Then Exit While
                Threading.Thread.Sleep(500)
            End While
        Catch
        End Try
    End Sub

    Private Sub DizinKopyala(src As String, dst As String)
        Directory.CreateDirectory(dst)
        For Each f As String In Directory.GetFiles(src)
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), True)
        Next
        For Each d As String In Directory.GetDirectories(src)
            DizinKopyala(d, Path.Combine(dst, Path.GetFileName(d)))
        Next
    End Sub

    Private Sub RunEnsure(hedef As String)
        ' kur yazar; eksikse en-iyi-gayret tamamla (yukseltmesiz basarisizsa sessiz).
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\Microsoft\Windows\CurrentVersion\Run", True)
                If k IsNot Nothing Then
                    If k.GetValue("AkilliTahtaKilit") Is Nothing Then k.SetValue("AkilliTahtaKilit", Path.Combine(hedef, MAIN_EXE))
                    If k.GetValue("AkilliTahtaKeepAlive") Is Nothing Then k.SetValue("AkilliTahtaKeepAlive", Path.Combine(hedef, WATCH_EXE))
                    If k.GetValue("AkilliTahtaAgent") Is Nothing Then k.SetValue("AkilliTahtaAgent", Path.Combine(AgentKlasoru(), "TahtaAgent.exe"))
                End If
            End Using
        Catch
        End Try
    End Sub

    Private Sub BayrakTemizle()
        Try
            Using k As RegistryKey = ConfigYaz()
                If k IsNot Nothing Then
                    k.DeleteValue(FLAG_SURUYOR, False)
                    k.DeleteValue(FLAG_BASLANGIC, False)
                End If
            End Using
        Catch
        End Try
    End Sub

    ' Eski yedekler birikmesin: en yeni 3 backup-* durur, gerisi silinir.
    Private Sub YedekBudala()
        Try
            Dim kok As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit")
            Dim dirs As New List(Of String)(Directory.GetDirectories(kok, "backup-*"))
            dirs.Sort()
            While dirs.Count > 3
                Try
                    Directory.Delete(dirs(0), True)
                Catch
                End Try
                dirs.RemoveAt(0)
            End While
        Catch
        End Try
    End Sub

    ' Controller log gorunumundeki UPDATE bolumu bayat kalmasin: app staging
    ' klasorundeki update.log'a kisa satirlar eklenir (bat donemi formati).
    Private Sub UpdateLog(msg As String)
        Try
            Dim dir As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "update")
            Directory.CreateDirectory(dir)
            Dim yol As String = Path.Combine(dir, "update.log")
            Try
                File.AppendAllText(yol, msg & vbCrLf)
            Catch ex As UnauthorizedAccessException
                ' Miras dosya baskasinin ACL'iyle kalmissa: sifirdan yaz.
                Try
                    File.Delete(yol)
                Catch
                End Try
                File.AppendAllText(yol, msg & vbCrLf)
            End Try
        Catch
        End Try
    End Sub
End Module
