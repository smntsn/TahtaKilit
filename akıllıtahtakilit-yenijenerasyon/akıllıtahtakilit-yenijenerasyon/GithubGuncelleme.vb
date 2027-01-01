' =========================================================================
' GithubGuncelleme.vb - GitHub Releases uzerinden sessiz otomatik
' guncelleme denetimi (repo PUBLIC olmalidir; kimlik/token gerekmez).
'  - Acilistan ILK_GECIKME_SN saniye sonra bir kez, sonra 6 saatte bir
'    reposunun "latest" release'ini sorgular.
'  - Release etiketi (surum) mevcut AppVersion'dan buyukse zip asset'i
'    indirir ve SHA-256 dogrular (asset digest veya SHA256SUMS.txt) ama
'    KURMAZ: paket hazir bekler, kilit ekraninin altinda "yeni surum
'    bulundu" banner'i cikar. Kullanici dokunup onay verirse
'    YukleneniUygula ayni hattan ajana devreder (Uygula -> applyupdate).
'    Daha once indirilmis paket hash'i tutarsa tekrar indirilmez.
'  - Kapatma: registry GithubGuncellemeKapali=1 (controller yazabilir).
'    DevMod=1 veya debugger bagliysa da atlanir.
'  - Ajana devir icin TOTP/imza secret'i gerekir; EtkinBase32 bos ise
'    indirme bile yapilmadan atlanir.
' =========================================================================
Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports Microsoft.Win32

