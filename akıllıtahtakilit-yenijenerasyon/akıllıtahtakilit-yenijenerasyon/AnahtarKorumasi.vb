' =========================================================================
' AnahtarKorumasi.vb - TOTP secret + OpenWeather anahtarinin tahtanin
' KENDI yerel kayitlarindan otomatik korunmasi/kurtarilmasi.
' Amac: public release paketi anahtar TASIMAZ (gomulu degerler bos).
' Tahta guncellendikce anahtarlar ilk once registry'de kalici yazilir:
'   1) Registry'de deger yoksa ama gomulu/etkin deger varsa -> yaz.
'   2) O da yoksa (temiz build) eski yedeklerdeki dll'lerde ara:
'      ajan backup-* klasorleri + kur'un "<hedef>-eski-*" klasorleri.
'      - TOTP: XOR(0x5A)+Base64 gomulu sabit cozulup Base32 dogrulanir.
'      - Weather: tam 32 kucuk hex karakter token'i.
'      Tekil sonuc varsa registry'ye (TotpSecret / WeatherApiKey) yazilir.
'      Birden cok farkli aday varsa yazilmaz, sadece loglanir (E424).
' Cagrildigi yerler: acilis (Form1_Load) ve her guncelleme devrinden
' once (AgGuncelleme.Uygula). Anahtar degerleri HICBIR ZAMAN loglanmaz.
' =========================================================================
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports Microsoft.Win32

