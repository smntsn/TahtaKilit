' =========================================================================
' KurForm.vb - kur.exe grafik kurulum penceresi (Windows 11 x64, WinForms).
' Tum kurulum mantigi Program.KurulumuCalistir'dedir (aynen korundu);
' bu form yalnizca hedef klasoru alir, loglari canli gosterir ve
' ilerlemeyi (1/5..5/5 adimlarindan) cubuga yansitir.
' =========================================================================
Imports System.IO
Imports System.Drawing
Imports System.Windows.Forms

Public Class KurForm
    Inherits Form

    Private _txtLog As RichTextBox
    Private _txtHedef As TextBox
    Private _lblDurum As Label
    Private _bar As ProgressBar
    Private _btnKur As Button
    Private _btnKapat As Button
    Private _btnGozAt As Button
    Private _calisiyor As Boolean = False

    Public Sub New(varsayilanHedef As String)
        Text = "Akıllı Tahta Kilit - Kurulum"
        StartPosition = FormStartPosition.CenterScreen
        ClientSize = New Size(780, 540)
        MinimumSize = New Size(640, 430)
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
            .Location = New Point(18, 76),
            .AutoSize = True}
        _txtHedef = New TextBox With {
            .Text = varsayilanHedef,
            .Location = New Point(18, 98),
            .Size = New Size(560, 26),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right}
        _btnGozAt = New Button With {
            .Text = "Göz At…",
            .Location = New Point(590, 96),
            .Size = New Size(172, 30),
            .Anchor = AnchorStyles.Top Or AnchorStyles.Right,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(31, 41, 55),
            .ForeColor = Color.White}
        _lblDurum = New Label With {
            .Text = "Başlamak için 'Kurulumu Başlat'a basın.",
            .Font = New Font("Segoe UI Semibold", 9.5F),
            .ForeColor = Color.FromArgb(251, 191, 36),
            .Location = New Point(18, 136),
            .AutoSize = True}
        _bar = New ProgressBar With {
            .Location = New Point(18, 162),
            .Size = New Size(744, 22),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right,
            .Minimum = 0,
            .Maximum = 100,
            .Value = 0}
        _txtLog = New RichTextBox With {
            .Location = New Point(18, 196),
            .Size = New Size(744, 262),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right Or AnchorStyles.Bottom,
            .ReadOnly = True,
            .Font = New Font("Consolas", 9F),
            .BackColor = Color.FromArgb(3, 7, 18),
            .ForeColor = Color.FromArgb(209, 213, 219),
            .BorderStyle = BorderStyle.FixedSingle,
            .WordWrap = False}
        _btnKur = New Button With {
            .Text = "Kurulumu Başlat",
            .Location = New Point(18, 476),
            .Size = New Size(210, 40),
            .Anchor = AnchorStyles.Left Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(37, 99, 235),
            .ForeColor = Color.White,
            .Font = New Font("Segoe UI Semibold", 10F)}
        _btnKapat = New Button With {
            .Text = "Kapat",
            .Location = New Point(652, 476),
            .Size = New Size(110, 40),
            .Anchor = AnchorStyles.Right Or AnchorStyles.Bottom,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(31, 41, 55),
            .ForeColor = Color.White,
            .Enabled = False}
        Controls.AddRange({lblBaslik, lblAlt, lblHedefEtiket, _txtHedef, _btnGozAt, _lblDurum, _bar, _txtLog, _btnKur, _btnKapat})
        AddHandler _btnGozAt.Click, AddressOf BtnGozAt_Click
        AddHandler _btnKur.Click, AddressOf BtnKur_Click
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
        _calisiyor = True
        _btnKur.Enabled = False
        _btnGozAt.Enabled = False
        _txtHedef.ReadOnly = True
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
            _lblDurum.Text = "Kurulum tamamlandı. Pencereyi kapatabilirsiniz."
        Else
            _lblDurum.ForeColor = Color.FromArgb(248, 113, 113)
            _lblDurum.Text = "Kurulum hatayla durdu — ayrıntılar logda ve kur-log.txt içinde."
        End If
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