Friend Module GithubGuncelleme
    Private Const REPO As String = "smntsn/TahtaKilit"
    Private Const ILK_GECIKME_SN As Integer = 45         ' acilistan ~45 sn sonra ilk kontrol
    Private Const TEKRAR_SAAT As Integer = 6              ' basarili kontrolde 6 saatte bir
    Private Const TEKRAR_HATA_SN As Integer = 300         ' basarisiz kontrolde 5 dk sonra tekrar
    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"

    Private _basladi As Boolean = False
    Private _calisiyor As Boolean = False
    Private ReadOnly _kapi As New Object()

    ' Indirilmis ama kullanici onayina bekleyen guncelleme (Form1 banner'i okur).
    Friend BekleyenVer As String = ""
    Friend BekleyenZip As String = ""
    Friend BekleyenSha As String = ""

    Friend ReadOnly Property HazirBekliyor() As Boolean
        Get
            Return BekleyenVer <> "" AndAlso BekleyenZip <> "" AndAlso File.Exists(BekleyenZip)
        End Get
    End Property

    Private Function DosyaSha256(yol As String) As String
        Try
            Using fs As New FileStream(yol, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using h As SHA256 = SHA256.Create()
                    Return BitConverter.ToString(h.ComputeHash(fs)).Replace("-", "").ToLowerInvariant()
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Friend Function YukleneniUygula() As Boolean
        If Not HazirBekliyor Then Return False
        Dim sonuc As String = AgGuncelleme.Uygula(BekleyenVer, BekleyenZip, BekleyenSha)
        Dim ok As Boolean = False
        Dim msg As String = sonuc
        Try
            Using d2 As JsonDocument = JsonDocument.Parse(sonuc)
                ok = d2.RootElement.GetProperty("ok").GetBoolean()
                msg = d2.RootElement.GetProperty("msg").GetString()
            End Using
        Catch
        End Try
        AgGuncelleme.HataKaydet("E424", "github devir sonucu ok=" & ok.ToString() & ": " & msg)
        Return ok
    End Function

    Public Sub Baslat()
        SyncLock _kapi
            If _basladi Then Exit Sub
            _basladi = True
        End SyncLock
        Dim t As New Threading.Thread(Sub()
                                          Threading.Thread.Sleep(ILK_GECIKME_SN * 1000)
                                          While True
                                              Dim basarili As Boolean = False
                                              Try
                                                  basarili = KontrolEtAsync().GetAwaiter().GetResult()
                                              Catch ex As Exception
                                                  Try
                                                      AgGuncelleme.HataKaydet("E424", "github kontrol hatasi: " & ex.GetType().Name & ": " & ex.Message)
                                                  Catch
                                                  End Try
                                              End Try
                                              Threading.Thread.Sleep(If(basarili, TEKRAR_SAAT * 3600 * 1000, TEKRAR_HATA_SN * 1000))
                                          End While
                                      End Sub)
        t.IsBackground = True
        t.Name = "GithubGuncelleme"
        t.Start()
    End Sub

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

    Private Async Function KontrolEtAsync() As Task(Of Boolean)
        SyncLock _kapi
            If _calisiyor Then Return True
            _calisiyor = True
        End SyncLock
        Dim client As HttpClient = Nothing
        Try
            If System.Diagnostics.Debugger.IsAttached Then Return True
            If ConfigDeger("GithubGuncellemeKapali") = "1" Then
                AgGuncelleme.HataKaydet("E424", "github guncelleme atlandi (GithubGuncellemeKapali=1)")
                Return True
            End If
            If ConfigDeger("DevMod") = "1" Then Return True
            If String.IsNullOrWhiteSpace(GomuluSecret.EtkinBase32()) Then
                AgGuncelleme.HataKaydet("E424", "github guncelleme atlandi (secret yok, ajana devredilemez)")
                Return False
            End If

            client = New HttpClient()
            client.Timeout = TimeSpan.FromMinutes(30)
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "TahtaKilit-Updater")
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json")
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28")

            Dim apiUrl As String = "https://api.github.com/repos/" & REPO & "/releases/latest"
            Using resp = Await client.GetAsync(apiUrl)
                If resp.StatusCode = Net.HttpStatusCode.NotFound Then
                    AgGuncelleme.HataKaydet("E424", "github: release yok (404)")
                    Return False
                End If
                If Not resp.IsSuccessStatusCode Then
                    AgGuncelleme.HataKaydet("E424", "github: api yaniti " & CInt(resp.StatusCode) & " " & resp.StatusCode.ToString())
                    Return False
                End If
                Dim json As String = Await resp.Content.ReadAsStringAsync()
                Dim tagVer As String = ""
                Dim zipAd As String = "", zipUrl As String = "", zipDigest As String = ""
                Dim sumsUrl As String = ""
                Using doc As JsonDocument = JsonDocument.Parse(json)
                    Dim root As JsonElement = doc.RootElement
                    Try
                        tagVer = root.GetProperty("tag_name").GetString()
                    Catch
                    End Try
                    If String.IsNullOrWhiteSpace(tagVer) Then
                        AgGuncelleme.HataKaydet("E424", "github: tag_name yok")
                        Return False
                    End If
                    tagVer = tagVer.Trim().TrimStart("v"c, "V"c)
                    Try
                        For Each a As JsonElement In root.GetProperty("assets").EnumerateArray()
                            Dim ad As String = "", url As String = "", dg As String = ""
                            Try : ad = a.GetProperty("name").GetString() : Catch : End Try
                            Try : url = a.GetProperty("browser_download_url").GetString() : Catch : End Try
                            Try : dg = a.GetProperty("digest").GetString() : Catch : End Try
                            If ad = "" OrElse url = "" Then Continue For
                            If ad.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then
                                sumsUrl = url
                            ElseIf ad.ToLowerInvariant().EndsWith(".zip") AndAlso zipUrl = "" Then
                                zipAd = ad : zipUrl = url : zipDigest = dg
                            End If
                        Next
                    Catch
                    End Try
                End Using
                If zipUrl = "" Then
                    AgGuncelleme.HataKaydet("E424", "github: v" & tagVer & " zip asset'i bulunamadi")
                    Return False
                End If
                If Not AgGuncelleme.SurumYeniMi(tagVer) Then
                    AgGuncelleme.HataKaydet("E424", "github: zaten guncel (v" & tagVer & ")")
                    Return True
                End If

                ' Beklenen SHA-256: once asset digest'i, yoksa SHA256SUMS.txt
                Dim beklenenSha As String = ""
                If Not String.IsNullOrWhiteSpace(zipDigest) AndAlso zipDigest.Contains(":") Then
                    beklenenSha = zipDigest.Split(":"c)(1).Trim().ToLowerInvariant()
                End If
                If beklenenSha = "" AndAlso sumsUrl <> "" Then
                    Try
                        Dim sums As String = Await client.GetStringAsync(sumsUrl)
                        For Each satir As String In sums.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                            Dim parca As String() = satir.Trim().Split({" ", vbTab}, StringSplitOptions.RemoveEmptyEntries)
                            If parca.Length >= 2 AndAlso parca(1).TrimStart("*"c).Equals(zipAd, StringComparison.OrdinalIgnoreCase) Then
                                beklenenSha = parca(0).Trim().ToLowerInvariant()
                                Exit For
                            End If
                        Next
                    Catch ex As Exception
                        AgGuncelleme.HataKaydet("E424", "github: SHA256SUMS alinamadi: " & ex.Message)
                    End Try
                End If

                Dim stg As String = AgGuncelleme.StagingDir()
                Directory.CreateDirectory(stg)
                Dim zipYolu As String = Path.Combine(stg, "github-paket.zip")
                Dim shaHex As String = ""
                Dim mevcutSha As String = ""
                If beklenenSha <> "" AndAlso File.Exists(zipYolu) Then
                    mevcutSha = DosyaSha256(zipYolu)
                End If
                If mevcutSha <> "" AndAlso mevcutSha.Equals(beklenenSha, StringComparison.OrdinalIgnoreCase) Then
                    shaHex = mevcutSha
                    AgGuncelleme.HataKaydet("E424", "github: v" & tagVer & " paketi zaten indirilmis, indirme atlandi")
                Else
                    AgGuncelleme.HataKaydet("E424", "github guncelleme bulundu v" & tagVer & ", indiriliyor: " & zipAd)
                    Try
                        If File.Exists(zipYolu) Then File.Delete(zipYolu)
                    Catch
                    End Try
                    Using r2 = Await client.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead)
                        r2.EnsureSuccessStatusCode()
                        Using fs As New FileStream(zipYolu, FileMode.Create, FileAccess.Write, FileShare.None, 65536, True)
                            Await r2.Content.CopyToAsync(fs)
                        End Using
                    End Using
                    shaHex = DosyaSha256(zipYolu)
                End If
                Dim mb As Double = Math.Round(New FileInfo(zipYolu).Length / 1048576.0, 1)
                If beklenenSha <> "" AndAlso Not beklenenSha.Equals(shaHex, StringComparison.OrdinalIgnoreCase) Then
                    AgGuncelleme.HataKaydet("E424", "github: SHA uyumsuz! beklenen=" & beklenenSha & " bulunan=" & shaHex & " - guncelleme IPTAL")
                    Try
                        File.Delete(zipYolu)
                    Catch
                    End Try
                    Return False
                End If
                If beklenenSha = "" Then
                    AgGuncelleme.HataKaydet("E424", "github: uyari checksum asset'i yok, dogrulanmadan devam")
                End If
                ' Otomatik kurulmaz: paket hazir bekler, kilit ekraninda banner gosterilir;
                ' kullanici dokunup onay verirse YukleneniUygula ajana devreder.
                BekleyenVer = tagVer
                BekleyenZip = zipYolu
                BekleyenSha = shaHex
                AgGuncelleme.HataKaydet("E424", "github: v" & tagVer & " indirildi (" & mb.ToString(System.Globalization.CultureInfo.InvariantCulture) & " MB, sha ok), kullanici onayi bekleniyor")
                Return True
            End Using
        Finally
            Try
                If client IsNot Nothing Then client.Dispose()
            Catch
            End Try
            SyncLock _kapi
                _calisiyor = False
            End SyncLock
        End Try
    End Function
End Module
