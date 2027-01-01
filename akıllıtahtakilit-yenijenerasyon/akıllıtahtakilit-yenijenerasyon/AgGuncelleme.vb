' =========================================================================
' AgGuncelleme.vb - Uzaktan guncelleme dinleyicisi (push modeli)
' ClassroomControl UpdateBegin/Chunk/End protokolu + updater.bat
' mantiginin akilli tahta uyarlamasi:
'  - Controller (ogretmen PC) TCP ile paket.zip gonderir (JSON satirlar).
'  - BEGIN'deki HMAC-SHA256 imzasi TotpSecret ile dogrulanir (imzasiz guncelleme yok).
'  - Boyut + SHA256 + surum karsilastirmasi gecer, updater.bat:
'    keepalive'yi ONCE oldurur, yedekler, paketi acar, yedek.dat'i korur,
'    Users:RX verir, ana programi baslatir, kendini siler.
' =========================================================================
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports Microsoft.Win32

Module AgGuncelleme
    Public Const GUNCELLEME_PORT As Integer = 47820
    Private Const CHUNK_MAX As Integer = 48 * 1024 ' ham bayt; base64 ~64KB/satir

    Private _dinleyici As TcpListener = Nothing
    Private _calisiyor As Boolean = False
    Private _mesgul As Boolean = False
    Private ReadOnly _kapi As New Object()

    Private _stgZip As String = ""
    Private _stgVer As String = ""
    Private _stgTotal As Long = 0
    Private _stgAlinan As Long = 0
    Private _stgSha As String = ""
    Private _stgIdx As Integer = 0
    Private _stgStream As FileStream = Nothing
    Private _stgBasladi As Boolean = False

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

    Public Sub Start()
        SyncLock _kapi
            If _calisiyor Then Exit Sub
            _calisiyor = True
        End SyncLock
        Dim t As New Threading.Thread(AddressOf DinleDongu)
        t.IsBackground = True
        t.Start()
    End Sub

    Public Sub [Stop]()
        SyncLock _kapi
            _calisiyor = False
        End SyncLock
        Try
            If _dinleyici IsNot Nothing Then _dinleyici.Stop()
        Catch
        End Try
    End Sub

    Private Sub DinleDongu()
        Try
            _dinleyici = New TcpListener(IPAddress.Any, GUNCELLEME_PORT)
            _dinleyici.Start()
        Catch
            Exit Sub
        End Try
        While True
            SyncLock _kapi
                If Not _calisiyor Then Exit While
            End SyncLock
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
        _dinleyici = Nothing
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
            ' "end" gondermeden kopan istemci (controller coktu / ag koptu) kilidi
            ' temizle; yoksa sonraki BEGIN "Baska guncelleme suruyor" ile bloklanir.
            ' Basarili Bitir zaten _stgBasladi=False yaptigi icin bu dal ona dokunmaz.
            If _stgBasladi Then
                Try
                    Iptal()
                Catch
                End Try
                AclSync(False)
            End If
        End Try
    End Sub

    Private Function Yanit(ok As Boolean, msg As String) As String
        Return JsonSerializer.Serialize(New Dictionary(Of String, Object) From {{"ok", ok}, {"msg", msg}})
    End Function

    Private Function YanitVeri(ok As Boolean, msg As String, satirlar As List(Of String)) As String
        Return JsonSerializer.Serialize(New Dictionary(Of String, Object) From {{"ok", ok}, {"msg", msg}, {"data", satirlar}})
    End Function

    ' Cihaz tespiti (controller listesi + ileride model-ozel fix'ler icin):
    ' model = BIOS ureticisi/urun adi; panel = monitor EDID (uretici kodu + urun).
    Private _cihazModel As String = Nothing
    Private _panelBilgi As String = Nothing

    Private Function GenelDegerMi(v As String) As Boolean
        If v Is Nothing Then Return True
        Dim s As String = v.Trim().ToLowerInvariant()
        If s = "" Then Return True
        For Each g As String In {"to be filled", "default string", "system product name", "not applicable", "unknown", "none", "n/a", "tbd", "referans", "o.e.m."}
            If s.Contains(g) Then Return True
        Next
        Return False
    End Function

    Private Function BiosDeger(ad As String) As String
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\DESCRIPTION\System\BIOS")
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue(ad)
                    If v IsNot Nothing Then Return Convert.ToString(v).Trim()
                End If
            End Using
        Catch
        End Try
        Return ""
    End Function

    Friend Function CihazModel() As String
        If _cihazModel IsNot Nothing Then Return _cihazModel
        Dim uretici As String = BiosDeger("SystemManufacturer")
        Dim urun As String = BiosDeger("SystemProductName")
        If GenelDegerMi(urun) Then urun = BiosDeger("BaseBoardProduct")
        If GenelDegerMi(urun) Then urun = BiosDeger("SystemVersion")
        If GenelDegerMi(uretici) Then uretici = ""
        If GenelDegerMi(urun) Then urun = ""
        If uretici <> "" AndAlso urun <> "" AndAlso Not urun.ToLowerInvariant().Contains(uretici.ToLowerInvariant()) Then
            _cihazModel = uretici & " " & urun
        Else
            _cihazModel = If(urun <> "", urun, uretici)
        End If
        Return _cihazModel
    End Function

    Friend Function PanelBilgi() As String
        If _panelBilgi IsNot Nothing Then Return _panelBilgi
        _panelBilgi = ""
        Try
            Using kok As RegistryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Enum\DISPLAY")
                If kok Is Nothing Then Return ""
                For Each alt As String In kok.GetSubKeyNames()
                    Using k1 As RegistryKey = kok.OpenSubKey(alt)
                        If k1 Is Nothing Then Continue For
                        For Each alt2 As String In k1.GetSubKeyNames()
                            Using k2 As RegistryKey = k1.OpenSubKey(alt2 & "\Device Parameters")
                                If k2 Is Nothing Then Continue For
                                Dim edid As Byte() = TryCast(k2.GetValue("EDID"), Byte())
                                If edid Is Nothing OrElse edid.Length < 128 Then Continue For
                                If Not (edid(0) = 0 AndAlso edid(1) = &HFF AndAlso edid(2) = &HFF AndAlso edid(3) = &HFF) Then Continue For
                                Dim b1 As Integer = edid(8), b2 As Integer = edid(9)
                                Dim kod As String = ChrW(64 + ((b1 >> 2) And 31)) & ChrW(64 + (((b1 And 3) << 3) Or (b2 >> 5))) & ChrW(64 + (b2 And 31))
                                Dim urunKod As Integer = edid(10) Or (edid(11) << 8)
                                Dim ad As String = ""
                                For Each off As Integer In {54, 72, 90, 108}
                                    If edid(off) = 0 AndAlso edid(off + 1) = 0 AndAlso edid(off + 2) = 0 AndAlso edid(off + 3) = &HFC Then
                                        Dim sb As New System.Text.StringBuilder()
                                        For j As Integer = off + 5 To off + 17
                                            Dim c As Byte = edid(j)
                                            If c = 0 OrElse c = &HA Then Exit For
                                            sb.Append(ChrW(c))
                                        Next
                                        ad = sb.ToString().Trim()
                                        Exit For
                                    End If
                                Next
                                _panelBilgi = kod & "-" & urunKod.ToString("X4") & If(ad <> "", " " & ad, "")
                                Return _panelBilgi
                            End Using
                        Next
                    End Using
                Next
            End Using
        Catch
        End Try
        Return _panelBilgi
    End Function

    Private Function PingYaniti() As String
        Return JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"ok", True}, {"msg", "v" & MevcutSurum()},
            {"model", CihazModel()}, {"panel", PanelBilgi()}, {"touch", Dokunmatik.Saglik()}})
    End Function

    ' Hata kodlari (controller teshisi icin, kilit.log'a "zaman|kod|detay" yazar):
    ' E100 hatali kod denemesi | E101 blokaj | E200 kapatma hatasi |
    ' E300 beklenmeyen hata | E310 rozet/kilit-soru hatasi |
    ' E401 imza/red | E410 guncelleme dogrulama hatasi | E411 guncelleme uygulandi |
    ' E420 uzaktan kilit/ac
    Private ReadOnly _logKapi As New Object()

    Public Sub HataKaydet(kod As String, detay As String)
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            SyncLock _logKapi
                File.AppendAllText(Path.Combine(exeDir, "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|" & kod & "|" & detay & vbCrLf)
            End SyncLock
        Catch
        End Try
    End Sub

    Private Function LogOku(limit As Integer) As List(Of String)
        Dim cikti As New List(Of String)()
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            ' Baslik satiri: surum zinciri tek bakista (version.txt + registry + exe tarihi)
            Dim vt As String = "?"
            Try
                Dim vf As String = Path.Combine(exeDir, "version.txt")
                If File.Exists(vf) Then vt = File.ReadAllText(vf).Trim()
            Catch
            End Try
            Dim rv As String = "?"
            Try
                Using k As RegistryKey = ConfigOku()
                    If k IsNot Nothing Then
                        Dim v As Object = k.GetValue("AppVersion")
                        If v IsNot Nothing AndAlso v.ToString() <> "" Then rv = v.ToString()
                    End If
                End Using
            Catch
            End Try
            Dim et As String = "?"
            Try
                et = File.GetLastWriteTime(Path.Combine(exeDir, "Security-BackgroundService.exe")).ToString("yyyy-MM-dd HH:mm")
            Catch
            End Try
            cikti.Add("INFO|version.txt=" & vt & "|AppVersion=" & rv & "|exe=" & et)
        Catch
        End Try
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            Dim p As String = Path.Combine(exeDir, "kilit.log")
            If File.Exists(p) Then
                Dim tum As String() = File.ReadAllLines(p)
                Dim bas As Integer = Math.Max(0, tum.Length - limit)
                For i As Integer = bas To tum.Length - 1
                    cikti.Add(tum(i))
                Next
            End If
        Catch
        End Try
        Try
            Dim up As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "update", "update.log")
            If File.Exists(up) Then
                Dim tum As String() = File.ReadAllLines(up)
                Dim bas As Integer = Math.Max(0, tum.Length - 30)
                For i As Integer = bas To tum.Length - 1
                    cikti.Add("UPDATE|" & tum(i))
                Next
            End If
        Catch
        End Try
        Try
            Dim ag As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TahtaKilitAgent", "agent.log")
            If File.Exists(ag) Then
                Dim tum As String() = File.ReadAllLines(ag)
                Dim bas As Integer = Math.Max(0, tum.Length - 20)
                For i As Integer = bas To tum.Length - 1
                    cikti.Add("AGENT|" & tum(i))
                Next
            End If
        Catch
        End Try
        Return cikti
    End Function

    Private Function LogKomut(root As JsonElement) As String
        Dim ts As Long = 0
        Try
            ts = root.GetProperty("ts").GetInt64()
        Catch
        End Try
        Dim limit As Integer = 100
        Try
            limit = root.GetProperty("limit").GetInt32()
        Catch
        End Try
        If limit <= 0 Then limit = 100
        If limit > 500 Then limit = 500
        Dim auth As String = StrEl(root, "auth")
        If Not IslemImzaDogrula("logs", ts, auth) Then
            HataKaydet("E401", "logs imza red")
            Return Yanit(False, "Imza gecersiz veya secret yok")
        End If
        Return YanitVeri(True, "Tamam", LogOku(limit))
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
                    Return PingYaniti()
                Case "status"
                    Return Yanit(True, If(Form1.SonKilitDurumuAcik, "acik", "kilitli"))
                Case "logs"
                    Return LogKomut(root)
                Case "clearlogs"
                    Return LogTemizle(root)
                Case "lock"
                    Return KilitKomut(root, True)
                Case "unlock"
                    Return KilitKomut(root, False)
                Case "begin"
                    Return Basla(root)
                Case "chunk"
                    Return Parca(root)
                Case "end"
                    Return Bitir()
                Case "abort"
                    Iptal()
                    Return Yanit(True, "Iptal")
                Case "duyuru"
                    Return DuyuruKomut(root)
                Case "secret"
                    Return SecretKomut(root)
                Case Else
                    Return Yanit(False, "Bilinmeyen komut")
            End Select
        End Using
    End Function

    ' Duyuru yalnizca controller push ile gelir (registry "Duyuru" + "DuyuruBitis").
    ' sureDk yoksa eski format (suresiz) kabul edilir.
    Private Function DuyuruKomut(root As JsonElement) As String
        Dim ts As Long = 0
        Try
            ts = root.GetProperty("ts").GetInt64()
        Catch
        End Try
        Dim metin As String = StrEl(root, "text")
        If metin Is Nothing Then metin = ""
        metin = metin.Trim()
        Dim dk As Integer = -1
        Dim dkVar As Boolean = False
        Try
            dk = root.GetProperty("sureDk").GetInt32()
            dkVar = True
        Catch
        End Try
        Dim gorselB64 As String = StrEl(root, "gorsel")
        If gorselB64 Is Nothing Then gorselB64 = ""
        Dim gorselAd As String = StrEl(root, "gorselAd")
        If gorselAd Is Nothing Then gorselAd = ""
        Dim gorselBayt As Byte() = Nothing
        Dim gorselSha As String = ""
        If gorselB64 <> "" Then
            Try
                gorselBayt = Convert.FromBase64String(gorselB64)
            Catch
                Return Yanit(False, "Gorsel cozulemedi")
            End Try
            If gorselBayt.Length > 3 * 1024 * 1024 Then Return Yanit(False, "Gorsel cok buyuk (en fazla 3MB)")
            Using sh As SHA256 = SHA256.Create()
                gorselSha = BitConverter.ToString(sh.ComputeHash(gorselBayt)).Replace("-", "")
            End Using
        End If
        Dim auth As String = StrEl(root, "auth")
        Dim mod_ As String = StrEl(root, "mod")
        If mod_ Is Nothing Then mod_ = ""
        mod_ = mod_.Trim().ToLowerInvariant()
        If mod_ <> "kilitlenince" AndAlso mod_ <> "kilitle" AndAlso mod_ <> "temizle" AndAlso mod_ <> "temizle-bekleyen" AndAlso mod_ <> "temizle-hepsi" Then mod_ = "hemen"
        Dim ok As Boolean = IslemImzaDogrula("duyuru|" & metin & "|" & dk & "|" & gorselSha & "|" & mod_, ts, auth)
        If Not ok Then
            ok = IslemImzaDogrula("duyuru|" & metin & "|" & dk & "|" & gorselSha, ts, auth)
        End If
        If Not ok AndAlso dkVar Then
            ok = IslemImzaDogrula("duyuru|" & metin & "|" & dk, ts, auth)
        End If
        If Not ok AndAlso Not dkVar Then
            ok = IslemImzaDogrula("duyuru|" & metin, ts, auth)
        End If
        If Not ok Then
            HataKaydet("E401", "duyuru imza red")
            Return Yanit(False, "Imza gecersiz veya secret yok")
        End If
        Dim suAnKilitli As Boolean = True
        Try
            Dim ff As Form1 = Form1.AnaOrnek
            ' SonKilitDurumuAcik = "kilit ACIK (acilmis/unlocked)". Kilitli olma durumu bunun tersi.
            If ff IsNot Nothing AndAlso Not ff.IsDisposed Then suAnKilitli = Not Form1.SonKilitDurumuAcik
        Catch
        End Try
        ' "kilitlenince": tahta ZATEN kilitliyse hemen goster; acikken bekleyen olarak sakla.
        Dim hemenGoster As Boolean = (mod_ = "kilitle") OrElse (mod_ = "hemen") OrElse (mod_ = "kilitlenince" AndAlso suAnKilitli)
        Dim gorselDosya As String = ""
        If gorselBayt IsNot Nothing Then
            Dim uz As String = ".png"
            Dim a As String = gorselAd.Trim().ToLowerInvariant()
            If a.EndsWith(".jpg") OrElse a.EndsWith(".jpeg") Then uz = ".jpg"
            Dim klasor As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "duyuru")
            Directory.CreateDirectory(klasor)
            For Each f As String In Directory.GetFiles(klasor, "duyuru.*")
                Try
                    File.Delete(f)
                Catch
                End Try
            Next
            File.WriteAllBytes(Path.Combine(klasor, "duyuru" & uz), gorselBayt)
            gorselDosya = "duyuru" & uz
        End If
        Try
            Using k As RegistryKey = ConfigYaz()
                If k IsNot Nothing Then
                    If metin = "" AndAlso gorselBayt Is Nothing Then
                        ' Hangi duyurular temizlenecek? (gösterilen / gösterilecek / hepsi)
                        Dim aktifTemizle As Boolean = (mod_ = "temizle") OrElse (mod_ = "temizle-hepsi")
                        Dim bekleyenTemizle As Boolean = (mod_ = "temizle-bekleyen") OrElse (mod_ = "temizle-hepsi")
                        ' Bilinmeyen/eski mod ile gelen bos duyuru: hepsini temizle.
                        If Not aktifTemizle AndAlso Not bekleyenTemizle Then
                            aktifTemizle = True
                            bekleyenTemizle = True
                        End If
                        If aktifTemizle Then
                            k.DeleteValue("Duyuru", False)
                            k.DeleteValue("DuyuruBitis", False)
                            k.DeleteValue("DuyuruGorsel", False)
                        End If
                        If bekleyenTemizle Then
                            k.DeleteValue("DuyuruBekleyen", False)
                            k.DeleteValue("DuyuruBekleyenSure", False)
                            k.DeleteValue("DuyuruBekleyenGorsel", False)
                        End If
                    ElseIf hemenGoster Then
                        k.SetValue("Duyuru", metin)
                        If dkVar AndAlso dk > 0 Then
                            k.SetValue("DuyuruBitis", DateTimeOffset.UtcNow.ToUnixTimeSeconds() + CLng(dk) * 60, RegistryValueKind.QWord)
                        Else
                            k.DeleteValue("DuyuruBitis", False)
                        End If
                        If gorselDosya <> "" Then k.SetValue("DuyuruGorsel", gorselDosya) Else k.DeleteValue("DuyuruGorsel", False)
                        k.DeleteValue("DuyuruBekleyen", False)
                        k.DeleteValue("DuyuruBekleyenSure", False)
                        k.DeleteValue("DuyuruBekleyenGorsel", False)
                    Else
                        k.SetValue("DuyuruBekleyen", metin)
                        If dkVar AndAlso dk > 0 Then
                            k.SetValue("DuyuruBekleyenSure", dk, RegistryValueKind.DWord)
                        Else
                            k.DeleteValue("DuyuruBekleyenSure", False)
                        End If
                        If gorselDosya <> "" Then k.SetValue("DuyuruBekleyenGorsel", gorselDosya) Else k.DeleteValue("DuyuruBekleyenGorsel", False)
                    End If
                End If
            End Using
        Catch
        End Try
        Try
            Dim f As Form1 = Form1.AnaOrnek
            If f IsNot Nothing AndAlso Not f.IsDisposed Then
                If mod_ = "kilitle" AndAlso Not suAnKilitli Then
                    f.BeginInvoke(New Action(AddressOf f.DisaridanKilitle))
                End If
                f.BeginInvoke(New Action(AddressOf f.DuyuruTazele))
                ' Tahta acikken "kilitlenince gosterilecek" duyuru geldiyse bilgi balonu.
                If Not hemenGoster AndAlso (metin <> "" OrElse gorselBayt IsNot Nothing) Then
                    f.BeginInvoke(New Action(AddressOf f.DuyuruBekleyenBalon))
                End If
            End If
        Catch
        End Try
        HataKaydet("E422", "duyuru alindi (" & metin.Length & " karakter" & If(dkVar AndAlso dk > 0, ", " & dk & " dk", "") & If(gorselBayt IsNot Nothing, ", gorsel", "") & ", " & mod_ & ")")
        If metin = "" AndAlso gorselBayt Is Nothing Then
            If mod_ = "temizle" Then Return Yanit(True, "Gösterilen duyurular temizlendi")
            If mod_ = "temizle-bekleyen" Then Return Yanit(True, "Gösterilecek duyurular temizlendi")
            If mod_ = "temizle-hepsi" Then Return Yanit(True, "Tüm duyurular temizlendi")
            Return Yanit(True, "Duyuru temizlendi")
        End If
        If Not hemenGoster Then Return Yanit(True, "Duyuru kilitlenince gosterilecek")
        Return Yanit(True, If(mod_ = "kilitle", "Tahta kilitlendi, duyuru gosteriliyor", "Duyuru alindi"))
    End Function

    ' Controller'dan yeni okul secret'i (TOTP + imza anahtari) gelir.
    ' Imza MEVCUT etkin secret ile dogrulanir; ancak dogruysa yeni anahtar
    ' yazilir. Boylece anahtari bilmeyen biri imza uretip degistiremez.
    Private Function SecretKomut(root As JsonElement) As String
        Dim ts As Long = 0
        Try
            ts = root.GetProperty("ts").GetInt64()
        Catch
        End Try
        Dim auth As String = StrEl(root, "auth")
        Dim yeni As String = StrEl(root, "newSecret").Trim().Replace(" ", "").ToUpperInvariant()
        If Not IslemImzaDogrula("secret|" & yeni, ts, auth) Then
            HataKaydet("E401", "secret imza red")
            Return Yanit(False, "Imza gecersiz veya secret yok")
        End If
        Try
            Dim b As Byte() = Base32Coz(yeni)
            If b Is Nothing OrElse b.Length < 10 Then Return Yanit(False, "Yeni secret cok kisa")
        Catch
            Return Yanit(False, "Gecersiz Base32")
        End Try
        Try
            Using k As RegistryKey = ConfigYaz()
                If k Is Nothing Then Return Yanit(False, "Registry yazilamadi")
                k.SetValue("TotpSecret", yeni)
                k.DeleteValue("TotpKapali", False)
            End Using
            HataKaydet("E420", "secret guncellendi (controller)")
            Return Yanit(True, "Secret guncellendi")
        Catch ex As Exception
            Return Yanit(False, "Kaydedilemedi: " & ex.Message)
        End Try
    End Function

    Private Function StrEl(e As JsonElement, ad As String) As String
        Try
            Return e.GetProperty(ad).GetString()
        Catch
            Return ""
        End Try
    End Function

    Private Function LogTemizle(root As JsonElement) As String
        Dim ts As Long = 0
        Try
            ts = root.GetProperty("ts").GetInt64()
        Catch
        End Try
        Dim auth As String = StrEl(root, "auth")
        If Not IslemImzaDogrula("clearlogs", ts, auth) Then
            HataKaydet("E401", "clearlogs imza red")
            Return Yanit(False, "Imza gecersiz veya secret yok")
        End If
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            Dim p As String = Path.Combine(exeDir, "kilit.log")
            Try
                If File.Exists(p) Then File.Delete(p)
            Catch
            End Try
            ' Temizlik denetlenebilsin: yeni dosya tek acilis satiriyle baslar.
            File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E000|log temizlendi (controller)" & vbCrLf)
            Return Yanit(True, "Log temizlendi")
        Catch ex As Exception
            Return Yanit(False, "Temizlenemedi: " & ex.Message)
        End Try
    End Function

    Private Function KilitKomut(root As JsonElement, kilitle As Boolean) As String
        Dim ts As Long = 0
        Try
            ts = root.GetProperty("ts").GetInt64()
        Catch
        End Try
        Dim auth As String = StrEl(root, "auth")
        Dim islem As String = If(kilitle, "lock", "unlock")
        If Not IslemImzaDogrula(islem, ts, auth) Then
            HataKaydet("E401", islem & " imza red")
            Return Yanit(False, "Imza gecersiz veya secret yok")
        End If
        Try
            Dim f As Form1 = Form1.AnaOrnek
            If f Is Nothing OrElse f.IsDisposed Then Return Yanit(False, "Form hazir degil")
            If kilitle Then
                f.BeginInvoke(New Action(AddressOf f.DisaridanKilitle))
            Else
                f.BeginInvoke(New Action(AddressOf f.DisaridanAc))
            End If
            HataKaydet("E420", "uzaktan " & If(kilitle, "kilitlendi", "acildi"))
            Return Yanit(True, If(kilitle, "Kilitleniyor", "Aciliyor"))
        Catch ex As Exception
            Return Yanit(False, "Calistirilamadi: " & ex.Message)
        End Try
    End Function

    Private Function IslemImzaDogrula(islem As String, ts As Long, auth As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(auth) Then Return False
            Dim fark As Long = Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts)
            If fark > 120 Then Return False ' tekrar-saldiri penceresi
            Dim sec As Byte() = TotpSecretBytes()
            If sec Is Nothing OrElse sec.Length = 0 Then Return False
            Dim veri As Byte() = Encoding.UTF8.GetBytes(islem & "|" & ts)
            Using h As New HMACSHA1(sec)
                Dim beklenen As String = BitConverter.ToString(h.ComputeHash(veri)).Replace("-", "")
                Return beklenen.Equals(auth, StringComparison.OrdinalIgnoreCase)
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function Basla(root As JsonElement) As String
        SyncLock _kapi
            If _mesgul Then Return Yanit(False, "Baska guncelleme suruyor")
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
                AclSync(False)
                Return Yanit(False, "Gecersiz baslangic")
            End If
            If Not ImzaDogrula(ver, total, sha, ts, auth) Then
                AclSync(False)
                HataKaydet("E401", "begin imza red v" & ver)
                Return Yanit(False, "Imza gecersiz veya secret yok")
            End If
            If Not SurumYeniMi(ver) Then
                AclSync(False)
                Return Yanit(True, "Zaten guncel (v" & MevcutSurum() & ")")
            End If
            Dim dir As String = StagingDir()
            Directory.CreateDirectory(dir)
            Iptal()
            _stgZip = Path.Combine(dir, "paket.zip")
            ' Create: eski/cokmus transfer artigi varsa uzerine yazar (CreateNew
            ' "Staging acilamadi"ya takiliyordu). Silme en-iyi-gayret, kilitliyse
            ' Create yine dener; olmadiysa sebebi loga yazilir.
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
                HataKaydet("E410", "staging acilamadi: " & ex2.Message)
                AclSync(False)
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
            AclSync(False)
            Return Yanit(False, "Hazirlanamadi: " & ex.Message)
        End Try
    End Function

    Private Sub AclSync(b As Boolean)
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
                AclSync(False)
                Return Yanit(False, "Boyut asimi")
            End If
            Return Yanit(True, (_stgAlinan * 100 \ _stgTotal) & "%")
        Catch ex As Exception
            Iptal()
            AclSync(False)
            Return Yanit(False, "Parca yazilamadi: " & ex.Message)
        End Try
    End Function

    Private Function Bitir() As String
        If Not _stgBasladi OrElse _stgStream Is Nothing OrElse _stgZip = "" Then Return Yanit(False, "Aktif guncelleme yok")
        Try
            _stgStream.Flush(True)
            _stgStream.Dispose()
            _stgStream = Nothing
            Dim info As New FileInfo(_stgZip)
            If info.Length <> _stgTotal Then
                Dim m As String = "Boyut uyusmadi (" & info.Length & "/" & _stgTotal & ")"
                HataKaydet("E410", m)
                Iptal()
                AclSync(False)
                Return Yanit(False, m)
            End If
            Dim hash As String
            Using fs As FileStream = File.OpenRead(_stgZip)
                Using sha As SHA256 = SHA256.Create()
                    hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                End Using
            End Using
            If Not String.IsNullOrWhiteSpace(_stgSha) AndAlso Not hash.Equals(_stgSha, StringComparison.OrdinalIgnoreCase) Then
                HataKaydet("E410", "hash uyusmadi v" & _stgVer)
                Iptal()
                AclSync(False)
                Return Yanit(False, "Hash uyusmadi, iptal")
            End If
            Dim ver As String = _stgVer
            Dim yol As String = _stgZip
            _stgBasladi = False
            _stgZip = ""
            HataKaydet("E411", "guncelleme uygulaniyor v" & ver)
            Dim r As String = Uygula(ver, yol, _stgSha)
            AclSync(False)
            Return r
        Catch ex As Exception
            Iptal()
            AclSync(False)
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

    Friend Function StagingDir() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "update")
    End Function

    Private Function MevcutSurum() As String
        Try
            Using k As RegistryKey = ConfigOku()
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue("AppVersion")
                    If v IsNot Nothing AndAlso v.ToString() <> "" Then Return v.ToString()
                End If
            End Using
        Catch
        End Try
        Return "0.0.0.0"
    End Function

    Friend Function SurumYeniMi(gelen As String) As Boolean
        Try
            Dim a As New Version(gelen.Trim().TrimStart("v"c, "V"c))
            Dim b As New Version(MevcutSurum().Trim().TrimStart("v"c, "V"c))
            Return a > b
        Catch
            Return True
        End Try
    End Function

    Private Function ImzaDogrula(ver As String, total As Long, sha As String, ts As Long, auth As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(auth) Then Return False
            Dim fark As Long = Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts)
            If fark > 120 Then Return False ' tekrar-saldiri penceresi
            Dim sec As Byte() = TotpSecretBytes()
            If sec Is Nothing OrElse sec.Length = 0 Then Return False
            Dim veri As Byte() = Encoding.UTF8.GetBytes(ver & "|" & total & "|" & sha & "|" & ts)
            Using h As New HMACSHA1(sec)
                Dim beklenen As String = BitConverter.ToString(h.ComputeHash(veri)).Replace("-", "")
                Return beklenen.Equals(auth, StringComparison.OrdinalIgnoreCase)
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function TotpSecretBytes() As Byte()
        Try
            ' Gomulu varsayilan + registry (controller/elle) override.
            Dim b32 As String = GomuluSecret.EtkinBase32()
            If String.IsNullOrWhiteSpace(b32) Then Return Nothing
            Return Base32Coz(b32.Trim().Replace(" ", "").ToUpperInvariant())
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

    ' Kurulumu ajana devreder (yonetimli kod; cmd/bat YOK). Ajan "devraldim"
    ' deyince TAMAM donulur ve app cekilir (dosyalari ajan degistirir).
    Friend Function Uygula(ver As String, zipYolu As String, sha As String) As String
        Dim hedef As String = ""
        Try
            hedef = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
        Catch
        End Try
        If String.IsNullOrEmpty(hedef) OrElse Not Directory.Exists(hedef) Then
            Return Yanit(False, "Hedef klasor bulunamadi")
        End If
        ' Kilit durumunu yeni ornege aktar (HKLM; taze ornek acilista okur).
        Try
            Using k As RegistryKey = ConfigYaz()
                If k IsNot Nothing Then k.SetValue("GuncellemeSonrasiAcik", If(Form1.SonKilitDurumuAcik, 1, 0))
            End Using
        Catch
        End Try
        Try
            AnahtarKorumasi.KoruZorla()
        Catch
        End Try
        HataKaydet("E411", "guncelleme devrediliyor v" & ver)
        Dim devir = AjanaDevret(ver, zipYolu, sha, hedef)
        If Not devir.ok Then
            HataKaydet("E410", "ajan devralmadi: " & devir.msg)
            AclSync(False)
            Return Yanit(False, "Ajan devralmadi (" & devir.msg & "), eski surum calisiyor")
        End If
        HataKaydet("E411", "ajan devraldi v" & ver & ": " & devir.msg)
        AclSync(False)
        Dim t As New Threading.Thread(Sub()
                                          Threading.Thread.Sleep(1500)
                                          Try
                                              Application.Exit()
                                          Catch
                                          End Try
                                      End Sub)
        t.IsBackground = True
        t.Start()
        Return Yanit(True, "Guncelleme v" & ver & " ajan tarafindan uygulaniyor (~1 dk), program yeniden baslatiliyor")
    End Function

    Private Function AjanaDevret(ver As String, zipYolu As String, sha As String, hedef As String) As (ok As Boolean, msg As String)
        Try
            Using c As New TcpClient()
                Dim ar As IAsyncResult = c.BeginConnect("127.0.0.1", 47821, Nothing, Nothing)
                If Not ar.AsyncWaitHandle.WaitOne(8000) Then Return (False, "Ajana baglanilamadi")
                Try
                    c.EndConnect(ar)
                Catch ex As Exception
                    Return (False, "Ajana baglanilamadi: " & ex.Message)
                End Try
                Using s As NetworkStream = c.GetStream()
                    s.ReadTimeout = 30000
                    s.WriteTimeout = 10000
                    Using wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True},
                          rd As New StreamReader(s, Encoding.UTF8)
                        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                        Dim sec As Byte() = TotpSecretBytes()
                        If sec Is Nothing OrElse sec.Length = 0 Then Return (False, "Secret yok")
                        Dim auth As String
                        Using h As New HMACSHA1(sec)
                            auth = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("applyupdate|" & ver & "|" & sha & "|" & ts))).Replace("-", "")
                        End Using
                        wr.WriteLine(JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
                            {"cmd", "applyupdate"}, {"version", ver}, {"zip", zipYolu},
                            {"sha", sha}, {"ts", ts}, {"auth", auth}, {"hedef", hedef}}))
                        Dim satir As String = Nothing
                        Try
                            satir = rd.ReadLine()
                        Catch ex As Exception
                            Return (False, "Ajan yanit vermedi: " & ex.Message)
                        End Try
                        If String.IsNullOrWhiteSpace(satir) Then Return (False, "Ajan baglantiyi kapatti")
                        Try
                            Using doc As JsonDocument = JsonDocument.Parse(satir)
                                Dim root As JsonElement = doc.RootElement
                                Dim ok As Boolean = False
                                Try
                                    ok = root.GetProperty("ok").GetBoolean()
                                Catch
                                End Try
                                Dim m As String = ""
                                Try
                                    m = root.GetProperty("msg").GetString()
                                Catch
                                End Try
                                Return (ok, m)
                            End Using
                        Catch
                            Return (False, "Ajan yaniti cozulemedi")
                        End Try
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Return (False, "Devredilemedi: " & ex.Message)
        End Try
    End Function
End Module
