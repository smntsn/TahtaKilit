' =========================================================================
' GomuluSecret.vb - Okul TOTP/imza anahtarinin program icine gomulmus hali.
'
' Amac: USB'den secret.dat / totp-secret.txt alinamasa veya tahtada eski
' surum kalmis olsa bile "TOTP KURULUMU" sari dugmesi GORUNMESIN; kod
' dogrudan gomulu varsayilan anahtarla calissin.
'
' Oncelik sirasi:
'   1) TotpKapali = 1            -> TOTP bilerek kapatilmis (bos)
'   2) TotpSecret dolu           -> controller'dan gonderilmis/elle girilmis
'   3) TotpSecret bos string     -> eski surumde bilerek kapatilmis (bos)
'   4) TotpSecret degeri yok     -> GOMULU VARSAYILAN
'
' Controller "Yeni Secret Uret ve Gonder" ile tum tahtalara farkli bir
' anahtar yazarsa registry degeri (2) gomulu degeri ezer.
' =========================================================================
Imports Microsoft.Win32

Friend Module GomuluSecret
    ' Okul geneli varsayilan anahtar. Kaynakta duz metin secret bulunmasin diye
    ' XOR(0x5A) + Base64 ile kodlanmistir. (Not: exe icindeki anahtar teknik
    ' olarak cikarilabilir; bu yalnizca duz metin ifsasini onler.)
    Private Const VARSAYILAN_KODLU As String = ""

    Private Const CONFIG_PATH As String = "Software\AkilliTahtaKilit"

    ' Kodlanmis varsayilani cozer; hata olursa bos doner.
    Public Function VarsayilanBase32() As String
        Try
            Dim b As Byte() = Convert.FromBase64String(VARSAYILAN_KODLU)
            For i As Integer = 0 To b.Length - 1
                b(i) = CByte(b(i) Xor &H5A)
            Next
            Return Text.Encoding.UTF8.GetString(b)
        Catch
            Return ""
        End Try
    End Function

    ' Etkin Base32 anahtar; bos string = TOTP kapali.
    Public Function EtkinBase32() As String
        Try
            Using k As RegistryKey = ConfigAc()
                If k IsNot Nothing Then
                    Dim kapali As Object = k.GetValue("TotpKapali")
                    If kapali IsNot Nothing AndAlso Convert.ToInt32(kapali) <> 0 Then Return ""
                    Dim v As Object = k.GetValue("TotpSecret")
                    If v IsNot Nothing Then
                        Dim s As String = Convert.ToString(v).Trim()
                        If s = "" Then Return "" ' eski surumde bilerek kapatilmis
                        Return s.Replace(" ", "").ToUpperInvariant()
                    End If
                End If
            End Using
        Catch
        End Try
        Return VarsayilanBase32()
    End Function

    Private Function ConfigAc() As RegistryKey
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
End Module