Friend Module AnahtarKorumasi
    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"
    Private _yapildi As Boolean = False
    Private ReadOnly _kapi As New Object()

    Private Function ConfigOkuDeger(ad As String) As String
        Try
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey(CONFIG_PATH, False)
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue(ad)
                    If v IsNot Nothing Then Return Convert.ToString(v)
                End If
            End Using
        Catch
        End Try
        Try
            Using k As RegistryKey = Registry.CurrentUser.OpenSubKey(CONFIG_PATH, False)
                If k IsNot Nothing Then
                    Dim v As Object = k.GetValue(ad)
                    If v IsNot Nothing Then Return Convert.ToString(v)
                End If
            End Using
        Catch
        End Try
        Return ""
    End Function

    Private Sub RegistryYaz(ad As String, deger As String)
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

    Public Sub Koru()
        SyncLock _kapi
            If _yapildi Then Exit Sub
            _yapildi = True
        End SyncLock
        Try
            Dim totpReg As String = ConfigOkuDeger("TotpSecret")
            Dim wxReg As String = ConfigOkuDeger("WeatherApiKey")
            Dim totpEksik As Boolean = totpReg = "" AndAlso GomuluSecret.EtkinBase32() = ""
            Dim wxEksik As Boolean = wxReg = "" AndAlso Form1.API_KEY = ""
            If totpReg = "" Then
                Dim etkin As String = GomuluSecret.EtkinBase32()
                If etkin <> "" Then
                    RegistryYaz("TotpSecret", etkin)
                    AgGuncelleme.HataKaydet("E424", "anahtar koruma: etkin TOTP secret registry'ye kalici yazildi")
                    totpEksik = False
                End If
            End If
            If wxReg = "" AndAlso Form1.API_KEY <> "" AndAlso Form1.API_KEY <> "YOUR_OPENWEATHERMAP_API_KEY" Then
                RegistryYaz("WeatherApiKey", Form1.API_KEY)
                AgGuncelleme.HataKaydet("E424", "anahtar koruma: OpenWeather anahtari registry'ye kalici yazildi")
                wxEksik = False
            End If
            If Not totpEksik AndAlso Not wxEksik Then Return
            ' Registry'de/gomulude yok: tahtanin eski yedek dll'lerinden kurtar.
            Dim bul As AnahtarBul = EskiYedeklerdeAra()
            If totpEksik AndAlso bul.TotpTekil <> "" Then
                RegistryYaz("TotpSecret", bul.TotpTekil)
                AgGuncelleme.HataKaydet("E424", "anahtar koruma: TOTP secret eski yedekten kurtarilip registry'ye yazildi")
            End If
            If wxEksik AndAlso bul.WeatherTekil <> "" Then
                RegistryYaz("WeatherApiKey", bul.WeatherTekil)
                AgGuncelleme.HataKaydet("E424", "anahtar koruma: OpenWeather anahtari eski yedekten kurtarilip registry'ye yazildi")
            End If
            If totpEksik AndAlso bul.TotpAdaySayisi > 1 Then
                AgGuncelleme.HataKaydet("E424", "anahtar koruma: TOTP icin " & bul.TotpAdaySayisi & " farkli aday bulundu, guvenlik icin yazilmadi")
            End If
            If wxEksik AndAlso bul.WeatherAdaySayisi > 1 Then
                AgGuncelleme.HataKaydet("E424", "anahtar koruma: Weather icin " & bul.WeatherAdaySayisi & " farkli aday bulundu, guvenlik icin yazilmadi")
            End If
        Catch ex As Exception
            Try
                AgGuncelleme.HataKaydet("E424", "anahtar koruma hatasi: " & ex.Message)
            Catch
            End Try
        End Try
    End Sub

    Public Sub KoruZorla()
        SyncLock _kapi
            _yapildi = False
        End SyncLock
        Koru()
    End Sub

    ' Hava durumu anahtari: once registry (tahtanin kendi kaydi), yoksa gomulu.
    Public Function WeatherApiKeyAl() As String
        Dim v As String = ConfigOkuDeger("WeatherApiKey")
        If v <> "" Then Return v
        Return Form1.API_KEY
    End Function

    Private Structure AnahtarBul
        Public TotpTekil As String
        Public WeatherTekil As String
        Public TotpAdaySayisi As Integer
        Public WeatherAdaySayisi As Integer
    End Structure

    Private Function EskiYedeklerdeAra() As AnahtarBul
        Dim sonuc As New AnahtarBul()
        Dim totpAday As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim wxAday As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim kokler As New List(Of String)()
        Try
            Dim pd As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit")
            If Directory.Exists(pd) Then
                For Each d As String In Directory.GetDirectories(pd, "backup-*")
                    kokler.Add(d)
                Next
            End If
        Catch
        End Try
        Try
            Dim exeDir As String = Application.StartupPath
            Dim ust As DirectoryInfo = Directory.GetParent(exeDir)
            If ust IsNot Nothing Then
                For Each d As String In Directory.GetDirectories(ust.FullName, Path.GetFileName(exeDir) & "-eski-*")
                    kokler.Add(d)
                Next
            End If
        Catch
        End Try
        Dim latin1 As Encoding = Encoding.GetEncoding("ISO-8859-1")
        For Each kok As String In kokler
            Dim dosyalar As String() = {}
            Try
                dosyalar = Directory.GetFiles(kok, "Security-BackgroundService.dll", SearchOption.AllDirectories)
            Catch
            End Try
            For Each f As String In dosyalar
                Try
                    TaramaYap(File.ReadAllBytes(f), latin1, totpAday, wxAday)
                Catch
                End Try
            Next
        Next
        sonuc.TotpAdaySayisi = totpAday.Count
        sonuc.WeatherAdaySayisi = wxAday.Count
        If totpAday.Count = 1 Then
            For Each t As String In totpAday : sonuc.TotpTekil = t : Next
        End If
        If wxAday.Count = 1 Then
            For Each w As String In wxAday : sonuc.WeatherTekil = w : Next
        End If
        Return sonuc
    End Function

    Private Sub TaramaYap(baytlar As Byte(), latin1 As Encoding, totpAday As HashSet(Of String), wxAday As HashSet(Of String))
        ' Latin1 tek-bayt esleme ile byte duzeyinde regex; UTF-16LE kosular
        ' ayrica Unicode'a cevrilerek degerlendirilir.
        Dim metin As String = latin1.GetString(baytlar)
        Dim adaylar As New List(Of String)()
        For Each m As Match In Regex.Matches(metin, "[\x20-\x7E]{8,}")
            adaylar.Add(m.Value)
        Next
        For Each m As Match In Regex.Matches(metin, "(?:[\x20-\x7E]\x00){8,}")
            Try
                adaylar.Add(Encoding.Unicode.GetString(latin1.GetBytes(m.Value)))
            Catch
            End Try
        Next
        For Each s0 As String In adaylar
            Dim s As String = s0.Trim()
            If Regex.IsMatch(s, "^[0-9a-f]{32}$") Then
                wxAday.Add(s)
                Continue For
            End If
            If s.Length < 24 OrElse s.Length > 64 OrElse (s.Length Mod 4) <> 0 Then Continue For
            If Not Regex.IsMatch(s, "^[A-Za-z0-9+/]+={0,2}$") Then Continue For
            Try
                Dim b As Byte() = Convert.FromBase64String(s)
                For i As Integer = 0 To b.Length - 1
                    b(i) = CByte(b(i) Xor &H5A)
                Next
                Dim cozum As String = Encoding.UTF8.GetString(b)
                If Regex.IsMatch(cozum, "^[A-Z2-7]{16,64}$") Then totpAday.Add(cozum)
            Catch
            End Try
        Next
    End Sub
End Module
