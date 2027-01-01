' =========================================================================
' MainForm.vb - Tahta guncelleme controller arayuzu:
' pano listesi + surum yoklama + eskiyi otomatik isaretleme + toplu gonderim.
' =========================================================================
Imports System.Drawing
Imports System.IO
Imports System.IO.Compression
Imports System.Text.Json
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Private WithEvents Liste As New ListView()
    Private WithEvents BtnTara As New Button()
    Private WithEvents BtnYokla As New Button()
    Private WithEvents BtnGuncelle As New Button()
    Private WithEvents BtnEkle As New Button()
    Private WithEvents BtnSil As New Button()
    Private WithEvents BtnKilitle As New Button()
    Private WithEvents BtnAc As New Button()
    Private WithEvents BtnLog As New Button()
    Private WithEvents BtnKurtar As New Button()
    Private WithEvents BtnDuyuru As New Button()
    Private WithEvents BtnDuyuruTemizle As New Button()
    Private WithEvents BtnPaket As New Button()
    Private WithEvents BtnSecret As New Button()
    Private WithEvents BtnSecretKilit As New Button()
    Private WithEvents BtnSecretGoster As New Button()
    Private WithEvents BtnSecretUret As New Button()
    Private WithEvents TxtSecret As New TextBox()
    Private _secretKilitli As Boolean = False
    Private LblPaket As New Label()
    Private LblDurum As New Label()
    Private Bar As New ModBar()
    Private Log As New RichTextBox()

    ' --- Modern koyu tema paleti ---
    Private Shared ReadOnly C_BG As Color = Color.FromArgb(11, 18, 32)
    Private Shared ReadOnly C_PANEL As Color = Color.FromArgb(17, 26, 46)
    Private Shared ReadOnly C_PANEL2 As Color = Color.FromArgb(24, 35, 58)
    Private Shared ReadOnly C_BTN As Color = Color.FromArgb(28, 37, 59)
    Private Shared ReadOnly C_LINE As Color = Color.FromArgb(40, 54, 80)
    Private Shared ReadOnly C_TXT As Color = Color.FromArgb(230, 237, 247)
    Private Shared ReadOnly C_MUTED As Color = Color.FromArgb(147, 164, 189)
    Private Shared ReadOnly C_ACCENT As Color = Color.FromArgb(99, 102, 241)
    Private Shared ReadOnly C_OK As Color = Color.FromArgb(34, 197, 94)
    Private Shared ReadOnly C_WARN As Color = Color.FromArgb(245, 158, 11)
    Private Shared ReadOnly C_BAD As Color = Color.FromArgb(239, 68, 68)
    Private Shared ReadOnly C_INFO As Color = Color.FromArgb(56, 189, 248)

    Private LblBaslik As New Label()
    Private _kpiToplamN As New Label()
    Private _kpiSeciliN As New Label()
    Private _kpiKilitliN As New Label()
    Private _kpiEskiN As New Label()
    Private _kpiAjanN As New Label()

    <Runtime.InteropServices.DllImport("uxtheme.dll", CharSet:=Runtime.InteropServices.CharSet.Unicode)>
    Private Shared Function SetWindowTheme(hwnd As IntPtr, pszSubAppName As String, pszSubIdList As String) As Integer
    End Function

    Private Panodakiler As New List(Of AgIstemci.TahtaBilgi)()
    Private Paket As AgIstemci.GuncellemePaketi = Nothing
    Private PaketYolu As String = ""
    Private _iptal As Threading.CancellationTokenSource = Nothing
    Private _mesgul As Boolean = False

    Public Sub New()
        Me.Text = "Tahta Güncelleme Controller"
        Me.AutoScaleMode = AutoScaleMode.None
        Me.ClientSize = New Size(1240, 980)
        Me.StartPosition = FormStartPosition.CenterScreen
        Me.FormBorderStyle = FormBorderStyle.FixedSingle
        Me.MaximizeBox = False
        Me.BackColor = C_BG
        Me.ForeColor = C_TXT
        Me.Font = New Font("Segoe UI", 9.0F, FontStyle.Regular)

        ' Baslik
        LblBaslik.Text = "TAHTA GÜNCELLEME CONTROLLER"
        LblBaslik.Font = New Font("Segoe UI Semibold", 15.0F, FontStyle.Bold)
        LblBaslik.ForeColor = C_TXT
        LblBaslik.AutoSize = True
        LblBaslik.Location = New Point(30, 28)

        LblPaket.AutoSize = False
        LblPaket.AutoEllipsis = True
        LblPaket.Size = New Size(1010, 22)
        LblPaket.ForeColor = C_MUTED
        LblPaket.Font = New Font("Segoe UI", 8.75F, FontStyle.Regular)
        LblPaket.Location = New Point(30, 68)
        LblPaket.Text = "Paket: yükleniyor..."

        ' Secret satiri
        Dim l2 As New Label()
        l2.Text = "🔑 Okul secret (Base32):"
        l2.AutoSize = True
        l2.ForeColor = C_MUTED
        l2.Location = New Point(30, 130)
        TxtSecret.UseSystemPasswordChar = True
        TxtSecret.Width = 330
        TxtSecret.Location = New Point(240, 124)
        TxtSecret.Height = 34
        TxtSecret.BackColor = Color.FromArgb(10, 19, 38)
        TxtSecret.ForeColor = C_TXT
        TxtSecret.BorderStyle = BorderStyle.FixedSingle
        TxtSecret.Font = New Font("Consolas", 9.5F, FontStyle.Regular)
        BtnSecret.Text = "💾 Kaydet"
        BtnSecret.Location = New Point(586, 124)
        BtnSecret.Size = New Size(110, 34)
        BtnSecretKilit.Text = "🔓 Kilidi Aç"
        BtnSecretKilit.Location = New Point(708, 124)
        BtnSecretKilit.Size = New Size(124, 34)
        BtnSecretGoster.Text = "👁 Göster"
        BtnSecretGoster.Location = New Point(844, 124)
        BtnSecretGoster.Size = New Size(110, 34)
        Dim l3 As New Label()
        l3.Text = "DPAPI ile şifreli saklanır."
        l3.AutoSize = True
        l3.ForeColor = C_MUTED
        l3.Font = New Font("Segoe UI", 8.25F, FontStyle.Regular)
        l3.Location = New Point(966, 133)

        ' KPI kartlari
        Dim kpiY As Integer = 186
        Dim kpiW As Integer = 212
        Dim kpiGap As Integer = 20
        Dim kpi1 As Panel = KpiOlustur(C_INFO, "Toplam Tahta", _kpiToplamN)
        Dim kpi2 As Panel = KpiOlustur(C_ACCENT, "Seçili", _kpiSeciliN)
        Dim kpi3 As Panel = KpiOlustur(C_BAD, "Kilitli", _kpiKilitliN)
        Dim kpi4 As Panel = KpiOlustur(C_WARN, "Eski Sürüm", _kpiEskiN)
        Dim kpi5 As Panel = KpiOlustur(C_OK, "Ajan Aktif", _kpiAjanN)
        Dim kpiListe As Panel() = {kpi1, kpi2, kpi3, kpi4, kpi5}
        For i As Integer = 0 To kpiListe.Length - 1
            kpiListe(i).Location = New Point(30 + i * (kpiW + kpiGap), kpiY)
            kpiListe(i).Size = New Size(kpiW, 96)
        Next

        ' Arac cubugu (gruplu, kaydirilamaz)
        Dim araclar As New FlowLayoutPanel() With {
            .Location = New Point(30, 312),
            .Size = New Size(1180, 140),
            .BackColor = C_PANEL,
            .Padding = New Padding(18, 16, 18, 0),
            .WrapContents = True,
            .AutoScroll = False
        }
        BtnTara.Text = "📡 Ağı Tara"
        BtnYokla.Text = "🔄 Sürümleri Yokla"
        BtnGuncelle.Text = "⬆️ Seçilenleri Güncelle"
        BtnKilitle.Text = "🔒 Seçilenleri Kilitle"
        BtnAc.Text = "🔓 Seçilenleri Aç"
        BtnKurtar.Text = "🛟 Seçilileri Kurtar"
        BtnDuyuru.Text = "📢 Duyuru Gönder"
        BtnDuyuruTemizle.Text = "🧹 Duyuruları Temizle"
        BtnLog.Text = "📋 Seçililerin Logu"
        BtnEkle.Text = "➕ Tahta Ekle"
        BtnSil.Text = "🗑️ Sil"
        BtnSecretUret.Text = "🔁 Yeni Secret Üret ve Gönder"
        ' stil
        StilBtn(BtnTara, Nothing) : StilBtn(BtnYokla, Nothing)
        StilBtn(BtnGuncelle, Nothing, True)
        StilBtn(BtnKilitle, C_BAD) : StilBtn(BtnAc, C_OK) : StilBtn(BtnKurtar, C_WARN)
        StilBtn(BtnDuyuru, C_INFO) : StilBtn(BtnDuyuruTemizle, Nothing)
        StilBtn(BtnLog, Nothing) : StilBtn(BtnEkle, Nothing) : StilBtn(BtnSil, C_BAD)
        StilBtn(BtnSecretUret, C_ACCENT)
        Dim aracBtnlar() As Button = {BtnTara, BtnYokla, BtnGuncelle, BtnKilitle, BtnAc, BtnKurtar, BtnDuyuru, BtnDuyuruTemizle, BtnLog, BtnEkle, BtnSil, BtnSecretUret}
        For Each b As Button In aracBtnlar
            b.AutoSize = True
            b.Padding = New Padding(14, 9, 14, 9)
            b.Margin = New Padding(0, 0, 14, 14)
            araclar.Controls.Add(b)
        Next

        ' Paket + secret butonlari stil
        StilBtn(BtnPaket, Nothing) : StilBtn(BtnSecret, Nothing) : StilBtn(BtnSecretKilit, Nothing) : StilBtn(BtnSecretGoster, Nothing)
        BtnPaket.Text = "📦 Paket Seç..."
        BtnPaket.Size = New Size(156, 32)
        ' LblPaket ile BtnPaket cakismasin: paket sec sag ustte
        BtnPaket.Location = New Point(1052, 62)

        ' Tablo
        Liste.View = View.Details
        Liste.CheckBoxes = True
        Liste.FullRowSelect = True
        Liste.GridLines = False
        Liste.BorderStyle = BorderStyle.None
        Liste.BackColor = C_PANEL
        Liste.ForeColor = C_TXT
        Liste.HeaderStyle = ColumnHeaderStyle.Nonclickable
        Liste.OwnerDraw = True
        Liste.Location = New Point(30, 486)
        Liste.Size = New Size(1180, 236)
        Liste.Columns.Add("Tahta", 120)
        Liste.Columns.Add("Özel Ad", 140)
        Liste.Columns.Add("IP", 105)
        Liste.Columns.Add("Marka / Model", 200)
        Liste.Columns.Add("Dokunmatik", 120)
        Liste.Columns.Add("Sürüm", 85)
        Liste.Columns.Add("Kilit", 85)
        Liste.Columns.Add("Son Hata", 95)
        Liste.Columns.Add("Ajan", 65)
        Liste.Columns.Add("Durum", 135)

        ' Ilerleme + durum
        Bar.Location = New Point(30, 748)
        Bar.Size = New Size(1180, 8)
        LblDurum.AutoSize = True
        LblDurum.ForeColor = C_MUTED
        LblDurum.Font = New Font("Segoe UI", 8.75F, FontStyle.Regular)
        LblDurum.Location = New Point(30, 768)
        LblDurum.MaximumSize = New Size(1180, 0)

        ' Log
        Log.ReadOnly = True
        Log.BorderStyle = BorderStyle.None
        Log.BackColor = Color.FromArgb(7, 13, 24)
        Log.ForeColor = C_MUTED
        Log.Font = New Font("Consolas", 9.0F, FontStyle.Regular)
        Log.DetectUrls = False
        Log.ScrollBars = RichTextBoxScrollBars.Vertical
        Log.Location = New Point(30, 800)
        Log.Size = New Size(1180, 150)

        Me.Controls.AddRange({LblBaslik, LblPaket, BtnPaket, l2, TxtSecret, BtnSecret, BtnSecretKilit, BtnSecretGoster, l3,
                              kpi1, kpi2, kpi3, kpi4, kpi5,
                              araclar,
                              Liste, Bar, LblDurum, Log})
        AddHandler Me.FormClosing, AddressOf AnaKapaniyor
        AddHandler Me.Shown, Sub()
                                 Try
                                     SetWindowTheme(Liste.Handle, "DarkMode_Explorer", Nothing)
                                     SetWindowTheme(Log.Handle, "DarkMode_Explorer", Nothing)
                                 Catch
                                 End Try
                             End Sub
    End Sub

    Private Function KpiOlustur(renk As Color, baslik As String, ByRef numLabel As Label) As Panel
        Dim p As New Panel() With {.BackColor = C_PANEL}
        Dim n As New Label() With {.Text = "0", .AutoSize = True,
            .Font = New Font("Segoe UI Semibold", 17.0F, FontStyle.Bold), .ForeColor = renk, .Location = New Point(16, 10)}
        Dim l As New Label() With {.Text = baslik.ToUpperInvariant(), .AutoSize = True,
            .Font = New Font("Segoe UI", 8.0F, FontStyle.Regular), .ForeColor = C_MUTED, .Location = New Point(16, 60)}
        p.Controls.Add(n)
        p.Controls.Add(l)
        numLabel = n
        Return p
    End Function

    Private Sub StilBtn(b As Button, renk As Color?, Optional birincil As Boolean = False)
        b.FlatStyle = FlatStyle.Flat
        b.UseVisualStyleBackColor = False
        b.Font = New Font("Segoe UI", 9.25F, FontStyle.Regular)
        b.FlatAppearance.BorderSize = 1
        b.FlatAppearance.BorderColor = C_LINE
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(45, 55, 80)
        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(35, 45, 70)
        If birincil Then
            b.BackColor = C_ACCENT
            b.ForeColor = Color.White
            b.FlatAppearance.BorderSize = 0
        ElseIf renk.HasValue Then
            b.BackColor = C_BTN
            b.ForeColor = renk.Value
        Else
            b.BackColor = C_BTN
            b.ForeColor = C_TXT
        End If
    End Sub


    Private Sub AnaKapaniyor(sender As Object, e As FormClosingEventArgs)
        Try
            If _iptal IsNot Nothing Then _iptal.Cancel()
        Catch
        End Try
    End Sub

    Private Sub MainForm_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        Panodakiler = Ayarlar.PanoYukle()
        Dim s As String = Ayarlar.SecretYukle()
        If s = "" Then s = Ayarlar.TotpSecretDosyaOku(PaketAdaylari())
        If s = "" Then
            ' Ne secret.dat ne totp-secret.txt: gomulu varsayilana dus.
            s = Ayarlar.VarsayilanSecret()
            Yaz("Secret bulunamadı: gömülü varsayılan kullanılıyor.")
        End If
        TxtSecret.Text = s
        ' Acilista her zaman kilitli: degisiklik icin once Kilidi Ac.
        SecretKilitle(True)
        PaketOtoBul()
        ListeyiCiz()
        Yaz("Hazır. Önce paket + secret, sonra Ağı Tara / Sürümleri Yokla.")
    End Sub

    Private Sub Yaz(m As String)
        Try
            Dim zm As Color = C_MUTED
            Dim u As String = m.ToUpperInvariant()
            If u.Contains("HATA") OrElse u.Contains("BAŞARISIZ") OrElse u.Contains("BASARISIZ") OrElse u.Contains("ULAŞILAM") OrElse u.Contains("ULASILAM") Then
                zm = C_BAD
            ElseIf u.Contains("TAMAM") OrElse u.Contains("YÜKLENDİ") OrElse u.Contains("YUKLENDI") OrElse u.Contains("BAŞLATIL") Then
                zm = C_OK
            ElseIf u.Contains("DUYURU") OrElse u.Contains("TEMİZLE") OrElse u.Contains("UYARI") Then
                zm = C_WARN
            ElseIf u.Contains("GÜNCELLE") OrElse u.Contains("GÖNDER") OrElse u.Contains("TARA") OrElse u.Contains("YOKLA") Then
                zm = C_INFO
            End If
            Log.SelectionStart = Log.TextLength
            Log.SelectionLength = 0
            Log.SelectionColor = Color.FromArgb(100, 116, 139)
            Log.AppendText("[" & DateTime.Now.ToString("HH:mm:ss") & "] ")
            Log.SelectionColor = zm
            Log.AppendText(m & vbCrLf)
            Log.SelectionStart = Log.TextLength
            Log.ScrollToCaret()
        Catch
        End Try
    End Sub

    Private Sub PaketOtoBul()
        Try
            For Each aday As String In PaketAdaylari()
                If Directory.Exists(aday) AndAlso File.Exists(Path.Combine(aday, "version.txt")) Then
                    PaketYukle(aday)
                    If Paket IsNot Nothing Then Return
                End If
            Next
            LblPaket.Text = "Paket: yok (Paket Seç ile USB\payload gösterin)"
        Catch ex As Exception
            LblPaket.Text = "Paket hatası: " & ex.Message
        End Try
    End Sub

    ' exe nereden calisirsa calissin payload bulunur:
    ' USB koku (yaninda payload), publish/dev klasorleri, ust klasorler, takili bellekler.
    Private Function PaketAdaylari() As List(Of String)
        Dim adaylar As New List(Of String)()
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            Dim d As String = exeDir
            For i As Integer = 1 To 8
                If String.IsNullOrEmpty(d) Then Exit For
                Dim p1 As String = Path.Combine(d, "payload")
                Dim p2 As String = Path.Combine(d, "USB", "payload")
                If Not adaylar.Contains(p1) Then adaylar.Add(p1)
                If Not adaylar.Contains(p2) Then adaylar.Add(p2)
                d = Path.GetDirectoryName(d)
            Next
        Catch
        End Try
        Try
            For Each drv As DriveInfo In DriveInfo.GetDrives()
                If drv.DriveType = DriveType.Removable AndAlso drv.IsReady Then
                    Dim r1 As String = Path.Combine(drv.RootDirectory.FullName, "payload")
                    Dim r2 As String = Path.Combine(drv.RootDirectory.FullName, "USB", "payload")
                    If Not adaylar.Contains(r1) Then adaylar.Add(r1)
                    If Not adaylar.Contains(r2) Then adaylar.Add(r2)
                End If
            Next
        Catch
        End Try
        Return adaylar
    End Function

    Private Sub PaketYukle(klasor As String)
        Try
            Dim eksik As New List(Of String)()
            For Each ad As String In {"version.txt", "Security-BackgroundService.exe", "keepalive.exe", "yedek.dat"}
                If Not File.Exists(Path.Combine(klasor, ad)) Then eksik.Add(ad)
            Next
            If eksik.Count > 0 Then
                Paket = Nothing
                LblPaket.Text = "Paket eksik (" & String.Join(", ", eksik) & "): " & klasor
                Yaz("Paket eksik: " & String.Join(", ", eksik))
                Exit Sub
            End If
            Dim ver As String = File.ReadAllText(Path.Combine(klasor, "version.txt")).Trim()
            Using ms As New MemoryStream()
                Using zip As New IO.Compression.ZipArchive(ms, IO.Compression.ZipArchiveMode.Create, True)
                    For Each f As String In Directory.GetFiles(klasor, "*", SearchOption.AllDirectories)
                        Dim ad As String = Path.GetFileName(f)
                        If ad.Equals("yedek-dagitim", StringComparison.OrdinalIgnoreCase) Then Continue For
                        Dim rel As String = f.Substring(klasor.Length).TrimStart(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, "/"c)
                        zip.CreateEntryFromFile(f, rel)
                    Next
                End Using
                Dim bayt As Byte() = ms.ToArray()
                Paket = New AgIstemci.GuncellemePaketi With {
                    .Surum = ver,
                    .Zip = bayt,
                    .Sha = AgIstemci.ShaHex(bayt)
                }
            End Using
            PaketYolu = klasor
            LblPaket.Text = "Paket: v" & ver & " (" & (Paket.Zip.Length \ 1024) & " KB) <- " & klasor
            Yaz("Paket yüklendi: v" & ver)
        Catch ex As Exception
            Paket = Nothing
            LblPaket.Text = "Paket hatası: " & ex.Message
        End Try
    End Sub

    Private Sub ListeyiCiz()
        Try
            Liste.BeginUpdate()
            Liste.Items.Clear()
            For Each t As AgIstemci.TahtaBilgi In Panodakiler
                Dim ozel As String = If(String.IsNullOrWhiteSpace(t.OzelAd), "Özel ad girmek için çift tıklayın", t.OzelAd)
                Dim cihaz As String = If(String.IsNullOrWhiteSpace(t.Model), "?", t.Model)
                If Not String.IsNullOrWhiteSpace(t.Panel) Then cihaz &= " • " & t.Panel
                Dim dokun As String = "?"
                If t.Touch = "OK" Then
                    dokun = "OK"
                ElseIf t.Touch = "TSYOK" Then
                    dokun = "TS Yok"
                ElseIf t.Touch = "HIDYOK" Then
                    dokun = "HID Yok"
                ElseIf t.Touch = "YOK" Then
                    dokun = "Hancer Yok"
                End If
                Dim it As New ListViewItem(New String() {t.Ad, ozel, t.Ip, cihaz, dokun, t.Surum, t.Kilit, t.SonHata, t.Ajan, t.Durum}) With {.UseItemStyleForSubItems = False}
                it.Checked = (t.Durum = "ESKİ")
                it.Tag = t
                Dim eskiMi As Boolean = (t.Durum = "ESKİ")
                Dim tamamMi As Boolean = (t.Durum IsNot Nothing AndAlso t.Durum.StartsWith("TAMAM"))
                Dim arka As Color = If(eskiMi, Color.FromArgb(46, 34, 18), If(tamamMi, Color.FromArgb(17, 40, 30), C_PANEL))
                it.BackColor = arka
                it.ForeColor = C_TXT
                For i As Integer = 0 To it.SubItems.Count - 1
                    it.SubItems(i).BackColor = arka
                    it.SubItems(i).ForeColor = C_TXT
                Next
                it.SubItems(1).ForeColor = If(String.IsNullOrWhiteSpace(t.OzelAd), Color.FromArgb(120, 135, 160), C_TXT)
                it.SubItems(3).ForeColor = If(String.IsNullOrWhiteSpace(t.Model) AndAlso String.IsNullOrWhiteSpace(t.Panel), C_MUTED, C_TXT)
                it.SubItems(4).ForeColor = If(t.Touch = "OK", C_OK, If(String.IsNullOrWhiteSpace(t.Touch), C_MUTED, C_WARN))
                it.SubItems(5).ForeColor = If(eskiMi, C_WARN, C_INFO)
                it.SubItems(6).ForeColor = If(t.Kilit = "Kilitli", C_BAD, If(t.Kilit = "Açık", C_OK, C_MUTED))
                it.SubItems(7).ForeColor = If(String.IsNullOrWhiteSpace(t.SonHata), C_MUTED, C_WARN)
                it.SubItems(8).ForeColor = If(t.Ajan IsNot Nothing AndAlso t.Ajan.StartsWith("Var"), C_OK, C_MUTED)
                it.SubItems(9).ForeColor = If(t.Durum IsNot Nothing AndAlso t.Durum.StartsWith("HATA"), C_BAD, C_MUTED)
                Liste.Items.Add(it)
            Next
            Liste.EndUpdate()
            GuncelKpi()
            Dim eski As Integer = Panodakiler.Where(Function(x) x.Durum = "ESKİ").Count()
            LblDurum.Text = Panodakiler.Count & " tahta, " & eski & " eski sürüm (otomatik işaretli)."
        Catch
        End Try
    End Sub

    ' KPI kartlarini guncel verilerle doldurur.
    Private Sub GuncelKpi()
        Try
            _kpiToplamN.Text = Panodakiler.Count.ToString()
            Dim secili As Integer = 0
            For Each it As ListViewItem In Liste.Items
                If it.Checked Then secili += 1
            Next
            _kpiSeciliN.Text = secili.ToString()
            _kpiKilitliN.Text = Panodakiler.Where(Function(x) x.Kilit = "Kilitli").Count().ToString()
            _kpiEskiN.Text = Panodakiler.Where(Function(x) x.Durum = "ESKİ").Count().ToString()
            _kpiAjanN.Text = Panodakiler.Where(Function(x) x.Ajan IsNot Nothing AndAlso x.Ajan.StartsWith("Var")).Count().ToString()
        Catch
        End Try
    End Sub

    ' ---- Tablo OwnerDraw: koyu baslik + renkli pill hucreleri ----
    Private _colBaslikFont As New Font("Segoe UI", 8.5F, FontStyle.Bold)
    Private _hucreFont As New Font("Segoe UI", 9.0F, FontStyle.Regular)
    Private _hucreBoldFont As New Font("Segoe UI Semibold", 9.0F, FontStyle.Bold)

    Private Sub Liste_DrawColumnHeader(sender As Object, e As DrawListViewColumnHeaderEventArgs) Handles Liste.DrawColumnHeader
        Try
            Using b As New SolidBrush(C_PANEL2)
                e.Graphics.FillRectangle(b, e.Bounds)
            End Using
            Using p As New Pen(C_LINE)
                e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1)
            End Using
            TextRenderer.DrawText(e.Graphics, e.Header.Text, _colBaslikFont,
                New Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), C_MUTED,
                TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis)
        Catch
        End Try
    End Sub

    Private Sub Liste_DrawItem(sender As Object, e As DrawListViewItemEventArgs) Handles Liste.DrawItem
        Try
            Dim arka As Color = e.Item.BackColor
            If e.Item.Selected Then arka = Color.FromArgb(44, 56, 92)
            Using b As New SolidBrush(arka)
                e.Graphics.FillRectangle(b, e.Bounds)
            End Using
        Catch
        End Try
    End Sub

    Private Sub Liste_DrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs) Handles Liste.DrawSubItem
        Try
            Dim r As Rectangle = e.Bounds
            If e.ColumnIndex = 0 Then
                Dim kutu As New Rectangle(r.X + 7, r.Y + (r.Height - 15) \ 2, 15, 15)
                ControlPaint.DrawCheckBox(e.Graphics, kutu, If(e.Item.Checked, ButtonState.Checked, ButtonState.Normal))
                Dim tr As New Rectangle(kutu.Right + 8, r.Y, r.Width - (kutu.Right + 8 - r.X) - 4, r.Height)
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, _hucreBoldFont, tr, C_TXT,
                    TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis)
                Return
            End If
            If e.ColumnIndex = 5 OrElse e.ColumnIndex = 6 OrElse e.ColumnIndex = 8 Then
                Dim t As AgIstemci.TahtaBilgi = TryCast(e.Item.Tag, AgIstemci.TahtaBilgi)
                PillCiz(e.Graphics, r, e.SubItem.Text, e.ColumnIndex, t)
                Return
            End If
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, _hucreFont,
                New Rectangle(r.X + 6, r.Y, r.Width - 10, r.Height), e.SubItem.ForeColor,
                TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        Catch
        End Try
    End Sub

    Private Sub PillCiz(g As Graphics, r As Rectangle, metin As String, kolon As Integer, t As AgIstemci.TahtaBilgi)
        metin = If(metin, "")
        If metin = "" OrElse metin = "—" OrElse metin = "?" Then
            TextRenderer.DrawText(g, metin, _hucreFont, New Rectangle(r.X + 8, r.Y, r.Width - 12, r.Height), C_MUTED,
                TextFormatFlags.Left Or TextFormatFlags.VerticalCenter)
            Return
        End If
        Dim dolgu As Color = Color.FromArgb(35, 45, 70)
        Dim yazi As Color = C_TXT
        Select Case kolon
            Case 5 ' Surum
                If t IsNot Nothing AndAlso t.Durum = "ESKİ" Then
                    dolgu = Color.FromArgb(58, 42, 16) : yazi = Color.FromArgb(252, 211, 77)
                Else
                    dolgu = Color.FromArgb(18, 45, 66) : yazi = Color.FromArgb(125, 211, 252)
                End If
            Case 6 ' Kilit
                If metin = "Kilitli" Then
                    dolgu = Color.FromArgb(60, 24, 26) : yazi = Color.FromArgb(252, 165, 165)
                Else
                    dolgu = Color.FromArgb(18, 45, 30) : yazi = Color.FromArgb(134, 239, 172)
                End If
            Case 8 ' Ajan
                If metin.StartsWith("Var") Then
                    dolgu = Color.FromArgb(18, 45, 30) : yazi = Color.FromArgb(134, 239, 172)
                Else
                    dolgu = Color.FromArgb(48, 36, 18) : yazi = Color.FromArgb(252, 211, 77)
                End If
        End Select
        Dim olc As Size = TextRenderer.MeasureText(metin, _hucreFont)
        Dim w As Integer = Math.Min(r.Width - 10, olc.Width + 18)
        Dim h As Integer = 21
        Dim pr As New Rectangle(r.X + 6, r.Y + (r.Height - h) \ 2, w, h)
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using path As Drawing2D.GraphicsPath = YuvarlakYol(pr, h \ 2)
            Using b As New SolidBrush(dolgu)
                g.FillPath(b, path)
            End Using
        End Using
        TextRenderer.DrawText(g, metin, _hucreFont, pr, yazi,
            TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis)
    End Sub

    Private Function YuvarlakYol(r As Rectangle, yaricap As Integer) As Drawing2D.GraphicsPath
        Dim yol As New Drawing2D.GraphicsPath()
        Dim d As Integer = yaricap * 2
        yol.AddArc(r.X, r.Y, d, d, 180, 90)
        yol.AddArc(r.Right - d, r.Y, d, d, 270, 90)
        yol.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
        yol.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
        yol.CloseFigure()
        Return yol
    End Function

    Private Sub PanoKaydet()
        Ayarlar.PanoKaydet(Panodakiler)
    End Sub

    ' Ozel ad sutununa cift tik: IP bazinda kalici ozel ad.
    Private Sub Liste_DoubleClick(sender As Object, e As EventArgs) Handles Liste.MouseDoubleClick
        Try
            Dim m As MouseEventArgs = TryCast(e, MouseEventArgs)
            If m Is Nothing Then Exit Sub
            Dim vur = Liste.HitTest(m.X, m.Y)
            If vur.Item Is Nothing OrElse vur.SubItem Is Nothing Then Exit Sub
            If vur.Item.SubItems.IndexOf(vur.SubItem) <> 1 Then Exit Sub
            Dim t As AgIstemci.TahtaBilgi = TryCast(vur.Item.Tag, AgIstemci.TahtaBilgi)
            If t Is Nothing Then Exit Sub
            Dim giris As String = InputBox("Özel ad (" & t.Ip & "):", "Özel Ad", If(t.OzelAd, ""))
            If giris Is Nothing OrElse String.IsNullOrWhiteSpace(giris) Then Exit Sub
            t.OzelAd = giris.Trim()
            PanoKaydet()
            ListeyiCiz()
            Yaz(t.Ip & ": özel ad kaydedildi.")
        Catch
        End Try
    End Sub

    Private Async Sub BtnTara_Click(sender As Object, e As EventArgs) Handles BtnTara.Click
        If _mesgul Then Exit Sub
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnTara.Enabled = False
        Yaz("Alt ağ taranıyor (47820)...")
        Try
            Dim prog = New Progress(Of String)(Sub(ip As String) LblDurum.Text = "Taranıyor: " & ip)
            Dim bulunan As List(Of AgIstemci.TahtaBilgi) = Await AgIstemci.TaraAsync(prog, _iptal.Token)
            Dim eklenen As Integer = 0
            For Each b As AgIstemci.TahtaBilgi In bulunan
                If Not Panodakiler.Any(Function(x) x.Ip = b.Ip) Then
                    Panodakiler.Add(b)
                    eklenen += 1
                Else
                    Dim m As AgIstemci.TahtaBilgi = Panodakiler.First(Function(x) x.Ip = b.Ip)
                    m.Surum = b.Surum
                    If Not String.IsNullOrWhiteSpace(b.Model) Then m.Model = b.Model
                    If Not String.IsNullOrWhiteSpace(b.Panel) Then m.Panel = b.Panel
                    If Not String.IsNullOrWhiteSpace(b.Touch) Then m.Touch = b.Touch
                End If
            Next
            PanoKaydet()
            ListeyiCiz()
            Yaz("Tarama bitti: " & bulunan.Count & " tahta (" & eklenen & " yeni).")
            Await SurumleriYokla(False)
        Catch ex As Exception
            Yaz("Tarama hatası/iptal: " & ex.Message)
        Finally
            BtnTara.Enabled = True
            _mesgul = False
        End Try
    End Sub

    Private Async Sub BtnYokla_Click(sender As Object, e As EventArgs) Handles BtnYokla.Click
        If _mesgul Then Exit Sub
        Await SurumleriYokla(True)
    End Sub

    Private Async Function SurumleriYokla(bilgilendir As Boolean) As Task
        If Panodakiler.Count = 0 Then
            Yaz("Pano boş: önce Ağı Tara veya Tahta Ekle.")
            Return
        End If
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnYokla.Enabled = False
        Try
            Dim paketVer As String = If(Paket Is Nothing, "", Paket.Surum)
            For Each t As AgIstemci.TahtaBilgi In Panodakiler
                Dim p = Await AgIstemci.PingAsync(t.Ip, AgIstemci.VARSAYILAN_PORT)
                If p.ok Then
                    t.Surum = p.msg.TrimStart("v"c, "V"c)
                    If Not String.IsNullOrWhiteSpace(p.model) Then t.Model = p.model
                    If Not String.IsNullOrWhiteSpace(p.panel) Then t.Panel = p.panel
                    If Not String.IsNullOrWhiteSpace(p.touch) Then t.Touch = p.touch
                    If paketVer <> "" AndAlso AgIstemci.SurumKarsilastir(paketVer, t.Surum) > 0 Then
                        t.Durum = "ESKİ"
                    ElseIf paketVer <> "" Then
                        t.Durum = "Güncel"
                    Else
                        t.Durum = ""
                    End If
                    Dim k = Await AgIstemci.DurumAsync(t.Ip, AgIstemci.VARSAYILAN_PORT)
                    If k.ok Then
                        t.Kilit = If(k.msg = "acik", "Açık", If(k.msg = "kilitli", "Kilitli", k.msg))
                    Else
                        t.Kilit = "?"
                    End If
                    Dim a = Await AgIstemci.AjanPingAsync(t.Ip)
                    t.Ajan = If(a.ok, "Var", "Yok")
                    If a.ok Then
                        Dim m As New System.Text.RegularExpressions.Regex("stash:(\S+)")
                        Dim mm As System.Text.RegularExpressions.Match = m.Match(a.msg)
                        If mm.Success AndAlso mm.Groups(1).Value <> "" AndAlso mm.Groups(1).Value <> "yok" Then
                            t.Ajan = "Var (" & mm.Groups(1).Value & ")"
                        End If
                    End If
                Else
                    Dim a2 = Await AgIstemci.AjanPingAsync(t.Ip)
                    If a2.ok Then
                        Dim m2 As New System.Text.RegularExpressions.Regex("stash:(\S+)")
                        Dim mm2 As System.Text.RegularExpressions.Match = m2.Match(a2.msg)
                        Dim sv As String = If(mm2.Success, mm2.Groups(1).Value, "?")
                        t.Durum = "UYGULAMA YOK (stash " & sv & ")"
                        t.Ajan = "Var"
                        t.Surum = "?"
                    Else
                        t.Durum = "Ulaşılamıyor"
                        t.Ajan = "?"
                    End If
                    t.Kilit = "?"
                End If
                ListeyiCiz()
                _iptal.Token.ThrowIfCancellationRequested()
            Next
            If bilgilendir Then Yaz("Sürüm yoklama bitti.")
        Catch ex As Exception
            Yaz("Yoklama hatası/iptal: " & ex.Message)
        Finally
            BtnYokla.Enabled = True
            _mesgul = False
        End Try
    End Function

    Private Async Sub BtnGuncelle_Click(sender As Object, e As EventArgs) Handles BtnGuncelle.Click
        If _mesgul Then Exit Sub
        If Paket Is Nothing Then
            Yaz("Önce paket seçin (USB\payload).")
            Exit Sub
        End If
        Dim sec As String = TxtSecret.Text.Trim().Replace(" ", "").ToUpperInvariant()
        If sec.Length < 16 Then
            Yaz("Önce okul secret girip Kaydet'e basın.")
            Exit Sub
        End If
        Dim secBayt As Byte() = Nothing
        Try
            secBayt = AgIstemci.Base32Coz(sec)
        Catch ex As Exception
            Yaz("Secret hatalı: " & ex.Message)
            Exit Sub
        End Try
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok (eskiler otomatik isaretlenir).")
            Exit Sub
        End If
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnGuncelle.Enabled = False
        Try
            Dim n As Integer = 0
            For Each t As AgIstemci.TahtaBilgi In hedefler
                n += 1
                ' Gonderim oncesi taze surum kontrolu: guncel/yeni/ulasilamaz tahtaya paket gitmez.
                t.Durum = "Sürüm kontrol..."
                ListeyiCiz()
                Dim pv = Await AgIstemci.PingAsync(t.Ip, AgIstemci.VARSAYILAN_PORT)
                If Not pv.ok Then
                    t.Durum = "ATLANDI: ulaşılamıyor"
                    t.Kilit = "?"
                    Yaz(t.Ip & " (" & n & "/" & hedefler.Count & "): " & t.Durum)
                    ListeyiCiz()
                    Continue For
                End If
                t.Surum = pv.msg.TrimStart("v"c, "V"c)
                If Not String.IsNullOrWhiteSpace(pv.model) Then t.Model = pv.model
                If Not String.IsNullOrWhiteSpace(pv.panel) Then t.Panel = pv.panel
                If Not String.IsNullOrWhiteSpace(pv.touch) Then t.Touch = pv.touch
                If AgIstemci.SurumKarsilastir(Paket.Surum, t.Surum) <= 0 Then
                    t.Durum = "ATLANDI: zaten güncel (v" & t.Surum & ")"
                    Yaz(t.Ip & " (" & n & "/" & hedefler.Count & "): " & t.Durum)
                    ListeyiCiz()
                    Continue For
                End If
                t.Durum = "Gönderiliyor..."
                ListeyiCiz()
                Bar.Value = 0
                Dim prog = New Progress(Of Integer)(Sub(yuzde As Integer) Bar.Value = Math.Min(100, Math.Max(0, yuzde)))
                Dim r = Await AgIstemci.GonderAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt, Paket, prog, _iptal.Token)
                If r.ok Then
                    t.Durum = "TAMAM: " & r.msg
                    t.Surum = Paket.Surum
                Else
                    t.Durum = "HATA: " & r.msg
                End If
                Yaz(t.Ip & " (" & n & "/" & hedefler.Count & "): " & t.Durum)
                ListeyiCiz()
            Next
            Yaz("Toplu gönderim bitti.")
        Catch ex As Exception
            Yaz("Gönderim hatası/iptal: " & ex.Message)
        Finally
            Bar.Value = 0
            BtnGuncelle.Enabled = True
            _mesgul = False
        End Try
    End Sub

    ' Tum isaretli tahtalara YENI okul secret'i uretip gonderir.
    ' Guvenlik: once mevcut anahtarla imzalanip gonderilir; butun tahtalar
    ' basarili olursa controller da yeni anahtari kaydeder. Herhangi biri
    ' basarisiz olursa, yeni anahtari almis tahtalar ESKI anahtara geri
    ' cevrilir (kismi/bozuk dagitimdan kacinilir).
    Private Async Sub BtnSecretUret_Click(sender As Object, e As EventArgs) Handles BtnSecretUret.Click
        If _mesgul Then Exit Sub
        Dim mevcut As String = TxtSecret.Text.Trim().Replace(" ", "").ToUpperInvariant()
        If mevcut.Length < 16 Then
            Yaz("Önce okul secret girip Kaydet'e basın.")
            Exit Sub
        End If
        Dim secBayt As Byte() = Nothing
        Try
            secBayt = AgIstemci.Base32Coz(mevcut)
        Catch ex As Exception
            Yaz("Secret hatalı: " & ex.Message)
            Exit Sub
        End Try
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok (eskiler otomatik isaretlenir).")
            Exit Sub
        End If

        Dim yeni As String = AgIstemci.YeniSecretUret()
        Dim onay As DialogResult = MessageBox.Show(Me,
            "Seçili " & hedefler.Count & " tahtaya YENİ okul anahtarı gönderilecek:" & vbCrLf & vbCrLf &
            yeni & vbCrLf & vbCrLf &
            "• Tüm tahtalar güncellenirse controller da bu anahtarı kaydeder." & vbCrLf &
            "• Eski Authenticator kayıtları ARTIK ÇALIŞMAZ." & vbCrLf &
            "• Yeni anahtarı Authenticator'a eklemeniz gerekir." & vbCrLf & vbCrLf &
            "Devam edilsin mi?", "Yeni Secret", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
        If onay <> DialogResult.Yes Then Exit Sub

        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnSecretUret.Enabled = False
        Dim basarili As New List(Of AgIstemci.TahtaBilgi)()
        Dim hatali As New List(Of AgIstemci.TahtaBilgi)()
        Try
            For Each t As AgIstemci.TahtaBilgi In hedefler
                t.Durum = "Secret güncelleniyor..."
                ListeyiCiz()
                Dim r = Await AgIstemci.SecretGonderAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt, yeni)
                If r.ok Then
                    t.Durum = "TAMAM: secret güncellendi"
                    basarili.Add(t)
                Else
                    t.Durum = "HATA: " & r.msg
                    hatali.Add(t)
                End If
                Yaz(t.Ip & ": " & t.Durum)
                ListeyiCiz()
            Next

            If hatali.Count = 0 Then
                If Ayarlar.SecretKaydet(yeni) Then
                    TxtSecret.Text = yeni
                    Yaz("Yeni secret TÜM tahtalara uygulandı ve controller'a kaydedildi.")
                Else
                    Yaz("UYARI: Tahtalar güncellendi ama secret kaydedilemedi! Yeni secret: " & yeni)
                End If
            Else
                ' Kismi dagitim: yeni anahtari almis tahtalari ESKI anahtara geri dondur.
                Yaz("Ulaşılamayan tahta var (" & hatali.Count & "). Değişiklik geri alınıyor...")
                Dim yeniBayt As Byte() = AgIstemci.Base32Coz(yeni)
                For Each t As AgIstemci.TahtaBilgi In basarili
                    Dim rb = Await AgIstemci.SecretGonderAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, yeniBayt, mevcut)
                    If rb.ok Then
                        t.Durum = "GERİ ALINDI (eski secret)"
                    Else
                        t.Durum = "KRİTİK: geri alınamadı - " & rb.msg
                        Yaz("KRİTİK: " & t.Ip & " yeni secret ile kaldı, eski secret ile erişilemez!")
                    End If
                    ListeyiCiz()
                Next
                Yaz("Değişiklik geri alındı; eski secret korundu.")
            End If
        Catch ex As Exception
            Yaz("Secret güncelleme hatası/iptal: " & ex.Message)
        Finally
            Bar.Value = 0
            BtnSecretUret.Enabled = True
            _mesgul = False
        End Try
    End Sub

    Private Sub BtnEkle_Click(sender As Object, e As EventArgs) Handles BtnEkle.Click
        Dim ip As String = InputBox("Tahta IP adresi:", "Tahta Ekle", "192.168.1.")
        If String.IsNullOrWhiteSpace(ip) Then Exit Sub
        ip = ip.Trim()
        If Panodakiler.Any(Function(x) x.Ip = ip) Then Exit Sub
        Panodakiler.Add(New AgIstemci.TahtaBilgi With {.Ad = "Tahta-" & ip, .Ip = ip, .Surum = "?", .Durum = ""})
        PanoKaydet()
        ListeyiCiz()
    End Sub

    Private Function SonHataBul(satirlar As List(Of String)) As String
        Try
            Dim rx As New System.Text.RegularExpressions.Regex("\|E\d{3}\|")
            For i As Integer = satirlar.Count - 1 To 0 Step -1
                Dim m As System.Text.RegularExpressions.Match = rx.Match(satirlar(i))
                If m.Success Then Return m.Value.Trim("|"c)
            Next
        Catch
        End Try
        Return ""
    End Function

    Private Async Sub BtnLog_Click(sender As Object, e As EventArgs) Handles BtnLog.Click
        If _mesgul Then Exit Sub
        Dim secBayt As Byte() = KilitSecretBayt()
        If secBayt Is Nothing Then Exit Sub
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok.")
            Exit Sub
        End If
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnLog.Enabled = False
        Try
            For Each t As AgIstemci.TahtaBilgi In hedefler
                t.Durum = "Log okunuyor..."
                ListeyiCiz()
                Dim r = Await AgIstemci.LogOkuAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt, 100)
                If Not r.ok Then
                    t.Durum = "HATA: " & r.msg
                    Yaz(t.Ip & ": log okunamadı: " & r.msg)
                    ListeyiCiz()
                    Continue For
                End If
                t.SonHata = SonHataBul(r.satirlar)
                t.Durum = "Log okundu (" & r.satirlar.Count & " satır)"
                ListeyiCiz()
                Yaz(t.Ip & ": " & r.satirlar.Count & " satır log alındı.")
                Using f As New LogForm(t.Ad & " [" & t.Ip & "]", r.satirlar)
                    Dim sonuc As DialogResult = f.ShowDialog(Me)
                    If sonuc = DialogResult.Yes AndAlso f.TemizleIstendi Then
                        Dim c = Await AgIstemci.LogTemizleAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt)
                        If c.ok Then
                            t.SonHata = ""
                            t.Durum = "Log temizlendi"
                            Yaz(t.Ip & ": log temizlendi.")
                        Else
                            t.Durum = "HATA: " & c.msg
                            Yaz(t.Ip & ": temizlenemedi: " & c.msg)
                        End If
                        ListeyiCiz()
                    End If
                End Using
            Next
        Catch ex As Exception
            Yaz("Log hatası/iptal: " & ex.Message)
        Finally
            BtnLog.Enabled = True
            _mesgul = False
        End Try
    End Sub

    Private Sub BtnSil_Click(sender As Object, e As EventArgs) Handles BtnSil.Click
        Dim silinecek As New List(Of AgIstemci.TahtaBilgi)()
        For Each it As ListViewItem In Liste.Items
            If it.Selected Then silinecek.Add(DirectCast(it.Tag, AgIstemci.TahtaBilgi))
        Next
        For Each t As AgIstemci.TahtaBilgi In silinecek
            Panodakiler.Remove(t)
        Next
        PanoKaydet()
        ListeyiCiz()
    End Sub

    Private Function KilitSecretBayt() As Byte()
        Dim sec As String = TxtSecret.Text.Trim().Replace(" ", "").ToUpperInvariant()
        If sec.Length < 16 Then
            Yaz("Önce okul secret girip Kaydet'e basın.")
            Return Nothing
        End If
        Try
            Dim b As Byte() = AgIstemci.Base32Coz(sec)
            If b.Length < 10 Then
                Yaz("Secret çok kısa.")
                Return Nothing
            End If
            Return b
        Catch ex As Exception
            Yaz("Secret hatalı: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Function IsaretliTahtalar() As List(Of AgIstemci.TahtaBilgi)
        Dim isaretli As New List(Of AgIstemci.TahtaBilgi)()
        For Each it As ListViewItem In Liste.Items
            If it.Checked Then isaretli.Add(DirectCast(it.Tag, AgIstemci.TahtaBilgi))
        Next
        Return isaretli
    End Function

    Private Function SeciliTahtalar() As List(Of AgIstemci.TahtaBilgi)
        Dim secilen As New List(Of AgIstemci.TahtaBilgi)()
        For Each it As ListViewItem In Liste.Items
            If it.Selected Then secilen.Add(DirectCast(it.Tag, AgIstemci.TahtaBilgi))
        Next
        Return secilen
    End Function

    Private Async Sub BtnKilitle_Click(sender As Object, e As EventArgs) Handles BtnKilitle.Click
        Await KilitKomutGonder(True)
    End Sub

    Private Async Sub BtnAc_Click(sender As Object, e As EventArgs) Handles BtnAc.Click
        Await KilitKomutGonder(False)
    End Sub

    Private Async Sub BtnKurtar_Click(sender As Object, e As EventArgs) Handles BtnKurtar.Click
        If _mesgul Then Exit Sub
        If Paket Is Nothing Then
            Yaz("Önce paket seçin (USB\payload).")
            Exit Sub
        End If
        Dim sec As String = TxtSecret.Text.Trim().Replace(" ", "").ToUpperInvariant()
        If sec.Length < 16 Then
            Yaz("Önce okul secret girip Kaydet'e basın.")
            Exit Sub
        End If
        Dim secBayt As Byte() = Nothing
        Try
            secBayt = AgIstemci.Base32Coz(sec)
        Catch ex As Exception
            Yaz("Secret hatalı: " & ex.Message)
            Exit Sub
        End Try
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok.")
            Exit Sub
        End If
        Dim r As DialogResult = MessageBox.Show(Me, hedefler.Count & " tahtaya komple kurulum (recover) gönderilsin mi?" & vbCrLf &
            "Mevcut program klasörü üzerine yazılır, yedek.dat korunur.",
            "Kurtar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        If r <> DialogResult.Yes Then Exit Sub
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnKurtar.Enabled = False
        Try
            Dim n As Integer = 0
            For Each t As AgIstemci.TahtaBilgi In hedefler
                n += 1
                t.Durum = "Kurtarılıyor..."
                ListeyiCiz()
                Bar.Value = 0
                Dim prog = New Progress(Of Integer)(Sub(yuzde As Integer) Bar.Value = Math.Min(100, Math.Max(0, yuzde)))
                Dim g = Await AgIstemci.GonderAsync(t.Ip, AgIstemci.AJAN_PORT, secBayt, Paket, prog, _iptal.Token)
                If g.ok Then
                    t.Durum = "TAMAM: " & g.msg
                    t.Surum = Paket.Surum
                Else
                    t.Durum = "HATA: " & g.msg
                End If
                Yaz(t.Ip & " (" & n & "/" & hedefler.Count & "): " & t.Durum)
                ListeyiCiz()
            Next
            Yaz("Kurtarma bitti.")
        Catch ex As Exception
            Yaz("Kurtarma hatası/iptal: " & ex.Message)
        Finally
            Bar.Value = 0
            BtnKurtar.Enabled = True
            _mesgul = False
        End Try
    End Sub

    Private Async Function KilitKomutGonder(kilitle As Boolean) As Task
        If _mesgul Then Exit Function
        Dim secBayt As Byte() = KilitSecretBayt()
        If secBayt Is Nothing Then Exit Function
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok (eskiler otomatik isaretlenir).")
            Exit Function
        End If
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnKilitle.Enabled = False
        BtnAc.Enabled = False
        Try
            Dim eylem As String = If(kilitle, "Kilitleniyor", "Açılıyor")
            For Each t As AgIstemci.TahtaBilgi In hedefler
                t.Durum = eylem & "..."
                ListeyiCiz()
                Dim r = Await AgIstemci.KilitKomutAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt, kilitle)
                If r.ok Then
                    t.Durum = "TAMAM: " & r.msg
                    t.Kilit = If(kilitle, "Kilitli", "Açık")
                Else
                    t.Durum = "HATA: " & r.msg
                End If
                Yaz(t.Ip & ": " & t.Durum)
                ListeyiCiz()
            Next
        Catch ex As Exception
            Yaz("Kilit komutu hatası/iptal: " & ex.Message)
        Finally
            BtnKilitle.Enabled = True
            BtnAc.Enabled = True
            _mesgul = False
        End Try
    End Function

    Private Function DuyuruOnay(hedefler As List(Of AgIstemci.TahtaBilgi), ByRef metin As String, ByRef dk As Integer, ByRef gorselYol As String, ByRef mod_ As String) As Boolean
        metin = ""
        dk = 40
        gorselYol = ""
        mod_ = "kilitlenince"
        Dim seciliGorsel As String = ""
        Dim gorselMs As IO.MemoryStream = Nothing
        Try
            Using dlg As New Form()
                dlg.Text = "Duyuru Önizleme ve Onay"
                dlg.ClientSize = New Size(680, 620)
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog
                dlg.StartPosition = FormStartPosition.CenterParent
                dlg.MaximizeBox = False
                dlg.MinimizeBox = False
                ' 1) Metin girisi (son taslak varsa onceden doldurulur)
                Dim taslak As Ayarlar.DuyuruTaslak = Ayarlar.DuyuruTaslakYukle()
                Dim lblMetin As New Label() With {.Text = "Duyuru metni:", .AutoSize = True, .Location = New Point(18, 18)}
                dlg.Controls.Add(lblMetin)
                Dim txt As New TextBox() With {.Multiline = True, .ScrollBars = ScrollBars.Vertical, .Location = New Point(18, 42), .Size = New Size(644, 58), .MaxLength = 500}
                txt.Text = If(taslak.Metin, "")
                dlg.Controls.Add(txt)
                ' 2) Tahta kilit ekrani gorunumuyle onizleme (yazi: sari kayan; gorsel: ortali resim)
                Dim pnl As New Panel() With {.BackColor = Color.Black, .Location = New Point(18, 112), .Size = New Size(644, 150), .BorderStyle = BorderStyle.FixedSingle}
                Dim wb As New WebBrowser() With {.Dock = DockStyle.Fill, .AllowNavigation = False, .IsWebBrowserContextMenuEnabled = False, .WebBrowserShortcutsEnabled = False}
                Dim pcb As New PictureBox() With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black, .Visible = False}
                pnl.Controls.Add(wb)
                pnl.Controls.Add(pcb)
                ' Gorsel secilince: kilit ekraninda nasil gorunecegini tam ekran gosterir.
                Dim btnTamEkran As New Button() With {.Text = "⛶ Kilit ekranı önizlemesi", .Size = New Size(200, 26), .Location = New Point(6, 118), .Visible = False, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(60, 60, 60), .ForeColor = Color.White}
                pnl.Controls.Add(btnTamEkran)
                btnTamEkran.BringToFront()
                dlg.Controls.Add(pnl)
                Dim onizlemeHazir As Boolean = False
                Dim sonGovde As String = ""
                ' Onizleme yerlesimi: metin ve gorsel birlikteyse gorsel ustte, yazi alttaki seritte.
                Dim OnizlemeYerlesim As Action = Sub()
                                                     Try
                                                         Dim w As Integer = pnl.ClientSize.Width
                                                         Dim h As Integer = pnl.ClientSize.Height
                                                         If w <= 0 OrElse h <= 0 Then Exit Sub
                                                         Dim yaziVar As Boolean = Not String.IsNullOrWhiteSpace(txt.Text)
                                                         Dim gorselVar As Boolean = (seciliGorsel <> "")
                                                         If gorselVar AndAlso yaziVar Then
                                                             Dim mh As Integer = Math.Min(44, Math.Max(28, CInt(h * 0.3)))
                                                             pcb.Dock = DockStyle.None
                                                             pcb.Bounds = New Rectangle(0, 0, w, h - mh)
                                                             wb.Dock = DockStyle.None
                                                             wb.Bounds = New Rectangle(0, h - mh, w, mh)
                                                             pcb.Visible = True
                                                             wb.Visible = True
                                                             wb.BringToFront()
                                                         ElseIf gorselVar Then
                                                             wb.Visible = False
                                                             pcb.Dock = DockStyle.Fill
                                                             pcb.Visible = True
                                                             pcb.BringToFront()
                                                         Else
                                                             pcb.Visible = False
                                                             wb.Dock = DockStyle.Fill
                                                             wb.Visible = True
                                                         End If
                                                         btnTamEkran.BringToFront()
                                                     Catch
                                                     End Try
                                                 End Sub
                Dim Yenile As Action = Sub()
                                           Dim parcalar As New List(Of String)()
                                           For Each ln As String In txt.Text.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                                               If Not String.IsNullOrWhiteSpace(ln) Then parcalar.Add(System.Net.WebUtility.HtmlEncode(ln.Trim()))
                                           Next
                                           Dim govde As String = String.Join("&nbsp;&nbsp;&nbsp;&nbsp;🔵&nbsp;&nbsp;&nbsp;&nbsp;", parcalar)
                                           If govde = "" Then govde = "(yazı yok — yalnız görsel)"
                                           sonGovde = govde
                                           ' Onizleme dokumani bir kez kurulur; yazdikca yalnizca icerik guncellenir.
                                           ' Boylece her tus vurusunda yeniden navigasyon olmaz ve kayan yazi basa donmez.
                                           Dim domOk As Boolean = False
                                           If onizlemeHazir Then
                                               Try
                                                   If wb.Document IsNot Nothing Then
                                                       Dim el As HtmlElement = wb.Document.GetElementById("mi")
                                                       If el IsNot Nothing Then
                                                           el.InnerHtml = govde
                                                           domOk = True
                                                       End If
                                                   End If
                                               Catch
                                               End Try
                                               If Not domOk Then onizlemeHazir = False
                                           End If
                                           If Not domOk Then wb.DocumentText = DuyuruOnizlemeHtml(govde)
                                           OnizlemeYerlesim()
                                       End Sub
                AddHandler wb.DocumentCompleted, Sub()
                                                     onizlemeHazir = True
                                                     Try
                                                         If wb.Document IsNot Nothing Then
                                                             Dim el As HtmlElement = wb.Document.GetElementById("mi")
                                                             If el IsNot Nothing Then el.InnerHtml = sonGovde
                                                         End If
                                                     Catch
                                                     End Try
                                                 End Sub
                AddHandler txt.TextChanged, Sub() Yenile()
                Yenile()
                AddHandler btnTamEkran.Click, Sub() DuyuruGorselTamEkranOnizle(seciliGorsel, txt.Text)
                ' 3) Sure + gorsel (istege bagli)
                Dim lblSure As New Label() With {.Text = "Süre (dk):", .AutoSize = True, .Location = New Point(18, 282)}
                dlg.Controls.Add(lblSure)
                Dim num As New NumericUpDown() With {.Minimum = 1, .Maximum = 1440, .Value = 40, .Width = 80, .Location = New Point(126, 278)}
                dlg.Controls.Add(num)
                Try
                    num.Value = Math.Max(num.Minimum, Math.Min(num.Maximum, If(taslak.Dakika <= 0, 40, taslak.Dakika)))
                Catch
                End Try
                Dim lblNot As New Label() With {.Text = "(bitince otomatik temizlenir)", .AutoSize = True, .ForeColor = C_MUTED, .Location = New Point(226, 282)}
                dlg.Controls.Add(lblNot)
                Dim btnGorsel As New Button() With {.Text = "Görsel seç (isteğe bağlı)", .Size = New Size(210, 30), .Location = New Point(452, 275)}
                dlg.Controls.Add(btnGorsel)
                AddHandler btnGorsel.Click,
                    Sub()
                        Try
                            If seciliGorsel <> "" Then
                                seciliGorsel = ""
                                pcb.Image = Nothing
                                btnTamEkran.Visible = False
                                btnGorsel.Text = "Görsel seç (isteğe bağlı)"
                                If gorselMs IsNot Nothing Then
                                    gorselMs.Dispose()
                                    gorselMs = Nothing
                                End If
                                OnizlemeYerlesim()
                                Exit Sub
                            End If
                            Using f As New OpenFileDialog()
                                f.Filter = "Desteklenen dosyalar|*.jpg;*.jpeg;*.png;*.pdf;*.mp4;*.mov;*.webm|Resim ve PDF|*.jpg;*.jpeg;*.png;*.pdf|Video|*.mp4;*.mov;*.webm"
                                If f.ShowDialog(dlg) <> DialogResult.OK Then Exit Sub
                                Dim fi As New IO.FileInfo(f.FileName)
                                If fi.Length > 2L * 1024 * 1024 Then
                                    MessageBox.Show(dlg, "Görsel 2MB'dan büyük olamaz.", "Duyuru", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                                    Exit Sub
                                End If
                                seciliGorsel = f.FileName
                                gorselMs = New IO.MemoryStream(IO.File.ReadAllBytes(f.FileName))
                                pcb.Image = Image.FromStream(gorselMs)
                                btnTamEkran.Visible = True
                                Dim kisa As String = fi.Name
                                If kisa.Length > 22 Then kisa = kisa.Substring(0, 22) & "..."
                                btnGorsel.Text = "Görsel: " & kisa
                                OnizlemeYerlesim()
                            End Using
                        Catch ex As Exception
                            MessageBox.Show(dlg, "Görsel açılamadı: " & ex.Message, "Duyuru", MessageBoxButtons.OK, MessageBoxIcon.Error)
                        End Try
                    End Sub
                ' Son taslakta gorsel varsa onu yukle
                If Not String.IsNullOrWhiteSpace(taslak.GorselYol) AndAlso File.Exists(taslak.GorselYol) Then
                    Try
                        seciliGorsel = taslak.GorselYol
                        gorselMs = New IO.MemoryStream(IO.File.ReadAllBytes(taslak.GorselYol))
                        pcb.Image = Image.FromStream(gorselMs)
                        btnTamEkran.Visible = True
                        Dim fiT As New IO.FileInfo(taslak.GorselYol)
                        Dim kisaT As String = fiT.Name
                        If kisaT.Length > 22 Then kisaT = kisaT.Substring(0, 22) & "..."
                        btnGorsel.Text = "Görsel: " & kisaT
                        OnizlemeYerlesim()
                    Catch
                        seciliGorsel = ""
                    End Try
                End If
                ' 4) Gosterim sekli
                Dim rbKilitlenince As New RadioButton() With {.Text = "Tahta kilitlendiğinde göster (süre kilit anından işler)", .AutoSize = True, .Location = New Point(18, 316), .Checked = True}
                Dim rbKilitle As New RadioButton() With {.Text = "Duyuru için tahtayı şimdi kilitle ve göster", .AutoSize = True, .Location = New Point(18, 346)}
                dlg.Controls.Add(rbKilitlenince)
                dlg.Controls.Add(rbKilitle)
                If taslak.GosterimModu = "kilitle" Then rbKilitle.Checked = True Else rbKilitlenince.Checked = True
                ' 5) Hedef listesi + adet
                Dim lblHedef As New Label() With {.Text = "Hedefler (" & hedefler.Count & " tahta):", .AutoSize = True, .Location = New Point(18, 384)}
                dlg.Controls.Add(lblHedef)
                Dim lb As New ListBox() With {.Location = New Point(18, 408), .Size = New Size(644, 146)}
                For Each t As AgIstemci.TahtaBilgi In hedefler
                    lb.Items.Add(t.Ad & " (" & t.Ip & ")")
                Next
                dlg.Controls.Add(lb)
                ' 6) Dugmeler
                Dim btnTamam As New Button() With {.Text = "✔ Tamam gönder", .Size = New Size(150, 38), .Location = New Point(378, 566), .DialogResult = DialogResult.OK}
                Dim btnVazgec As New Button() With {.Text = "Vazgeç", .Size = New Size(120, 38), .Location = New Point(542, 566), .DialogResult = DialogResult.Cancel}
                dlg.Controls.Add(btnTamam)
                dlg.Controls.Add(btnVazgec)
                dlg.AcceptButton = btnTamam
                dlg.CancelButton = btnVazgec
                Tema.KoyuUygula(dlg)
                Tema.StilBtn(btnTamam, Nothing, True)
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return False
                metin = txt.Text.Trim()
                dk = CInt(num.Value)
                gorselYol = seciliGorsel
                mod_ = If(rbKilitle.Checked, "kilitle", "kilitlenince")
                If metin = "" AndAlso gorselYol = "" Then
                    MessageBox.Show(Me, "Duyuru metni ve görseli boş.", "Duyuru", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return False
                End If
                ' Taslagi kaydet: son onay ("Her sey tamam mi?") Hayir dense bile kaybolmasin.
                Ayarlar.DuyuruTaslakKaydet(New Ayarlar.DuyuruTaslak With {.Metin = metin, .Dakika = dk, .GorselYol = gorselYol, .GosterimModu = mod_})
            End Using
            If gorselMs IsNot Nothing Then
                gorselMs.Dispose()
                gorselMs = Nothing
            End If
            Dim ozet As String = metin
            If ozet.Length > 80 Then ozet = ozet.Substring(0, 80) & "..."
            If ozet = "" Then ozet = "(yalniz gorsel)"
            Dim kip As String = If(mod_ = "kilitle", "kilitlenip gosterilecek", "kilitlenince gosterilecek")
            Return MessageBox.Show(Me, hedefler.Count & " tahtaya " & dk & " dk sureyle su duyuru " & kip & "?" & vbCrLf & """" & ozet & """" & vbCrLf & vbCrLf & "Her şey tamam mı?", "Duyuru Onay", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
        Finally
            If gorselMs IsNot Nothing Then
                gorselMs.Dispose()
                gorselMs = Nothing
            End If
        End Try
    End Function

    Private Function DuyuruOnizlemeHtml(govde As String) As String
        Return "<!DOCTYPE html><html><head><meta http-equiv='X-UA-Compatible' content='IE=edge'>" &
            "<style>body { margin:0; overflow:hidden; background:black; }" &
            ".mc { width:100vw; overflow:hidden; white-space:nowrap; padding-top:30px; }" &
            ".mi { display:inline-block; animation:scroll 12s linear infinite; " &
            "font-family:'Segoe UI',sans-serif; font-size:22pt; font-weight:bold; color:yellow; }" &
            "@keyframes scroll { 0% { transform:translate3d(0,0,0); } 100% { transform:translate3d(-100%,0,0); } }" &
            "</style></head><body><div class='mc'><div class='mi' id='mi'>" & govde & "</div></div></body></html>"
    End Function

    ' Duyurudaki gorselin (ve varsa metnin) kilit ekraninda nasil gorunecegini onizler.
    ' Kilit ekranindaki PcbDuyuru + kayan yazi ile ayni gorunum.
    Private Sub DuyuruGorselTamEkranOnizle(yol As String, metin As String)
        Try
            If String.IsNullOrWhiteSpace(yol) OrElse Not File.Exists(yol) Then Return
            Dim ms As IO.MemoryStream = Nothing
            Dim img As Image = Nothing
            Try
                ms = New IO.MemoryStream(IO.File.ReadAllBytes(yol))
                img = Image.FromStream(ms)
            Catch
                If ms IsNot Nothing Then ms.Dispose()
                MessageBox.Show(Me, "Bu dosya görsel olarak önizlenemiyor. Kilit ekranındaki duyuru için JPG/PNG görsel kullanın.", "Duyuru Önizleme", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End Try
            Dim yaziVar As Boolean = Not String.IsNullOrWhiteSpace(metin)
            Dim govde As String = ""
            If yaziVar Then
                Dim parcalar As New List(Of String)()
                For Each ln As String In metin.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                    If Not String.IsNullOrWhiteSpace(ln) Then parcalar.Add(System.Net.WebUtility.HtmlEncode(ln.Trim()))
                Next
                govde = String.Join("&nbsp;&nbsp;&nbsp;&nbsp;🔵&nbsp;&nbsp;&nbsp;&nbsp;", parcalar)
                If govde = "" Then yaziVar = False
            End If
            Using f As New Form()
                f.Text = "Kilit Ekranı Önizlemesi"
                f.FormBorderStyle = FormBorderStyle.None
                f.StartPosition = FormStartPosition.Manual
                f.Bounds = Screen.FromPoint(Cursor.Position).Bounds
                f.BackColor = Color.Black
                f.KeyPreview = True
                f.TopMost = True
                f.ShowInTaskbar = False
                Dim pb As New PictureBox() With {.SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black, .Image = img}
                f.Controls.Add(pb)
                Dim wb2 As WebBrowser = Nothing
                If yaziVar Then
                    wb2 = New WebBrowser() With {.AllowNavigation = False, .IsWebBrowserContextMenuEnabled = False, .WebBrowserShortcutsEnabled = False, .ScrollBarsEnabled = False}
                    f.Controls.Add(wb2)
                End If
                Dim lbl As New Label() With {.Text = If(yaziVar, "Kilit ekranı önizlemesi (görsel + kayan yazı) — kapatmak için tıklayın veya ESC", "Kilit ekranı önizlemesi (görsel) — kapatmak için tıklayın veya ESC"), .AutoSize = True, .ForeColor = Color.White, .BackColor = Color.FromArgb(140, 0, 0, 0), .Location = New Point(20, 20), .Padding = New Padding(8, 4, 8, 4)}
                f.Controls.Add(lbl)
                lbl.BringToFront()
                Dim Yerlesim As Action = Sub()
                                             Try
                                                 Dim w As Integer = f.ClientSize.Width
                                                 Dim h As Integer = f.ClientSize.Height
                                                 Dim mh As Integer = Math.Min(120, Math.Max(60, CInt(h * 0.14)))
                                                 If yaziVar AndAlso wb2 IsNot Nothing Then
                                                     pb.Bounds = New Rectangle(0, 0, w, h - mh)
                                                     wb2.Bounds = New Rectangle(0, h - mh, w, mh)
                                                 Else
                                                     pb.Bounds = New Rectangle(0, 0, w, h)
                                                 End If
                                                 If yaziVar AndAlso wb2 IsNot Nothing Then wb2.BringToFront()
                                                 lbl.BringToFront()
                                             Catch
                                             End Try
                                         End Sub
                AddHandler f.Resize, Sub() Yerlesim()
                AddHandler f.Shown, Sub()
                                        Yerlesim()
                                        If yaziVar AndAlso wb2 IsNot Nothing Then wb2.DocumentText = DuyuruOnizlemeHtml(govde)
                                    End Sub
                AddHandler pb.Click, Sub() f.Close()
                AddHandler lbl.Click, Sub() f.Close()
                AddHandler f.KeyDown, Sub(s, e)
                                            If e.KeyCode = Keys.Escape Then f.Close()
                                        End Sub
                AddHandler f.FormClosed, Sub()
                                             Try
                                                 pb.Image = Nothing
                                                 img.Dispose()
                                             Catch
                                             End Try
                                             Try
                                                 ms.Dispose()
                                             Catch
                                             End Try
                                         End Sub
                f.ShowDialog(Me)
            End Using
        Catch ex As Exception
            MessageBox.Show(Me, "Önizleme açılamadı: " & ex.Message, "Duyuru Önizleme", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    ' temizleMod: "" ise normal duyuru gonderilir. Aksi halde temizleme modu:
    '   "temizle"         -> gosterilen (aktif) duyurular
    '   "temizle-bekleyen"-> gosterilecek (bekleyen) duyurular
    '   "temizle-hepsi"   -> hepsi
    Private Async Function DuyuruGonder(temizleMod As String) As Task
        If _mesgul Then Exit Function
        Dim temizle As Boolean = Not String.IsNullOrEmpty(temizleMod)
        Dim secBayt As Byte() = KilitSecretBayt()
        If secBayt Is Nothing Then
            MessageBox.Show(Me, "Duyuru göndermek için önce okul secret'ını (Base32) girip Kaydet'e basın." & vbCrLf & "Secret girilmeden duyuru gönderilemez/temizlenemez.", "Duyuru", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Exit Function
        End If
        Dim hedefler As List(Of AgIstemci.TahtaBilgi) = IsaretliTahtalar()
        If hedefler.Count = 0 Then
            Yaz("Tik isaretli tahta yok (eskiler otomatik isaretlenir).")
            MessageBox.Show(Me, "Hiç tahta işaretli değil. Duyuru göndermek için listede tahta(ları) tikleyin.", "Duyuru", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Exit Function
        End If
        Dim metin As String = ""
        Dim dk As Integer = 40
        Dim gorselYol As String = ""
        Dim mod_ As String = "hemen"
        If temizle Then
            Dim aciklama As String
            Select Case temizleMod
                Case "temizle-bekleyen"
                    aciklama = "GÖSTERİLECEK (bekleyen) duyurular temizlenecek." & vbCrLf & "Şu an gösterilen duyuru korunur."
                Case "temizle-hepsi"
                    aciklama = "TÜM duyurular (gösterilen + gösterilecek) temizlenecek."
                Case Else
                    aciklama = "Şu an GÖSTERİLEN duyuru temizlenecek." & vbCrLf & "Gösterilecek (bekleyen) duyuru korunur."
            End Select
            If MessageBox.Show(Me, hedefler.Count & " tahtada:" & vbCrLf & vbCrLf & aciklama & vbCrLf & vbCrLf & "Devam edilsin mi?", "Duyuruları Temizle", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
                Yaz("Duyuru temizleme vazgecildi.")
                Exit Function
            End If
        Else
            If Not DuyuruOnay(hedefler, metin, dk, gorselYol, mod_) Then
                Yaz("Duyuru vazgecildi.")
                Exit Function
            End If
            If metin = "" AndAlso gorselYol = "" Then
                Yaz("Duyuru metni ve görseli boş.")
                Exit Function
            End If
            If metin.Length > 500 Then
                Yaz("Duyuru çok uzun (en fazla 500 karakter).")
                Exit Function
            End If
        End If
        Dim gorselB64 As String = ""
        Dim gorselAd As String = ""
        ' Gorsel yoksa imza degeri BOS olmali (tahta tarafi bos bekliyor).
        Dim gorselSha As String = ""
        If Not temizle AndAlso gorselYol <> "" Then
            Try
                Dim gb As Byte() = IO.File.ReadAllBytes(gorselYol)
                gorselB64 = Convert.ToBase64String(gb)
                gorselAd = IO.Path.GetFileName(gorselYol)
                gorselSha = AgIstemci.Sha256Hex(gb)
            Catch ex As Exception
                Yaz("Gorsel okunamadi: " & ex.Message)
                Exit Function
            End Try
        End If
        _mesgul = True
        _iptal = New Threading.CancellationTokenSource()
        BtnDuyuru.Enabled = False
        BtnDuyuruTemizle.Enabled = False
        Try
            For Each t As AgIstemci.TahtaBilgi In hedefler
                t.Durum = "Duyuru gönderiliyor..."
                ListeyiCiz()
                Dim r = Await AgIstemci.DuyuruAsync(t.Ip, AgIstemci.VARSAYILAN_PORT, secBayt, metin, If(temizle, 0, dk), If(temizle, "", gorselB64), If(temizle, "", gorselAd), If(temizle, "", gorselSha), If(temizle, temizleMod, mod_))
                If r.ok Then
                    t.Durum = "TAMAM: " & r.msg
                Else
                    t.Durum = "HATA: " & r.msg
                End If
                Yaz(t.Ip & ": " & t.Durum)
                ListeyiCiz()
            Next
            ' Gonderim tamamlandi: duyuru taslagini temizle.
            If Not temizle Then Ayarlar.DuyuruTaslakSil()
        Catch ex As Exception
            Yaz("Duyuru hatası/iptal: " & ex.Message)
        Finally
            BtnDuyuru.Enabled = True
            BtnDuyuruTemizle.Enabled = True
            _mesgul = False
        End Try
    End Function

    Private Async Sub BtnDuyuru_Click(sender As Object, e As EventArgs) Handles BtnDuyuru.Click
        Await DuyuruGonder("")
    End Sub

    Private Async Sub BtnDuyuruTemizle_Click(sender As Object, e As EventArgs) Handles BtnDuyuruTemizle.Click
        Dim m As String = TemizleModSec()
        If m = "" Then Exit Sub
        Await DuyuruGonder(m)
    End Sub

    ' Temizle: hangi duyurular temizlensin? (3 secenek)
    Private Function TemizleModSec() As String
        Try
            Using dlg As New Form()
                dlg.Text = "Duyuruları Temizle"
                dlg.ClientSize = New Size(400, 210)
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog
                dlg.StartPosition = FormStartPosition.CenterParent
                dlg.MaximizeBox = False
                dlg.MinimizeBox = False
                Dim lbl As New Label() With {.Text = "Hangi duyurular temizlensin?", .AutoSize = True, .Location = New Point(15, 15)}
                dlg.Controls.Add(lbl)
                Dim rb1 As New RadioButton() With {.Text = "Gösterilen duyurular (şu an ekranda)", .AutoSize = True, .Location = New Point(20, 50), .Checked = True}
                Dim rb2 As New RadioButton() With {.Text = "Gösterilecek duyurular (bekleyen)", .AutoSize = True, .Location = New Point(20, 78)}
                Dim rb3 As New RadioButton() With {.Text = "Hepsi (gösterilen + gösterilecek)", .AutoSize = True, .Location = New Point(20, 106)}
                dlg.Controls.Add(rb1) : dlg.Controls.Add(rb2) : dlg.Controls.Add(rb3)
                Dim ok As New Button() With {.Text = "Temizle", .Size = New Size(110, 32), .Location = New Point(150, 155), .DialogResult = DialogResult.OK}
                Dim iptal As New Button() With {.Text = "Vazgeç", .Size = New Size(110, 32), .Location = New Point(270, 155), .DialogResult = DialogResult.Cancel}
                dlg.Controls.Add(ok) : dlg.Controls.Add(iptal)
                dlg.AcceptButton = ok
                dlg.CancelButton = iptal
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return ""
                If rb3.Checked Then Return "temizle-hepsi"
                If rb2.Checked Then Return "temizle-bekleyen"
                Return "temizle"
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Sub BtnPaket_Click(sender As Object, e As EventArgs) Handles BtnPaket.Click
        Using f As New FolderBrowserDialog()
            f.Description = "USB\payload klasörünü seçin (içinde version.txt olmalı)"
            If f.ShowDialog(Me) = DialogResult.OK Then PaketYukle(f.SelectedPath)
        End Using
    End Sub

    Private Sub BtnSecret_Click(sender As Object, e As EventArgs) Handles BtnSecret.Click
        Dim s As String = TxtSecret.Text.Trim().Replace(" ", "").ToUpperInvariant()
        If s.Length < 16 Then
            Yaz("Secret çok kısa.")
            Exit Sub
        End If
        Try
            Dim b As Byte() = AgIstemci.Base32Coz(s)
            If b.Length < 10 Then
                Yaz("Secret çok kısa (en az 16 Base32 karakter).")
                Exit Sub
            End If
        Catch ex As Exception
            Yaz("Secret hatalı: " & ex.Message)
            Exit Sub
        End Try
        If Ayarlar.SecretKaydet(s) Then
            TxtSecret.Text = s
            SecretKilitle(True)
            Yaz("Secret şifreli saklandı, alan kilitlendi.")
        Else
            Yaz("Secret saklanamadı.")
        End If
    End Sub

    ' Kayitli secret yanlislikla degismesin: alan salt-okunur + Kaydet kapali.
    Private Sub SecretKilitle(kilitli As Boolean)
        _secretKilitli = kilitli
        TxtSecret.ReadOnly = kilitli
        BtnSecret.Enabled = Not kilitli
        BtnSecretKilit.Text = If(kilitli, "Kilidi Aç", "Kilitle")
    End Sub

    Private Sub BtnSecretKilit_Click(sender As Object, e As EventArgs) Handles BtnSecretKilit.Click
        SecretKilitle(Not _secretKilitli)
        If Not _secretKilitli Then Yaz("Secret alani acik: degistirip Kaydet'e basin.")
    End Sub

    Private Sub BtnSecretGoster_Click(sender As Object, e As EventArgs) Handles BtnSecretGoster.Click
        TxtSecret.UseSystemPasswordChar = Not TxtSecret.UseSystemPasswordChar
        BtnSecretGoster.Text = If(TxtSecret.UseSystemPasswordChar, "👁 Göster", "🙈 Gizle")
    End Sub
End Class

' Modern ince ilerleme cubugu (Panel tabanli; ProgressBar renklendirilemedigi icin).
<System.ComponentModel.DesignerCategory("Code")>
Friend Class ModBar
    Inherits Panel
    Private ReadOnly dolgu As New Panel()
    Private _min As Integer = 0
    Private _max As Integer = 100
    Private _val As Integer = 0

    Public Sub New()
        Me.DoubleBuffered = True
        Me.BackColor = Color.FromArgb(30, 41, 59)
        dolgu.BackColor = Color.FromArgb(56, 189, 248)
        dolgu.Dock = DockStyle.Left
        dolgu.Width = 0
        Me.Controls.Add(dolgu)
    End Sub

    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    <System.ComponentModel.Browsable(False)>
    Public Property Minimum As Integer
        Get
            Return _min
        End Get
        Set(value As Integer)
            _min = value
            Uygula()
        End Set
    End Property

    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    <System.ComponentModel.Browsable(False)>
    Public Property Maximum As Integer
        Get
            Return _max
        End Get
        Set(value As Integer)
            _max = value
            Uygula()
        End Set
    End Property

    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    <System.ComponentModel.Browsable(False)>
    Public Property Value As Integer
        Get
            Return _val
        End Get
        Set(value As Integer)
            _val = value
            Uygula()
        End Set
    End Property

    Private Sub Uygula()
        Try
            Dim aralik As Integer = Math.Max(1, _max - _min)
            Dim oran As Double = (_val - _min) / CDbl(aralik)
            If oran < 0 Then oran = 0
            If oran > 1 Then oran = 1
            dolgu.Width = CInt(Me.ClientSize.Width * oran)
        Catch
        End Try
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Uygula()
    End Sub
End Class
