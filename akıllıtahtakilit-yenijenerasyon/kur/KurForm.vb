' =========================================================================
' KurForm.vb - kur.exe grafik kurulum penceresi (Windows 11 x64, WinForms).
' Tum kurulum mantigi Program.KurulumuCalistir'dedir (aynen korundu);
' bu form:
'  - USB'den okunan TOTP secret'i acilista gösterir + QR kodu üretir
'    (telefon Authenticator'a ekleme icin, otpauth:// URI).
'  - "Yeni Secret Üret" dugmesiyle rastgele 20 bayt Base32 secret yaratir;
'    kurulumda kutudaki deger kullanilir (Program.TotpOverride).
'  - Kurulum bitince programi OTOMATIK baslatmaz; "Şimdi Başlat ve Kilitle"
'    / "Sonraki Açılışta Kilitle" secenekleri gosterir.
' =========================================================================
Imports System.IO
Imports System.Drawing
Imports System.Windows.Forms
Imports System.Security.Cryptography
Imports System.Text

Public Class KurForm
    Inherits Form

    Private _txtLog As RichTextBox
    Private _txtHedef As TextBox
    Private _txtTotp As TextBox
    Private _lblDurum As Label
    Private _lblSecim As Label
    Private _bar As ProgressBar
    Private _btnKur As Button
    Private _btnKapat As Button
    Private _btnGozAt As Button
    Private _btnYeniTotp As Button
    Private _btnSimdiKilitle As Button
    Private _btnSonrakiAcilis As Button
    Private _picQr As PictureBox
    Private _lblQrUyari As Label
    Private _pnlFark As Panel
    Private _radMevcut As RadioButton
    Private _radUsb As RadioButton
    Private _lblMevcutDeger As Label
    Private _lblUsbDeger As Label
    Private _lblQrHint As Label
    Private _usbSecret As String = ""
    Private _mevcutSecret As String = ""
    Private _calisiyor As Boolean = False

    Public Sub New(varsayilanHedef As String)
        Text = "Akıllı Tahta Kilit - Kurulum"
        StartPosition = FormStartPosition.CenterScreen
        ClientSize = New Size(780, 650)
        MinimumSize = New Size(640, 520)
        Font = New Font("Segoe UI", 9.5F)
        FormBorderStyle = FormBorderStyle.FixedSingle
        MaximizeBox = False
        BackColor = Color.FromArgb(17, 24, 39)

        Dim lblBaslik As New Label With {
            .Text = "Akıllı Tahta Kilit",
            .Font = New Font("Segoe UI Semibold", 17F),
            .ForeColor = Color.White,
            .Location = New Point(18, 12),
            .AutoSize = True}
        Dim lblAlt As New Label With {
            .Text = "Kurulum / güncelleme sihirbazı (USB payload'ından) — Windows 11 (x64)",
            .ForeColor = Color.FromArgb(156, 163, 175),
            .Location = New Point(18, 46),
            .AutoSize = True}
        Dim lblHedefEtiket As New Label With {
            .Text = "Kurulum klasörü:",
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.White,
            .Location = New Point(18, 74),
            .AutoSize = True}
        _txtHedef = New TextBox With {
            .Text = varsayilanHedef,
            .Location = New Point(18, 96),
            .Size = New Size(560, 26),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right}
        _btnGozAt = New Button With {
            .Text = "Göz At…",
            .Location = New Point(590, 94),
            .Size = New Size(172, 30),
            .Anchor = AnchorStyles.Top Or AnchorStyles.Right,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(31, 41, 55),
            .ForeColor = Color.White}
        Dim lblTotpEtiket As New Label With {
            .Text = "TOTP Secret (USB'den okundu — bu anahtar kilit ekranında Authenticator kodu için kullanılır):",
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.White,
            .Location = New Point(18, 134),
            .AutoSize = True}
        _txtTotp = New TextBox With {
            .Location = New Point(18, 158),
            .Size = New Size(560, 26),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right,
            .Font = New Font("Consolas", 10F),
            .BackColor = Color.FromArgb(3, 7, 18),
            .ForeColor = Color.FromArgb(251, 191, 36)}
        _btnYeniTotp = New Button With {
            .Text = "Yeni Secret Üret",
            .Location = New Point(590, 156),
            .Size = New Size(172, 30),
            .Anchor = AnchorStyles.Top Or AnchorStyles.Right,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(146, 64, 14),
            .ForeColor = Color.White}
        _picQr = New PictureBox With {
            .Location = New Point(604, 198),
            .Size = New Size(158, 158),
            .Anchor = AnchorStyles.Top Or AnchorStyles.Right,
            .SizeMode = PictureBoxSizeMode.StretchImage,
            .BackColor = Color.White,
            .BorderStyle = BorderStyle.FixedSingle}
        _lblQrUyari = New Label With {
            .Location = New Point(604, 198),
            .Size = New Size(158, 158),
            .Anchor = AnchorStyles.Top Or AnchorStyles.Right,
            .TextAlign = ContentAlignment.MiddleCenter,
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.FromArgb(185, 28, 28),
            .BackColor = Color.FromArgb(254, 242, 242),
            .BorderStyle = BorderStyle.FixedSingle,
            .Visible = False}
        _lblQrHint = New Label With {
            .Text = "Telefonunuzdaki Authenticator uygulamasına bu QR kodu okutarak TOTP'yi ekleyin. Secret'i kimseyle paylaşmayın; değiştirirseniz kurulumda kutudaki güncel değer kullanılır.",
            .ForeColor = Color.FromArgb(156, 163, 175),
            .Location = New Point(18, 200),
            .Size = New Size(560, 52),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right}
        _lblDurum = New Label With {
            .Text = "Başlamak için 'Kurulumu Başlat'a basın.",
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.FromArgb(251, 191, 36),
            .Location = New Point(18, 366),
            .AutoSize = True,
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom}
        _bar = New ProgressBar With {
            .Location = New Point(18, 392),
            .Size = New Size(744, 22),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Right Or AnchorStyles.Bottom,
            .Minimum = 0,
            .Maximum = 100,
            .Value = 0}
        _txtLog = New RichTextBox With {
            .Location = New Point(18, 426),
            .Size = New Size(744, 128),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right Or AnchorStyles.Bottom,
            .ReadOnly = True,
            .Font = New Font("Consolas", 9F),
            .BackColor = Color.FromArgb(3, 7, 18),
            .ForeColor = Color.FromArgb(209, 213, 219),
            .BorderStyle = BorderStyle.FixedSingle,
            .WordWrap = False}
        _btnKur = New Button With {
            .Text = "Kurulumu Başlat",
            .Location = New Point(18, 596),
            .Size = New Size(210, 40),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(37, 99, 235),
            .ForeColor = Color.White,
            .Font = New Font("Segoe UI Semibold", 10F)}
        _lblSecim = New Label With {
            .Text = "Kurulum tamamlandı. Kilit programı ne zaman başlasın?",
            .Font = New Font("Segoe UI Semibold", 10F),
            .ForeColor = Color.FromArgb(74, 222, 128),
            .Location = New Point(18, 564),
            .AutoSize = True,
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom,
            .Visible = False}
        _btnSimdiKilitle = New Button With {
            .Text = "Şimdi Başlat ve Kilitle",
            .Location = New Point(18, 594),
            .Size = New Size(230, 40),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(37, 99, 235),
            .ForeColor = Color.White,
            .Font = New Font("Segoe UI Semibold", 10F),
            .Visible = False}
        _btnSonrakiAcilis = New Button With {
            .Text = "Sonraki Açılışta Kilitle",
            .Location = New Point(260, 594),
            .Size = New Size(290, 40),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(31, 41, 55),
            .ForeColor = Color.White,
            .Font = New Font("Segoe UI Semibold", 10F),
            .Visible = False}
        _btnKapat = New Button With {
            .Text = "Kapat",
            .Location = New Point(652, 594),
            .Size = New Size(110, 40),
            .Anchor = AnchorStyles.Right Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(31, 41, 55),
            .ForeColor = Color.White}
        _pnlFark = New Panel With {
            .Location = New Point(18, 194),
            .Size = New Size(560, 104),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right,
            .BackColor = Color.FromArgb(31, 41, 55),
            .BorderStyle = BorderStyle.FixedSingle,
            .Visible = False}
        Dim lblFark As New Label With {
            .Text = "Sistemde kurulu TOTP secret, USB'dekinden farklı. Hangisi kullanılsın?",
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.FromArgb(251, 191, 36),
            .Location = New Point(10, 6),
            .AutoSize = True}
        _lblMevcutDeger = New Label With {
            .Font = New Font("Consolas", 8.5F),
            .ForeColor = Color.FromArgb(134, 239, 172),
            .Location = New Point(10, 26),
            .AutoSize = True}
        _lblUsbDeger = New Label With {
            .Font = New Font("Consolas", 8.5F),
            .ForeColor = Color.FromArgb(125, 211, 252),
            .Location = New Point(10, 42),
            .AutoSize = True}
        _radMevcut = New RadioButton With {
            .Text = "Mevcut kurulu secret'i koru (telefon kayıtları çalışmaya devam eder)",
            .ForeColor = Color.White,
            .Location = New Point(10, 60),
            .AutoSize = True}
        _radUsb = New RadioButton With {
            .Text = "USB secret'ini kullan (telefonlara QR ile yeniden ekleyin)",
            .ForeColor = Color.White,
            .Location = New Point(10, 82),
            .AutoSize = True}
        _pnlFark.Controls.AddRange({lblFark, _lblMevcutDeger, _lblUsbDeger, _radMevcut, _radUsb})
        Controls.AddRange({lblBaslik, lblAlt, lblHedefEtiket, _txtHedef, _btnGozAt, lblTotpEtiket, _txtTotp, _btnYeniTotp, _picQr, _lblQrUyari, _pnlFark, _lblQrHint, _lblDurum, _bar, _txtLog, _btnKur, _lblSecim, _btnSimdiKilitle, _btnSonrakiAcilis, _btnKapat})
        AddHandler _btnGozAt.Click, AddressOf BtnGozAt_Click
        AddHandler _btnYeniTotp.Click, AddressOf BtnYeniTotp_Click
        _lblQrUyari.BringToFront()
        AddHandler _txtTotp.TextChanged, Sub() QrGuncelle()
        AddHandler _txtTotp.Leave, Sub() QrGuncelle()
        AddHandler _radMevcut.CheckedChanged, AddressOf RadSecimChanged
        AddHandler _radUsb.CheckedChanged, AddressOf RadSecimChanged
        AddHandler _btnKur.Click, AddressOf BtnKur_Click
        AddHandler _btnSimdiKilitle.Click, AddressOf BtnSimdiKilitle_Click
        AddHandler _btnSonrakiAcilis.Click, AddressOf BtnSonrakiAcilis_Click
        AddHandler _btnKapat.Click, Sub() Close()
        AddHandler FormClosing, AddressOf KurForm_FormClosing

        Program.LogEkle = AddressOf LogEkleGui
        Dim usbDir As String = AppDomain.CurrentDomain.BaseDirectory
        Dim payloadExe As String = Path.Combine(usbDir, "payload", "Security-BackgroundService.exe")
        If Not File.Exists(payloadExe) Then
            LogEkleGui("HATA: payload bulunamadi: " & payloadExe)
            LogEkleGui("USB duzeni: kur.exe yaninda 'payload' klasoru olmali.")
            _lblDurum.Text = "Payload bulunamadı — USB klasörü eksik/yanlış."
            _lblDurum.ForeColor = Color.FromArgb(248, 113, 113)
            _btnKur.Enabled = False
            _btnKapat.Enabled = True
        End If

        ' Acilista USB secret'ini goster; sistemdeki kurulu secret farkliysa secim sor.
        _usbSecret = Program.TotpSecretOku(usbDir)
        _mevcutSecret = Program.RegistryTotpOku()
        If _usbSecret <> "" AndAlso _mevcutSecret <> "" Then
            _lblMevcutDeger.Text = "Tahtadaki kurulu: " & _mevcutSecret
            _lblUsbDeger.Text = "USB'deki:         " & _usbSecret
            If NormalizeSecret(_usbSecret) <> NormalizeSecret(_mevcutSecret) Then
                _txtTotp.Text = _mevcutSecret
                _pnlFark.Height = 104
                _pnlFark.Visible = True
                _lblQrHint.Location = New Point(18, 304)
                _radMevcut.Checked = True
                LogEkleGui("Sistemde kurulu TOTP secret, USB'dekinden farkli bulundu. Karsilastirma panelde gosteriliyor; varsayilan: mevcut korunuyor, isterseniz USB secret'ini secebilirsiniz.")
            Else
                lblFark.Text = "Tahtadaki ve USB secret'i aynı — seçim gerekmez."
                lblFark.ForeColor = Color.FromArgb(74, 222, 128)
                _radMevcut.Visible = False
                _radUsb.Visible = False
                _txtTotp.Text = _usbSecret
                _pnlFark.Height = 64
                _pnlFark.Visible = True
                _lblQrHint.Location = New Point(18, 266)
                LogEkleGui("Tahtadaki kurulu TOTP secret ile USB'deki secret ayni bulundu.")
            End If
        ElseIf _usbSecret <> "" Then
            _txtTotp.Text = _usbSecret
            LogEkleGui("USB'den TOTP secret okundu (payload/totp-secret.txt). QR kodu telefon Authenticator'ina eklenebilir.")
        ElseIf _mevcutSecret <> "" Then
            _txtTotp.Text = _mevcutSecret
            LogEkleGui("USB'de totp-secret.txt yok; sistemde kurulu TOTP secret kullanilacak.")
        Else
            LogEkleGui("USB'de totp-secret.txt bulunamadi ve sistemde kurulu secret yok. 'Yeni Secret Uret' dugmesiyle olusturun veya elle yazin.")
        End If
        QrGuncelle()
    End Sub

    Private Function NormalizeSecret(s As String) As String
        Return s.Trim().Replace(" ", "").ToUpperInvariant().TrimEnd("="c)
    End Function

    Private Sub RadSecimChanged(sender As Object, e As EventArgs)
        If _radMevcut.Checked Then
            _txtTotp.Text = _mevcutSecret
        ElseIf _radUsb.Checked Then
            _txtTotp.Text = _usbSecret
        Else
            Return
        End If
        QrGuncelle()
    End Sub

    Private Sub QrUyariGoster(mesaj As String)
        If _picQr.Image IsNot Nothing Then
            Dim eski As Image = _picQr.Image
            _picQr.Image = Nothing
            eski.Dispose()
        End If
        _lblQrUyari.Text = "⚠ QR oluşturulamadı" & vbCrLf & vbCrLf & mesaj
        _lblQrUyari.Visible = True
    End Sub

    Private Function SecretHata(sec As String) As String
        If sec = "" Then Return "TOTP secret bekleniyor." & vbCrLf & vbCrLf & "'Yeni Secret Üret' düğmesine basın veya geçerli bir secret yazın."
        If sec.Length < 16 Then Return "Çok kısa (" & sec.Length & " karakter)." & vbCrLf & vbCrLf & "En az 16 karakter olmalı; yalnızca A–Z ve 2–7 harf/rakamları kullanın."
        For Each ch As Char In sec
            If "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(ch) < 0 Then
                Return "'" & ch & "' karakteri geçersiz." & vbCrLf & vbCrLf & "Yalnızca A–Z ve 2–7 kullanın (boşluklar yoksayılır)."
            End If
        Next
        Return "Geçerli bir Base32 formatında değil." & vbCrLf & vbCrLf & "En az 16 karakter; yalnızca A–Z ve 2–7."
    End Function

    Private Sub QrGuncelle()
        Dim sec As String = _txtTotp.Text.Trim().Replace(" ", "").ToUpperInvariant().TrimEnd("="c)
        If sec = "" OrElse Not Program.Base32Ok(sec) Then
            QrUyariGoster(SecretHata(sec))
            Return
        End If
        _lblQrUyari.Visible = False
        Try
            Dim otpUri As String = "otpauth://totp/" & System.Uri.EscapeDataString("AkilliTahtaKilit:Okul") &
                                "?secret=" & sec & "&issuer=AkilliTahtaKilit"
            Using gen As New QRCoder.QRCodeGenerator()
                Using data As QRCoder.QRCodeData = gen.CreateQrCode(otpUri, QRCoder.QRCodeGenerator.ECCLevel.Q)
                    Using qr As New QRCoder.QRCode(data)
                        Dim bmp As Bitmap = qr.GetGraphic(6)
                        If _picQr.Image IsNot Nothing Then
                            Dim eski2 As Image = _picQr.Image
                            _picQr.Image = bmp
                            eski2.Dispose()
                        Else
                            _picQr.Image = bmp
                        End If
                    End Using
                End Using
            End Using
        Catch ex As Exception
            QrUyariGoster("QR kodu üretilemedi: " & ex.Message)
            LogEkleGui("UYARI: QR kodu uretilemedi: " & ex.Message)
        End Try
    End Sub

    Private Function YeniBase32Uret() As String
        Dim b(19) As Byte
        Using rng As RandomNumberGenerator = RandomNumberGenerator.Create()
            rng.GetBytes(b)
        End Using
        Const ALPH As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        Dim sb As New StringBuilder()
        Dim bits As Integer = 0, val As Integer = 0
        For Each byt As Byte In b
            val = (val << 8) Or byt
            bits += 8
            While bits >= 5
                bits -= 5
                sb.Append(ALPH((val >> bits) And 31))
            End While
        Next
        If bits > 0 Then sb.Append(ALPH((val << (5 - bits)) And 31))
        Return sb.ToString()
    End Function

    Private Sub BtnYeniTotp_Click(sender As Object, e As EventArgs)
        _radMevcut.Checked = False
        _radUsb.Checked = False
        _pnlFark.Visible = False
        _lblQrHint.Location = New Point(18, 200)
        _txtTotp.Text = YeniBase32Uret()
        QrGuncelle()
        LogEkleGui("Yeni TOTP secret uretildi; kurulumda kutudaki bu deger kullanilacak. QR kodu telefonunuzdaki Authenticator'a ekleyin.")
    End Sub

    Private Sub BtnGozAt_Click(sender As Object, e As EventArgs)
        Using d As New FolderBrowserDialog With {.Description = "Kurulum klasörünü seçin", .SelectedPath = _txtHedef.Text}
            If d.ShowDialog(Me) = DialogResult.OK Then _txtHedef.Text = d.SelectedPath
        End Using
    End Sub

    Private Sub BtnKur_Click(sender As Object, e As EventArgs)
        If _calisiyor Then Return
        Dim hedef As String = _txtHedef.Text.Trim()
        If hedef = "" Then
            MessageBox.Show(Me, "Kurulum klasörü boş olamaz.", "Akıllı Tahta Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Program.TotpOverride = _txtTotp.Text.Trim()
        _calisiyor = True
        _btnKur.Enabled = False
        _btnYeniTotp.Enabled = False
        _btnGozAt.Enabled = False
        _txtHedef.ReadOnly = True
        _txtTotp.ReadOnly = True
        _radMevcut.Enabled = False
        _radUsb.Enabled = False
        _btnKapat.Enabled = False
        _bar.Style = ProgressBarStyle.Continuous
        _bar.Value = 0
        _lblDurum.ForeColor = Color.FromArgb(251, 191, 36)
        _lblDurum.Text = "Kurulum sürüyor…"
        Task.Run(Sub()
                     Dim kod As Integer = Program.KurulumuCalistir(hedef)
                     Program.SonucKodu = kod
                     BeginInvoke(Sub() KurulumBitti(kod))
                 End Sub)
    End Sub

    Private Sub KurulumBitti(kod As Integer)
        _calisiyor = False
        _btnKapat.Enabled = True
        If kod = 0 Then
            _bar.Value = 100
            _lblDurum.ForeColor = Color.FromArgb(74, 222, 128)
            _lblDurum.Text = "Kurulum tamamlandı."
            ' Program otomatik baslatilmadi: secim kullanicida.
            _btnKur.Visible = False
            _lblSecim.Visible = True
            _btnSimdiKilitle.Visible = True
            _btnSonrakiAcilis.Visible = True
        Else
            _lblDurum.ForeColor = Color.FromArgb(248, 113, 113)
            _lblDurum.Text = "Kurulum hatayla durdu — ayrıntılar logda ve kur-log.txt içinde."
        End If
    End Sub

    Private Sub BtnSimdiKilitle_Click(sender As Object, e As EventArgs)
        Dim exeYolu As String = Path.Combine(_txtHedef.Text.Trim(), "Security-BackgroundService.exe")
        Try
            Process.Start(exeYolu)
            LogEkleGui("Program baslatildi, kilit ekrani acilacak.")
        Catch ex As Exception
            LogEkleGui("HATA: Program baslatilamadi: " & ex.Message)
        End Try
        Close()
    End Sub

    Private Sub BtnSonrakiAcilis_Click(sender As Object, e As EventArgs)
        LogEkleGui("Program sonraki sistem acilisinda otomatik kilitleyecek sekilde birakildi (otomatik baslatma kayitlari yazildi).")
        Close()
    End Sub

    Private Sub KurForm_FormClosing(sender As Object, e As FormClosingEventArgs)
        If _calisiyor Then
            e.Cancel = True
            MessageBox.Show(Me, "Kurulum sürüyor; lütfen bitmesini bekleyin.", "Akıllı Tahta Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Sub LogEkleGui(line As String)
        If InvokeRequired Then
            BeginInvoke(Sub() LogEkleGui(line))
            Return
        End If
        _txtLog.AppendText(line & vbCrLf)
        _txtLog.SelectionStart = _txtLog.TextLength
        _txtLog.ScrollToCaret()
        Dim govde As String = line
        Dim idx As Integer = line.IndexOf("] ")
        If idx > 0 Then govde = line.Substring(idx + 2)
        If govde.StartsWith("1/5") Then _bar.Value = Math.Max(_bar.Value, 12)
        If govde.StartsWith("2/5") Then _bar.Value = Math.Max(_bar.Value, 28)
        If govde.StartsWith("3/5") Then _bar.Value = Math.Max(_bar.Value, 48)
        If govde.StartsWith("4") Then _bar.Value = Math.Max(_bar.Value, 72)
        If govde.StartsWith("5/5") Then _bar.Value = Math.Max(_bar.Value, 92)
        If govde.Contains("tamamlandi") Then _bar.Value = 100
        _lblDurum.Text = govde
    End Sub
End Class
