' =========================================================================
' Ayarlar.vb - Tahta listesi (boards.json) + okul secret'i (DPAPI sifreli).
' Secret duz metin saklanmaz; yalnizca bu Windows kullanicisi okuyabilir.
' =========================================================================
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json

Module Ayarlar
    ' Program icine gomulmus varsayilan okul secret'i. secret.dat veya
    ' totp-secret.txt bulunamazsa bu kullanilir (USB'den gelmese de controller
    ' calissin). Tahtalardaki gomulu degerle AYNI olmalidir.
    ' Duz metin olmasin diye XOR(0x5A) + Base64 ile kodlanmistir.
    Private Const VARSAYILAN_KODLU As String = ""

    Public Function VarsayilanSecret() As String
        Try
            Dim b As Byte() = Convert.FromBase64String(VARSAYILAN_KODLU)
            For i As Integer = 0 To b.Length - 1
                b(i) = CByte(b(i) Xor &H5A)
            Next
            Return Encoding.UTF8.GetString(b)
        Catch
            Return ""
        End Try
    End Function

    Private Function Klasor() As String
        Return Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
    End Function

    Private Function PanoYolu() As String
        Return Path.Combine(Klasor(), "boards.json")
    End Function

    Private Function SecretYolu() As String
        Return Path.Combine(Klasor(), "secret.dat")
    End Function

    Public Function PanoYukle() As List(Of AgIstemci.TahtaBilgi)
        Try
            Dim p As String = PanoYolu()
            If Not File.Exists(p) Then Return New List(Of AgIstemci.TahtaBilgi)()
            Dim l As List(Of AgIstemci.TahtaBilgi) = JsonSerializer.Deserialize(Of List(Of AgIstemci.TahtaBilgi))(File.ReadAllText(p))
            Return If(l, New List(Of AgIstemci.TahtaBilgi)())
        Catch
            Return New List(Of AgIstemci.TahtaBilgi)()
        End Try
    End Function

    Public Sub PanoKaydet(liste As List(Of AgIstemci.TahtaBilgi))
        Try
            Dim sade = liste.Select(Function(x) New AgIstemci.TahtaBilgi With {.Ad = x.Ad, .Ip = x.Ip, .OzelAd = If(x.OzelAd, "")}).ToList()
            File.WriteAllText(PanoYolu(), JsonSerializer.Serialize(sade, New JsonSerializerOptions With {.WriteIndented = True}))
        Catch
        End Try
    End Sub

    Public Function SecretYukle() As String
        Try
            Dim p As String = SecretYolu()
            If Not File.Exists(p) Then Return ""
            Dim korumali As Byte() = File.ReadAllBytes(p)
            Dim acik As Byte() = ProtectedData.Unprotect(korumali, Nothing, DataProtectionScope.CurrentUser)
            Return Encoding.UTF8.GetString(acik)
        Catch
            Return ""
        End Try
    End Function

    ' USB'deki totp-secret.txt yedegi: DPAPI dosyasi yoksa/baska kullaniciysa
    ' secret buradan okunur (duz metin, controller klasorune ELLE konur).
    Public Function TotpSecretDosyaOku(adayKlasorler As List(Of String)) As String
        Try
            Dim yerler As New List(Of String)()
            yerler.Add(Path.Combine(Klasor(), "totp-secret.txt"))
            If adayKlasorler IsNot Nothing Then
                For Each k As String In adayKlasorler
                    Try
                        yerler.Add(Path.Combine(k, "totp-secret.txt"))
                    Catch
                    End Try
                Next
            End If
            For Each p As String In yerler.Distinct()
                Try
                    If File.Exists(p) Then
                        Dim s As String = File.ReadAllText(p).Trim().Replace(" ", "").Replace(vbCrLf, "").Replace(vbLf, "").ToUpperInvariant()
                        If s.Length >= 16 Then Return s
                    End If
                Catch
                End Try
            Next
        Catch
        End Try
        Return ""
    End Function

    Public Function SecretKaydet(secret As String) As Boolean
        Try
            Dim acik As Byte() = Encoding.UTF8.GetBytes(secret.Trim().Replace(" ", "").ToUpperInvariant())
            Dim korumali As Byte() = ProtectedData.Protect(acik, Nothing, DataProtectionScope.CurrentUser)
            File.WriteAllBytes(SecretYolu(), korumali)
            Return True
        Catch
            Return False
        End Try
    End Function

    ' Son girilen duyuru taslagi: onay "Hayir" dense veya pencere kapansa da kaybolmasin.
    Public Class DuyuruTaslak
        Public Property Metin As String = ""
        Public Property Dakika As Integer = 40
        Public Property GorselYol As String = ""
        Public Property GosterimModu As String = "kilitlenince"
    End Class

    Private Function DuyuruTaslakYolu() As String
        Return Path.Combine(Klasor(), "duyuru-taslak.json")
    End Function

    Public Function DuyuruTaslakYukle() As DuyuruTaslak
        Try
            Dim p As String = DuyuruTaslakYolu()
            If Not File.Exists(p) Then Return New DuyuruTaslak()
            Dim t As DuyuruTaslak = JsonSerializer.Deserialize(Of DuyuruTaslak)(File.ReadAllText(p))
            If t Is Nothing Then Return New DuyuruTaslak()
            If String.IsNullOrWhiteSpace(t.GosterimModu) Then t.GosterimModu = "kilitlenince"
            Return t
        Catch
            Return New DuyuruTaslak()
        End Try
    End Function

    Public Sub DuyuruTaslakKaydet(t As DuyuruTaslak)
        Try
            If t Is Nothing Then Return
            File.WriteAllText(DuyuruTaslakYolu(), JsonSerializer.Serialize(t, New JsonSerializerOptions With {.WriteIndented = True}))
        Catch
        End Try
    End Sub

    Public Sub DuyuruTaslakSil()
        Try
            Dim p As String = DuyuruTaslakYolu()
            If File.Exists(p) Then File.Delete(p)
        Catch
        End Try
    End Sub
End Module
