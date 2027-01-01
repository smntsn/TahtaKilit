' Form1.vb - Akıllı Tahta Kilit (v1.9.6 Final - 40dk Kilit Sorunu Giderildi)
            ' PnlDosyaIndirme.Visible = False  ' test hang
Imports System.Net.Http
Imports System.Threading.Tasks
Imports Microsoft.Win32
Imports QRCoder
Imports System.Text.Json
Imports System.Text.Json.Serialization
Imports System.Reflection
Imports System.Runtime.InteropServices
Imports System.Drawing
Imports System.Linq
Imports System.IO
Imports System.Diagnostics
Imports System.ComponentModel
Imports System.Text
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports System.Security.Cryptography
Imports Microsoft.Web.WebView2.Core

Partial Public Class Form1
    ' =========================================================================
    ' 1. DEĞİŞKENLER VE SABİTLER
    ' =========================================================================
    Private IsScreenLocked As Boolean = False
    Private IsSystemResetting As Boolean = False

    Private ShutdownTimeRemaining As Integer = 1800
    Private Const SHUTDOWN_LIMIT_HOUR As Integer = 16

    ' --- YENİ: Zaman Bazlı Kilit Değişkeni ---
    ' DateTime.MaxValue = Kilitlenme devre dışı demek
    Private ManualLockTargetTime As DateTime = DateTime.MaxValue
    Private Const MANUAL_UNLOCK_MINUTES As Integer = 40
    ' -----------------------------------------

    Private Const MESSAGE_SEPARATOR As String = "&nbsp;&nbsp;&nbsp;&nbsp;🔵&nbsp;&nbsp;&nbsp;&nbsp;"

    Private LastAnnouncementContent As String = ""
    ' Gorsel duyuru icin ayri anahtar (metin ile cakismasin).
    Private LastGorselContent As String = ""
    Private AppVersionString As String = "v1.0"

    ' Async/UI güvenliği: üst üste binen ağ çağrılarını engelle
    Private _weatherLoading As Boolean = False
    Private _bingLoading As Boolean = False

    Private _hookID As IntPtr = IntPtr.Zero
    Private _proc As NativeMethods.LowLevelKeyboardProc = AddressOf HookCallback
    Private Const DEFAULT_CITY As String = "İznik, TR"
    Private Const REGISTRY_PATH As String = "Software\AkilliTahtaKilit"
    Private Const RUN_KEY As String = "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"

    ' Config HKLM'dedir (kur Users:Modify ACL'li acar; ogrenci de okur/yazar).
    ' Okuma HKLM -> HKCU yedeklidir (eski tek-kullanici kurulumlar calismaya devam eder).
    Private Function ConfigOku() As RegistryKey
        Try
            Dim k As RegistryKey = Registry.LocalMachine.OpenSubKey(REGISTRY_PATH, False)
            If k IsNot Nothing Then Return k
        Catch
        End Try
        Try
            Return Registry.CurrentUser.OpenSubKey(REGISTRY_PATH, False)
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ConfigYaz() As RegistryKey
        Try
            Return Registry.LocalMachine.CreateSubKey(REGISTRY_PATH)
        Catch
        End Try
        Try
            Return Registry.CurrentUser.CreateSubKey(REGISTRY_PATH)
        Catch
            Return Nothing
        End Try
    End Function

    Private Const MARQUEE_SPEED_PPS As Integer = 120

    ' Ölçekleme
    Private ScaleFactor As Single = 1.0F
    Private CurrentDPI As Single = 96.0F

    ' =========================================================================
    ' 2. KONTROLLER
    ' =========================================================================
    Private WithEvents TimerSaat As New Timer()
    Private WithEvents TimerHavaDurumu As New Timer()
    ' TimerManualUnlock ve TimerLockCheck SİLİNDİ (kontrol TimerSaat içinde)
    Private WithEvents TimerAutoShutdown As New Timer()
    Private WithEvents TimerAnnouncementCheck As New Timer()
    Private WithEvents TimerStartupDelay As New Timer()
    Private WithEvents TimerKilitBekcisi As New Timer()
    Private ShutdownHoldBaseText As String = "⏻  BİLGİSAYARI KAPAT"

    ' Kilit bekçisi durumu (ClassroomControl LockdownWatchdog uyarlaması)
    Private _bekciAyniHwnd As IntPtr = IntPtr.Zero
    Private _bekciAyniSayac As Integer = 0
    Private _bekciGeriYurutme As Integer = 0
    Private _kapanisaIzinVer As Boolean = False
    ' Dev-cikis butonu: yalnizca gelistirme makinesinde kilit ekraninda gorunur.
    ' Tahtalarda DevMod kaydi olmaz -> buton hic olusmaz.
    Private _hookCtrlDown As Boolean = False
    ' Ctrl+T+K kisayolu icin T takibi (2.5 sn icinde K gelirse tetiklenir).
    Private _hookTDown As Boolean = False
    Private _hookTTick As Integer = 0

    Private Function DevModAktif() As Boolean
        If System.Diagnostics.Debugger.IsAttached Then Return True
        Try
            Using k As RegistryKey = ConfigOku()
                If k IsNot Nothing AndAlso Convert.ToInt32(k.GetValue("DevMod", 0)) = 1 Then Return True
            End Using
        Catch
        End Try
        Return False
    End Function
    ' Uzaktan guncelleme oncesi kilit durumu (paylasilan: AgGuncelleme okur)
    Public Shared SonKilitDurumuAcik As Boolean = False
    ' Uzaktan komutlarin marshal edilecegi form ornegi
    Friend Shared AnaOrnek As Form1 = Nothing
    Private _guncellemeBalonu As String = ""

    ' Acilis bekleme ekrani (yavas bilgisayarlar): arayuz bilesenleri ve arkaplan
    ' surecleri hazir olana kadar siyah ekranda "Lütfen bekleyin..." gosterilir.
    Private PnlBekle As Panel = Nothing
    Private LblBekle As Label = Nothing
    Private _arayuzHazir As Boolean = False
    Private _vlcOnIsitmaBitti As Boolean = False
    Private _bekleBaslangic As DateTime = DateTime.MinValue
    Private WithEvents TimerBekleKapat As New Timer()

    Private WithEvents NotifyIcon1 As New NotifyIcon()

    Private WithEvents TrayMenu As New ContextMenuStrip()
    Private WithEvents MnuLockNow As New ToolStripMenuItem()
    Private WithEvents MnuAbout As New ToolStripMenuItem()
    Private WithEvents MnuExitApp As New ToolStripMenuItem()
    Private WithEvents MnuTotpSetup As New ToolStripMenuItem()
    Private WithEvents MnuBackupGen As New ToolStripMenuItem()
    Private WithEvents MnuRozetBoyut As New ToolStripMenuItem()
    Private WithEvents MnuRozetS As New ToolStripMenuItem()
    Private WithEvents MnuRozetM As New ToolStripMenuItem()
    Private WithEvents MnuRozetL As New ToolStripMenuItem()
    Private WithEvents BtnSetupTotp As New Button()

    Private WithEvents TrayMenuLeft As New ContextMenuStrip()
    Private WithEvents MnuLockNowLeft As New ToolStripMenuItem()

    Private WithEvents LblTarihSaat As New Label()
    Private WithEvents LblTarih As New Label()
    Private WithEvents LblKilitMesaji As New Label()
    ' Saat altindaki "Tahta kilitli" rozeti (modern pill)
    Private WithEvents _kilitPill As New Panel()
    Private WithEvents _kilitPillLbl As New Label()
    ' 0 = mavi isik (varsayilan), 1 = gorsel (Bing), 2 = duz koyu gri (projeksiyon)
    Private _arkaPlanMod As Integer = 0
    ' Hava durumu efektleri (kar/yagmur/firtina/gunes): sprite tabanli, dusuk FPS.
    Private WithEvents TimerHavaEfekti As New Timer()
    Private WithEvents TimerPanelAnim As New Timer()
    Private _animBaslangicTop As Integer = 0
    Private _animHedefTop As Integer = 0
    Private _animAdim As Integer = 0
    Private _animToplam As Integer = 10
    Private _animasyonKapali As Boolean = False
    Private _efektTip As Integer = 0
    Private _efektIlklendi As Boolean = False
    Private _efGenislik As Integer = 0
    Private _efYukseklik As Integer = 0
    Private _efTick As Integer = 0
    Private ReadOnly _efRandom As New Random()
    Private _efX As Single()
    Private _efY As Single()
    Private _efHiz As Single()
    Private _efBoyut As Single()
    Private _efFaz As Single()
    Private _karSprite As Bitmap = Nothing
    Private _yagmurSprite As Bitmap = Nothing
    Private _yagmurSprites As Bitmap() = Nothing
    Private _gunesSprite As Bitmap = Nothing
    Private _simsekKalan As Integer = 0
    Private _simsekSayac As Integer = 0
    ' Arka plan cache (gradyan/gorsel bir kez cizilir, sonra blit).
    Private _bgCache As Bitmap = Nothing
    Private _bgCacheMod As Integer = -1
    Private _bgCacheImg As Image = Nothing
    Private WithEvents FlowForecast As New FlowLayoutPanel()
    Private WithEvents LblWeatherCredit As New Label()

    Private WithEvents ChkAutoShutdown As New CheckBox()
    Private WithEvents LblShutdownCountdown As New Label()
    Private WithEvents BtnShutdownNow As New Button()

    Private WithEvents WbMarquee As New MarqueePanel()
    Private WithEvents PcbDuyuru As New PictureBox()
    Private WithEvents PcbDosya As New PictureBox()
    Private WithEvents BtnGelenDosyalar As New Button()
    Private PnlVideoBekle As New Panel()
    Private LblVideoBekle As New Label()
    Private BtnVideoIptal As New Button()
    Private _videoCts As Threading.CancellationTokenSource = Nothing
    Private WithEvents LstDosyalar As New ListBox()
    Private LblDosyalar As New Label()
    Private WithEvents WvPdf As Microsoft.Web.WebView2.WinForms.WebView2
    Private _pdfSuanAcik As String = ""
    Private _resimSuanAcik As String = ""
    Private VvVideo As Object = Nothing
    Private _vlc As Object = Nothing
    Private _mp As Object = Nothing
    Private _videoDestekli As Boolean = False
    Private WithEvents BtnOynatDuraklat As New Button()
    Private WithEvents BtnGeriDon As New Button()
    Private PnlQr As New Panel()
    Private PcbQr As New PictureBox()
    Private LblQr As New Label()
    Private PnlDosyaIndirme As New Panel()
    Private LblDosyaDurum As New Label()
    Private WithEvents BarDosya As New ProgressBar()
    Private _dosyaQrBmp As Bitmap = Nothing
    Private _dosyaMs As IO.MemoryStream = Nothing
    Private _bekleyenDosyaYol As String = ""
    Private _bekleyenDosyaAd As String = ""
    Private _bekleyenDosyaTur As String = ""
    Private _acilincaAcilacakDosya As String = ""
    Private _acilincaHedefKlasor As String = ""
    Private WithEvents TrkVideo As New TrackBar()
    Private LblVideoSure As New Label()
    Private WithEvents TrkSes As New TrackBar()
    Private LblSes As New Label()
    Private _videoKaydiriyor As Boolean = False
    Private _duyuruMs As IO.MemoryStream = Nothing

    Private WithEvents BtnKapat As New Button()
    Private WithEvents LblGelistirmeUyarisi As New Label()
    Private WithEvents LblVersiyon As New Label()
    Private WithEvents LblGuncellemeBanner As New Label()
    Private _bannerReddedildi As Boolean = False
    Private WithEvents LblIP As New Label()
    Private _sonIP As String = ""
    Private _saatSayac As Integer = 0

    Private WithEvents PnlPassword As New Panel()
    Private WithEvents TxtPassword As New TextBox()
    Private WithEvents BtnUnlock As New Button()
    Private WithEvents LblPasswordPrompt As New Label()
    Private WithEvents BtnHidePassword As New Button()

    Private WithEvents BtnBackgroundToggle As New Button()
    Private WithEvents BtnToggleClock As New Button()
    Private WithEvents BtnDosyaAlGoruntule As New Button()
    Private WithEvents BtnToggleWeather As New Button()
    Private WithEvents BtnKalibrasyon As New Button()
    Private _efektTestModu As Boolean = False
    Private _efektTestBtns As New List(Of Button)()
    Private _kalibrasyonSuruyor As Boolean = False
    Private WithEvents BtnSaatKontrol As New Button()
    Private _saatKontrolSuruyor As Boolean = False
    Private _otomatikSaatKontrol As Boolean = False
    Private _saatUyariGosterildi As Boolean = False

    ' Ag zaman asimi: yavas agda UI ve yenilemeler kilitlenmesin (varsayilan 100sn cok uzun)
    Private Shared ReadOnly client As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(15)}

    ' --- API MODELLERİ ---
    Public Class GunTahmini
        Public Property Tarih As DateTime
        Public Property MaxSicaklik As Double
        Public Property MinSicaklik As Double
        Public Property Kod As Integer
    End Class
    ' Kayan yazi paneli: metin bir kez bitmap'e render edilir, timer ile blit kaydirilir.
    ' WebBrowser (IE) sureci acilmaz; RAM ve CPU dostu. Sarmal (wrap) dongu.
    Private Class MarqueePanel
        Inherits Panel
        Private _bmp As Bitmap = Nothing
        Private _offset As Integer = 0
        Private _metin As String = ""
        Private WithEvents _timer As New Timer()

        Public Sub New()
            DoubleBuffered = True
            BackColor = Color.Black
            _timer.Interval = 33
            AddHandler _timer.Tick, AddressOf TimerTick
        End Sub

        Public Sub MetinAyarla(t As String)
            _metin = If(t, "")
            YenidenKur()
        End Sub

        Protected Overrides Sub OnResize(e As EventArgs)
            MyBase.OnResize(e)
            If _metin <> "" Then YenidenKur()
        End Sub

        Private Sub YenidenKur()
            If _bmp IsNot Nothing Then
                Dim eski As Bitmap = _bmp
                _bmp = Nothing
                eski.Dispose()
            End If
            _offset = 0
            If _metin = "" OrElse Me.Width <= 0 OrElse Me.Height <= 0 Then
                _timer.Stop()
                Invalidate()
                Return
            End If
            Dim fontPt As Single = CSng(Math.Min(28, Math.Max(12, Me.Height * 0.4)))
            Using f As New Font("Segoe UI Emoji", fontPt, FontStyle.Bold)
                Using g0 As Graphics = Me.CreateGraphics()
                    Dim olcu As SizeF = g0.MeasureString(_metin & "   ", f)
                    Dim metinW As Integer = Math.Max(10, CInt(Math.Ceiling(olcu.Width)))
                    Dim toplam As Integer = Me.Width + metinW + 40
                    _bmp = New Bitmap(toplam, Me.Height)
                    Using g As Graphics = Graphics.FromImage(_bmp)
                        g.Clear(Color.Black)
                        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAlias
                        Using br As New SolidBrush(Color.Yellow)
                            Using sf As New StringFormat() With {.Alignment = StringAlignment.Near, .LineAlignment = StringAlignment.Center, .FormatFlags = StringFormatFlags.NoWrap}
                                g.DrawString(_metin & "   ", f, br, New RectangleF(Me.Width, 0, metinW, Me.Height), sf)
                            End Using
                        End Using
                    End Using
                End Using
            End Using
            _timer.Start()
            Invalidate()
        End Sub

        Private Sub TimerTick(sender As Object, e As EventArgs)
            If _bmp Is Nothing Then
                _timer.Stop()
                Return
            End If
            _offset += 4
            If _offset >= _bmp.Width Then _offset = 0
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            If _bmp Is Nothing OrElse Me.Width <= 0 OrElse Me.Height <= 0 Then Return
            Dim kalan As Integer = _bmp.Width - _offset
            If kalan >= Me.Width Then
                e.Graphics.DrawImage(_bmp, New Rectangle(0, 0, Me.Width, Me.Height), New Rectangle(_offset, 0, Me.Width, Me.Height), GraphicsUnit.Pixel)
            Else
                If kalan > 0 Then
                    e.Graphics.DrawImage(_bmp, New Rectangle(0, 0, kalan, Me.Height), New Rectangle(_offset, 0, kalan, Me.Height), GraphicsUnit.Pixel)
                End If
                Dim ikinci As Integer = Me.Width - kalan
                If ikinci > 0 Then
                    e.Graphics.DrawImage(_bmp, New Rectangle(kalan, 0, ikinci, Me.Height), New Rectangle(0, 0, ikinci, Me.Height), GraphicsUnit.Pixel)
                End If
            End If
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                Try : _timer.Stop() : _timer.Dispose() : Catch : End Try
                If _bmp IsNot Nothing Then
                    Try : _bmp.Dispose() : Catch : End Try
                    _bmp = Nothing
                End If
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

    Public Class BingImageResponse
        Public Property images As BingImage()
    End Class
    Public Class BingImage
        Public Property url As String
    End Class

    ' =========================================================================
    ' 3. FORM YÜKLEME VE BAŞLANGIÇ
    ' =========================================================================

    Private Function VideoDestekVar() As Boolean
        Try
            Dim ana As String = Application.StartupPath
            If String.IsNullOrWhiteSpace(ana) Then ana = AppDomain.CurrentDomain.BaseDirectory
            If Not File.Exists(Path.Combine(ana, "LibVLCSharp.dll")) Then Return False
            If Not File.Exists(Path.Combine(ana, "LibVLCSharp.WinForms.dll")) Then Return False
            If Not Directory.Exists(Path.Combine(ana, "libvlc", "win-x64")) Then Return False
            If Not File.Exists(Path.Combine(ana, "libvlc", "win-x64", "libvlc.dll")) Then Return False
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Sub BaslangicBekleEkraniniKur()
        Try
            If PnlBekle IsNot Nothing Then Return
            PnlBekle = New Panel() With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .Visible = False}
            LblBekle = New Label() With {
                .Text = "Lütfen bekleyin...",
                .ForeColor = Color.White,
                .BackColor = Color.Black,
                .AutoSize = False,
                .TextAlign = ContentAlignment.MiddleCenter,
                .Dock = DockStyle.Fill,
                .Font = New Font("Segoe UI", 28.0F, FontStyle.Bold)
            }
            PnlBekle.Controls.Add(LblBekle)
            Me.Controls.Add(PnlBekle)
        Catch
        End Try
    End Sub

    Private Sub BaslangicBekleGoster()
        Try
            BaslangicBekleEkraniniKur()
            If PnlBekle IsNot Nothing Then
                PnlBekle.Visible = True
                PnlBekle.BringToFront()
                Me.Refresh()
                Application.DoEvents()
            End If
        Catch
        End Try
    End Sub

    Private Sub BaslangicBekleKapat()
        Try
            If PnlBekle IsNot Nothing AndAlso PnlBekle.Visible Then
                PnlBekle.Visible = False
                PnlBekle.SendToBack()
                AgGuncelleme.HataKaydet("E000", "arayuz hazir: acilis bekleme ekrani kapatildi")
            End If
            Me.Refresh()
        Catch
        End Try
    End Sub

    ' Form yuklendikten ve cizildikten hemen sonra bekleme ekranini kapatir
    ' (zamanlayiciyi beklemeden). Boylece acilis daha erken gorunur.
    Private Sub BekleEkraniniKapatZamanla()
        Try
            Me.BeginInvoke(New Action(Sub()
                                          _arayuzHazir = True
                                          BekleKapatDene()
                                      End Sub))
        Catch
        End Try
    End Sub

    Private Sub TimerBekleKapat_Tick(sender As Object, e As EventArgs) Handles TimerBekleKapat.Tick
        BekleKapatDene()
    End Sub

    ' Bekleme ekranini kapatmadan once arayuz + VLC on-isitmasinin bitmesini bekler.
    Private Sub BekleKapatDene()
        Try
            ' Bekleme ekrani yalnizca ARAYUZ hazir olunca kapanir.
            ' VLC on-isitmasi ARKA PLANDA devam eder; ilk video acilisi onu
            ' kisa sure bekleyip hazir motoru kullanir (DosyaVideoGoster).
            If _arayuzHazir Then
                TimerBekleKapat.Stop()
                BaslangicBekleKapat()
            End If
        Catch
        End Try
    End Sub

    Private Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ' En basta siyah "Lütfen bekleyin..." ekrani: yavas bilgisayarda arayuz
        ' bilesenleri ve arkaplan surecleri hazir olana kadar gorunur kalir.
        BaslangicBekleGoster()
        _bekleBaslangic = DateTime.Now
        _arayuzHazir = False
        _vlcOnIsitmaBitti = False
        TimerBekleKapat.Interval = 150
        TimerBekleKapat.Enabled = True
        Dim _acilisSw As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        AgGuncelleme.HataKaydet("E423", "acilis: basladi")
        BaslangicGecikmesiniKaldir()
        SetWebBrowserFeatures()
        AgGuncelleme.HataKaydet("E423", "acilis t0a webbrowser (" & _acilisSw.ElapsedMilliseconds & "ms)")
        KilitliOrtamSertlestir()
        AgGuncelleme.HataKaydet("E423", "acilis t0b sertlestir (" & _acilisSw.ElapsedMilliseconds & "ms)")
        BildirimKimligiKur()
        AgGuncelleme.HataKaydet("E423", "acilis t1 sertlestirme (" & _acilisSw.ElapsedMilliseconds & "ms)")
        DosyaPaylasim.KilitKontrolu = Function() Me.IsScreenLocked
        DosyaPaylasim.Baslat()
        AgGuncelleme.HataKaydet("E423", "acilis t2 dosya sunucu (" & _acilisSw.ElapsedMilliseconds & "ms)")
        DosyaListesiYukle()
        IsSystemResetting = True
        ' Önceki zorla kapatma/crash'te gizli kalmış olabilecek görev çubuğunu geri getir.
        ' Kilitlenme gerekiyorsa KilitKapat zaten yeniden gizler.
        TaskbarVisible(True)

        CalculateScaleFactor()
        CalculateAppVersion()
        AnahtarKorumasi.Koru()
        Dokunmatik.BaslangicKaydi()
        AgGuncelleme.HataKaydet("E423", "acilis t3 olcek/surum (" & _acilisSw.ElapsedMilliseconds & "ms)")
        _videoDestekli = VideoDestekVar()
        AgGuncelleme.HataKaydet("E423", "baslangic: _videoDestekli=" & _videoDestekli.ToString() & " LibVLCSharp.dll=" & File.Exists(Path.Combine(Application.StartupPath, "LibVLCSharp.dll")).ToString() & " libvlc.dll=" & File.Exists(Path.Combine(Application.StartupPath, "libvlc", "win-x64", "libvlc.dll")).ToString())
        ' LibVLC motorunu arka planda onceden isit (ilk video acilisi hizlansin)
        If _videoDestekli Then
            Task.Run(Sub()
                Try
                    If _vlc Is Nothing Then
                        _vlc = Activator.CreateInstance(Type.GetType("LibVLCSharp.Shared.LibVLC, LibVLCSharp"), New String() {"--quiet", "--intf=dummy"})
                        AgGuncelleme.HataKaydet("E423", "LibVLC on-isitma OK")
                    End If
                Catch ex As Exception
                    AgGuncelleme.HataKaydet("E423", "LibVLC on-isitma FAIL: " & ex.GetType().Name & ": " & ex.Message)
                Finally
                    _vlcOnIsitmaBitti = True
                End Try
            End Sub)
        Else
            ' Video motoru yok: bekleme ekrani VLC'yi beklemez.
            _vlcOnIsitmaBitti = True
        End If
        InitializeDynamicComponents()
        AgGuncelleme.HataKaydet("E423", "acilis: bilesenler hazir (" & _acilisSw.ElapsedMilliseconds & "ms)")
        SetAutoStart()
        StartWatchdog()
        AnaOrnek = Me
        AgGuncelleme.Start()
        AgGuncelleme.HataKaydet("E423", "acilis: ag/ajan hazir (" & _acilisSw.ElapsedMilliseconds & "ms)")
        GithubGuncelleme.Baslat()
        Try
            AddHandler Microsoft.Win32.SystemEvents.DisplaySettingsChanged, AddressOf EkranDegisti
        Catch
        End Try

        LblVersiyon.Text = AppVersionString

        If IsRunningUnderDebugger() Then
            Me.Opacity = 1.0
            Me.ShowInTaskbar = True
            Me.WindowState = FormWindowState.Normal
            Me.FormBorderStyle = FormBorderStyle.Sizable
            SetupDevelopmentMode()
            IsSystemResetting = False
            TimerStartupDelay.Interval = 1200
            TimerStartupDelay.Enabled = True
            BekleEkraniniKapatZamanla()
            Return
        End If

        If IsFirstRun() Then
            Me.Opacity = 1.0
            Me.ShowInTaskbar = True
            SetupFirstRunWizard()
        ElseIf Convert.ToInt32(GetRegistrySetting("GuncellemeSonrasiAcik", 0)) = 1 Then
            ' Uzaktan guncelleme oncesi kilit acikti: acik devam et + bilgi balonu.
            SaveRegistrySetting("GuncellemeSonrasiAcik", 0)
            KilitAc(-1, False)
            _guncellemeBalonu = "Program güncellendi."
        Else
            KilitKapat()
        End If

        AgGuncelleme.HataKaydet("E423", "acilis: kilit/arayuz hazir (" & _acilisSw.ElapsedMilliseconds & "ms)")
        IsSystemResetting = False
        TimerStartupDelay.Interval = 1200
        TimerStartupDelay.Enabled = True
        BekleEkraniniKapatZamanla()
    End Sub

    Private Async Sub TimerStartupDelay_Tick(sender As Object, e As EventArgs) Handles TimerStartupDelay.Tick
        TimerStartupDelay.Stop()

        ' Arka plan modu geri yukle (0 mavi isik, 1 gorsel, 2 siyah/gri)
        Try
            _arkaPlanMod = Convert.ToInt32(GetRegistrySetting("ArkaPlanMod", If(Convert.ToInt32(GetRegistrySetting("ShowBingImage", 0)) = 1, 1, 0)))
        Catch
            _arkaPlanMod = 0
        End Try
        Try
            _animasyonKapali = Convert.ToInt32(GetRegistrySetting("AnimasyonKapali", 0)) = 1
        Catch
        End Try
        If _arkaPlanMod = 1 Then
            Await SetBingBackground()
            If Me.BackgroundImage Is Nothing Then _arkaPlanMod = 0
        Else
            ClearBackground()
        End If
        BtnBackgroundToggle.Text = ArkaPlanButonMetni()
        Me.Invalidate()

        Dim clockPref As Integer = Convert.ToInt32(GetRegistrySetting("ShowClock", 1))
        If clockPref = 0 Then
            LblTarihSaat.Visible = False
            BtnToggleClock.Text = "🕒 Saati Göster"
        End If

        Dim weatherPref As Integer = Convert.ToInt32(GetRegistrySetting("ShowWeather", 1))
        If weatherPref = 0 Then
            FlowForecast.Visible = False
            BtnToggleWeather.Text = "⛅ Hava Durumu Göster"
        End If

        DuyuruTazele()
        RefreshSetupUi()
        ' Arayuz + arkaplan tercihleri hazir. VLC on-isitmasi da bitince ekran kapanir.
        _arayuzHazir = True
        BekleKapatDene()
        If GetTotpSecret() Is Nothing Then
            Try
                NotifyIcon1.ShowBalloonTip(8000, "Kurulum Gerekli", "TOTP kurulmamis. Yedek kodla acip TOTP KURULUMU dugmesine basin.", ToolTipIcon.Warning)
            Catch
            End Try
        ElseIf _guncellemeBalonu <> "" Then
            Try
                NotifyIcon1.ShowBalloonTip(5000, "Bilgi", _guncellemeBalonu, ToolTipIcon.Info)
            Catch
            End Try
            _guncellemeBalonu = ""
        End If
        Await GetWeatherAsync(DEFAULT_CITY)
    End Sub

    ' =========================================================================
    ' 4. KİLİT MANTIĞI
    ' =========================================================================

    ' KilitKapat reentrancy kilidi: Async Sub await noktasinda UI thread'i
    ' birakir; o sirada dokunma/timer/controller ikinci KilitKapat sokarsa
    ' pencere durumu + senkron dosya/ag okuma ic ice gecer ve donma olur.
    Private _kilitSuruyor As Boolean = False

    Private Async Sub KilitKapat()
        If _kilitSuruyor Then Exit Sub
        _kilitSuruyor = True
        Try
            ' Bekleyen duyuru varsa kilit aninda aktiflesir (suresi simdi baslar).
            BekleyenDuyuruVarsaAktiveEt()
            ' Her kilitlenmede taze dosya-alma jetonu + QR (eski baglanti olur).
            Try
                DosyaPaylasim.YeniJeton()
            Catch
            End Try
            DosyaQrGoster(False)
            DosyaListesiKonumla()
            Try
                If Not String.IsNullOrWhiteSpace(_sonIP) AndAlso _sonIP <> "-" Then
                    AgGuncelleme.HataKaydet("E423", "dosya alma: http://" & _sonIP & ":" & DosyaPaylasim.DOSYA_PORT & "/u/" & DosyaPaylasim.Jeton())
                End If
            Catch
            End Try
            IsSystemResetting = True
        ShutdownTimeRemaining = 1800
        TimerAutoShutdown.Stop()
        ShutdownHoldCancel()
        ' Varsayilan: kapali (kullanici acikca isaretlesin).
        ChkAutoShutdown.Checked = False
        PnlPassword.Visible = False
        TxtPassword.Clear()

        ' Kilitlenince manuel süreyi sıfırla (Devre dışı bırak)
        ManualLockTargetTime = DateTime.MaxValue

        IsSystemResetting = False

        StartWatchdog()
        SetHook()
        TaskbarVisible(False)
        TimerKilitBekcisi.Start()

        Me.Opacity = 1
        Me.Show()
        Me.FormBorderStyle = FormBorderStyle.None
        Me.WindowState = FormWindowState.Normal
        Me.Bounds = Screen.PrimaryScreen.Bounds
        Me.WindowState = FormWindowState.Maximized
        Me.TopMost = True
        NativeMethods.SetForegroundWindow(Me.Handle)

        IsScreenLocked = True
        SonKilitDurumuAcik = False
        RozetGizle()
        LblKilitMesaji.Text = "Tahta kilitli. Açmak için ekrana çift tıklayıp Authenticator kodunu veya yedek kodu girin."
        If GetTotpSecret() Is Nothing Then
            LblKilitMesaji.Text = "KURULUM GEREKLI: asagidaki TOTP KURULUMU dugmesine basip okul secretini girin."
        End If
        RefreshSetupUi()
        NotifyIcon1.Visible = True
        TimerSaat.Start()
        TimerHavaDurumu.Start()
        HavaEfektiGuncelle()

        Me.Update()
        AdjustControlPositions()
        Await GetWeatherAsync(DEFAULT_CITY)

        CheckShutdownLogic()
        DuyuruTazele()
        Finally
            _kilitSuruyor = False
        End Try
    End Sub

    ' Uzaktan controller komutlari (AgGuncelleme BeginInvoke ile cagirir, UI thread).
    Friend Sub DisaridanKilitle()
        KilitKapat()
    End Sub

    Friend Sub DisaridanAc()
        KilitAc(MANUAL_UNLOCK_MINUTES)
    End Sub

    Private Sub KilitAc(Optional dakika As Integer = 40, Optional balonGoster As Boolean = True)
        Unhook()
        TaskbarVisible(True)
        TimerKilitBekcisi.Stop()
        RozetGoster()
        Me.Visible = False
        Me.TopMost = False
        IsScreenLocked = False
        SonKilitDurumuAcik = True
        TimerSaat.Start() ' Saat timeri arka planda çalışmaya devam etmeli (Süre kontrolü için)
        TimerHavaDurumu.Stop()
        TimerHavaEfekti.Stop()
        TimerAutoShutdown.Stop()
        ShutdownHoldCancel()
        LblShutdownCountdown.Visible = False
        BtnShutdownNow.Visible = False

        LblKilitMesaji.Text = "KİLİT AÇIK."

        If dakika < 0 Then
            ' Suresiz: rozete basip kilitleyene (veya guncelleme sonrasi) kadar acik.
            ManualLockTargetTime = DateTime.MaxValue
            If balonGoster Then
                Try
                    NotifyIcon1.ShowBalloonTip(5000, "Kilit Açık", "Kilidi kapatmak için sarı kilit rozetine 3 sn basılı tutun.", ToolTipIcon.Info)
                Catch
                End Try
            End If
        Else
            ' Hedef saat: bilgisayar uyusa bile tarih ilerler, uyaninca kilitlenir.
            If dakika <= 0 Then dakika = MANUAL_UNLOCK_MINUTES
            ManualLockTargetTime = DateTime.Now.AddMinutes(dakika)
            If balonGoster Then
                Try
                    NotifyIcon1.ShowBalloonTip(5000, "Oturum Açıldı", $"{dakika} dakika sonra otomatik kilitlenecek.", ToolTipIcon.Info)
                Catch
                End Try
            End If
        End If
        ' Kilit acildi: QR rozeti + indirme cubugu + dosya listesi gizlenir.
        DosyaQrGoster(False)
        PnlDosyaIndirme.Visible = False
        LblDosyalar.Visible = False
        LstDosyalar.Visible = False
    End Sub

    ' Sifre/kodla acilis sonrasi sure sorusu. Donus: dakika; -1 = rozete basana kadar.
    Private Function KilitSuresiSec() As Integer
        Using dlg As New Form()
            dlg.Text = "Kilit Süresi"
            dlg.Size = New Size(S(360), S(310))
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog
            dlg.StartPosition = FormStartPosition.CenterScreen
            dlg.TopMost = True
            dlg.MaximizeBox = False
            dlg.MinimizeBox = False
            Dim lbl As New Label() With {.Text = "Bu istemci ne kadar süre sonra kilitlensin?", .AutoSize = True, .Location = New Point(S(20), S(15))}
            dlg.Controls.Add(lbl)
            Dim secimler As String() = {"20 dakika sonra kilitlensin", "30 dakika sonra kilitlensin", "40 dakika sonra kilitlensin", "Rozete basıp kilitleyene kadar açık kalsın"}
            Dim degerler As Integer() = {20, 30, 40, -1}
            Dim radios As New List(Of RadioButton)()
            For i As Integer = 0 To secimler.Length - 1
                Dim r As New RadioButton() With {.Text = secimler(i), .AutoSize = True, .Location = New Point(S(25), S(45) + i * S(32)), .Tag = degerler(i)}
                If i = 2 Then r.Checked = True
                dlg.Controls.Add(r)
                radios.Add(r)
            Next
            Dim btnOk As New Button() With {.Text = "Tamam", .Size = New Size(S(120), S(40)), .Location = New Point(S(40), S(45) + 4 * S(32) + S(10)), .DialogResult = DialogResult.OK}
            Dim btnIptal As New Button() With {.Text = "Vazgeç", .Size = New Size(S(120), S(40)), .Location = New Point(S(180), S(45) + 4 * S(32) + S(10)), .DialogResult = DialogResult.Cancel}
            dlg.Controls.Add(btnOk)
            dlg.Controls.Add(btnIptal)
            dlg.AcceptButton = btnOk
            dlg.CancelButton = btnIptal
            If dlg.ShowDialog(Me) <> DialogResult.OK Then Return MANUAL_UNLOCK_MINUTES
            For Each r As RadioButton In radios
                If r.Checked Then Return CInt(r.Tag)
            Next
            Return MANUAL_UNLOCK_MINUTES
        End Using
    End Function

    ' =========================================================================
    ' 5. YARDIMCI METOTLAR
    ' =========================================================================

    ' Windows acilisinda Run anahtari uygulamalari geciktirir; bu gecikmeyi kaldir.
    Private Sub BaslangicGecikmesiniKaldir()
        Try
            Using k As RegistryKey = Registry.CurrentUser.CreateSubKey("Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize")
                k.SetValue("StartupDelayInMSec", 0, RegistryValueKind.DWord)
            End Using
        Catch
        End Try
    End Sub

    Private Sub SetAutoStart()
        Dim UygulamaYolu As String = Process.GetCurrentProcess().MainModule.FileName
        If UygulamaYolu.EndsWith(".dll") Then
            UygulamaYolu = UygulamaYolu.Replace(".dll", ".exe")
        End If
        ' HKLM Run: kur yazar; yukseltmesiz calisan app eksikse tamamlamaya calisir
        ' (basaramazsa sessiz gecer, kur zaten yazmistir).
        Dim key As RegistryKey = Nothing
        Try
            key = Registry.LocalMachine.OpenSubKey(RUN_KEY, True)
        Catch
        End Try
        If key Is Nothing Then Exit Sub
        Try
            key.SetValue("AkilliTahtaKilit", UygulamaYolu)
            ' Bekci de otomatik baslasin (yoksa kill sonrasi cubuk ortada kalir)
            Try
                Dim keepYol As String = Path.Combine(Path.GetDirectoryName(UygulamaYolu), "keepalive.exe")
                If File.Exists(keepYol) Then key.SetValue("AkilliTahtaKeepAlive", keepYol)
            Catch
            End Try
            key.Close()
        Catch
        End Try
    End Sub

    Private Sub CheckShutdownLogic()
        Dim currentHour As Integer = DateTime.Now.Hour
        ChkAutoShutdown.Enabled = True

        If currentHour >= SHUTDOWN_LIMIT_HOUR Then
            ChkAutoShutdown.Text = "Mesai saati bitti"
            ChkAutoShutdown.ForeColor = Color.FromArgb(251, 146, 60)
        Else
            ChkAutoShutdown.Text = "30 dk. içinde kilit açılmazsa bilgisayarı otomatik kapat"
            ChkAutoShutdown.ForeColor = Color.FromArgb(205, 217, 236)
        End If

        If ChkAutoShutdown.Checked Then
            LblShutdownCountdown.Visible = True
            BtnShutdownNow.Visible = True

            If Not TimerAutoShutdown.Enabled Then
                TimerAutoShutdown.Start()
                Dim minutes As Integer = ShutdownTimeRemaining \ 60
                Dim seconds As Integer = ShutdownTimeRemaining Mod 60
                LblShutdownCountdown.Text = $"Kilit açılmazsa sistem {minutes:00}:{seconds:00} sonra kapatılacak"
            End If
        Else
            TimerAutoShutdown.Stop()
            ShutdownHoldCancel()
            LblShutdownCountdown.Visible = False
            BtnShutdownNow.Visible = False
        End If

        AdjustControlPositions()
    End Sub

    Private Function CreateLockIcon() As Icon
        Dim size As Integer = 32
        Dim bmp As New Bitmap(size, size)
        Using g As Graphics = Graphics.FromImage(bmp)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim bodyBrush As New SolidBrush(Color.FromArgb(255, 200, 0))
            Dim bodyRect As New Rectangle(6, 14, 20, 16)
            g.FillRectangle(bodyBrush, bodyRect)
            g.DrawRectangle(New Pen(Color.FromArgb(200, 150, 0), 1), bodyRect)
            Dim shacklePen As New Pen(Color.Gray, 4)
            g.DrawArc(shacklePen, 9, 3, 14, 16, 180, 180)
            g.DrawLine(shacklePen, 9, 11, 9, 14)
            g.DrawLine(shacklePen, 23, 11, 23, 14)
            g.FillEllipse(Brushes.Black, 14, 19, 4, 4)
            g.FillPolygon(Brushes.Black, New Point() {New Point(16, 21), New Point(14, 26), New Point(18, 26)})
        End Using
        Return Icon.FromHandle(bmp.GetHicon())
    End Function

    Private Sub StartWatchdog()
        Try
            Dim korumaYolu As String = Path.Combine(Application.StartupPath, "keepalive.exe")
            If File.Exists(korumaYolu) Then
                If Process.GetProcessesByName("keepalive").Length = 0 Then
                    Process.Start(korumaYolu)
                End If
            End If
        Catch
        End Try
        ' Karsilikli yasatma: ajan olmusse kaldir (ajan da bizi izler).
        Try
            If Process.GetProcessesByName("TahtaAgent").Length = 0 Then
                Dim agentYolu As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TahtaKilitAgent", "TahtaAgent.exe")
                If File.Exists(agentYolu) Then Process.Start(agentYolu)
            End If
        Catch
        End Try
    End Sub

    Private Sub CalculateAppVersion()
        ' Tek dogruluk kaynagi: kur.exe'nin yazdigi version.txt -> registry AppVersion.
        ' Eski yontem (exe yazilma tarihi) gunluk derlemelerde kaydigi icin kaldirildi.
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            Dim vf As String = Path.Combine(exeDir, "version.txt")
            If File.Exists(vf) Then
                Dim v As String = File.ReadAllText(vf).Trim().TrimStart("v"c, "V"c)
                If v <> "" Then
                    AppVersionString = "v" & v
                    ' Kendini onarma: updater/elle kopya sonrasi registry eski kalmissa
                    ' controller tahtayi eski sanar. version.txt her zaman kazanir.
                    Try
                        Using k As RegistryKey = ConfigYaz()
                            If k IsNot Nothing Then k.SetValue("AppVersion", v)
                        End Using
                    Catch
                    End Try
                End If
            End If
        Catch
        End Try
    End Sub

    ' --- ÖLÇEKLEME ---
    Private Sub CalculateScaleFactor()
        Dim screenHeight As Integer = Screen.PrimaryScreen.Bounds.Height
        Using g As Graphics = Me.CreateGraphics()
            CurrentDPI = g.DpiX
        End Using
        ScaleFactor = screenHeight / 1080.0F
        If ScaleFactor < 0.6F Then ScaleFactor = 0.6F
        DisposeClockFont()
    End Sub

    Private Function S(value As Integer) As Integer
        Return CInt(value * ScaleFactor)
    End Function

    Private Function GetScaledFont(fontName As String, baseSize As Single, style As FontStyle) As Font
        Dim dpiRatio As Single = CurrentDPI / 96.0F
        Dim finalSize As Single = (baseSize * ScaleFactor) / dpiRatio
        If finalSize < 8.0F Then finalSize = 8.0F
        Return New Font(fontName, finalSize, style)
    End Function

    ' Saat fontu önbelleği: her saniye yeni Font üretip GDI sızdırmayı engeller.
    Private _clockFont As Font = Nothing
    Private _clockFontSmall As Boolean? = Nothing

    Private Sub ApplyClockFont(small As Boolean)
        If _clockFontSmall.HasValue AndAlso _clockFontSmall.Value = small AndAlso _clockFont IsNot Nothing Then Exit Sub
        Dim baseSize As Single = If(small, 24.0F, 84.0F)
        Dim f As Font = GetScaledFont("Segoe UI", baseSize, FontStyle.Regular)
        Dim old As Font = _clockFont
        _clockFont = f
        _clockFontSmall = small
        LblTarihSaat.Font = f
        If old IsNot Nothing Then old.Dispose()
    End Sub

    Private Sub DisposeClockFont()
        If _clockFont IsNot Nothing Then
            LblTarihSaat.Font = Nothing
            _clockFont.Dispose()
            _clockFont = Nothing
            _clockFontSmall = Nothing
        End If
    End Sub

    ' Kontrole yuvarlak kose bolgesi (Region) uygular (modern gorunum).
    Private Sub YuvarlakYap(c As Control, yaricap As Integer)
        Try
            If c.Width <= 0 OrElse c.Height <= 0 Then Exit Sub
            yaricap = Math.Max(0, Math.Min(yaricap, Math.Min(c.Width, c.Height) \ 2))
            If yaricap <= 0 Then Return
            Using yol As New Drawing2D.GraphicsPath()
                Dim d As Integer = yaricap * 2
                yol.AddArc(0, 0, d, d, 180, 90)
                yol.AddArc(c.Width - d, 0, d, d, 270, 90)
                yol.AddArc(c.Width - d, c.Height - d, d, d, 0, 90)
                yol.AddArc(0, c.Height - d, d, d, 90, 90)
                yol.CloseFigure()
                c.Region = New Region(yol)
            End Using
        Catch
        End Try
    End Sub

    ' Kilit ekrani arka plani: saf siyah yerine hafif mavi isik (glow) + vinyet.
    ' Bing arkaplani seciliyse ona dokunulmaz.
    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        Try
            Dim w As Integer = Me.ClientSize.Width
            Dim h As Integer = Me.ClientSize.Height
            If w <= 0 OrElse h <= 0 Then Return
            ' Arka plan (gradyan/gorsel) bir kez bitmap'e cizilir; sonraki
            ' boyamalar sadece blit. Boyut/mod/gorsel degisince yeniden kurulur.
            If _bgCache Is Nothing OrElse _bgCache.Width <> w OrElse _bgCache.Height <> h OrElse
               _bgCacheMod <> _arkaPlanMod OrElse _bgCacheImg IsNot Me.BackgroundImage Then
                BgCacheOlustur(w, h)
            End If
            If _bgCache Is Nothing Then
                MyBase.OnPaintBackground(e)
                Return
            End If
            Dim clip As Rectangle = e.ClipRectangle
            If clip.Width > 0 AndAlso clip.Height > 0 Then
                e.Graphics.DrawImage(_bgCache, clip, clip, GraphicsUnit.Pixel)
            Else
                e.Graphics.DrawImage(_bgCache, 0, 0)
            End If
            ' Hava durumu efekti arka planin hemen ustune (kontrollerin altina) cizilir;
            ' seffaf kontroller arka plani yeniden boyarken de efekt gorunur kalir.
            EfektCiz(e.Graphics)
        Catch
            Try
                MyBase.OnPaintBackground(e)
            Catch
            End Try
        End Try
    End Sub

    Private Sub BgCacheOlustur(w As Integer, h As Integer)
        Dim eski As Bitmap = _bgCache
        _bgCache = New Bitmap(w, h)
        Using g As Graphics = Graphics.FromImage(_bgCache)
            If Me.BackgroundImage IsNot Nothing Then
                g.DrawImage(Me.BackgroundImage, New Rectangle(0, 0, w, h))
                ' Gorsel arkaplanda okunabilirlik icin TEK parca cok-durakli dikey gradyan.
                Using br As New Drawing2D.LinearGradientBrush(
                        New Rectangle(0, 0, w, h), Color.Black, Color.Black, Drawing2D.LinearGradientMode.Vertical)
                    Dim cb As New Drawing2D.ColorBlend(6)
                    cb.Colors = New Color() {
                        Color.FromArgb(140, 0, 0, 0),
                        Color.FromArgb(0, 0, 0, 0),
                        Color.FromArgb(150, 0, 0, 0),
                        Color.FromArgb(150, 0, 0, 0),
                        Color.FromArgb(0, 0, 0, 0),
                        Color.FromArgb(185, 0, 0, 0)}
                    cb.Positions = New Single() {0.0F, 0.13F, 0.32F, 0.58F, 0.80F, 1.0F}
                    br.InterpolationColors = cb
                    g.FillRectangle(br, New Rectangle(0, 0, w, h))
                End Using
            ElseIf _arkaPlanMod = 2 Then
                g.Clear(Color.FromArgb(19, 19, 21))
            Else
                g.Clear(Color.Black)
                Dim cx As Integer = w \ 2
                Dim cy As Integer = CInt(h * 0.40)
                Dim rad As Integer = CInt(Math.Max(w, h) * 0.58)
                Using yol As New Drawing2D.GraphicsPath()
                    yol.AddEllipse(cx - rad, cy - rad, rad * 2, rad * 2)
                    Using pg As New Drawing2D.PathGradientBrush(yol)
                        pg.CenterPoint = New PointF(cx, cy)
                        pg.CenterColor = Color.FromArgb(42, 45, 92, 255)
                        pg.SurroundColors = New Color() {Color.FromArgb(0, 10, 20, 40)}
                        g.FillPath(pg, yol)
                    End Using
                End Using
                Dim cy2 As Integer = CInt(h * 1.08)
                Using yol As New Drawing2D.GraphicsPath()
                    yol.AddEllipse(cx - rad, cy2 - rad, rad * 2, rad * 2)
                    Using pg As New Drawing2D.PathGradientBrush(yol)
                        pg.CenterPoint = New PointF(cx, cy2)
                        pg.CenterColor = Color.FromArgb(26, 14, 165, 233)
                        pg.SurroundColors = New Color() {Color.FromArgb(0, 0, 0, 0)}
                        g.FillPath(pg, yol)
                    End Using
                End Using
            End If
        End Using
        _bgCacheMod = _arkaPlanMod
        _bgCacheImg = Me.BackgroundImage
        If eski IsNot Nothing Then eski.Dispose()
    End Sub

    Private Sub SetWebBrowserFeatures()
        Try
            Dim fileName As String = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName)
            Using key As RegistryKey = Registry.CurrentUser.CreateSubKey("Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION")
                key.SetValue(fileName, 11001, RegistryValueKind.DWord)
            End Using
        Catch
        End Try
    End Sub

    Private Sub InitializeDynamicComponents()
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None
        Me.DoubleBuffered = True
        Me.BackColor = Color.Black
        Me.BackgroundImageLayout = ImageLayout.Stretch

        Me.FormBorderStyle = FormBorderStyle.None
        Me.WindowState = FormWindowState.Maximized
        Me.Opacity = 0
        Me.ShowInTaskbar = False

        TimerSaat.Interval = 1000
        TimerHavaEfekti.Interval = 100
        TimerHavaDurumu.Interval = 1800000

        ' TimerManualUnlock İPTAL EDİLDİ - TimerSaat KULLANILIYOR
        'TimerManualUnlock.Enabled = False

        TimerAutoShutdown.Interval = 1000
        TimerAutoShutdown.Enabled = False

        TimerAnnouncementCheck.Interval = 30000
        TimerAnnouncementCheck.Enabled = True

        TimerKilitBekcisi.Interval = 500
        TimerKilitBekcisi.Enabled = False

        NotifyIcon1.Text = "İstemci Kilit Sistemi"
        Try
            NotifyIcon1.Icon = CreateLockIcon()
        Catch
            NotifyIcon1.Icon = SystemIcons.Shield
        End Try
        NotifyIcon1.Visible = True

        ' --- SAĞ TIK MENÜSÜ ---
        MnuLockNow.Text = "🔒 Şimdi Kilitle"
        MnuLockNow.Font = New Font("Segoe UI", 9, FontStyle.Bold)

        MnuAbout.Text = "ℹ️ Hakkında"
        MnuAbout.Font = New Font("Segoe UI", 9, FontStyle.Bold)

        MnuExitApp.Text = "❌ Programdan Tamamen Çık"
        MnuExitApp.ForeColor = Color.Red
        MnuExitApp.Font = New Font("Segoe UI", 9, FontStyle.Bold)

        MnuTotpSetup.Text = "🔑 TOTP Kur / Değiştir"
        MnuTotpSetup.Font = New Font("Segoe UI", 9, FontStyle.Bold)

        MnuBackupGen.Text = "🎫 Yedek Kod Üret (1000)"
        MnuBackupGen.Font = New Font("Segoe UI", 9, FontStyle.Bold)

        MnuRozetBoyut.Text = "🔍 Rozet Boyutu"
        MnuRozetBoyut.Font = New Font("Segoe UI", 9, FontStyle.Bold)
        MnuRozetS.Text = "Küçük (32)"
        MnuRozetS.Tag = 32
        MnuRozetM.Text = "Orta (64)"
        MnuRozetM.Tag = 64
        MnuRozetL.Text = "Büyük (128)"
        MnuRozetL.Tag = 128
        For Each mi As ToolStripMenuItem In {MnuRozetS, MnuRozetM, MnuRozetL}
            mi.Font = New Font("Segoe UI", 9, FontStyle.Bold)
            AddHandler mi.Click, AddressOf MnuRozetBoyutSec
        Next
        MnuRozetBoyut.DropDownItems.AddRange({MnuRozetS, MnuRozetM, MnuRozetL})
        RozetBoyutIsaretle()

        TrayMenu.Items.AddRange({MnuLockNow, MnuAbout, New ToolStripSeparator(), MnuTotpSetup, MnuBackupGen, MnuRozetBoyut, New ToolStripSeparator(), MnuExitApp})
        NotifyIcon1.ContextMenuStrip = TrayMenu

        ' --- SOL TIK MENÜSÜ ---
        MnuLockNowLeft.Text = "🔒 Şimdi Kilitle"
        MnuLockNowLeft.Font = New Font("Segoe UI", 9, FontStyle.Bold)
        AddHandler MnuLockNowLeft.Click, AddressOf MnuLockNow_Click
        TrayMenuLeft.Items.Add(MnuLockNowLeft)

        With LblTarihSaat
            .ForeColor = Color.FromArgb(244, 248, 255)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 84, FontStyle.Regular)
            .Padding = New Padding(0)
            .AutoSize = True
            .TextAlign = ContentAlignment.MiddleCenter
        End With

        With LblTarih
            .ForeColor = Color.FromArgb(159, 178, 207)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 20, FontStyle.Regular)
            .AutoSize = True
            .TextAlign = ContentAlignment.MiddleCenter
        End With

        With LblKilitMesaji
            .ForeColor = Color.FromArgb(203, 214, 232)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 13, FontStyle.Regular)
            .Padding = New Padding(S(6), S(4), S(6), S(4))
            .AutoSize = True
            .Text = "Tahta kilitli. Açmak için ekrana çift tıklayıp Authenticator kodunu veya yedek kodu girin."
        End With

        ' Saat altindaki "Tahta kilitli" rozeti
        With _kilitPill
            .Size = New Size(S(260), S(54))
            .BackColor = Color.FromArgb(28, 38, 60)
            .Visible = False
        End With
        With _kilitPillLbl
            .Text = "🔒  Tahta kilitli"
            .Font = GetScaledFont("Segoe UI", 13, FontStyle.Regular)
            .ForeColor = Color.FromArgb(205, 217, 236)
            .AutoSize = False
            .Dock = DockStyle.Fill
            .TextAlign = ContentAlignment.MiddleCenter
            .BackColor = Color.Transparent
        End With
        _kilitPill.Controls.Add(_kilitPillLbl)
        YuvarlakYap(_kilitPill, S(27))

        With WbMarquee
            .Visible = False
            .Dock = DockStyle.Bottom
            .Height = S(80)
        End With

        With PcbDuyuru
            .Dock = DockStyle.Fill
            .SizeMode = PictureBoxSizeMode.Zoom
            .BackColor = Color.Black
            .Visible = False
        End With

        With PcbDosya
            .Dock = DockStyle.Fill
            .SizeMode = PictureBoxSizeMode.Zoom
            .BackColor = Color.Black
            .Visible = False
        End With
        BtnGelenDosyalar.Text = "Gelen dosyalar"
        BtnGelenDosyalar.Size = New Size(S(120), S(28))
        BtnGelenDosyalar.BackColor = Color.FromArgb(60, 60, 60)
        BtnGelenDosyalar.ForeColor = Color.White
        BtnGelenDosyalar.FlatStyle = FlatStyle.Flat
        BtnGelenDosyalar.Visible = False
        AddHandler BtnGelenDosyalar.Click, AddressOf BtnGelenDosyalar_Click
        Me.Controls.Add(BtnGelenDosyalar)
        BtnGelenDosyalar.BringToFront()
        PnlVideoBekle.BackColor = Color.FromArgb(180, 0, 0, 0)
        PnlVideoBekle.Dock = DockStyle.Fill
        PnlVideoBekle.Visible = False
         LblVideoBekle.Text = "Video açılıyor, lütfen bekleyin..."
        LblVideoBekle.ForeColor = Color.White
        LblVideoBekle.Font = GetScaledFont("Segoe UI", 16, FontStyle.Bold)
        LblVideoBekle.AutoSize = True
        LblVideoBekle.Anchor = AnchorStyles.None
        PnlVideoBekle.Controls.Add(LblVideoBekle)
        BtnVideoIptal.Text = "Geri Don"
        BtnVideoIptal.Size = New Size(S(120), S(32))
        BtnVideoIptal.BackColor = Color.White
        BtnVideoIptal.FlatStyle = FlatStyle.Flat
        BtnVideoIptal.Visible = True
        AddHandler BtnVideoIptal.Click, AddressOf BtnVideoIptal_Click
        PnlVideoBekle.Controls.Add(BtnVideoIptal)
        Me.Controls.Add(PnlVideoBekle)
        PnlVideoBekle.BringToFront()

        WvPdf = New Microsoft.Web.WebView2.WinForms.WebView2()
        With WvPdf
            .Dock = DockStyle.Fill
            .BackColor = Color.Black
            .Visible = False
        End With
        AddHandler WvPdf.NavigationCompleted, AddressOf WvPdf_NavigationCompleted

        If _videoDestekli Then
            Try
                VvVideo = Activator.CreateInstance(Type.GetType("LibVLCSharp.WinForms.VideoView, LibVLCSharp.WinForms"))
                With VvVideo
                    .Dock = DockStyle.Fill
                    .BackColor = Color.Black
                    .Visible = False
                End With
            Catch
                _videoDestekli = False
                VvVideo = Nothing
            End Try
        End If
        If VvVideo Is Nothing Then
            ' placeholder: video destegi yoksa nesne olusmaz, kod yollarinda korunur.
        End If
        TrkVideo.Minimum = 0
        TrkVideo.Maximum = 1000
        TrkVideo.TickFrequency = 100
        TrkVideo.SmallChange = 10
        TrkVideo.LargeChange = 50
        TrkVideo.Visible = False
        TrkVideo.Width = S(600)
        LblVideoSure.ForeColor = Color.White
        LblVideoSure.BackColor = Color.Transparent
        LblVideoSure.Font = GetScaledFont("Consolas", 11, FontStyle.Bold)
        LblVideoSure.AutoSize = True
        LblVideoSure.Visible = False
        ' Ses kontrolu (0-100), registry'de saklanir.
        TrkSes.Minimum = 0
        TrkSes.Maximum = 100
        TrkSes.TickFrequency = 10
        TrkSes.SmallChange = 5
        TrkSes.LargeChange = 10
        Try
            TrkSes.Value = Math.Max(0, Math.Min(100, Convert.ToInt32(GetRegistrySetting("Ses", 80))))
        Catch
            TrkSes.Value = 80
        End Try
        TrkSes.Visible = False
        TrkSes.Width = S(200)
        AddHandler TrkSes.Scroll, AddressOf TrkSes_Degisti
        LblSes.Text = "🔊"
        LblSes.ForeColor = Color.White
        LblSes.BackColor = Color.Transparent
        LblSes.Font = GetScaledFont("Segoe UI", 12, FontStyle.Bold)
        LblSes.AutoSize = True
        LblSes.Visible = False
        AddHandler TrkVideo.Scroll, AddressOf TrkVideo_Kaydirildi
        AddHandler TrkVideo.MouseDown, Sub(s As Object, ev As MouseEventArgs) _videoKaydiriyor = True
        AddHandler TrkVideo.MouseUp, AddressOf TrkVideo_Birakildi
        BtnOynatDuraklat.Text = "⏸ Duraklat"
        BtnOynatDuraklat.Font = GetScaledFont("Segoe UI", 12, FontStyle.Bold)
        BtnOynatDuraklat.Size = New Size(S(160), S(45))
        BtnOynatDuraklat.BackColor = Color.White
        BtnOynatDuraklat.Visible = False

        With BtnGeriDon
            .Text = "← Kilit Ekranına Dön"
            .Font = GetScaledFont("Segoe UI", 14, FontStyle.Bold)
            .Size = New Size(S(300), S(50))
            .BackColor = Color.White
            .FlatStyle = FlatStyle.Flat
            .Visible = False
        End With

        PnlQr.BackColor = Color.Transparent
        PnlQr.Size = New Size(S(200), S(230))
        PcbQr.SizeMode = PictureBoxSizeMode.Zoom
        PcbQr.Location = New Point(S(15), S(5))
        PcbQr.Size = New Size(S(170), S(170))
        PcbQr.BackColor = Color.White
        PnlQr.Controls.Add(PcbQr)
        LblQr.Text = "Okutun veya yazın:"
        LblQr.ForeColor = Color.LightGray
        LblQr.Font = GetScaledFont("Segoe UI", 8, FontStyle.Regular)
        LblQr.AutoSize = True
        LblQr.MaximumSize = New Size(S(190), 0)
        LblQr.Location = New Point(S(5), S(180))
        PnlQr.Controls.Add(LblQr)
        PnlQr.Visible = False

        PnlDosyaIndirme.BackColor = Color.FromArgb(200, 20, 20, 20)
        PnlDosyaIndirme.Size = New Size(S(320), S(70))
        LblDosyaDurum.ForeColor = Color.White
        LblDosyaDurum.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
        LblDosyaDurum.AutoSize = True
        LblDosyaDurum.Location = New Point(S(10), S(8))
        PnlDosyaIndirme.Controls.Add(LblDosyaDurum)
        BarDosya.Location = New Point(S(10), S(35))
        BarDosya.Size = New Size(S(300), S(20))
        BarDosya.Minimum = 0
        BarDosya.Maximum = 100
        PnlDosyaIndirme.Controls.Add(BarDosya)
        PnlDosyaIndirme.Visible = False

        With ChkAutoShutdown
            .Text = "30 dk. içinde kilit açılmazsa bilgisayarı otomatik kapat"
            .ForeColor = Color.FromArgb(205, 217, 236)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 10, FontStyle.Regular)
            .FlatStyle = FlatStyle.Flat
            .AutoSize = True
            .Cursor = Cursors.Hand
            .Visible = True
            .Enabled = True
        End With

        With LblShutdownCountdown
            .Text = "Kilit açılmazsa..."
            .ForeColor = Color.FromArgb(252, 211, 77)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Consolas", 13, FontStyle.Bold)
            .Padding = New Padding(S(4))
            .AutoSize = True
            .Visible = False
        End With

        With BtnShutdownNow
            .Text = "⏻  BİLGİSAYARI KAPAT"
            .Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
            .BackColor = Color.FromArgb(185, 28, 28)
            .ForeColor = Color.White
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderSize = 0
            .FlatAppearance.MouseOverBackColor = Color.FromArgb(210, 40, 40)
            .Size = New Size(S(220), S(42))
            .AutoSize = False
            .Cursor = Cursors.Hand
            .Visible = False
        End With
        YuvarlakYap(BtnShutdownNow, S(12))

        With FlowForecast
            .AutoSize = True
            .FlowDirection = FlowDirection.LeftToRight
            .BackColor = Color.Transparent
        End With

        With LblWeatherCredit
            .Text = "Veri: Open-Meteo (CC BY 4.0)"
            .ForeColor = Color.FromArgb(120, 135, 160)
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 8, FontStyle.Regular)
            .TextAlign = ContentAlignment.MiddleRight
            .AutoSize = False
            .Size = New Size(S(260), S(18))
            .Visible = False
        End With

        With LblVersiyon
            .ForeColor = Color.Gray
            .BackColor = Color.Transparent
            .Font = GetScaledFont("Segoe UI", 9, FontStyle.Regular)
            .AutoSize = True
        End With

        With LblGuncellemeBanner
            .Text = ""
            .BackColor = Color.FromArgb(120, 82, 10)
            .ForeColor = Color.FromArgb(253, 224, 171)
            .Font = GetScaledFont("Segoe UI Semibold", 11, FontStyle.Bold)
            .TextAlign = ContentAlignment.MiddleCenter
            .AutoSize = False
            .Size = New Size(S(420), S(36))
            .Cursor = Cursors.Hand
            .Visible = False
        End With

        With LblIP
            .ForeColor = Color.FromArgb(192, 206, 228)
            .BackColor = Color.FromArgb(30, 40, 62)
            .Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
            .AutoSize = False
            .Size = New Size(S(240), S(44))
            .TextAlign = ContentAlignment.MiddleCenter
            .Padding = New Padding(0)
            .Text = "🌐  ..."
        End With
        YuvarlakYap(LblIP, S(22))

        With BtnKapat
            .Text = "Geliştirme Çıkışı"
            .BackColor = Color.Yellow
            .Visible = False
            .AutoSize = True
        End With

        With LblGelistirmeUyarisi
            .Text = "VS Altında Çalışıyor!"
            .ForeColor = Color.Yellow
            .BackColor = Color.Transparent
            .Visible = False
            .AutoSize = True
        End With

        With BtnBackgroundToggle
            .Text = "🖼️ Görsel Arkaplan"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .AutoSize = True
            .Cursor = Cursors.Hand
        End With

        With BtnToggleClock
            .Text = "🕒 Saati Gizle"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .Size = New Size(S(150), S(35))
            .Cursor = Cursors.Hand
        End With

        With BtnDosyaAlGoruntule
            .Text = "📁 Dosya Al/Görüntüle"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .Size = New Size(S(150), S(35))
            .Cursor = Cursors.Hand
        End With

        With BtnToggleWeather
            .Text = "⛅ Hava Durumu Gizle"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .Size = New Size(S(150), S(35))
            .Cursor = Cursors.Hand
        End With

        With BtnKalibrasyon
            .Text = "🎯 Kalibrasyon"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .Size = New Size(S(150), S(35))
            .Cursor = Cursors.Hand
            .Visible = False
        End With

        ' Efekt test dugmeleri: yalnizca sanal makinede (VMware/VirtualBox/QEMU) ve
        ' exe yaninda efekt-test.txt varsa gorunur; gercek tahtalarda asla gorunmez.
        _efektTestModu = File.Exists(Path.Combine(Application.StartupPath, "efekt-test.txt")) AndAlso SanalMakineMi()
        Dim efektTestleri As New List(Of Tuple(Of String, Integer)) From {
            Tuple.Create("❄ Kar", 1), Tuple.Create("🌧 Yağmur", 2),
            Tuple.Create("⛈ Fırtına", 3), Tuple.Create("☀ Güneş", 4), Tuple.Create("✖ Efekt Yok", 0)}
        For Each ft As Tuple(Of String, Integer) In efektTestleri
            Dim b As New Button() With {
                .Text = ft.Item1,
                .Tag = ft.Item2,
                .BackColor = Color.FromArgb(26, 36, 58),
                .ForeColor = Color.FromArgb(222, 231, 246),
                .FlatStyle = FlatStyle.Flat,
                .Size = New Size(S(150), S(34)),
                .Cursor = Cursors.Hand,
                .Visible = False}
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            b.FlatAppearance.BorderSize = 1
            AddHandler b.Click, AddressOf EfektTest_Click
            _efektTestBtns.Add(b)
            Me.Controls.Add(b)
        Next

        With BtnSaatKontrol
            .Text = "🕐 Saat Kontrol"
            .BackColor = Color.FromArgb(26, 36, 58)
            .ForeColor = Color.FromArgb(222, 231, 246)
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            .FlatAppearance.BorderSize = 1
            .Size = New Size(S(150), S(35))
            .Cursor = Cursors.Hand
            .Visible = False
        End With

        With BtnHidePassword
            .Text = "GİZLE"
            .Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
            .BackColor = Color.Orange
            .ForeColor = Color.White
            .Size = New Size(S(180), S(40))
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderSize = 0
        End With

        With BtnSetupTotp
            .Text = "🔑 TOTP KURULUMU BAŞLAT"
            .Font = GetScaledFont("Segoe UI", 16, FontStyle.Bold)
            .BackColor = Color.Yellow
            .ForeColor = Color.Black
            .FlatStyle = FlatStyle.Flat
            .AutoSize = True
            .Cursor = Cursors.Hand
            .Visible = False
        End With

        ' === Modern koyu kilit-acma karti (buyuk, ortali) ===
        Dim padW As Integer = S(324)
        With PnlPassword
            .Size = New Size(padW, S(648))
            .BackColor = Color.FromArgb(19, 29, 48)
            .BorderStyle = BorderStyle.None
            .Visible = False
        End With

        With LblPasswordPrompt
            .Text = "🔒  Tahta Kilitli"
            .Font = GetScaledFont("Segoe UI", 15, FontStyle.Bold)
            .ForeColor = Color.FromArgb(232, 238, 249)
            .AutoSize = True
            .BackColor = Color.Transparent
        End With

        Dim padBtnSize As Integer = S(74)
        Dim padGap As Integer = S(14)
        Dim padIcerikW As Integer = (3 * padBtnSize) + (2 * padGap)
        Dim padStartX As Integer = (padW - padIcerikW) \ 2
        Dim padStartY As Integer = S(156)

        With TxtPassword
            .PasswordChar = ChrW(0)
            .Font = GetScaledFont("Consolas", 22, FontStyle.Bold)
            .Size = New Size(padIcerikW, S(60))
            .Location = New Point(padStartX, S(80))
            .TextAlign = HorizontalAlignment.Center
            .ReadOnly = True
            .BorderStyle = BorderStyle.None
            .BackColor = Color.FromArgb(8, 14, 28)
            .ForeColor = Color.FromArgb(234, 241, 253)
        End With

        With BtnUnlock
            .Text = "🔓  AÇ"
            .Font = GetScaledFont("Segoe UI", 13, FontStyle.Bold)
            .BackColor = Color.FromArgb(99, 102, 241)
            .ForeColor = Color.White
            .Size = New Size(padIcerikW, S(54))
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderSize = 0
            .Cursor = Cursors.Hand
        End With

        With BtnHidePassword
            .Text = "✕  GİZLE"
            .Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
            .BackColor = Color.FromArgb(28, 37, 59)
            .ForeColor = Color.FromArgb(200, 214, 234)
            .Size = New Size(padIcerikW, S(44))
            .FlatStyle = FlatStyle.Flat
            .FlatAppearance.BorderSize = 0
            .Cursor = Cursors.Hand
        End With

        ' Baslik ortala
        LblPasswordPrompt.Location = New Point((padW - LblPasswordPrompt.Width) \ 2, S(24))

        For i As Integer = 1 To 9
            Dim btnNum As New Button()
            btnNum.Text = i.ToString()
            btnNum.Font = GetScaledFont("Segoe UI", 18, FontStyle.Bold)
            btnNum.Size = New Size(padBtnSize, padBtnSize)
            btnNum.BackColor = Color.FromArgb(28, 37, 59)
            btnNum.ForeColor = Color.FromArgb(234, 241, 253)
            btnNum.FlatStyle = FlatStyle.Flat
            btnNum.FlatAppearance.BorderSize = 0
            btnNum.FlatAppearance.MouseOverBackColor = Color.FromArgb(48, 61, 92)
            btnNum.Cursor = Cursors.Hand
            Dim col As Integer = (i - 1) Mod 3
            Dim row As Integer = (i - 1) \ 3
            btnNum.Location = New Point(padStartX + (col * (padBtnSize + padGap)), padStartY + (row * (padBtnSize + padGap)))
            YuvarlakYap(btnNum, S(16))
            AddHandler btnNum.Click, AddressOf BtnNumber_Click
            PnlPassword.Controls.Add(btnNum)
        Next

        Dim lastRowY As Integer = padStartY + (3 * (padBtnSize + padGap))

        Dim btnClear As New Button()
        btnClear.Text = "C"
        btnClear.ForeColor = Color.FromArgb(252, 165, 165)
        btnClear.Font = GetScaledFont("Segoe UI", 17, FontStyle.Bold)
        btnClear.Size = New Size(padBtnSize, padBtnSize)
        btnClear.BackColor = Color.FromArgb(28, 37, 59)
        btnClear.FlatStyle = FlatStyle.Flat
        btnClear.FlatAppearance.BorderSize = 0
        btnClear.Cursor = Cursors.Hand
        btnClear.Location = New Point(padStartX, lastRowY)
        YuvarlakYap(btnClear, S(16))
        AddHandler btnClear.Click, Sub() TxtPassword.Clear()
        PnlPassword.Controls.Add(btnClear)

        Dim btnZero As New Button()
        btnZero.Text = "0"
        btnZero.Font = GetScaledFont("Segoe UI", 18, FontStyle.Bold)
        btnZero.Size = New Size(padBtnSize, padBtnSize)
        btnZero.BackColor = Color.FromArgb(28, 37, 59)
        btnZero.ForeColor = Color.FromArgb(234, 241, 253)
        btnZero.FlatStyle = FlatStyle.Flat
        btnZero.FlatAppearance.BorderSize = 0
        btnZero.FlatAppearance.MouseOverBackColor = Color.FromArgb(48, 61, 92)
        btnZero.Cursor = Cursors.Hand
        btnZero.Location = New Point(padStartX + (padBtnSize + padGap), lastRowY)
        YuvarlakYap(btnZero, S(16))
        AddHandler btnZero.Click, AddressOf BtnNumber_Click
        PnlPassword.Controls.Add(btnZero)

        Dim btnBack As New Button()
        btnBack.Text = "⌫"
        btnBack.ForeColor = Color.FromArgb(252, 211, 77)
        btnBack.Font = GetScaledFont("Segoe UI", 17, FontStyle.Bold)
        btnBack.Size = New Size(padBtnSize, padBtnSize)
        btnBack.BackColor = Color.FromArgb(28, 37, 59)
        btnBack.FlatStyle = FlatStyle.Flat
        btnBack.FlatAppearance.BorderSize = 0
        btnBack.Cursor = Cursors.Hand
        btnBack.Location = New Point(padStartX + 2 * (padBtnSize + padGap), lastRowY)
        YuvarlakYap(btnBack, S(16))
        AddHandler btnBack.Click, AddressOf BtnBack_Click
        PnlPassword.Controls.Add(btnBack)

        BtnUnlock.Location = New Point(padStartX, lastRowY + padBtnSize + S(24))
        BtnHidePassword.Location = New Point(padStartX, BtnUnlock.Bottom + S(14))

        YuvarlakYap(PnlPassword, S(22))
        AddHandler PnlPassword.Paint, AddressOf PnlPassword_Paint
        YuvarlakYap(TxtPassword, S(12))
        YuvarlakYap(BtnUnlock, S(13))
        YuvarlakYap(BtnHidePassword, S(11))

        PnlPassword.Controls.Add(LblPasswordPrompt)
        PnlPassword.Controls.Add(TxtPassword)
        PnlPassword.Controls.Add(BtnUnlock)
        PnlPassword.Controls.Add(BtnHidePassword)

        Me.Controls.Add(LblTarihSaat)
        Me.Controls.Add(LblTarih)
        Me.Controls.Add(LblKilitMesaji)
        Me.Controls.Add(_kilitPill)
        Me.Controls.Add(ChkAutoShutdown)
        Me.Controls.Add(LblShutdownCountdown)
        Me.Controls.Add(BtnShutdownNow)
        Me.Controls.Add(FlowForecast)
        Me.Controls.Add(LblWeatherCredit)
        Me.Controls.Add(LblVersiyon)
        Me.Controls.Add(LblGuncellemeBanner)
        Me.Controls.Add(LblIP)
        Me.Controls.Add(BtnKapat)
        Me.Controls.Add(LblGelistirmeUyarisi)
        Me.Controls.Add(BtnBackgroundToggle)
        Me.Controls.Add(BtnToggleClock)
        Me.Controls.Add(BtnDosyaAlGoruntule)
        Me.Controls.Add(BtnToggleWeather)
        Me.Controls.Add(BtnSaatKontrol)
        Me.Controls.Add(BtnKalibrasyon)
        Me.Controls.Add(BtnSetupTotp)
        Me.Controls.Add(PnlPassword)
        Me.Controls.Add(WbMarquee)
        Me.Controls.Add(PcbDuyuru)
        PcbDuyuru.SendToBack()
        Me.Controls.Add(PcbDosya)
        PcbDosya.SendToBack()
        Me.Controls.Add(WvPdf)
        WvPdf.SendToBack()
        If VvVideo IsNot Nothing Then
            Me.Controls.Add(VvVideo)
            VvVideo.SendToBack()
        End If
        Me.Controls.Add(TrkVideo)
        Me.Controls.Add(LblVideoSure)
        Me.Controls.Add(TrkSes)
        Me.Controls.Add(LblSes)
        Me.Controls.Add(PnlQr)
        PnlQr.Location = New Point(S(15), S(15))
        PnlQr.BringToFront()
        Me.Controls.Add(PnlDosyaIndirme)
        PnlDosyaIndirme.Location = New Point(S(15), S(210))
        PnlDosyaIndirme.BringToFront()
        LblDosyalar.Text = "Gelen dosyalar:"
        LblDosyalar.ForeColor = Color.White
        LblDosyalar.BackColor = Color.Transparent
        LblDosyalar.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
        LblDosyalar.AutoSize = True
        LblDosyalar.Visible = False
        Me.Controls.Add(LblDosyalar)
        LstDosyalar.Font = GetScaledFont("Segoe UI", 9, FontStyle.Regular)
        LstDosyalar.BackColor = Color.FromArgb(30, 30, 30)
        LstDosyalar.ForeColor = Color.White
        LstDosyalar.Visible = False
        Me.Controls.Add(LstDosyalar)
        LstDosyalar.BringToFront()
        Me.Controls.Add(BtnGeriDon)
        BtnGeriDon.Location = New Point((Me.ClientSize.Width - BtnGeriDon.Width) \ 2, Me.ClientSize.Height - S(140))
        BtnGeriDon.BringToFront()
        Me.Controls.Add(BtnOynatDuraklat)
        BtnOynatDuraklat.Visible = False
        AddHandler BtnGeriDon.Click, AddressOf BtnGeriDon_Click
        AddHandler BtnOynatDuraklat.Click, AddressOf BtnOynatDuraklat_Click
        AddHandler DosyaPaylasim.YuklemeBasladi, AddressOf DosyaYuklemeBasladi
        AddHandler DosyaPaylasim.YuklemeIlerleme, AddressOf DosyaYuklemeIlerleme
        AddHandler DosyaPaylasim.YuklemeBitti, AddressOf DosyaYuklemeBitti
        AddHandler DosyaPaylasim.YuklemeHata, AddressOf DosyaYuklemeHata
    End Sub

    ' --- OLAYLAR VE YARDIMCILAR ---
    Private Sub Form1_DoubleClick(sender As Object, e As EventArgs) Handles _
        Me.DoubleClick,
        LblTarihSaat.DoubleClick,
        LblTarih.DoubleClick,
        _kilitPill.DoubleClick,
        _kilitPillLbl.DoubleClick,
        LblKilitMesaji.DoubleClick,
        LblVersiyon.DoubleClick,
        FlowForecast.DoubleClick,
        LblShutdownCountdown.DoubleClick,
        LblPasswordPrompt.DoubleClick,
        LblGelistirmeUyarisi.DoubleClick,
        PcbDuyuru.DoubleClick

        ' Kilit gecisi bitmeden sifre paneli acma (yarim yuklenmis arayuz + dokunma yigilmasi)
        If _kilitSuruyor OrElse IsSystemResetting Then Exit Sub
        If IsScreenLocked OrElse IsRunningUnderDebugger() Then
            If PnlPassword.Visible Then
                PnlPassword.Visible = False
                TxtPassword.Clear()
            Else
                TxtPassword.Clear()
                SifrePaneliGoster()
            End If
            HavaEfektiGuncelle()
        End If
    End Sub

    Private Sub TimerSaat_Tick(sender As Object, e As EventArgs) Handles TimerSaat.Tick
        LblTarihSaat.Text = DateTime.Now.ToString("HH:mm")
        LblTarih.Text = DateTime.Now.ToString("dddd, d MMMM yyyy")
        LblTarihSaat.TextAlign = ContentAlignment.MiddleCenter
        LblTarih.TextAlign = ContentAlignment.MiddleCenter
        VideoSureGuncelle()
        _saatSayac += 1
        If _saatSayac = 1 OrElse _saatSayac Mod 30 = 0 Then IPGuncelle()
        If GithubGuncelleme.HazirBekliyor AndAlso Not _bannerReddedildi AndAlso IsScreenLocked AndAlso Not LblGuncellemeBanner.Visible Then
            GuncellemeBannerGoster()
        End If
        If _saatSayac Mod 60 = 0 Then Dokunmatik.BekciKontrol()
        ' Sessiz saat denetimi: acilista 60sn bekle (ag otursun), sonra 5dk'da bir.
        ' Fark buyukse buton gorunur olur, degilse gizli kalir.
        If _saatSayac = 60 OrElse (_saatSayac > 60 AndAlso _saatSayac Mod 300 = 0) Then OtomatikSaatKontrol()
        If Not _soruAcik Then AdjustControlPositions()

        If IsScreenLocked AndAlso Not _kalibrasyonSuruyor Then
            ' Focus çalmayı azalt: TopMost/Maximize durumunu koru, öne getirme
            ' sadece başka pencere öne geçmişse yapılır. Activate +
            ' SetForegroundWindow her saniye çağrılmaz (dokunmatik klavye titremesi yapar).
            ' Soru penceresi acikken one-getirme YOK (surukleme takilmasin).
            If Me.WindowState <> FormWindowState.Maximized Then
                Me.WindowState = FormWindowState.Maximized
            End If
            If Not Me.TopMost Then Me.TopMost = True
            If Not _soruAcik Then
                Try
                    If NativeMethods.GetForegroundWindow() <> Me.Handle Then
                        Me.BringToFront()
                    End If
                Catch
                End Try
            End If
            CheckShutdownLogic()
        Else
            ' --- YENİ: ZAMAN BAZLI KONTROL (UYKU MODU DÜZELTMESİ) ---
            ' Eğer sistem açık ama manuel süre dolmuşsa kilitle
            If DateTime.Now >= ManualLockTargetTime Then
                Try
                    NotifyIcon1.ShowBalloonTip(5000, "Süre Doldu", "Manuel oturum süresi doldu. Sistem kilitlendi.", ToolTipIcon.Warning)
                Catch
                End Try
                KilitKapat()
            End If
        End If
        RozetZOrderGuncelle()
    End Sub

    ' Kilit ekranindan saat dogrulama: TOTP saate bagli, saat bozuksa kod tutmaz
    ' ve masaustune cikilamadigi icin saat duzeltilemezdi. Once internet saatiyle
    ' karsilastirir; fark buyukse tek tusla duzeltmeyi dener (yetki yoksa yol gosterir).
    Private Async Sub BtnSaatKontrol_Click(sender As Object, e As EventArgs) Handles BtnSaatKontrol.Click
        If _saatKontrolSuruyor Then Exit Sub
        _saatKontrolSuruyor = True
        BtnSaatKontrol.Enabled = False
        Dim eski As String = BtnSaatKontrol.Text
        BtnSaatKontrol.Text = "🕐 Ölçülüyor..."
        Try
            Dim net As DateTime? = Await InternetSaatiAl()
            Dim olcum As DateTime = DateTime.UtcNow
            If net Is Nothing Then
                MessageBox.Show("İnternet saatine ulaşılamadı (ağ kısıtlı olabilir)." & vbCrLf & "Sistem saati: " & DateTime.Now.ToString("dd.MM.yyyy HH:mm"), "Saat Kontrol", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Else
                Dim sn As Long = CLng(Math.Abs((net.Value - DateTime.UtcNow).TotalSeconds))
                If sn < 90 Then
                    BtnSaatKontrol.Visible = False
                    _saatUyariGosterildi = False
                    MessageBox.Show("Sistem saati doğru (fark " & sn & " sn)." & vbCrLf & "Kodlar tutmuyorsa sebep başka (secret/kod hatası).", "Saat Kontrol", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Else
                    Dim soru As String = "Sistem saati YANLIŞ görünüyor!" & vbCrLf & "Sistem: " & DateTime.Now.ToString("dd.MM.yyyy HH:mm") & vbCrLf & "İnternet: " & net.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm") & vbCrLf & "Fark: " & (sn \ 60) & " dk" & vbCrLf & vbCrLf & "TOTP kodları bu yüzden tutmaz. Otomatik düzeltilsin mi?"
                    If MessageBox.Show(soru, "Saat Kontrol", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) = DialogResult.Yes Then
                        If Await SistemSaatiniYaz(net.Value, olcum) Then
                            BtnSaatKontrol.Visible = False
                            _saatUyariGosterildi = False
                            MessageBox.Show("Saat düzeltildi: " & DateTime.Now.ToString("dd.MM.yyyy HH:mm") & vbCrLf & "Şimdi kodla açmayı deneyin.", "Saat Kontrol", MessageBoxButtons.OK, MessageBoxIcon.Information)
                        Else
                            MessageBox.Show("Saat değiştirilemedi (yetki yok)." & vbCrLf & "Öğretmen girişiyle Denetim Masası > Tarih ve Saat'ten düzeltin.", "Saat Kontrol", MessageBoxButtons.OK, MessageBoxIcon.Error)
                        End If
                    End If
                End If
            End If
        Finally
            BtnSaatKontrol.Text = eski
            BtnSaatKontrol.Enabled = True
            _saatKontrolSuruyor = False
        End Try
    End Sub

    Private Async Function InternetSaatiAl() As Task(Of DateTime?)
        ' 1) NTP (time.windows.net UDP/123)
        Try
            Using udp As New System.Net.Sockets.UdpClient()
                Dim istek(47) As Byte
                istek(0) = &H1B
                Dim gonder As Task(Of Integer) = udp.SendAsync(istek, istek.Length, "time.windows.net", 123)
                If Await Task.WhenAny(gonder, Task.Delay(4000)) IsNot gonder Then Return Await InternetSaatiHttp()
                Await gonder
                Dim al As Task(Of System.Net.Sockets.UdpReceiveResult) = udp.ReceiveAsync()
                If Await Task.WhenAny(al, Task.Delay(4000)) IsNot al Then Return Await InternetSaatiHttp()
                Dim veri As Byte() = al.Result.Buffer
                If veri IsNot Nothing AndAlso veri.Length >= 48 Then
                    Dim ntpSn As ULong = (CULng(veri(40)) << 24) Or (CULng(veri(41)) << 16) Or (CULng(veri(42)) << 8) Or CULng(veri(43))
                    Dim ntpFr As ULong = (CULng(veri(44)) << 24) Or (CULng(veri(45)) << 16) Or (CULng(veri(46)) << 8) Or CULng(veri(47))
                    Return New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(CLng(ntpSn) - 2208988800L + ntpFr / 4294967296.0)
                End If
            End Using
        Catch
        End Try
        Return Await InternetSaatiHttp()
    End Function

    Private Async Function InternetSaatiHttp() As Task(Of DateTime?)
        ' 2a) Google Date basligi (API'siz HTTPS; hemen her agda acik)
        Try
            Using hc As New System.Net.Http.HttpClient() With {.Timeout = TimeSpan.FromSeconds(6)}
                Using resp As System.Net.Http.HttpResponseMessage = Await hc.GetAsync("https://www.google.com", System.Net.Http.HttpCompletionOption.ResponseHeadersRead)
                    Dim vals As IEnumerable(Of String) = Nothing
                    If resp.Headers.TryGetValues("Date", vals) Then
                        Dim t As String = vals.FirstOrDefault()
                        Dim g As DateTime
                        If DateTime.TryParseExact(t, "ddd, dd MMM yyyy HH:mm:ss 'GMT'", Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AssumeUniversal Or Globalization.DateTimeStyles.AdjustToUniversal, g) Then Return g
                    End If
                End Using
            End Using
        Catch
        End Try
        ' 2b) worldtimeapi yedegi
        Try
            Using hc As New System.Net.Http.HttpClient() With {.Timeout = TimeSpan.FromSeconds(6)}
                Dim j As String = Await hc.GetStringAsync("http://worldtimeapi.org/api/ip")
                Dim isaret As String = """datetime"":"""
                Dim b As Integer = j.IndexOf(isaret)
                If b >= 0 Then
                    Dim t As String = j.Substring(b + isaret.Length, 25)
                    Dim d As DateTime
                    If DateTime.TryParse(t, d) Then Return d.ToUniversalTime()
                End If
            End Using
        Catch
        End Try
        Return Nothing
    End Function

    Private Async Function SistemSaatiniYaz(utc As DateTime, olcum As DateTime) As Task(Of Boolean)
        ' Hedef = olcum ani + gecen sure (olcumle uygulama arasi kayma olmasin).
        Dim hedef As DateTime
        Try
            hedef = utc.ToUniversalTime().Add(DateTime.UtcNow - olcum).ToLocalTime()
        Catch
            hedef = utc.ToLocalTime()
        End Try
        ' 1) Sessiz deneme (uygulama zaten yukseltilmisse UAC cikmadan olur).
        Try
            Dim u As DateTime = utc.ToUniversalTime()
            Dim st As New NativeMethods.SYSTEMTIME With {
                .wYear = CShort(u.Year), .wMonth = CShort(u.Month), .wDay = CShort(u.Day),
                .wHour = CShort(u.Hour), .wMinute = CShort(u.Minute), .wSecond = CShort(u.Second),
                .wMilliseconds = CShort(u.Millisecond), .wDayOfWeek = CShort(u.DayOfWeek)}
            If NativeMethods.SetSystemTime(st) Then Return Await SaatDogrulandi()
        Catch
        End Try
        ' 2) Yukseltmeli terminal: sifre yoksa/otomatikse kendiliginden olur,
        '    yonetici sifresi varsa ogretmen UAC ekraninda girer.
        Try
            Dim psi As New ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -Command ""Set-Date -Date '" & hedef.ToString("yyyy-MM-dd HH:mm:ss") & "'""")
            psi.UseShellExecute = True
            psi.Verb = "runas"
            psi.WindowStyle = ProcessWindowStyle.Hidden
            Using p As Process = Process.Start(psi)
                If p Is Nothing Then Return False
                Await Task.Run(Sub() p.WaitForExit(120000))
                If Not p.HasExited OrElse p.ExitCode <> 0 Then Return False
            End Using
            Return Await SaatDogrulandi()
        Catch ex As Exception
            ' UAC reddi (1223) veya baslatma hatasi: sessiz don, yol gosterilir.
            Return False
        End Try
    End Function

    Private Async Function SaatDogrulandi() As Task(Of Boolean)
        Try
            Await Task.Delay(1500)
            Dim net As DateTime? = Await InternetSaatiAl()
            If net Is Nothing Then Return True
            Return Math.Abs((net.Value - DateTime.UtcNow).TotalSeconds) < 90
        Catch
            Return True
        End Try
    End Function

    Private Async Sub TimerHavaDurumu_Tick(sender As Object, e As EventArgs) Handles TimerHavaDurumu.Tick
        If Not IsScreenLocked Then Exit Sub
        Await GetWeatherAsync(DEFAULT_CITY)
    End Sub

    Private Sub Form1_Resize(sender As Object, e As EventArgs) Handles Me.Resize
        AdjustControlPositions()
    End Sub

    ' Sag alt kosede versiyonun ustundeki IP (DHCP degisimine karsi periyodik).
    ' Sessiz denetim: fark buyukse butonu gosterir (+bir kez balon), normalse gizler.
    Private Async Sub OtomatikSaatKontrol()
        If _otomatikSaatKontrol OrElse _saatKontrolSuruyor Then Exit Sub
        _otomatikSaatKontrol = True
        Try
            Dim net As DateTime? = Await InternetSaatiAl()
            If net Is Nothing Then Exit Sub
            Dim sn As Long = CLng(Math.Abs((net.Value - DateTime.UtcNow).TotalSeconds))
            If sn >= 90 Then
                BtnSaatKontrol.Visible = True
                If Not _saatUyariGosterildi Then
                    _saatUyariGosterildi = True
                    Try
                        NotifyIcon1.ShowBalloonTip(5000, "Saat Uyarısı", "Sistem saati internet saatinden farklı. Düzeltmek için Saat Kontrol'e basın.", ToolTipIcon.Warning)
                    Catch
                    End Try
                End If
            Else
                BtnSaatKontrol.Visible = False
                _saatUyariGosterildi = False
            End If
        Finally
            _otomatikSaatKontrol = False
        End Try
    End Sub

    Private Sub IPGuncelle()
        Try
            Dim bulunan As String = ""
            Dim yedek As String = ""
            For Each a As System.Net.IPAddress In System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName()).AddressList
                If a.AddressFamily <> System.Net.Sockets.AddressFamily.InterNetwork Then Continue For
                If System.Net.IPAddress.IsLoopback(a) Then Continue For
                Dim s As String = a.ToString()
                If s.StartsWith("169.254.") Then
                    If yedek = "" Then yedek = s
                    Continue For
                End If
                bulunan = s
                Exit For
            Next
            If bulunan = "" Then bulunan = If(yedek <> "", yedek, "-")
            If bulunan <> _sonIP Then
                _sonIP = bulunan
                LblIP.Text = "🌐  " & bulunan
                If IsScreenLocked AndAlso PnlQr.Visible Then DosyaQrGoster(True)
            End If
        Catch
        End Try
    End Sub

    ' Kilitli ortam sertlestirme (kendi HKCU kovani; yukseltmesiz yazilabilir).
    ' - NoDesktopCreation=1: sanal masa olusturmayi OS seviyesinde engeller
    '   (VM'de dogrulandi; Win10/11). Yedek masa zaten varsa bekci geri ceker.
    ' - Gorev Gorunumu dugmesini gizler (bekci acik pencereyi zaten kapatir).
    ' - Hassas dokunmatik yuzey 3/4-parmak kaydirma: anahtar varsa kapatir
    '   (IR cercevelerde anahtar yoktur, sessiz gecilir).
    ' NOT: Win kisayollari kancada olur (Win+Tab/Ctrl+Win+D dahil).
    ' Masa SILMENIN belgeli API'si yok (undocumented COM = surumler arasi cokus
    ' riski); olusturma kapali + bekci takibi ile yedek masalar bos kalir.
    Private Sub KilitliOrtamSertlestir()
        Try
            Using k As RegistryKey = Registry.CurrentUser.CreateSubKey("Software\Microsoft\Windows\CurrentVersion\Policies\Explorer")
                k.SetValue("NoDesktopCreation", 1)
            End Using
        Catch
        End Try
        Try
            Using k As RegistryKey = Registry.CurrentUser.CreateSubKey("Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced")
                k.SetValue("ShowTaskViewButton", 0)
            End Using
        Catch
        End Try
        Try
            Using k As RegistryKey = Registry.CurrentUser.CreateSubKey("Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad")
                k.SetValue("ThreeFingerSlideEnabled", 0)
                k.SetValue("FourFingerSlideEnabled", 0)
            End Using
        Catch
        End Try
        ' Politika degisikligini duyur (oturum kapatmadan etkinlessin).
        ' HWND_BROADCAST tum pencerelere yayilir ve yavas sistemlerde acilisi bloklar;
        ' arka planda kisa zaman asimiyla yap.
        Task.Run(Sub()
                     Try
                         Dim r As IntPtr = IntPtr.Zero
                         NativeMethods.SendMessageTimeout(New IntPtr(&HFFFF), &H1A, IntPtr.Zero, "Policy", &H2, 300, r)
                     Catch
                     End Try
                 End Sub)
    End Sub

    ' Bildirim basliginda exe adi ("Security-BackgroundService") yerine
    ' "İstemci Kilit Sistemi" gorunsun: isleme ozel AppUserModelID + ayni ID
    ' damgali Baslat menusu kisayolu (toast basligi kisayol adindan gelir).
    Private Const BILDIRIM_APP_ID As String = "TahtaKilit.IstemciKilitSistemi"
    Private Sub BildirimKimligiKur()
        Try
            NativeMethods.SetCurrentProcessExplicitAppUserModelID(BILDIRIM_APP_ID)
        Catch
        End Try
        NotifyIcon1.Text = "İstemci Kilit Sistemi"
        ' Kisayol olusturma (WScript.Shell COM) ilk acilista yavas olabilir; arka planda yap.
        Task.Run(Sub()
                     Try
                         Dim startDir As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft\Windows\Start Menu\Programs")
                         Directory.CreateDirectory(startDir)
                         Dim lnk As String = Path.Combine(startDir, "İstemci Kilit Sistemi.lnk")
                         Dim exe As String = Process.GetCurrentProcess().MainModule.FileName
                         Dim ws As Object = CreateObject("WScript.Shell")
                         Dim sc As Object = ws.CreateShortcut(lnk)
                         sc.TargetPath = exe
                         sc.WorkingDirectory = Path.GetDirectoryName(exe)
                         sc.Description = "İstemci Kilit Sistemi"
                         sc.Save()
                         Dim iid As New Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF74")
                         Dim store As NativeMethods.IPropertyStore = Nothing
                         If NativeMethods.SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, 2, iid, store) = 0 AndAlso store IsNot Nothing Then
                             Dim pkey As New NativeMethods.PROPERTYKEY With {.fmtid = New Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), .pid = 5}
                             Dim pv As New NativeMethods.PROPVARIANT()
                             pv.vt = 31
                             pv.pszVal = Marshal.StringToCoTaskMemUni(BILDIRIM_APP_ID)
                             Try
                                 If store.[SetValue](pkey, pv) = 0 Then store.Commit()
                             Finally
                                 NativeMethods.PropVariantClear(pv)
                             End Try
                         End If
                     Catch
                     End Try
                 End Sub)
    End Sub

    Private Sub AdjustControlPositions()
        If Me.ClientSize.Width = 0 Or Me.ClientSize.Height = 0 Then Exit Sub

        Dim tarihGap As Integer = S(16)
        If PnlPassword.Visible Then
            ApplyClockFont(True)
            LblTarihSaat.Top = S(20)
        Else
            ApplyClockFont(False)
            Dim blokH As Integer = LblTarihSaat.Height + tarihGap + LblTarih.Height
            LblTarihSaat.Top = Math.Max(S(10), (Me.ClientSize.Height - blokH) \ 2)
        End If
        LblTarihSaat.Left = (Me.ClientSize.Width - LblTarihSaat.Width) \ 2
        ' Tarih etiketi saatin altinda, ortali; gorunurlugu saat ile ayni
        LblTarih.Visible = LblTarihSaat.Visible AndAlso Not PnlPassword.Visible
        LblTarih.Left = (Me.ClientSize.Width - LblTarih.Width) \ 2
        LblTarih.Top = LblTarihSaat.Bottom + tarihGap
        ' Gorsel arkaplanda tarih daha acik renkte (okunabilirlik)
        LblTarih.ForeColor = If(_arkaPlanMod = 1, Color.FromArgb(216, 226, 242), Color.FromArgb(159, 178, 207))

        Dim bottomMargin As Integer = S(10)
        If WbMarquee.Visible Then
            bottomMargin = WbMarquee.Height + S(10)
        End If

        LblKilitMesaji.Location = New Point(S(20), Me.ClientSize.Height - LblKilitMesaji.Height - bottomMargin)
        LblKilitMesaji.BringToFront()

        ' Saat altindaki "Tahta kilitli" rozeti (ortali)
        _kilitPill.Visible = LblKilitMesaji.Visible AndAlso LblTarihSaat.Visible AndAlso Not PnlPassword.Visible AndAlso IsScreenLocked
        If _kilitPill.Visible Then
            Dim kmY As Integer = LblTarih.Bottom + S(30)
            _kilitPill.Location = New Point((Me.ClientSize.Width - _kilitPill.Width) \ 2, kmY)
            _kilitPill.BringToFront()
        End If

        If BtnSetupTotp.Visible Then
            BtnSetupTotp.Location = New Point((Me.ClientSize.Width - BtnSetupTotp.Width) / 2, LblKilitMesaji.Top - BtnSetupTotp.Height - S(20))
            BtnSetupTotp.BringToFront()
        End If

        ChkAutoShutdown.Location = New Point(S(20), LblKilitMesaji.Top - ChkAutoShutdown.Height - S(10))
        LblShutdownCountdown.Location = New Point(ChkAutoShutdown.Right + S(20), ChkAutoShutdown.Top)
        LblShutdownCountdown.BringToFront()
        BtnShutdownNow.Location = New Point(LblShutdownCountdown.Right + S(20), ChkAutoShutdown.Top)
        BtnShutdownNow.BringToFront()

        FlowForecast.Top = S(10)
        FlowForecast.Left = Me.ClientSize.Width - FlowForecast.Width - S(10)
        If FlowForecast.Visible Then
            BtnToggleWeather.Location = New Point(Me.ClientSize.Width - BtnToggleWeather.Width - S(10), FlowForecast.Bottom + S(5))
        Else
            BtnToggleWeather.Location = New Point(Me.ClientSize.Width - BtnToggleWeather.Width - S(10), S(10))
        End If
        BtnSaatKontrol.Width = BtnToggleWeather.Width
        BtnSaatKontrol.Height = BtnToggleWeather.Height
        BtnSaatKontrol.Location = New Point(Me.ClientSize.Width - BtnSaatKontrol.Width - S(10), BtnToggleWeather.Bottom + S(5))
        LblWeatherCredit.Visible = FlowForecast.Visible
        LblWeatherCredit.Left = Me.ClientSize.Width - LblWeatherCredit.Width - S(10)
        LblWeatherCredit.Top = BtnSaatKontrol.Bottom + S(2)

        If WbMarquee.Visible Then
            LblVersiyon.Location = New Point(Me.ClientSize.Width - LblVersiyon.Width - S(10), WbMarquee.Top - LblVersiyon.Height - S(5))
        Else
            LblVersiyon.Location = New Point(Me.ClientSize.Width - LblVersiyon.Width - S(10), Me.ClientSize.Height - LblVersiyon.Height - S(10))
        End If

        If LblGuncellemeBanner.Visible Then
            LblGuncellemeBanner.Left = (Me.ClientSize.Width - LblGuncellemeBanner.Width) \ 2
            LblGuncellemeBanner.Top = Me.ClientSize.Height - bottomMargin - LblGuncellemeBanner.Height - S(8)
            LblGuncellemeBanner.BringToFront()
        End If
        ' IP: sol ustte chip (mockup)
        LblIP.Location = New Point(S(24), S(24))

        BtnBackgroundToggle.Location = New Point(Me.ClientSize.Width - BtnBackgroundToggle.Width - S(10), LblVersiyon.Top - BtnBackgroundToggle.Height - S(12))
        BtnToggleClock.Width = BtnBackgroundToggle.Width
        BtnToggleClock.Height = BtnBackgroundToggle.Height
        BtnToggleClock.Location = New Point(Me.ClientSize.Width - BtnToggleClock.Width - S(10), BtnBackgroundToggle.Top - BtnToggleClock.Height - S(6))
        BtnDosyaAlGoruntule.Width = BtnToggleClock.Width
        BtnDosyaAlGoruntule.Height = BtnToggleClock.Height
        BtnDosyaAlGoruntule.Location = New Point(Me.ClientSize.Width - BtnDosyaAlGoruntule.Width - S(10), BtnToggleClock.Top - BtnDosyaAlGoruntule.Height - S(6))
        BtnKalibrasyon.Width = BtnDosyaAlGoruntule.Width
        BtnKalibrasyon.Height = BtnDosyaAlGoruntule.Height
        BtnKalibrasyon.Location = New Point(Me.ClientSize.Width - BtnKalibrasyon.Width - S(10), BtnDosyaAlGoruntule.Top - BtnKalibrasyon.Height - S(6))
        BtnKalibrasyon.Visible = IsScreenLocked AndAlso Dokunmatik.HancerKurulu()

        Dim efektY As Integer = S(64)
        For Each b As Button In _efektTestBtns
            b.Location = New Point(S(10), efektY)
            b.Visible = _efektTestModu AndAlso IsScreenLocked
            efektY += b.Height + S(6)
        Next

        Dim devButtonStartY As Integer = BtnSaatKontrol.Bottom + S(20)
        BtnKapat.Location = New Point(Me.ClientSize.Width - BtnKapat.Width - S(10), devButtonStartY)
        LblGelistirmeUyarisi.Location = New Point(BtnKapat.Left - LblGelistirmeUyarisi.Width - S(5), BtnKapat.Top + S(5))

        PnlPassword.Left = (Me.ClientSize.Width - PnlPassword.Width) / 2
        PnlPassword.Top = (Me.ClientSize.Height - PnlPassword.Height) / 2
        PnlPassword.BringToFront()
        PnlQr.Location = New Point(S(15), S(15))
        PnlDosyaIndirme.Location = New Point(S(15), PnlQr.Bottom + S(10))
        DosyaListesiKonumla()
        If BtnGeriDon.Visible Then
            If VvVideo IsNot Nothing AndAlso VvVideo.Visible Then
                ' Oynatma/durdurma sirasinda kucuk kontroller (ilerleme + ses gorunur),
                ' video bitince buyuk kontroller.
                Dim videoBitti As Boolean = (_mp Is Nothing) OrElse BtnOynatDuraklat.Text.StartsWith("↻")
                VideoKontroller(Not videoBitti)
            Else
                BtnGeriDon.Location = New Point((Me.ClientSize.Width - BtnGeriDon.Width) \ 2, Me.ClientSize.Height - S(140))
                BtnGeriDon.BringToFront()
            End If
        End If
        If BtnGelenDosyalar.Visible Then
            BtnGelenDosyalar.Location = New Point(Me.ClientSize.Width - BtnGelenDosyalar.Width - S(10), Me.ClientSize.Height - BtnGelenDosyalar.Height - S(10))
            BtnGelenDosyalar.BringToFront()
        End If
        DuyuruYerlesim()
        ' Acilis bekleme ekrani her zaman en ustte kalsin.
        If PnlBekle IsNot Nothing AndAlso PnlBekle.Visible Then PnlBekle.BringToFront()
    End Sub

    ' "Kilit Ekranına Dön" tusunu metne gore boyutlandirir (kucuk modda yazi kirpilmasin).
    Private Sub GeriDonTusunuSigdir(kucuk As Boolean)
        Try
            If kucuk Then
                BtnGeriDon.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
                Dim olc As Size = TextRenderer.MeasureText(BtnGeriDon.Text, BtnGeriDon.Font)
                BtnGeriDon.Size = New Size(olc.Width + S(22), Math.Max(S(30), olc.Height + S(10)))
            Else
                BtnGeriDon.Font = GetScaledFont("Segoe UI", 14, FontStyle.Bold)
                Dim olc As Size = TextRenderer.MeasureText(BtnGeriDon.Text, BtnGeriDon.Font)
                BtnGeriDon.Size = New Size(Math.Max(S(300), olc.Width + S(30)), Math.Max(S(45), olc.Height + S(14)))
            End If
        Catch
        End Try
    End Sub

    ' Video oynarken butonlar kucuk + ortada; bitince/durunca eski boy/yer.
    Private Sub VideoKontroller(kucuk As Boolean)
        Try
            If kucuk Then
                GeriDonTusunuSigdir(True)
                BtnOynatDuraklat.Size = New Size(S(110), S(30))
            Else
                GeriDonTusunuSigdir(False)
                BtnOynatDuraklat.Size = New Size(S(160), S(45))
                TrkVideo.Visible = False
                LblVideoSure.Visible = False
                TrkSes.Visible = False
                LblSes.Visible = False
            End If
            Dim y As Integer = Me.ClientSize.Height - If(kucuk, S(50), S(140))
            If kucuk Then
                BtnOynatDuraklat.Location = New Point(Me.ClientSize.Width - BtnOynatDuraklat.Width - S(10), y)
                BtnGeriDon.Location = New Point(BtnOynatDuraklat.Left - BtnGeriDon.Width - S(10), y)
            Else
                Dim toplam As Integer = BtnOynatDuraklat.Width + S(10) + BtnGeriDon.Width
                Dim x0 As Integer = (Me.ClientSize.Width - toplam) \ 2
                BtnOynatDuraklat.Location = New Point(x0, y)
                BtnGeriDon.Location = New Point(x0 + BtnOynatDuraklat.Width + S(10), y)
            End If
            If kucuk Then
                TrkVideo.Width = Math.Min(Me.ClientSize.Width - S(40), S(640))
                TrkVideo.Location = New Point((Me.ClientSize.Width - TrkVideo.Width) \ 2, y - S(42))
                TrkVideo.Visible = True
                TrkVideo.BringToFront()
                LblVideoSure.Location = New Point((Me.ClientSize.Width - LblVideoSure.Width) \ 2, y - S(70))
                LblVideoSure.Visible = True
                LblVideoSure.BringToFront()
                ' Ses kontrolu sol altta: hoparlor etiketi + kaydirici.
                LblSes.Location = New Point(S(12), y - S(26))
                LblSes.Visible = True
                LblSes.BringToFront()
                TrkSes.Width = Math.Min(S(200), Math.Max(S(120), Me.ClientSize.Width \ 6))
                TrkSes.Location = New Point(S(40), y)
                TrkSes.Visible = True
                TrkSes.BringToFront()
            End If
            BtnOynatDuraklat.Visible = True
            BtnOynatDuraklat.BringToFront()
            BtnGeriDon.BringToFront()
        Catch
        End Try
    End Sub

    Private Sub VideoSureGuncelle()
        Try
            If Not (VvVideo IsNot Nothing AndAlso VvVideo.Visible) OrElse _mp Is Nothing Then Exit Sub
            If _videoKaydiriyor Then Exit Sub
            Dim uz As Long = 0
            Try
                uz = _mp.Length
            Catch
            End Try
            If uz > 0 Then
                Dim oran As Integer = CInt((_mp.Time * 1000) \ uz)
                If oran < 0 Then oran = 0
                If oran > 1000 Then oran = 1000
                TrkVideo.Value = oran
                LblVideoSure.Text = SureYaz(_mp.Time) & " / " & SureYaz(uz)
            End If
        Catch
        End Try
    End Sub

    Private Sub TrkVideo_Kaydirildi(sender As Object, e As EventArgs)
        Try
            If _mp Is Nothing Then Exit Sub
            _videoKaydiriyor = True
            Dim oran As Single = CSng(TrkVideo.Value) / 1000.0F
            If oran < 0 Then oran = 0
            If oran > 1 Then oran = 1
            _mp.Position = oran
        Catch
        End Try
    End Sub

    Private Sub TrkVideo_Birakildi(sender As Object, e As MouseEventArgs)
        _videoKaydiriyor = False
    End Sub

    Private Sub TrkSes_Degisti(sender As Object, e As EventArgs)
        Try
            SaveRegistrySetting("Ses", TrkSes.Value)
            If _mp IsNot Nothing Then _mp.Volume = TrkSes.Value
            LblSes.Text = If(TrkSes.Value = 0, "🔇", "🔊")
        Catch
        End Try
    End Sub

    Private Function SureYaz(ms As Long) As String
        Try
            If ms < 0 Then ms = 0
            Dim s As Long = ms \ 1000
            Return (s \ 60).ToString("00") & ":" & (s Mod 60).ToString("00")
        Catch
            Return "--:--"
        End Try
    End Function

    Private Sub VideoBitti(sender As Object, e As EventArgs)
        Try
            AgGuncelleme.HataKaydet("E423", "VideoBitti (EndReached) tetiklendi")
            Me.BeginInvoke(New Action(AddressOf VideoBittiUi))
        Catch
        End Try
    End Sub

    Private Sub VideoBittiUi()
        Try
            If _mp Is Nothing Then Exit Sub
            BtnOynatDuraklat.Text = "↻ Tekrar Oynat"
            VideoKontroller(False)
        Catch
        End Try
    End Sub

    Private Sub RefreshSetupUi()
        Dim need As Boolean = (GetTotpSecret() Is Nothing)
        BtnSetupTotp.Visible = need
        BtnKapat.Visible = DevModAktif()
        If need OrElse BtnKapat.Visible Then AdjustControlPositions()
    End Sub

    Private Sub BtnSetupTotp_Click(sender As Object, e As EventArgs) Handles BtnSetupTotp.Click
        MnuTotpSetup_Click(Nothing, EventArgs.Empty)
        RefreshSetupUi()
    End Sub

    Private Sub TimerAnnouncementCheck_Tick(sender As Object, e As EventArgs) Handles TimerAnnouncementCheck.Tick
        If _soruAcik Then Exit Sub ' suruklemeyi kesmesin
        DuyuruTazele()
    End Sub

    ' Duyuru yalnizca controller push ile gelir (registry "Duyuru" + "DuyuruBitis").
    ' Sure dolunca controller'a ihtiyac olmadan kendiliginden temizlenir.
    Friend Sub DuyuruTazele()
        Try
            Dim bitis As Long = 0
            Try
                bitis = Convert.ToInt64(GetRegistrySetting("DuyuruBitis", 0))
            Catch
            End Try
            If bitis > 0 AndAlso DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= bitis Then
                DuyuruTemizleHepsi()
                DuyuruGorselKapat()
                DuyuruUygula("", False)
                DuyuruYerlesim()
                Return
            End If

            ' Aktif metin (kayan yazi)
            Dim ham As String = Convert.ToString(GetRegistrySetting("Duyuru", ""))
            Dim metinVar As Boolean = Not String.IsNullOrWhiteSpace(ham)
            Dim govde As String = ""
            If metinVar Then
                Dim lines As String() = ham.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                If lines.Length > 0 Then
                    govde = String.Join(MESSAGE_SEPARATOR, lines.Select(Function(x) System.Net.WebUtility.HtmlEncode(x.Trim())))
                Else
                    metinVar = False
                End If
            End If

            ' Aktif gorsel
            Dim gorselAd As String = Convert.ToString(GetRegistrySetting("DuyuruGorsel", ""))
            Dim gorselVar As Boolean = False
            If Not String.IsNullOrWhiteSpace(gorselAd) Then
                Dim yol As String = Path.Combine(DuyuruKlasoru(), gorselAd.Trim())
                If File.Exists(yol) Then
                    DuyuruGorselGoster(yol)
                    gorselVar = True
                End If
            End If
            If Not gorselVar Then DuyuruGorselKapat()

            ' Metni goster/gizle. Gorsel varsa da yazi altta kayan serit olarak gosterilir.
            DuyuruUygula(govde, metinVar)

            DuyuruYerlesim()
        Catch
        End Try
    End Sub

    ' Duyuru yerlesimi: gorsel + kayan yazi birlikteyken gorsel ustte,
    ' yazi alttaki seritte gosterilir. Tek basina gorsel ise tam ekran.
    Private Sub DuyuruYerlesim()
        Try
            If Me.ClientSize.Width <= 0 OrElse Me.ClientSize.Height <= 0 Then Exit Sub
            Dim yaziVar As Boolean = WbMarquee.Visible
            Dim gorselVar As Boolean = PcbDuyuru.Visible
            If gorselVar AndAlso yaziVar Then
                PcbDuyuru.Dock = DockStyle.None
                Dim mh As Integer = WbMarquee.Height
                PcbDuyuru.Bounds = New Rectangle(0, 0, Me.ClientSize.Width, Math.Max(0, Me.ClientSize.Height - mh))
                PcbDuyuru.BringToFront()
                WbMarquee.BringToFront()
            Else
                If PcbDuyuru.Dock <> DockStyle.Fill Then
                    PcbDuyuru.Dock = DockStyle.Fill
                    PcbDuyuru.BringToFront()
                End If
            End If
        Catch
        End Try
    End Sub

    ' Tahta acikken "kilitlenince gosterilecek" duyuru geldiginde bilgi balonu.
    Friend Sub DuyuruBekleyenBalon()
        Try
            NotifyIcon1.ShowBalloonTip(8000, "Duyuru", "Duyuru geldi, tahta kilitlenince gösterilecek.", ToolTipIcon.Info)
            AgGuncelleme.HataKaydet("E422", "bekleyen duyuru icin balon gosterildi")
        Catch
        End Try
    End Sub

    Private Function DuyuruKlasoru() As String
        Dim d As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AkilliTahtaKilit", "duyuru")
        Try
            Directory.CreateDirectory(d)
        Catch
        End Try
        Return d
    End Function

    Private Sub DuyuruGorselGoster(yol As String)
        Try
            If PnlPassword.Visible Then
                PnlPassword.Visible = False
                TxtPassword.Clear()
            End If
            ' NOT: Metin (kayan yazi) ile birlikte gosterilebilir; burada gizlenmez.
            LblTarihSaat.Visible = False
            Dim anahtar As String = "IMG:" & yol & ":" & New FileInfo(yol).Length
            If LastGorselContent = anahtar AndAlso PcbDuyuru.Visible Then Return
            LastGorselContent = anahtar
            DuyuruGorselKapatResim()
            _duyuruMs = New IO.MemoryStream(File.ReadAllBytes(yol))
            PcbDuyuru.Image = Image.FromStream(_duyuruMs)
            If Not PcbDuyuru.Visible Then
                PcbDuyuru.Visible = True
                PcbDuyuru.BringToFront()
                PnlPassword.BringToFront()
                AdjustControlPositions()
            End If
        Catch
        End Try
    End Sub

    Private Sub DuyuruGorselKapatResim()
        Try
            If PcbDuyuru.Image IsNot Nothing Then
                PcbDuyuru.Image.Dispose()
                PcbDuyuru.Image = Nothing
            End If
        Catch
        End Try
        Try
            If _duyuruMs IsNot Nothing Then
                _duyuruMs.Dispose()
                _duyuruMs = Nothing
            End If
        Catch
        End Try
    End Sub

    Private Sub DuyuruGorselKapat()
        DuyuruGorselKapatResim()
        LastGorselContent = ""
        If PcbDuyuru.Visible Then
            PcbDuyuru.Visible = False
            Dim saatAcik As Boolean = True
            Try
                saatAcik = Convert.ToInt32(GetRegistrySetting("ShowClock", 1)) <> 0
            Catch
            End Try
            LblTarihSaat.Visible = saatAcik
            AdjustControlPositions()
        End If
    End Sub

    ' Kilit aninda bekleyen duyuruyu aktiflestir (suresi kilit anindan isler).
    Friend Sub BekleyenDuyuruVarsaAktiveEt()
        Try
            Dim bekleyen As String = Convert.ToString(GetRegistrySetting("DuyuruBekleyen", ""))
            Dim bekleyenGorsel As String = Convert.ToString(GetRegistrySetting("DuyuruBekleyenGorsel", ""))
            If String.IsNullOrWhiteSpace(bekleyen) AndAlso String.IsNullOrWhiteSpace(bekleyenGorsel) Then Return
            Dim dk As Integer = 0
            Try
                dk = Convert.ToInt32(GetRegistrySetting("DuyuruBekleyenSure", 0))
            Catch
            End Try
            Using k As RegistryKey = ConfigYaz()
                If k IsNot Nothing Then
                    k.SetValue("Duyuru", If(bekleyen, ""))
                    If dk > 0 Then
                        k.SetValue("DuyuruBitis", DateTimeOffset.UtcNow.ToUnixTimeSeconds() + CLng(dk) * 60, RegistryValueKind.QWord)
                    Else
                        k.DeleteValue("DuyuruBitis", False)
                    End If
                    If bekleyenGorsel <> "" Then k.SetValue("DuyuruGorsel", bekleyenGorsel) Else k.DeleteValue("DuyuruGorsel", False)
                    k.DeleteValue("DuyuruBekleyen", False)
                    k.DeleteValue("DuyuruBekleyenSure", False)
                    k.DeleteValue("DuyuruBekleyenGorsel", False)
                End If
            End Using
            AgGuncelleme.HataKaydet("E422", "bekleyen duyuru kilitte aktiflesti")
            DuyuruTazele()
        Catch
        End Try
    End Sub

    Private Sub BtnDosyaAlGoruntule_Click(sender As Object, e As EventArgs) Handles BtnDosyaAlGoruntule.Click
        Try
            OpenDosyaDialog()
        Catch
        End Try
    End Sub

    Private Sub BtnGelenDosyalar_Click(sender As Object, e As EventArgs) Handles BtnGelenDosyalar.Click
        Try
            OpenDosyaDialog()
        Catch
        End Try
    End Sub

    Private Sub OpenDosyaDialog()
        Try
            If _dlgDosya IsNot Nothing AndAlso Not _dlgDosya.IsDisposed Then
                Try
                    _dlgDosya.Close()
                Catch
                End Try
                Return
            End If
            Dim dlg As New Form()
            dlg.Text = "Dosya Al / Görüntüle"
            dlg.ClientSize = New Size(S(540), S(672))
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog
            dlg.AutoScaleMode = AutoScaleMode.None
            dlg.StartPosition = FormStartPosition.CenterParent
            dlg.TopMost = True
            dlg.MaximizeBox = False
            dlg.MinimizeBox = False
            dlg.BackColor = Color.FromArgb(11, 18, 32)
            dlg.ForeColor = Color.FromArgb(232, 238, 249)
            dlg.Font = New Font("Segoe UI", 9.0F, FontStyle.Regular)

            Dim url As String = If(String.IsNullOrWhiteSpace(_sonIP) OrElse _sonIP = "-", "", "http://" & _sonIP & ":" & DosyaPaylasim.DOSYA_PORT & "/u/" & DosyaPaylasim.Jeton())

            Dim lblHint As New Label() With {.Text = "Yerel ağa bağlı bir cihazdan dosya gönderilebilir.", .AutoSize = False, .Size = New Size(S(504), S(24)), .Location = New Point(S(18), S(16)), .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.FromArgb(147, 164, 189)}
            dlg.Controls.Add(lblHint)

            ' IP chip (mockup)
            Dim lblIP As New Label() With {.Text = "🌐  " & If(String.IsNullOrWhiteSpace(_sonIP) OrElse _sonIP = "-", "-", _sonIP), .AutoSize = False, .Size = New Size(S(240), S(38)), .Location = New Point((S(540) - S(240)) \ 2, S(46)), .TextAlign = ContentAlignment.MiddleCenter, .BackColor = Color.FromArgb(30, 40, 62), .ForeColor = Color.FromArgb(200, 214, 234), .Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)}
            YuvarlakYap(lblIP, S(19))
            dlg.Controls.Add(lblIP)

            Dim pcb As New PictureBox() With {.Size = New Size(S(210), S(210)), .Location = New Point((S(540) - S(210)) \ 2, S(96)), .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.White}
            YuvarlakYap(pcb, S(16))
            dlg.Controls.Add(pcb)
            Try
                If url <> "" Then
                    Using g As New QRCoder.QRCodeGenerator()
                        Using veri = g.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.L)
                            Using q As New QRCoder.QRCode(veri)
                                pcb.Image = q.GetGraphic(8)
                            End Using
                        End Using
                    End Using
                End If
            Catch
            End Try

            Dim lblUrl As New Label() With {.Text = url, .AutoSize = False, .Size = New Size(S(504), S(24)), .Location = New Point(S(18), S(314)), .Font = GetScaledFont("Consolas", 9, FontStyle.Regular), .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.FromArgb(147, 164, 189)}
            dlg.Controls.Add(lblUrl)

            Dim lblKayit As New Label() With {.Text = "Kayıt klasörü: " & DosyaPaylasim.BelgelerKlasoru(), .AutoSize = False, .Size = New Size(S(504), S(22)), .Location = New Point(S(18), S(342)), .Font = GetScaledFont("Segoe UI", 8.5, FontStyle.Regular), .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.FromArgb(120, 138, 168), .AutoEllipsis = True}
            dlg.Controls.Add(lblKayit)

            Dim lblListe As New Label() With {.Text = "Gelen dosyalar", .AutoSize = True, .Location = New Point(S(18), S(372)), .Font = GetScaledFont("Segoe UI", 11, FontStyle.Bold), .ForeColor = Color.FromArgb(214, 224, 240)}
            dlg.Controls.Add(lblListe)

            Dim lst As New ListView() With {.Location = New Point(S(18), S(398)), .Size = New Size(S(504), S(168)), .Font = GetScaledFont("Segoe UI", 9, FontStyle.Regular), .View = View.Details, .FullRowSelect = True, .GridLines = False, .MultiSelect = False, .HideSelection = False, .HeaderStyle = ColumnHeaderStyle.Clickable, .BorderStyle = BorderStyle.None, .BackColor = Color.FromArgb(17, 26, 46), .ForeColor = Color.FromArgb(232, 238, 249)}
            lst.Columns.Add("Ad", S(300), HorizontalAlignment.Left)
            lst.Columns.Add("Zaman", S(110), HorizontalAlignment.Left)
            lst.Columns.Add("Tür", S(80), HorizontalAlignment.Left)
            AddHandler lst.ColumnClick, AddressOf DlgListeKolonTiklandi
            dlg.Controls.Add(lst)
            _dlgList = lst
            GelenListeyiDoldur(lst)

            Dim lblDlgDurum As New Label() With {.Text = "", .AutoSize = False, .Size = New Size(S(504), S(20)), .Location = New Point(S(18), S(572)), .Font = GetScaledFont("Segoe UI", 9, FontStyle.Regular), .ForeColor = Color.FromArgb(147, 164, 189)}
            Dim prgDlg As New ModBar() With {.Location = New Point(S(18), S(598)), .Size = New Size(S(504), S(8)), .Visible = False}
            dlg.Controls.Add(lblDlgDurum)
            dlg.Controls.Add(prgDlg)
            _dlgProgress = prgDlg
            _dlgLabel = lblDlgDurum

            Dim btnGoster As New Button() With {.Text = "📄  Göster", .Size = New Size(S(130), S(38)), .Location = New Point(S(18), S(618)), .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(34, 197, 94), .ForeColor = Color.White, .Cursor = Cursors.Hand}
            btnGoster.FlatAppearance.BorderSize = 0
            Dim btnSil As New Button() With {.Text = "🗑️  Sil", .Size = New Size(S(110), S(38)), .Location = New Point(S(158), S(618)), .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(185, 28, 28), .ForeColor = Color.White, .Cursor = Cursors.Hand}
            btnSil.FlatAppearance.BorderSize = 0
            Dim btnKapat As New Button() With {.Text = "Kapat", .Size = New Size(S(120), S(38)), .Location = New Point(S(402), S(618)), .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(28, 37, 59), .ForeColor = Color.FromArgb(210, 222, 240), .Cursor = Cursors.Hand, .DialogResult = DialogResult.Cancel}
            btnKapat.FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)
            YuvarlakYap(btnGoster, S(11))
            YuvarlakYap(btnSil, S(11))
            YuvarlakYap(btnKapat, S(11))
            AddHandler btnGoster.Click, Sub()
                Dim g = SeciliGelenDosya(lst)
                If g Is Nothing Then Return
                If Not File.Exists(g.Yol) Then
                    MessageBox.Show(dlg, "Dosya bulunamadi.", "Dosya", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End If
                dlg.Close()
                DosyaTamEkranGoster(g.Yol, If(g.Tur, "resim"))
            End Sub
            AddHandler btnSil.Click, Sub()
                Dim g = SeciliGelenDosya(lst)
                If g Is Nothing Then Return
                If MessageBox.Show(dlg, "Secilen dosya silinsin mi?", "Sil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
                Try
                    If File.Exists(g.Yol) Then File.Delete(g.Yol)
                Catch
                End Try
                ' Silinen dosyanin adi tekrar gonderilebilsin.
                Try
                    DosyaPaylasim.AdSerbest(g.Ad)
                Catch
                End Try
                _gelenDosyalar.Remove(g)
                GelenListeyiDoldur(lst)
            End Sub
            dlg.Controls.Add(btnGoster)
            dlg.Controls.Add(btnSil)
            dlg.Controls.Add(btnKapat)
            AddHandler btnKapat.Click, Sub() dlg.Close()
            dlg.CancelButton = btnKapat

            _dlgDosya = dlg
            AddHandler dlg.FormClosed, Sub()
                _dlgDosya = Nothing
                _dlgList = Nothing
                _dlgProgress = Nothing
                _dlgLabel = Nothing
            End Sub
            dlg.Show(Me)
        Catch
        End Try
    End Sub

    Private Sub GelenListeyiDoldur(lst As ListView)
        Try
            If lst Is Nothing OrElse lst.IsDisposed Then Return
            lst.BeginUpdate()
            lst.Items.Clear()
            Dim arka As Color = Color.FromArgb(17, 26, 46)
            For Each g In GelenListesiSirala()
                Dim it As New ListViewItem(If(g.Ad, "")) With {.UseItemStyleForSubItems = False}
                it.SubItems.Add(ZamanMetni(g.Zaman))
                it.SubItems.Add(TurMetni(g.Tur))
                it.Tag = g
                it.BackColor = arka
                it.ForeColor = Color.FromArgb(232, 238, 249)
                For i As Integer = 0 To it.SubItems.Count - 1
                    it.SubItems(i).BackColor = arka
                    it.SubItems(i).ForeColor = Color.FromArgb(232, 238, 249)
                Next
                it.SubItems(1).ForeColor = Color.FromArgb(147, 164, 189)
                Dim t As String = TurMetni(g.Tur)
                it.SubItems(2).ForeColor = If(t = "PDF", Color.FromArgb(252, 165, 165), If(t = "Video", Color.FromArgb(125, 211, 252), Color.FromArgb(134, 239, 172)))
                lst.Items.Add(it)
            Next
            lst.EndUpdate()
        Catch
        End Try
    End Sub

    ' Kolon basligina tiklaninca siralamayi degistirir.
    Private Sub DlgListeKolonTiklandi(sender As Object, e As ColumnClickEventArgs)
        Try
            Dim anahtar As String = "zaman"
            Select Case e.Column
                Case 0
                    anahtar = "ad"
                Case 1
                    anahtar = "zaman"
                Case 2
                    anahtar = "tur"
            End Select
            If anahtar = _listeSiralama Then
                _listeArtan = Not _listeArtan
            Else
                _listeSiralama = anahtar
                ' Ad/Tur icin artan, zaman icin azalan (en yeni ustte) varsayilan.
                _listeArtan = (anahtar <> "zaman")
            End If
            If _dlgList IsNot Nothing AndAlso Not _dlgList.IsDisposed Then GelenListeyiDoldur(_dlgList)
        Catch
        End Try
    End Sub

    Private Function GelenListesiSirala() As List(Of GelenDosya)
        Dim q As IEnumerable(Of GelenDosya) = _gelenDosyalar
        Select Case _listeSiralama
            Case "ad"
                q = If(_listeArtan, q.OrderBy(Function(g) If(g.Ad, "")), q.OrderByDescending(Function(g) If(g.Ad, "")))
            Case "tur"
                q = If(_listeArtan, q.OrderBy(Function(g) TurMetni(g.Tur)), q.OrderByDescending(Function(g) TurMetni(g.Tur)))
            Case Else
                q = If(_listeArtan, q.OrderBy(Function(g) g.Zaman), q.OrderByDescending(Function(g) g.Zaman))
        End Select
        Return q.ToList()
    End Function

    Private Function TurMetni(tur As String) As String
        Select Case If(tur, "").ToLowerInvariant()
            Case "pdf"
                Return "PDF"
            Case "video"
                Return "Video"
            Case "resim"
                Return "Resim"
            Case Else
                Return tur
        End Select
    End Function

    Private Function ZamanMetni(zaman As Long) As String
        Try
            If zaman <= 0 Then Return "-"
            Return DateTimeOffset.FromUnixTimeSeconds(zaman).ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        Catch
            Return "-"
        End Try
    End Function

    Private Function SeciliGelenDosya(lst As ListView) As GelenDosya
        Try
            If lst Is Nothing OrElse lst.IsDisposed Then Return Nothing
            If lst.SelectedItems.Count = 0 Then Return Nothing
            Return TryCast(lst.SelectedItems(0).Tag, GelenDosya)
        Catch
            Return Nothing
        End Try
    End Function

    Private Sub DosyaQrGoster(goster As Boolean)
        Try
            If goster AndAlso Not String.IsNullOrWhiteSpace(_sonIP) AndAlso _sonIP <> "-" Then
                Dim url As String = "http://" & _sonIP & ":" & DosyaPaylasim.DOSYA_PORT & "/u/" & DosyaPaylasim.Jeton()
                Using g As New QRCoder.QRCodeGenerator()
                    Using veri = g.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.L)
                        Using q As New QRCoder.QRCode(veri)
                            Dim bmp As Bitmap = q.GetGraphic(16)
                            If _dosyaQrBmp IsNot Nothing Then
                                Try
                                    _dosyaQrBmp.Dispose()
                                Catch
                                End Try
                            End If
                            _dosyaQrBmp = bmp
                            PcbQr.Image = _dosyaQrBmp
                            LblQr.Text = "Yerel ağa bağlı bir cihazdan dosya gönderilebilir." & vbCrLf & url
                        End Using
                    End Using
                End Using
                PnlQr.Visible = True
                PnlQr.BringToFront()
            Else
                PnlQr.Visible = False
            End If
        Catch
            Try
                PnlQr.Visible = False
            Catch
            End Try
        End Try
    End Sub

    Private Sub DosyaYuklemeBasladi(dosyaAd As String, toplam As Long)
        Try
            Me.BeginInvoke(New Action(Of String, Long)(AddressOf DosyaYuklemeBasladiUi), dosyaAd, toplam)
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeBasladiUi(dosyaAd As String, toplam As Long)
        Try
            AgGuncelleme.HataKaydet("E423", "dosya alma basladi: " & Math.Round(toplam / 1048576.0, 1).ToString(System.Globalization.CultureInfo.InvariantCulture) & " MB")
            If _dlgLabel IsNot Nothing AndAlso Not _dlgLabel.IsDisposed Then
                _dlgLabel.Text = "Aliniyor: " & dosyaAd
                If _dlgProgress IsNot Nothing AndAlso Not _dlgProgress.IsDisposed Then
                    _dlgProgress.Minimum = 0
                    _dlgProgress.Maximum = 100
                    _dlgProgress.Value = 0
                    _dlgProgress.Visible = True
                End If
            Else
                LblDosyaDurum.Text = "Aliniyor: " & dosyaAd
                BarDosya.Value = 0
                PnlDosyaIndirme.Visible = True
                PnlDosyaIndirme.BringToFront()
            End If
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeIlerleme(alinan As Long, toplam As Long)
        Try
            Me.BeginInvoke(New Action(Of Long, Long)(AddressOf DosyaYuklemeIlerlemeUi), alinan, toplam)
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeIlerlemeUi(alinan As Long, toplam As Long)
        Try
            Dim yuzde As Integer = 0
            If toplam > 0 Then yuzde = CInt((alinan * 100) \ toplam)
            If yuzde < 0 Then yuzde = 0
            If yuzde > 100 Then yuzde = 100
            If _dlgProgress IsNot Nothing AndAlso Not _dlgProgress.IsDisposed Then
                _dlgProgress.Value = yuzde
                If _dlgLabel IsNot Nothing AndAlso Not _dlgLabel.IsDisposed Then _dlgLabel.Text = _dlgLabel.Text.Split("|"c)(0) & " | %" & yuzde
            ElseIf PnlDosyaIndirme.Visible Then
                BarDosya.Value = yuzde
                LblDosyaDurum.Text = LblDosyaDurum.Text.Split("|"c)(0) & " | %" & yuzde
            End If
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeBitti(yol As String, ozgunAd As String, tur As String)
        Try
            Me.BeginInvoke(New Action(Of String, String, String)(AddressOf DosyaYuklemeBittiUi), yol, ozgunAd, tur)
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeBittiUi(yol As String, ozgunAd As String, tur As String)
        Try
            If String.IsNullOrWhiteSpace(yol) OrElse Not File.Exists(yol) Then Return
            Dim hedefKlasor As String = DosyaPaylasim.BelgelerKlasoru()
            Try
                Directory.CreateDirectory(hedefKlasor)
            Catch
            End Try
            Dim ad As String = GuvenliDosyaAdi(ozgunAd)
            If ad = "dosya" OrElse ad = "dosya.bin" Then ad = "alinan-dosya" & Path.GetExtension(yol)
            Dim hedef As String = BenzersizYol(hedefKlasor, ad)
            File.Copy(yol, hedef)
            Try
                File.Delete(yol)
            Catch
            End Try
            DosyaListeyeEkle(ad, hedef, tur)
            Try
                If _dlgProgress IsNot Nothing AndAlso Not _dlgProgress.IsDisposed Then _dlgProgress.Visible = False
                If _dlgLabel IsNot Nothing AndAlso Not _dlgLabel.IsDisposed Then _dlgLabel.Text = ""
            Catch
            End Try
            Try
                If _dlgList IsNot Nothing AndAlso Not _dlgList.IsDisposed Then GelenListeyiDoldur(_dlgList)
            Catch
            End Try
            ' Onay kutusunu dogrudan gosterme: kisa sure bekle; ayni anda gelen dosyalar
            ' TEK kutuda birlestirilip EN YENI dosya icin sorulur.
            Try
                Dim g As GelenDosya = DosyaListedenBul(hedef)
                If g IsNot Nothing Then
                    _promptBekleyen = g
                    _dosyaPromptTimer.Interval = 1800
                    _dosyaPromptTimer.Stop()
                    _dosyaPromptTimer.Start()
                End If
            Catch
            End Try
            AgGuncelleme.HataKaydet("E423", "dosya alindi+kaydedildi: " & ad)
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "dosya kaydedilemedi: " & ex.Message)
            Try
                MessageBox.Show(Me, "Dosya kaydedilemedi: " & ex.Message, "Dosya", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Catch
            End Try
        End Try
    End Sub

    Private Function DosyaListedenBul(yol As String) As GelenDosya
        Try
            For Each g As GelenDosya In _gelenDosyalar
                If String.Equals(g.Yol, yol, StringComparison.OrdinalIgnoreCase) Then Return g
            Next
        Catch
        End Try
        Return Nothing
    End Function

    ' Bekleme sonrasi "Dosya alindi" onay kutusu: yalnizca en yeni dosya icin, tek kutu.
    Private Sub DosyaPromptTimer_Tick(sender As Object, e As EventArgs) Handles _dosyaPromptTimer.Tick
        _dosyaPromptTimer.Stop()
        If _dosyaMsgAcik Then Return
        Dim g As GelenDosya = _promptBekleyen
        If g Is Nothing Then Return
        If Not File.Exists(g.Yol) Then Return
        _dosyaMsgAcik = True
        _promptGosterilen = g
        Try
            If MessageBox.Show(Me, g.Ad & " Belgelere kaydedildi." & vbCrLf & "Kilit ekranda gösterilsin mi?", "Dosya Alındı", MessageBoxButtons.YesNo, MessageBoxIcon.Information) = DialogResult.Yes Then
                If File.Exists(g.Yol) Then DosyaTamEkranGoster(g.Yol, If(g.Tur, "resim"))
            End If
        Catch
        Finally
            _dosyaMsgAcik = False
        End Try
        ' Kutu acikken daha yeni bir dosya geldiyse, en yeni icin bir kez daha sor (tek kutu).
        If _promptBekleyen IsNot Nothing AndAlso Not Object.ReferenceEquals(_promptBekleyen, _promptGosterilen) Then
            _dosyaPromptTimer.Start()
        End If
    End Sub

    Private Sub DosyaYuklemeHata(mesaj As String)
        Try
            Me.BeginInvoke(New Action(Of String)(AddressOf DosyaYuklemeHataUi), mesaj)
        Catch
        End Try
    End Sub

    Private Sub DosyaYuklemeHataUi(mesaj As String)
        Try
            PnlDosyaIndirme.Visible = False
            Try
                If _dlgProgress IsNot Nothing AndAlso Not _dlgProgress.IsDisposed Then _dlgProgress.Visible = False
                If _dlgLabel IsNot Nothing AndAlso Not _dlgLabel.IsDisposed Then _dlgLabel.Text = ""
            Catch
            End Try
            AgGuncelleme.HataKaydet("E423", "dosya alinamadi: " & mesaj)
            Try
                MessageBox.Show(Me, "Dosya alinamadi: " & mesaj, "Dosya", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Catch
            End Try
        Catch
        End Try
    End Sub

    Private Class GelenDosya
        Public Property Ad As String = ""
        Public Property Yol As String = ""
        Public Property Tur As String = ""
        Public Property Zaman As Long = 0
    End Class

    Private _dlgDosya As Form = Nothing
    Private _dlgList As ListView = Nothing
    Private _dlgProgress As ModBar = Nothing
    Private _dlgLabel As Label = Nothing
    Private _gelenDosyalar As New List(Of GelenDosya)()
    Private _listeGuncelleniyor As Boolean = False
    ' Dosya Al/Goruntule listesi siralama durumu. Varsayilan: zaman (en yeni ustte).
    Private _listeSiralama As String = "zaman"
    Private _listeArtan As Boolean = False
    ' "Dosya alindi" onay kutusu: ayni anda gelen dosyalar tek kutuda birlestirilsin,
    ' kutu en yeni dosya icin gosterilsin (her dosya icin ayri kutu olmasin).
    Private WithEvents _dosyaPromptTimer As New Timer()
    Private _dosyaMsgAcik As Boolean = False
    Private _promptBekleyen As GelenDosya = Nothing
    Private _promptGosterilen As GelenDosya = Nothing

    Private Sub DosyaListeyeEkle(ad As String, yol As String, tur As String)
        Try
            _gelenDosyalar.Add(New GelenDosya With {.Ad = ad, .Yol = yol, .Tur = tur, .Zaman = DateTimeOffset.UtcNow.ToUnixTimeSeconds()})
            While _gelenDosyalar.Count > 20
                _gelenDosyalar.RemoveAt(0)
            End While
            DosyaListesiKaydet()
            DosyaListesiCiz()
        Catch
        End Try
    End Sub

    Private Sub DosyaListesiKaydet()
        Try
            Dim sade As New List(Of Dictionary(Of String, String))()
            For Each g As GelenDosya In _gelenDosyalar
                Dim d As New Dictionary(Of String, String)()
                d("a") = If(g.Ad, "")
                d("y") = If(g.Yol, "")
                d("t") = If(g.Tur, "")
                d("z") = g.Zaman.ToString()
                sade.Add(d)
            Next
            SaveRegistrySetting("DosyaListesi", System.Text.Json.JsonSerializer.Serialize(sade))
        Catch
        End Try
    End Sub

    Private Sub DosyaListesiYukle()
        Try
            _gelenDosyalar.Clear()
            Dim ham As String = Convert.ToString(GetRegistrySetting("DosyaListesi", ""))
            If String.IsNullOrWhiteSpace(ham) Then Return
            Using doc As System.Text.Json.JsonDocument = System.Text.Json.JsonDocument.Parse(ham)
                For Each el As System.Text.Json.JsonElement In doc.RootElement.EnumerateArray()
                    Dim g As New GelenDosya()
                    Try
                        g.Ad = el.GetProperty("a").GetString()
                    Catch
                    End Try
                    Try
                        g.Yol = el.GetProperty("y").GetString()
                    Catch
                    End Try
                    Try
                        g.Tur = el.GetProperty("t").GetString()
                    Catch
                    End Try
                    Try
                        g.Zaman = el.GetProperty("z").GetInt64()
                    Catch
                    End Try
                    If g.Zaman <= 0 AndAlso Not String.IsNullOrWhiteSpace(g.Yol) Then
                        ' Eski kayitlarda zaman yok: dosyanin degistirilme zamanini kullan.
                        Try
                            If File.Exists(g.Yol) Then g.Zaman = New DateTimeOffset(File.GetLastWriteTime(g.Yol)).ToUnixTimeSeconds()
                        Catch
                        End Try
                    End If
                    If Not String.IsNullOrWhiteSpace(g.Yol) AndAlso File.Exists(g.Yol) Then _gelenDosyalar.Add(g)
                    If _gelenDosyalar.Count >= 20 Then Exit For
                Next
            End Using
            DosyaListesiCiz()
        Catch
        End Try
    End Sub

    ' Gelen dosya listesi: kilit ekraninda solda, QR + indirme cubugunun altinda.
    ' Tiklanan dosya icin "kilit ekranda gosterilsin mi?" sorulur.
    Private Sub GelenDosyalarTamEkranModu(tamEkran As Boolean)
        Try
            If tamEkran Then
                LblDosyalar.Visible = False
                LstDosyalar.Visible = False
                GeriDonTusunuSigdir(True)
                BtnGeriDon.Location = New Point(S(10), Me.ClientSize.Height - BtnGeriDon.Height - S(10))
                BtnGeriDon.BringToFront()
                BtnDosyaAlGoruntule.Visible = True
                BtnDosyaAlGoruntule.Size = New Size(S(120), S(28))
                BtnDosyaAlGoruntule.Location = New Point(Me.ClientSize.Width - BtnDosyaAlGoruntule.Width - S(10), Me.ClientSize.Height - BtnDosyaAlGoruntule.Height - S(10))
                BtnDosyaAlGoruntule.BringToFront()
                BtnGelenDosyalar.Visible = False
            Else
                BtnGelenDosyalar.Visible = False
                BtnDosyaAlGoruntule.Visible = True
                BtnDosyaAlGoruntule.Size = New Size(S(150), S(35))
                BtnDosyaAlGoruntule.Location = New Point(Me.ClientSize.Width - BtnDosyaAlGoruntule.Width - S(10), BtnToggleClock.Top - BtnDosyaAlGoruntule.Height - S(5))
                BtnDosyaAlGoruntule.BringToFront()
            End If
        Catch
        End Try
    End Sub

    Private Sub DosyaListesiKonumla()
        Try
            ' Inline liste kaldirildi; gelen dosyalar pencerede gosterilir.
            LblDosyalar.Visible = False
            LstDosyalar.Visible = False
        Catch
        End Try
    End Sub

    Private Sub DosyaListesiCiz()
        Try
            _listeGuncelleniyor = True
            LstDosyalar.BeginUpdate()
            LstDosyalar.Items.Clear()
            For Each g As GelenDosya In _gelenDosyalar
                LstDosyalar.Items.Add(g.Ad)
            Next
            LstDosyalar.EndUpdate()
        Catch
        Finally
            _listeGuncelleniyor = False
        End Try
        DosyaListesiKonumla()
    End Sub

    Private Sub LstDosyalar_SelectedIndexChanged(sender As Object, e As EventArgs) Handles LstDosyalar.SelectedIndexChanged
        Try
            If _listeGuncelleniyor Then Return
            If LstDosyalar.SelectedIndex < 0 OrElse LstDosyalar.SelectedIndex >= _gelenDosyalar.Count Then Return
            Dim g As GelenDosya = _gelenDosyalar(LstDosyalar.SelectedIndex)
            LstDosyalar.SelectedIndex = -1
            If g Is Nothing OrElse String.IsNullOrWhiteSpace(g.Yol) OrElse Not File.Exists(g.Yol) Then Return
            Dim soru As String = """" & g.Ad & """ kilit ekranda gosterilsin mi?"
            If MessageBox.Show(Me, soru, "Dosya", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            If g.Tur = "video" AndAlso Not File.Exists(g.Yol) Then Return
            DosyaTamEkranGoster(g.Yol, If(g.Tur, "resim"))
        Catch
        End Try
    End Sub

    Private Async Sub DosyaTamEkranGoster(yol As String, tur As String)
        Try
            GelenDosyalarTamEkranModu(True)
            _bekleyenDosyaYol = yol
            ' PDF/resim gosterilirken oynayan video arka planda devam etmesin.
            ' Video icin DosyaVideoGoster zaten kendi temizligini yapar.
            If tur <> "video" Then VideoOynatmayiDurdur()
            If PnlPassword.Visible Then
                PnlPassword.Visible = False
                TxtPassword.Clear()
            End If
            WbMarquee.Visible = False
            PcbDuyuru.Visible = False
            LblTarihSaat.Visible = False
            LblKilitMesaji.Visible = False
            DuyuruGorselKapatResim()
            If tur = "pdf" Then
                DosyaPdfGoster(yol)
                Return
            End If
            If tur = "video" Then
                DosyaVideoGoster(yol)
                Return
            End If
            If _dosyaMs IsNot Nothing Then
                Try
                    _dosyaMs.Dispose()
                Catch
                End Try
                _dosyaMs = Nothing
            End If
            _resimSuanAcik = yol
            Try
                Await WvPdf.EnsureCoreWebView2Async()
                If WvPdf.CoreWebView2 IsNot Nothing Then
                    WvPdf.CoreWebView2.Settings.IsZoomControlEnabled = True
                    WvPdf.ZoomFactor = 1.0
                    WebView2DosyaGoster(yol)
                End If
            Catch ex As Exception
                AgGuncelleme.HataKaydet("E423", "resim motoru baslatilamadi: " & ex.Message)
                ' Fallback: PictureBox
                _resimSuanAcik = ""
                _dosyaMs = New IO.MemoryStream(File.ReadAllBytes(yol))
                PcbDosya.Image = Image.FromStream(_dosyaMs)
                If Not PcbDosya.Visible Then
                    PcbDosya.Visible = True
                    PcbDosya.BringToFront()
                End If
                BtnGeriDon.Visible = True
                BtnGeriDon.BringToFront()
                AdjustControlPositions()
                Return
            End Try
            If Not WvPdf.Visible Then
                WvPdf.Visible = True
                WvPdf.BringToFront()
            End If
            If Not BtnGeriDon.Visible Then
                BtnGeriDon.Visible = True
                BtnGeriDon.BringToFront()
            End If
            AdjustControlPositions()
            AgGuncelleme.HataKaydet("E423", "resim kilit ekranda gosteriliyor (pinch-zoom)")
            AgGuncelleme.HataKaydet("E423", "dosya kilit ekranda gosteriliyor")
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "dosya gosterilemedi: " & ex.Message)
            DosyaBekleyenTemizle(True)
        End Try
    End Sub

    Private Sub WvPdf_NavigationCompleted(sender As Object, e As Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs)
        Try
            If Not e.IsSuccess Then
                AgGuncelleme.HataKaydet("E423", "WebView2 nav FAIL: " & e.WebErrorStatus.ToString() & " url=" & If(WvPdf.Source, New Uri("about:blank")).ToString())
            Else
                AgGuncelleme.HataKaydet("E423", "WebView2 nav OK: " & If(WvPdf.Source, New Uri("about:blank")).ToString())
            End If
        Catch
        End Try
    End Sub

    ' WebView2: dosyayi yerel HTTP sunucusu (47822) uzerinden gosterir.
    ' file:// ve .local sanal host sorunlarini atlar.
    Private Sub WebView2DosyaGoster(yol As String)
        Try
            If WvPdf.CoreWebView2 Is Nothing Then Return
            Dim url As String = DosyaPaylasim.GoruntuleUrl(yol)
            AgGuncelleme.HataKaydet("E423", "WebView2 navigate: " & url)
            WvPdf.CoreWebView2.Navigate(url)
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "WebView2DosyaGoster hata: " & ex.Message)
        End Try
    End Sub

    Private Async Sub DosyaPdfGoster(yol As String)
        Try
            _pdfSuanAcik = yol
            Try
                Await WvPdf.EnsureCoreWebView2Async()
                If WvPdf.CoreWebView2 IsNot Nothing Then
                    WvPdf.CoreWebView2.Settings.IsZoomControlEnabled = True
                    WvPdf.ZoomFactor = 1.0
                    WebView2DosyaGoster(yol)
                End If
            Catch ex As Exception
                AgGuncelleme.HataKaydet("E423", "PDF motoru baslatilamadi (WebView2 yok?): " & ex.Message)
                MessageBox.Show(Me, "PDF görüntüleyici başlatılamadı (WebView2 eksik olabilir)." & vbCrLf & "Dosyayı kaydedip kilidi açtıktan sonra açın.", "PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End Try
            If Not WvPdf.Visible Then
                WvPdf.Visible = True
                WvPdf.BringToFront()
            End If
            If Not BtnGeriDon.Visible Then
                BtnGeriDon.Visible = True
                BtnGeriDon.BringToFront()
            End If
            AdjustControlPositions()
            AgGuncelleme.HataKaydet("E423", "PDF kilit ekranda gosteriliyor")
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "PDF gosterilemedi: " & ex.Message)
            DosyaBekleyenTemizle(True)
        End Try
    End Sub

    Private Async Sub DosyaVideoGoster(yol As String)
        Dim baslangic As DateTime = DateTime.Now
        Try
            DosyaVideoKapat()
            _bekleyenDosyaYol = yol
            If PnlPassword.Visible Then
                PnlPassword.Visible = False
                TxtPassword.Clear()
            End If
            If WbMarquee.Visible Then WbMarquee.Visible = False
            If PcbDuyuru.Visible Then DuyuruGorselKapat()
            If PcbDosya.Visible Then
                PcbDosya.Visible = False
                DuyuruGorselKapatResim()
            End If
            If _dosyaMs IsNot Nothing Then
                Try
                    _dosyaMs.Dispose()
                Catch
                End Try
                _dosyaMs = Nothing
            End If
            LblTarihSaat.Visible = False
            If Not _videoDestekli Then
                AgGuncelleme.HataKaydet("E423", "video destegi yok (LibVLC eksik)")
                MessageBox.Show(Me, "Video oynatici desteklenmiyor (LibVLC eksik)." & vbCrLf & "Dosyayi kaydedip kilidi actiktan sonra acin.", "Video", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If

            ' "Video aciliyor, lutfen bekleyin" overlay (UI thread bloklanmasin)
            Try
                LblVideoBekle.Location = New Point((PnlVideoBekle.Width - LblVideoBekle.Width) \ 2, (PnlVideoBekle.Height - LblVideoBekle.Height) \ 2 - S(20))
                BtnVideoIptal.Location = New Point((PnlVideoBekle.Width - BtnVideoIptal.Width) \ 2, LblVideoBekle.Bottom + S(20))
            Catch
            End Try
            PnlVideoBekle.Visible = True
            PnlVideoBekle.BringToFront()
            BtnGelenDosyalar.Visible = False
            BtnDosyaAlGoruntule.Visible = False
            Application.DoEvents()

            Dim t0 As DateTime = DateTime.Now
            _videoCts = New Threading.CancellationTokenSource()
            Dim token As Threading.CancellationToken = _videoCts.Token

            Dim vlc As Object = _vlc
            Dim mp As Object = Nothing
            Dim media As Object = Nothing
            Dim hata As String = Nothing
            Dim iptal As Boolean = False
            Await Task.Run(Sub()
                Try
                    Dim s1 As DateTime = DateTime.Now
                    If token.IsCancellationRequested Then
                        iptal = True
                        Return
                    End If
                    If vlc Is Nothing AndAlso _videoDestekli Then
                        ' On-isitma hala suruyorsa kisa sure onu bekle: ikinci LibVLC motoru kurmayalim.
                        Dim bekle As Integer = 0
                        While vlc Is Nothing AndAlso Not _vlcOnIsitmaBitti AndAlso bekle < 8000
                            Threading.Thread.Sleep(100)
                            bekle += 100
                            vlc = _vlc
                        End While
                    End If
                    If vlc Is Nothing Then
                        vlc = Activator.CreateInstance(Type.GetType("LibVLCSharp.Shared.LibVLC, LibVLCSharp"), New String() {"--quiet", "--intf=dummy"})
                    End If
                    AgGuncelleme.HataKaydet("E423", "video step1 LibVLC: " & (DateTime.Now - s1).TotalMilliseconds.ToString("F0") & "ms")
                    If token.IsCancellationRequested Then
                        iptal = True
                        Return
                    End If
                    Dim s2 As DateTime = DateTime.Now
                    Dim ft As Type = Type.GetType("LibVLCSharp.Shared.FromType, LibVLCSharp")
                    Dim fromPath As Object = [Enum].Parse(ft, "FromPath")
                    media = Activator.CreateInstance(Type.GetType("LibVLCSharp.Shared.Media, LibVLCSharp"), vlc, yol, fromPath)
                    AgGuncelleme.HataKaydet("E423", "video step2 Media: " & (DateTime.Now - s2).TotalMilliseconds.ToString("F0") & "ms")
                    If token.IsCancellationRequested Then
                        iptal = True
                        Return
                    End If
                    Dim s3 As DateTime = DateTime.Now
                    mp = Activator.CreateInstance(Type.GetType("LibVLCSharp.Shared.MediaPlayer, LibVLCSharp"), media)
                    AgGuncelleme.HataKaydet("E423", "video step3 MediaPlayer: " & (DateTime.Now - s3).TotalMilliseconds.ToString("F0") & "ms")
                Catch ex As Exception
                    If Not token.IsCancellationRequested Then
                        hata = ex.GetType().Name & ": " & ex.Message
                        If ex.InnerException IsNot Nothing Then hata &= " | " & ex.InnerException.Message
                    Else
                        iptal = True
                    End If
                End Try
            End Sub, token)

            AgGuncelleme.HataKaydet("E423", "video Task.Run bitti, iptal=" & iptal.ToString() & ", hata=" & If(hata, "yok"))
            If iptal Then
                Try
                    If mp IsNot Nothing Then DirectCast(mp, IDisposable).Dispose()
                Catch
                End Try
                Try
                    If media IsNot Nothing Then DirectCast(media, IDisposable).Dispose()
                Catch
                End Try
                Try
                    If vlc IsNot Nothing AndAlso vlc IsNot _vlc Then DirectCast(vlc, IDisposable).Dispose()
                Catch
                End Try
                AgGuncelleme.HataKaydet("E423", "video acilisi iptal edildi")
                Return
            End If

            If hata IsNot Nothing Then
                AgGuncelleme.HataKaydet("E423", "video motoru baslatilamadi: " & hata)
                MessageBox.Show(Me, "Video oynatici baslatilamadi." & vbCrLf & "Dosyayi kaydedip kilidi actiktan sonra acin.", "Video", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If

            _vlc = vlc
            _mp = mp
            Try
                _mp.Volume = TrkSes.Value
            Catch
            End Try
            ' UI thread (Await sonrasi context korunur)
            VvVideo.MediaPlayer = _mp
            Try
                Dim ev As Reflection.EventInfo = _mp.GetType().GetEvent("EndReached")
                If ev IsNot Nothing Then ev.AddEventHandler(_mp, New EventHandler(AddressOf VideoBitti))
            Catch
            End Try
            Try
                If media IsNot Nothing Then media.Dispose()
            Catch
            End Try
            TrkVideo.Value = 0
            LblVideoSure.Text = "--:--"
            VideoKontroller(True)
            If VvVideo IsNot Nothing AndAlso Not VvVideo.Visible Then
                VvVideo.Visible = True
                VvVideo.BringToFront()
            End If
            BtnOynatDuraklat.Text = "⏸ Duraklat"
            BtnGeriDon.Visible = True
            AdjustControlPositions()
            Try
                PnlVideoBekle.Visible = False
            Catch
            End Try
            _mp.Play()
            AgGuncelleme.HataKaydet("E423", "video kilit ekranda oynatiliyor (sure=" & (DateTime.Now - baslangic).TotalMilliseconds.ToString("F0") & "ms)")
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "video gosterilemedi (" & (DateTime.Now - baslangic).TotalMilliseconds.ToString("F0") & "ms): " & ex.GetType().Name & ": " & ex.Message & If(ex.InnerException IsNot Nothing, " | " & ex.InnerException.GetType().Name & ": " & ex.InnerException.Message, ""))
            DosyaVideoKapat()
            DosyaBekleyenTemizle(True)
        Finally
            Try
                PnlVideoBekle.Visible = False
            Catch
            End Try
            Try
                BtnDosyaAlGoruntule.Visible = True
                BtnDosyaAlGoruntule.Size = New Size(S(150), S(35))
                BtnDosyaAlGoruntule.Location = New Point(Me.ClientSize.Width - BtnDosyaAlGoruntule.Width - S(10), BtnToggleClock.Top - BtnDosyaAlGoruntule.Height - S(5))
                BtnDosyaAlGoruntule.BringToFront()
                Application.DoEvents()
            Catch
            End Try
        End Try
    End Sub

    Private Sub BtnVideoIptal_Click(sender As Object, e As EventArgs)
        Try
            If _videoCts IsNot Nothing Then
                Try
                    _videoCts.Cancel()
                Catch
                End Try
            End If
            Try
                PnlVideoBekle.Visible = False
            Catch
            End Try
            Try
                BtnDosyaAlGoruntule.Visible = True
                BtnDosyaAlGoruntule.BringToFront()
                Application.DoEvents()
            Catch
            End Try
            BtnGeriDon_Click(sender, e)
            AgGuncelleme.HataKaydet("E423", "video acilisi iptal edildi")
        Catch
        End Try
    End Sub

    Private Sub DosyaVideoKapat()
        ' Oynayan videoyu durdurur ama LibVLC motorunu (_vlc) KORUR.
        ' Boylece acilista on-isitilan motor tekrar kullanilir; motor her video
        ' acilisinda yeniden olusturulmaz (bu, on-isitmayi anlamsiz kilardi).
        VideoOynatmayiDurdur()
    End Sub

    ' Oynayan videoyu durdurur ve video kontrollerini gizler.
    ' _vlc motorunu korur; boylece sonraki video acilisi hizli olur.
    Private Sub VideoOynatmayiDurdur()
        Try
            If _mp IsNot Nothing Then
                Try
                    _mp.Stop()
                Catch
                End Try
                Try
                    _mp.Dispose()
                Catch
                End Try
                _mp = Nothing
            End If
        Catch
        End Try
        Try
            If VvVideo IsNot Nothing Then VvVideo.MediaPlayer = Nothing
        Catch
        End Try
        Try
            If VvVideo IsNot Nothing Then VvVideo.Visible = False
            BtnOynatDuraklat.Visible = False
            TrkVideo.Visible = False
            LblVideoSure.Visible = False
            TrkSes.Visible = False
            LblSes.Visible = False
        Catch
        End Try
    End Sub

    Private Sub BtnOynatDuraklat_Click(sender As Object, e As EventArgs)
        Try
            If _mp Is Nothing Then Exit Sub
            If _mp.IsPlaying Then
                _mp.SetPause(True)
                BtnOynatDuraklat.Text = "▶ Oynat"
            Else
                If BtnOynatDuraklat.Text.StartsWith("↻") Then
                    _mp.Position = 0
                    VideoKontroller(True)
                End If
                _mp.Play()
                BtnOynatDuraklat.Text = "⏸ Duraklat"
            End If
        Catch
        End Try
    End Sub

    Private Sub BtnGeriDon_Click(sender As Object, e As EventArgs)
        Try
            BtnGeriDon.Visible = False
            Try
                If WvPdf.Visible Then WvPdf.Visible = False
            Catch
            End Try
            _pdfSuanAcik = ""
            _resimSuanAcik = ""
            LblKilitMesaji.Visible = IsScreenLocked
            Try
                LblTarihSaat.Visible = (Convert.ToInt32(GetRegistrySetting("ShowClock", 1)) <> 0)
            Catch
            End Try
            GelenDosyalarTamEkranModu(False)
            DosyaVideoKapat()
            Try
                If PcbDosya.Visible Then PcbDosya.Visible = False
                If PcbDosya.Image IsNot Nothing Then
                    PcbDosya.Image.Dispose()
                    PcbDosya.Image = Nothing
                End If
            Catch
            End Try
            TrkVideo.Visible = False
            LblVideoSure.Visible = False
            BtnOynatDuraklat.Visible = False
            TrkSes.Visible = False
            LblSes.Visible = False
            DuyuruTazele()
            AdjustControlPositions()
        Catch
        End Try
    End Sub

    Private Sub DosyaBekleyenTemizle(dosyayiSil As Boolean)
        Try
            ' Yeni model: dosyalar dogrudan Belgelere kaydedilir, silinmez.
            ' Bu rutin sadece goruntuleyici durum alanlarini temizler.
            _bekleyenDosyaYol = ""
            _bekleyenDosyaAd = ""
            _bekleyenDosyaTur = ""
        Catch
        End Try
    End Sub

    Private Sub DosyaBelgelereKaydet(kaynak As String, ozgunAd As String, actiktanSonra As Boolean)
        Try
            Dim hedefKlasor As String = DosyaPaylasim.BelgelerKlasoru()
            Directory.CreateDirectory(hedefKlasor)
            Dim ad As String = GuvenliDosyaAdi(ozgunAd)
            Dim hedef As String = Path.Combine(hedefKlasor, ad)
            Dim sayac As Integer = 1
            While File.Exists(hedef)
                sayac += 1
                hedef = Path.Combine(hedefKlasor, Path.GetFileNameWithoutExtension(ad) & " (" & sayac & ")" & Path.GetExtension(ad))
            End While
            File.Copy(kaynak, hedef)
            If actiktanSonra Then
                Try
                    Process.Start(New ProcessStartInfo(hedef) With {.UseShellExecute = True})
                Catch ex As Exception
                    AgGuncelleme.HataKaydet("E423", "dosya acilamadi: " & ex.Message)
                End Try
                Try
                    Process.Start("explorer.exe", "/select,""" & hedef & """")
                Catch
                End Try
            End If
            AgGuncelleme.HataKaydet("E423", "dosya kaydedildi: " & hedef)
            DosyaBekleyenTemizle(True)
        Catch ex As Exception
            AgGuncelleme.HataKaydet("E423", "dosya kaydedilemedi: " & ex.Message)
        End Try
    End Sub

    Private Function GuvenliDosyaAdi(ad As String) As String
        Try
            Dim sb As New StringBuilder()
            For Each ch As Char In ad.Trim()
                If Char.IsLetterOrDigit(ch) OrElse ch = "."c OrElse ch = "-"c OrElse ch = "_"c OrElse ch = " "c OrElse ch = "("c OrElse ch = ")"c Then sb.Append(ch)
            Next
            Dim s As String = sb.ToString().Trim().Trim("."c)
            If s = "" Then s = "dosya"
            If s.Length > 80 Then s = s.Substring(s.Length - 80)
            If Path.GetExtension(s) = "" Then s &= ".bin"
            Return s
        Catch
            Return "dosya.bin"
        End Try
    End Function

    Private Sub DuyuruTemizleHepsi()
        Try
            Using k As RegistryKey = ConfigYaz()
                If k IsNot Nothing Then
                    k.DeleteValue("Duyuru", False)
                    k.DeleteValue("DuyuruBitis", False)
                    k.DeleteValue("DuyuruGorsel", False)
                    k.DeleteValue("DuyuruBekleyen", False)
                    k.DeleteValue("DuyuruBekleyenSure", False)
                    k.DeleteValue("DuyuruBekleyenGorsel", False)
                End If
            End Using
        Catch
        End Try
        Try
            For Each f As String In Directory.GetFiles(DuyuruKlasoru(), "duyuru.*")
                Try
                    File.Delete(f)
                Catch
                End Try
            Next
        Catch
        End Try
    End Sub




    Private Sub DuyuruUygula(foundText As String, fileFound As Boolean)
        If Me.IsDisposed OrElse Not Me.IsHandleCreated Then Exit Sub
        If fileFound AndAlso Not String.IsNullOrEmpty(foundText) Then
            If LastAnnouncementContent <> foundText Then
                LastAnnouncementContent = foundText
                ' Kayan yazi: WebBrowser yerine sprite blit (IE sureci acilmaz, RAM tasarrufu).
                WbMarquee.MetinAyarla(foundText)
            End If
            If Not WbMarquee.Visible Then
                WbMarquee.Visible = True
                AdjustControlPositions()
            End If
        Else
            LastAnnouncementContent = ""
            If WbMarquee.Visible Then
                WbMarquee.Visible = False
                AdjustControlPositions()
            End If
        End If
    End Sub

    Private Sub ChkAutoShutdown_CheckedChanged(sender As Object, e As EventArgs) Handles ChkAutoShutdown.CheckedChanged
        If IsSystemResetting Then Return
        SaveRegistrySetting("AutoShutdownEnabled", If(ChkAutoShutdown.Checked, 1, 0))
        If IsScreenLocked Then CheckShutdownLogic()
    End Sub

    Private Sub TimerAutoShutdown_Tick(sender As Object, e As EventArgs) Handles TimerAutoShutdown.Tick
        If ShutdownTimeRemaining > 0 Then
            ShutdownTimeRemaining -= 1
            Dim minutes As Integer = ShutdownTimeRemaining \ 60
            Dim seconds As Integer = ShutdownTimeRemaining Mod 60
            LblShutdownCountdown.Text = $"Kilit açılmazsa sistem {minutes:00}:{seconds:00} sonra kapatılacak"
            If ShutdownTimeRemaining < 60 Then
                LblShutdownCountdown.ForeColor = If(ShutdownTimeRemaining Mod 2 = 0, Color.Red, Color.Yellow)
            End If
        Else
            TimerAutoShutdown.Stop()
            PerformShutdown()
        End If
    End Sub

    ' Tek dokunus -> onay penceresi (onay kutusu isaretlenince Kapat aktif).
    ' (Eski 6 sn basili tutma dokunmatik tahtada sag tik olarak algilaniyordu.)
    Private Sub BtnShutdownNow_Click(sender As Object, e As EventArgs) Handles BtnShutdownNow.Click
        If Not IsScreenLocked Then Exit Sub
        If KapatOnayAl() Then PerformShutdown()
    End Sub

    ' Kapatma onayi: koyu tema, "Kapatmayi onayliyorum" kutusu isaretlenmeden
    ' Kapat dugmesi etkinlesmez.
    Private Function KapatOnayAl() As Boolean
        Try
            Using dlg As New Form()
                dlg.Text = "Bilgisayarı kapat"
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog
                dlg.ClientSize = New Size(S(460), S(232))
                dlg.StartPosition = FormStartPosition.CenterParent
                dlg.AutoScaleMode = AutoScaleMode.None
                dlg.TopMost = True
                dlg.MaximizeBox = False
                dlg.MinimizeBox = False
                dlg.ShowInTaskbar = False
                dlg.BackColor = Color.FromArgb(11, 18, 32)
                dlg.ForeColor = Color.FromArgb(232, 238, 249)

                Dim lbl As New Label() With {
                    .Text = "Tahta bilgisayarı kapatılsın mı?",
                    .AutoSize = False,
                    .Size = New Size(S(420), S(40)),
                    .Location = New Point(S(20), S(22)),
                    .TextAlign = ContentAlignment.MiddleCenter,
                    .Font = GetScaledFont("Segoe UI", 12, FontStyle.Bold),
                    .ForeColor = Color.FromArgb(232, 238, 249)}

                Dim chk As New CheckBox() With {
                    .Text = "Kapatmayı onaylıyorum",
                    .AutoSize = True,
                    .Location = New Point(S(56), S(80)),
                    .ForeColor = Color.FromArgb(205, 217, 236),
                    .Font = GetScaledFont("Segoe UI", 10, FontStyle.Regular),
                    .FlatStyle = FlatStyle.Flat,
                    .Cursor = Cursors.Hand}

                Dim btnKapat As New Button() With {
                    .Text = "⏻  Kapat",
                    .Size = New Size(S(180), S(46)),
                    .Location = New Point(S(40), S(148)),
                    .FlatStyle = FlatStyle.Flat,
                    .BackColor = Color.FromArgb(185, 28, 28),
                    .ForeColor = Color.White,
                    .Cursor = Cursors.Hand,
                    .Enabled = False}
                btnKapat.FlatAppearance.BorderSize = 0

                Dim btnVazgec As New Button() With {
                    .Text = "Vazgeç",
                    .Size = New Size(S(180), S(46)),
                    .Location = New Point(S(240), S(148)),
                    .FlatStyle = FlatStyle.Flat,
                    .BackColor = Color.FromArgb(28, 37, 59),
                    .ForeColor = Color.FromArgb(210, 222, 240),
                    .Cursor = Cursors.Hand,
                    .DialogResult = DialogResult.Cancel}
                btnVazgec.FlatAppearance.BorderColor = Color.FromArgb(60, 76, 108)

                YuvarlakYap(btnKapat, S(12))
                YuvarlakYap(btnVazgec, S(12))
                AddHandler chk.CheckedChanged, Sub() btnKapat.Enabled = chk.Checked
                AddHandler btnKapat.Click, Sub()
                    dlg.DialogResult = DialogResult.OK
                    dlg.Close()
                End Sub

                dlg.Controls.Add(lbl)
                dlg.Controls.Add(chk)
                dlg.Controls.Add(btnKapat)
                dlg.Controls.Add(btnVazgec)
                dlg.CancelButton = btnVazgec
                dlg.AcceptButton = btnKapat

                Return dlg.ShowDialog(Me) = DialogResult.OK
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Sub ShutdownHoldCancel()
        Try
            BtnShutdownNow.Text = ShutdownHoldBaseText
        Catch
        End Try
    End Sub

    Private Function IsPasswordCorrect(input As String) As Boolean
        Return CheckUnlockCode(input) <> UnlockMethod.None
    End Function

    ' =========================================================================
    ' 12. TOTP + YEDEK KOD İLE KİLİT AÇMA (okul geneli)
    ' =========================================================================
    Private Enum UnlockMethod
        None
        Totp
        Backup
    End Enum

    Private Const TOTP_STEP_SEC As Integer = 30
    Private Const TOTP_WINDOW As Integer = 2 ' ±2 adım (±60sn) tolerans
    Private Const BACKUP_TOTAL As Integer = 1000
    Private Const BACKUP_BLOCK_SIZE As Integer = 50
    Private Const BACKUP_FILE_NAME As String = "yedek.dat"
    Private Const BACKUP_CODE_LEN As Integer = 8
    Private Const MAX_FAIL As Integer = 5
    Private Const LOCK_SEC As Integer = 30

    Private _failCount As Integer = 0
    Private _lockUntil As DateTime = DateTime.MinValue

    Private Function CheckUnlockCode(input As String) As UnlockMethod
        Dim code As String = If(input, "").Trim().Replace(" ", "")
        If code = "" Then Return UnlockMethod.None
        If DateTime.Now < _lockUntil Then Return UnlockMethod.None
        If VerifyTotp(code) Then Return UnlockMethod.Totp
        If VerifyAndConsumeBackup(code) Then Return UnlockMethod.Backup
        Return UnlockMethod.None
    End Function

    Private Function InputBlocked() As Boolean
        Return DateTime.Now < _lockUntil
    End Function

    Private Sub RegisterUnlockSuccess(method As UnlockMethod)
        _failCount = 0
        _lockUntil = DateTime.MinValue
        AuditLog(method.ToString(), True)
    End Sub

    Private Sub RegisterUnlockFail()
        _failCount += 1
        If _failCount >= MAX_FAIL Then
            _lockUntil = DateTime.Now.AddSeconds(LOCK_SEC)
            _failCount = 0
            Try
                AgGuncelleme.HataKaydet("E101", "blokaj 30sn")
            Catch
            End Try
        End If
        AuditLog("hatali", False)
        Try
            AgGuncelleme.HataKaydet("E100", "hatali kod")
        Catch
        End Try
    End Sub

    Private Sub AuditLog(method As String, ok As Boolean)
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            File.AppendAllText(Path.Combine(exeDir, "kilit.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}|{method}|{If(ok, "OK", "HATA")}{vbCrLf}")
        Catch
        End Try
    End Sub

    ' --- TOTP (RFC 6238, SHA1, 30sn, 6 hane) ---
    ' Okul secret'i: registry TotpSecret doluysa o, degilse GOMULU varsayilan.
    ' TotpKapali=1 veya deger bilerek bos birakilmissa TOTP kapali kalir.
    ' (GomuluSecret modulu tum tahtalarda ayni oncelik sirasini uygular.)
    Private Function GetTotpSecret() As Byte()
        Try
            Dim b32 As String = GomuluSecret.EtkinBase32()
            If String.IsNullOrWhiteSpace(b32) Then Return Nothing
            Return Base32Decode(b32.Trim().Replace(" ", "").ToUpperInvariant())
        Catch
            Return Nothing
        End Try
    End Function

    Private Function VerifyTotp(input As String) As Boolean
        If input Is Nothing OrElse input.Length <> 6 OrElse Not input.All(Function(c) Char.IsDigit(c)) Then Return False
        Dim secret As Byte() = GetTotpSecret()
        If secret Is Nothing OrElse secret.Length = 0 Then Return False
        Dim counter As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds() \ TOTP_STEP_SEC
        For i As Long = counter - TOTP_WINDOW To counter + TOTP_WINDOW
            If ComputeTotp(secret, i) = input Then Return True
        Next
        Return False
    End Function

    Private Function ComputeTotp(secret As Byte(), counter As Long) As String
        Dim msg(7) As Byte
        Dim c As Long = counter
        For i As Integer = 7 To 0 Step -1
            msg(i) = CByte(c And &HFF)
            c >>= 8
        Next
        Using h As New HMACSHA1(secret)
            Dim hash As Byte() = h.ComputeHash(msg)
            Dim offset As Integer = hash(hash.Length - 1) And &HF
            ' NOT: VB.NETte Byte << n kaydirma yapmaz, once CInt sart
            Dim bb As Integer = ((CInt(hash(offset)) And &H7F) << 24) Or (CInt(hash(offset + 1)) << 16) Or (CInt(hash(offset + 2)) << 8) Or CInt(hash(offset + 3))
            Return (bb Mod 1000000).ToString("D6")
        End Using
    End Function

    Private Function Base32Encode(data As Byte()) As String
        Const ALPH As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        Dim sb As New StringBuilder()
        Dim bits As Integer = 0, val As Integer = 0
        For Each b As Byte In data
            val = (val << 8) Or b
            bits += 8
            While bits >= 5
                bits -= 5
                sb.Append(ALPH((val >> bits) And 31))
            End While
        Next
        If bits > 0 Then sb.Append(ALPH((val << (5 - bits)) And 31))
        Return sb.ToString()
    End Function

    Private Function Base32Decode(s As String) As Byte()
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

    ' --- Tek kullanımlık yedek kodlar (1000 adet, hash'li) ---
    Private Class BackupEntry
        Public Property Hash As String
        Public Property Used As Boolean
        Public Property Block As Integer
    End Class

    Private Function BackupPath() As String
        Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
        Return Path.Combine(exeDir, BACKUP_FILE_NAME)
    End Function

    Private Function HashCode(s As String) As String
        Using sha As SHA256 = SHA256.Create()
            Dim b As Byte() = sha.ComputeHash(Encoding.UTF8.GetBytes(s))
            Return BitConverter.ToString(b).Replace("-", "")
        End Using
    End Function

    Private Function LoadBackup() As List(Of BackupEntry)
        Try
            Dim p As String = BackupPath()
            If Not File.Exists(p) Then Return New List(Of BackupEntry)()
            Dim json As String = File.ReadAllText(p)
            Dim list As List(Of BackupEntry) = JsonSerializer.Deserialize(Of List(Of BackupEntry))(json)
            Return If(list, New List(Of BackupEntry)())
        Catch
            Return New List(Of BackupEntry)()
        End Try
    End Function

    Private Sub SaveBackup(list As List(Of BackupEntry))
        Try
            File.WriteAllText(BackupPath(), JsonSerializer.Serialize(list))
        Catch
        End Try
    End Sub

    Private Function VerifyAndConsumeBackup(input As String) As Boolean
        If input Is Nothing OrElse input.Length <> BACKUP_CODE_LEN OrElse Not input.All(Function(c) Char.IsDigit(c)) Then Return False
        Dim list As List(Of BackupEntry) = LoadBackup()
        If list.Count = 0 Then Return False
        Dim h As String = HashCode(input)
        Dim e As BackupEntry = list.FirstOrDefault(Function(x) Not x.Used AndAlso x.Hash = h)
        If e Is Nothing Then Return False
        e.Used = True
        SaveBackup(list)
        Dim kalan As Integer = list.Where(Function(x) Not x.Used).Count()
        If kalan <= BACKUP_TOTAL * 0.2 Then
            Try
                NotifyIcon1.ShowBalloonTip(5000, "Yedek Kod", $"Kalan yedek kod: {kalan}. Yeni havuz üretin.", ToolTipIcon.Warning)
            Catch
            End Try
        End If
        Return True
    End Function

    Private Function BackupRemaining() As Integer
        Return LoadBackup().Where(Function(x) Not x.Used).Count()
    End Function

    Private Sub GenerateBackupCodes()
        Dim codes As New List(Of String)()
        Dim seen As New HashSet(Of String)()
        While codes.Count < BACKUP_TOTAL
            Dim sb As New StringBuilder(BACKUP_CODE_LEN)
            For i As Integer = 1 To BACKUP_CODE_LEN
                sb.Append(RandomNumberGenerator.GetInt32(0, 10).ToString())
            Next
            Dim c As String = sb.ToString()
            If seen.Add(c) Then codes.Add(c)
        End While
        Dim list As New List(Of BackupEntry)()
        For i As Integer = 0 To codes.Count - 1
            list.Add(New BackupEntry With {.Hash = HashCode(codes(i)), .Used = False, .Block = (i \ BACKUP_BLOCK_SIZE) + 1})
        Next
        SaveBackup(list)
        Try
            Dim exeDir As String = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)
            Dim distDir As String = Path.Combine(exeDir, "yedek-dagitim")
            Directory.CreateDirectory(distDir)
            Dim blockCount As Integer = BACKUP_TOTAL \ BACKUP_BLOCK_SIZE
            For b As Integer = 1 To blockCount
                Dim lines As New List(Of String) From {
                    $"# Okul Tahta Kilidi - Yedek Kodlar Blok {b:00}/{blockCount:00}",
                    $"# Ogretmen: ..............................  Tarih: ............",
                    "# Her kod TEK KULLANIMLIK. Kullananin ustunu ciz."
                }
                For i As Integer = (b - 1) * BACKUP_BLOCK_SIZE To b * BACKUP_BLOCK_SIZE - 1
                    lines.Add(codes(i))
                Next
                File.WriteAllLines(Path.Combine(distDir, $"yedek-blok-{b:00}.txt"), lines)
            Next
        Catch ex As Exception
            MessageBox.Show($"Dagitim dosyalari yazilamadi: {ex.Message}", "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End Try
        MessageBox.Show($"{BACKUP_TOTAL} yedek kod uretildi (20 blok x 50). Dagitim dosyalari 'yedek-dagitim' klasorunde. Yazdirip zarfla dagitin, sonra klasoru guvenli silin.",
            "Yedek Kod", MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    ' --- Admin menüsü (geçerli açma koduyla korunur) ---
    Private Function AdminAuth() As Boolean
        Dim inputPass As String = GetPasswordFromUser()
        If String.IsNullOrEmpty(inputPass) Then Return False
        Dim m As UnlockMethod = CheckUnlockCode(inputPass)
        If m = UnlockMethod.None Then
            If InputBlocked() Then
                MessageBox.Show("Cok fazla hatali deneme. 30 sn bekleyin.", "Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Else
                RegisterUnlockFail()
                MessageBox.Show("Hatalı kod.", "Güvenlik", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End If
            Return False
        End If
        RegisterUnlockSuccess(m)
        Return True
    End Function

    Private Sub MnuTotpSetup_Click(sender As Object, e As EventArgs) Handles MnuTotpSetup.Click
        Dim firstSetup As Boolean = (GetTotpSecret() Is Nothing)
        If Not firstSetup AndAlso Not AdminAuth() Then Exit Sub
        Dim cur As String = GomuluSecret.EtkinBase32()
        ' NOT: InputBox kullanma! Iptal ile bos-Tamam ayirt edilemez, secret yanlislikla silinir.
        Using dlg As New Form()
            dlg.Text = If(firstSetup, "TOTP Kur (ILK KURULUM)", "TOTP Kur / Değiştir")
            dlg.Size = New Size(S(460), S(280))
            dlg.StartPosition = FormStartPosition.CenterScreen
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog
            dlg.MaximizeBox = False
            dlg.MinimizeBox = False
            Dim lbl As New Label()
            lbl.Text = "Okul geneli TOTP gizli anahtari (Base32):"
            lbl.AutoSize = True
            lbl.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
            lbl.Location = New Point(S(20), S(15))
            Dim txt As New TextBox()
            txt.Text = cur
            txt.Font = New Font("Consolas", 11, FontStyle.Regular)
            txt.Width = S(400)
            txt.Location = New Point(S(20), S(45))
            Dim btnGen As New Button()
            btnGen.Text = "Rastgele Üret"
            btnGen.Size = New Size(S(150), S(38))
            btnGen.Location = New Point(S(20), S(95))
            AddHandler btnGen.Click, Sub()
                                        Try
                                            Dim rb(19) As Byte
                                            Using rr As RandomNumberGenerator = RandomNumberGenerator.Create()
                                                rr.GetBytes(rb)
                                            End Using
                                            txt.Text = Base32Encode(rb)
                                        Catch ex As Exception
                                            MessageBox.Show(dlg, $"Uretilemedi: {ex.Message}", "TOTP", MessageBoxButtons.OK, MessageBoxIcon.Error)
                                        End Try
                                    End Sub
            Dim btnOk As New Button()
            btnOk.Text = "Kaydet"
            btnOk.DialogResult = DialogResult.OK
            btnOk.Size = New Size(S(110), S(38))
            btnOk.Location = New Point(S(20), S(150))
            Dim btnOff As New Button()
            btnOff.Text = "TOTP'yi Kapat"
            btnOff.ForeColor = Color.DarkRed
            btnOff.Size = New Size(S(140), S(38))
            btnOff.Location = New Point(S(145), S(150))
            Dim btnCancel As New Button()
            btnCancel.Text = "Vazgeç"
            btnCancel.DialogResult = DialogResult.Cancel
            btnCancel.Size = New Size(S(110), S(38))
            btnCancel.Location = New Point(S(300), S(150))
            AddHandler btnOff.Click, Sub()
                                        Dim r As DialogResult = MessageBox.Show(dlg, "TOTP kapatilsin mi? Authenticator kodlari calismaz.", "TOTP",
                                            MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
                                        If r = DialogResult.Yes Then dlg.DialogResult = DialogResult.Abort
                                    End Sub
            dlg.AcceptButton = btnOk
            dlg.CancelButton = btnCancel
            dlg.TopMost = True
            dlg.Controls.Add(lbl)
            dlg.Controls.Add(txt)
            dlg.Controls.Add(btnGen)
            dlg.Controls.Add(btnOk)
            dlg.Controls.Add(btnOff)
            dlg.Controls.Add(btnCancel)
            Dim res As DialogResult = dlg.ShowDialog(Me)
            If res = DialogResult.Cancel Then Exit Sub ' Vazgec: hicbir sey degismez
            If res = DialogResult.Abort Then
                SaveRegistrySetting("TotpKapali", 1)
                SaveRegistrySetting("TotpSecret", "")
                MessageBox.Show(Me, "TOTP kapatildi. Artik sadece yedek kod gecerli.", "TOTP", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Exit Sub
            End If
            Dim yeni As String = txt.Text.Trim().Replace(" ", "").ToUpperInvariant()
            If yeni = "" Then Exit Sub
            Try
                Dim test As Byte() = Base32Decode(yeni)
                If test.Length < 10 Then
                    MessageBox.Show(Me, "Anahtar cok kisa (en az 16 Base32 karakter onerilir).", "TOTP", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Exit Sub
                End If
            Catch
                MessageBox.Show(Me, "Gecersiz Base32. Izinli karakterler: A-Z ve 2-7.", "TOTP", MessageBoxButtons.OK, MessageBoxIcon.Error)
                Exit Sub
            End Try
            SaveRegistrySetting("TotpSecret", yeni)
            SaveRegistrySetting("TotpKapali", 0)
            If IsScreenLocked Then
                LblKilitMesaji.Text = "Tahta kilitli. Açmak için ekrana çift tıklayıp Authenticator kodunu veya yedek kodu girin."
            End If
            MessageBox.Show(Me, "TOTP kuruldu. Test icin uygulamadaki 6 haneli kodu kilit ekraninda deneyin.",
                "TOTP", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Using
    End Sub

    Private Sub MnuBackupGen_Click(sender As Object, e As EventArgs) Handles MnuBackupGen.Click
        If Not AdminAuth() Then Exit Sub
        If BackupRemaining() > 0 Then
            Dim r As DialogResult = MessageBox.Show($"Kullanilmamis {BackupRemaining()} kod var. Yeniden uretmek eskileri IPTAL eder. Devam?", "Yedek Kod",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
            If r <> DialogResult.Yes Then Exit Sub
        End If
        GenerateBackupCodes()
    End Sub

    Private Sub PerformShutdown()
        Try
            If IsRunningUnderDebugger() Then
                MessageBox.Show(Me, "Süre doldu! Bilgisayar kapatılıyor (Simülasyon).", "Shutdown", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Else
                Process.Start("shutdown", "/s /f /t 0")
            End If
        Catch ex As Exception
            ' Korumasiz Process.Start UI thread'de patlarsa program kapaniyordu.
            ' Hatayi logla, kullaniciya goster, ayakta kal.
            Try
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E200|kapatma-hatasi " & ex.GetType().Name & ":" & ex.Message & vbCrLf)
            Catch
            End Try
            Try
                MessageBox.Show(Me, $"Bilgisayar kapatılamadı: {ex.Message}", "Kapat", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Catch
            End Try
        End Try
    End Sub

    Private Sub BtnNumber_Click(sender As Object, e As EventArgs)
        If InputBlocked() Then Exit Sub
        Dim btn As Button = CType(sender, Button)
        TxtPassword.Text &= btn.Text
        Dim m As UnlockMethod = CheckUnlockCode(TxtPassword.Text)
        If m <> UnlockMethod.None Then
            RegisterUnlockSuccess(m)
            KilitAc(KilitSuresiSec())
            PnlPassword.Visible = False
            TxtPassword.Clear()
        ElseIf TxtPassword.Text.Length >= BACKUP_CODE_LEN Then
            RegisterUnlockFail()
            If InputBlocked() Then
                MessageBox.Show("Cok fazla hatali deneme. 30 sn bekleyin.", "Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                TxtPassword.Clear()
            End If
        End If
    End Sub

    Private Sub BtnBack_Click(sender As Object, e As EventArgs)
        If TxtPassword.Text.Length > 0 Then
            TxtPassword.Text = TxtPassword.Text.Substring(0, TxtPassword.Text.Length - 1)
        End If
    End Sub

    Private Sub BtnUnlock_Click(sender As Object, e As EventArgs) Handles BtnUnlock.Click
        If InputBlocked() Then
            MessageBox.Show("Cok fazla hatali deneme. 30 sn bekleyin.", "Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Exit Sub
        End If
        Dim m As UnlockMethod = CheckUnlockCode(TxtPassword.Text)
        If m <> UnlockMethod.None Then
            RegisterUnlockSuccess(m)
            KilitAc(KilitSuresiSec())
            PnlPassword.Visible = False
        Else
            RegisterUnlockFail()
            MessageBox.Show("Hatalı Şifre.", "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error)
            TxtPassword.Clear()
        End If
    End Sub

    Private Sub NotifyIcon1_DoubleClick(sender As Object, e As EventArgs) Handles NotifyIcon1.DoubleClick
        KilitIste(Me, Rectangle.Empty)
    End Sub

    Private _rozet As RozetForm = Nothing
    ' Rozet z-sirasi durumu: True = onde (TopMost), False = arkada.
    ' Gecislerde bir kez degistirilir, her saniye BringToFront yok.
    Private _rozetOnde As Boolean = True
    ' Soru penceresi acikken arka plan one-getirme/agir isler duraklatilir
    ' (pencere suruklerken "yanit vermiyor" gorunumu olusmasin).
    Private _soruAcik As Boolean = False

    ' Rozet alani: kilit formunun bulundugu ekran (dokunulan ekran).
    ' Baslangicta/projeksiyon takilinca birincil ekran degisebilir;
    ' rozet hep kilidin oldugu ekranda kalir, diger ekrana tasamaz.
    Private Function RozetEkrani() As Screen
        Try
            If Me.IsHandleCreated Then Return Screen.FromHandle(Me.Handle)
        Catch
        End Try
        Try
            If Me.Bounds.Width > 0 AndAlso Me.Bounds.Height > 0 Then Return Screen.FromRectangle(Me.Bounds)
        Catch
        End Try
        Return Screen.PrimaryScreen
    End Function

    Private Sub EkranDegisti(sender As Object, e As EventArgs)
        Try
            If IsScreenLocked Then Exit Sub
            If _rozet Is Nothing OrElse _rozet.IsDisposed OrElse Not _rozet.Visible Then Exit Sub
            _rozet.Konumla(RozetEkrani().WorkingArea)
        Catch
        End Try
    End Sub

    ' Rozet boyutu: 32 (en kucuk, varsayilan) + 2 katlanarak 64/128.
    Private Shared ReadOnly ROZET_BOYUTLAR As Integer() = {32, 64, 128}

    Private Function RozetBoyutOku() As Integer
        Try
            Dim v As Integer = Convert.ToInt32(GetRegistrySetting("RozetBoyut", 32))
            If v = 20 Then Return 32 ' eski secim tasiyici
            If ROZET_BOYUTLAR.Contains(v) Then Return v
        Catch
        End Try
        Return 32
    End Function

    Private Sub RozetBoyutIsaretle()
        Try
            Dim cur As Integer = RozetBoyutOku()
            For Each mi As ToolStripMenuItem In {MnuRozetS, MnuRozetM, MnuRozetL}
                mi.Checked = (Convert.ToInt32(mi.Tag) = cur)
            Next
        Catch
        End Try
    End Sub

    Private Sub MnuRozetBoyutSec(sender As Object, e As EventArgs)
        Try
            Dim mi As ToolStripMenuItem = DirectCast(sender, ToolStripMenuItem)
            Dim px As Integer = Convert.ToInt32(mi.Tag)
            If Not ROZET_BOYUTLAR.Contains(px) Then Exit Sub
            SaveRegistrySetting("RozetBoyut", px)
            RozetBoyutIsaretle()
            If _rozet IsNot Nothing AndAlso Not _rozet.IsDisposed AndAlso _rozet.Visible Then
                _rozet.BoyutAyarla(px)
            End If
        Catch
        End Try
    End Sub

    Private Sub RozetGoster()
        Try
            If _rozet Is Nothing OrElse _rozet.IsDisposed Then
                _rozet = New RozetForm()
                AddHandler _rozet.KilitIstendi, AddressOf Rozet_KilitIstendi
            End If
            _rozet.BoyutAyarla(RozetBoyutOku())
            _rozet.Konumla(RozetEkrani().WorkingArea)
            If Not _rozet.Visible Then _rozet.Show()
            ' Show sonrasi olcekleme bitebilir; konumu gercek boyuta gore sabitle.
            _rozet.Konumla(RozetEkrani().WorkingArea)
            _rozet.TopMost = True
            _rozet.BringToFront()
            _rozetOnde = True
            Try
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E313|rozet-durum|gorunur=" & _rozet.Visible.ToString() &
                    "|sag=" & _rozet.Right.ToString() & "|alt=" & _rozet.Bottom.ToString() &
                    "|gen=" & _rozet.Width.ToString() & "x" & _rozet.Height.ToString() & vbCrLf)
            Catch
            End Try
        Catch ex As Exception
            Try
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E312|rozetgoster-hata|" & ex.GetType().Name & ":" & ex.Message & vbCrLf)
            Catch
            End Try
        End Try
    End Sub

    Private Sub RozetGizle()
        Try
            If _rozet IsNot Nothing AndAlso Not _rozet.IsDisposed Then _rozet.Hide()
        Catch
        End Try
    End Sub

    ' Rozet her zaman ustte DEGILDIR: ondeki pencere tam ekran / maximize ise
    ' (video, oyun, tam ekran uygulama) rozet arkaya alinir; normal pencerede
    ' veya kendi pencerelerimizdeyken one doner. Saniyede bir, geciste bir kez.
    Private Sub RozetZOrderGuncelle()
        Try
            If _rozet Is Nothing OrElse _rozet.IsDisposed OrElse Not _rozet.Visible Then Exit Sub
            If IsScreenLocked Then Exit Sub
            Dim fg As IntPtr = NativeMethods.GetForegroundWindow()
            If fg = IntPtr.Zero Then Exit Sub
            Dim pid As UInteger = 0
            NativeMethods.GetWindowThreadProcessId(fg, pid)
            If pid = CUInt(Process.GetCurrentProcess().Id) Then
                If Not _rozetOnde Then
                    _rozet.TopMost = True
                    _rozet.BringToFront()
                    _rozetOnde = True
                End If
                Exit Sub
            End If
            ' Masaustu/gorev cubugu tam ekrani kaplar ama uygulama degildir: rozet onde.
            Dim sinif As String = ""
            Try
                Dim sb As New System.Text.StringBuilder(256)
                NativeMethods.GetClassNameW(fg, sb, sb.Capacity)
                sinif = sb.ToString().ToLowerInvariant()
            Catch
            End Try
            If sinif = "progman" OrElse sinif = "workerw" OrElse sinif = "shell_traywnd" Then
                If Not _rozetOnde Then
                    _rozet.TopMost = True
                    _rozet.BringToFront()
                    _rozetOnde = True
                End If
                Exit Sub
            End If
            Dim tamEkran As Boolean = False
            Try
                If NativeMethods.IsZoomed(fg) Then
                    tamEkran = True
                Else
                    Dim r As NativeMethods.RECT
                    If NativeMethods.GetWindowRect(fg, r) Then
                        Try
                            Dim b As Rectangle = Screen.FromHandle(fg).Bounds
                            If r.Left <= b.Left AndAlso r.Top <= b.Top AndAlso
                               r.Right >= b.Right AndAlso r.Bottom >= b.Bottom Then tamEkran = True
                        Catch
                        End Try
                    End If
                End If
            Catch
            End Try
            If tamEkran Then
                If _rozetOnde Then
                    _rozet.TopMost = False
                    _rozet.SendToBack()
                    _rozetOnde = False
                End If
            Else
                If Not _rozetOnde Then
                    _rozet.TopMost = True
                    _rozet.BringToFront()
                    _rozetOnde = True
                End If
            End If
        Catch
        End Try
    End Sub

    Private Sub Rozet_KilitIstendi()
        If IsScreenLocked Then Exit Sub
        Try
            If _rozet IsNot Nothing AndAlso Not _rozet.IsDisposed AndAlso _rozet.Visible Then
                KilitIste(_rozet, _rozet.Bounds)
            Else
                KilitIste(Me, Rectangle.Empty)
            End If
        Catch ex As Exception
            Try
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E310|rozet-hata|" & ex.GetType().Name & ":" & ex.Message & vbCrLf)
            Catch
            End Try
        End Try
    End Sub

    Private Sub KilitIste(sahip As Form, anchor As Rectangle)
        If IsScreenLocked Then Exit Sub
        ' Sahip her zaman ana form: rozet NOACTIVATE penceredir, modal sahipligi
        ' onda olursa tasma/etkinlestirme dongusu yasanir. Konum anchor ile verilir.
        Try
            _soruAcik = True
            Using dlg As New KilitSorForm(anchor)
                If dlg.ShowDialog(Me) = DialogResult.Yes Then KilitKapat()
            End Using
        Catch ex As Exception
            Try
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "kilit.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "|E310|kilitiste-hata|" & ex.GetType().Name & ":" & ex.Message & vbCrLf)
            Catch
            End Try
        Finally
            _soruAcik = False
        End Try
    End Sub

    Private Sub MnuLockNow_Click(sender As Object, e As EventArgs) Handles MnuLockNow.Click, MnuLockNowLeft.Click
        KilitKapat()
    End Sub

    Private Sub MnuAbout_Click(sender As Object, e As EventArgs) Handles MnuAbout.Click
        Dim abt As New Form()
        abt.Text = "Hakkında"
        abt.Size = New Size(S(500), S(600))
        abt.StartPosition = FormStartPosition.CenterScreen
        abt.FormBorderStyle = FormBorderStyle.FixedDialog
        abt.MaximizeBox = False
        abt.MinimizeBox = False
        abt.BackColor = Color.White

        Dim lblTitle As New Label()
        lblTitle.Text = $"Akıllı Tahta Kilit {AppVersionString}"
        lblTitle.Font = GetScaledFont("Segoe UI", 18, FontStyle.Bold)
        lblTitle.ForeColor = Color.DarkBlue
        lblTitle.AutoSize = True
        lblTitle.Location = New Point((abt.ClientSize.Width - lblTitle.PreferredWidth) / 2, S(20))

        Dim lblDesc As New Label()
        lblDesc.Text = "Osman Tosun tarafından bol bol espresso ☕, biraz bonfile 🥩, az zaman ⏳ ve çokça kod satırıyla 💻 hiçbir karşılık beklenmeden ve garanti sunulmadan gönüllü olarak 🚀 geliştirilmiştir."
        lblDesc.Font = GetScaledFont("Segoe UI Emoji", 11, FontStyle.Regular)
        lblDesc.TextAlign = ContentAlignment.TopCenter
        lblDesc.AutoSize = False
        lblDesc.Size = New Size(S(460), S(120))
        lblDesc.Location = New Point((abt.ClientSize.Width - lblDesc.Width) / 2, S(70))

        Dim lblReq As New Label()
        lblReq.Text = "--- GEREKSİNİMLER ---" & vbCrLf &
                      "🛠️ Derleme: Visual Studio 2026" & vbCrLf &
                      "⚙️ Çalıştırma: Windows 10/11" & vbCrLf &
                      "📦 Runtime: .NET Framework 10" & vbCrLf & vbCrLf &
                      "🆓 Bu program tamamen ücretsiz ve açık kaynak koduyla dağıtılmaktadır. 🔓"
        lblReq.Font = GetScaledFont("Consolas", 10, FontStyle.Regular)
        lblReq.ForeColor = Color.Gray
        lblReq.TextAlign = ContentAlignment.TopCenter
        lblReq.AutoSize = False
        lblReq.Size = New Size(S(460), S(180))
        lblReq.Location = New Point((abt.ClientSize.Width - lblReq.Width) / 2, S(200))

        Dim btnThanks As New Button()
        btnThanks.Text = "❤️ Teşekkürler"
        btnThanks.Font = GetScaledFont("Segoe UI", 12, FontStyle.Bold)
        btnThanks.BackColor = Color.Pink
        btnThanks.ForeColor = Color.DarkRed
        btnThanks.FlatStyle = FlatStyle.Flat
        btnThanks.FlatAppearance.BorderSize = 0
        btnThanks.Size = New Size(S(200), S(50))
        btnThanks.Cursor = Cursors.Hand
        btnThanks.Location = New Point((abt.ClientSize.Width - btnThanks.Width) / 2, S(420))
        AddHandler btnThanks.Click, Sub() abt.Close()

        abt.Controls.Add(lblTitle)
        abt.Controls.Add(lblDesc)
        abt.Controls.Add(lblReq)
        abt.Controls.Add(btnThanks)
        abt.TopMost = True
        abt.ShowDialog(Me)
    End Sub

    Private Function GetPasswordFromUser() As String
        Dim passForm As New Form()
        passForm.Text = "Güvenli Çıkış"
        passForm.Size = New Size(S(400), S(250))
        passForm.StartPosition = FormStartPosition.CenterScreen
        passForm.FormBorderStyle = FormBorderStyle.FixedDialog
        passForm.MaximizeBox = False
        passForm.MinimizeBox = False

        Dim lbl As New Label()
        lbl.Text = "Yönetici şifresini girin:"
        lbl.AutoSize = True
        lbl.Font = GetScaledFont("Segoe UI", 12, FontStyle.Bold)
        lbl.Location = New Point(S(20), S(20))

        Dim txt As New TextBox()
        txt.PasswordChar = ChrW(0)
        txt.Font = GetScaledFont("Segoe UI", 12, FontStyle.Regular)
        txt.Width = S(340)
        txt.Location = New Point(S(20), S(60))

        Dim btnOk As New Button()
        btnOk.Text = "Tamam"
        btnOk.DialogResult = DialogResult.OK
        btnOk.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
        btnOk.Size = New Size(S(100), S(40))
        btnOk.Location = New Point(S(120), S(120))

        Dim btnCancel As New Button()
        btnCancel.Text = "İptal"
        btnCancel.DialogResult = DialogResult.Cancel
        btnCancel.Font = GetScaledFont("Segoe UI", 10, FontStyle.Bold)
        btnCancel.Size = New Size(S(100), S(40))
        btnCancel.Location = New Point(S(240), S(120))

        passForm.AcceptButton = btnOk
        passForm.CancelButton = btnCancel
        passForm.TopMost = True

        passForm.Controls.Add(lbl)
        passForm.Controls.Add(txt)
        passForm.Controls.Add(btnOk)
        passForm.Controls.Add(btnCancel)

        If passForm.ShowDialog(Me) = DialogResult.OK Then
            Return txt.Text
        Else
            Return String.Empty
        End If
    End Function

    Private Sub DevCikisYap()
        ' Sifreli cikisla ayni temizlik, sifre sorulmadan (yalnizca DevMod).
        Try
            AuditLog("dev-cikis", True)
        Catch
        End Try
        Try
            For Each p As Process In Process.GetProcessesByName("keepalive")
                p.Kill()
            Next
        Catch
        End Try
        _kapanisaIzinVer = True
        Application.Exit()
    End Sub

    Private Sub MnuExitApp_Click(sender As Object, e As EventArgs) Handles MnuExitApp.Click
        Dim inputPass As String = GetPasswordFromUser()
        If String.IsNullOrEmpty(inputPass) Then Exit Sub
        If IsPasswordCorrect(inputPass) Then
            Try
                For Each p As Process In Process.GetProcessesByName("keepalive")
                    p.Kill()
                Next
            Catch
            End Try
            _kapanisaIzinVer = True
            Application.Exit()
        Else
            MessageBox.Show("Hatalı Şifre! Çıkış iptal edildi.", "Güvenlik Hatası", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Sub ClearBackground()
        Dim old As Image = Me.BackgroundImage
        Me.BackgroundImage = Nothing
        Me.BackColor = Color.Black
        If old IsNot Nothing Then old.Dispose()
    End Sub

    Private Async Sub BtnBackgroundToggle_Click(sender As Object, e As EventArgs) Handles BtnBackgroundToggle.Click
        Try
            If _arkaPlanMod = 0 Then
                ' Mavi isik -> Gorsel (Bing)
                BtnBackgroundToggle.Text = "⏳ Yükleniyor..."
                BtnBackgroundToggle.Enabled = False
                Await SetBingBackground()
                BtnBackgroundToggle.Enabled = True
                _arkaPlanMod = If(Me.BackgroundImage IsNot Nothing, 1, 0)
            ElseIf _arkaPlanMod = 1 Then
                ' Gorsel -> Siyah/Gri (projeksiyon)
                ClearBackground()
                _arkaPlanMod = 2
            Else
                ' Siyah/Gri -> Mavi isik (varsayilan)
                ClearBackground()
                _arkaPlanMod = 0
            End If
            SaveRegistrySetting("ArkaPlanMod", _arkaPlanMod)
            SaveRegistrySetting("ShowBingImage", If(_arkaPlanMod = 1, 1, 0))
            BtnBackgroundToggle.Text = ArkaPlanButonMetni()
            Me.Invalidate()
            HavaEfektiGuncelle()
            AdjustControlPositions()
        Catch
        End Try
    End Sub

    ' Buton, tiklayinca GECILEcek modu gosterir.
    Private Function ArkaPlanButonMetni() As String
        Select Case _arkaPlanMod
            Case 1
                Return "🌫️ Siyah/Gri"
            Case 2
                Return "🔵 Mavi Işık"
            Case Else
                Return "🖼️ Görsel Arkaplan"
        End Select
    End Function

    Private Sub BtnToggleClock_Click(sender As Object, e As EventArgs) Handles BtnToggleClock.Click
        If LblTarihSaat.Visible Then
            LblTarihSaat.Visible = False
            BtnToggleClock.Text = "🕒 Saati Göster"
            SaveRegistrySetting("ShowClock", 0)
        Else
            LblTarihSaat.Visible = True
            BtnToggleClock.Text = "🕒 Saati Gizle"
            SaveRegistrySetting("ShowClock", 1)
        End If
        AdjustControlPositions()
    End Sub

    Private Sub BtnToggleWeather_Click(sender As Object, e As EventArgs) Handles BtnToggleWeather.Click
        If FlowForecast.Visible Then
            FlowForecast.Visible = False
            LblWeatherCredit.Visible = False
            BtnToggleWeather.Text = "⛅ Hava Durumu Göster"
            SaveRegistrySetting("ShowWeather", 0)
        Else
            FlowForecast.Visible = True
            LblWeatherCredit.Visible = True
            BtnToggleWeather.Text = "⛅ Hava Durumu Gizle"
            SaveRegistrySetting("ShowWeather", 1)
        End If
        HavaEfektiGuncelle()
        AdjustControlPositions()
    End Sub

    Private Sub BtnHidePassword_Click(sender As Object, e As EventArgs) Handles BtnHidePassword.Click
        PnlPassword.Visible = False
        HavaEfektiGuncelle()
        AdjustControlPositions()
    End Sub

    ' Gunceleme banner'i: indirilmis paketin hazir oldugunu alt kisimda gosterir.
    Private Sub GuncellemeBannerGoster()
        Try
            LblGuncellemeBanner.Text = "⬇ Yeni sürüm bulundu (v" & GithubGuncelleme.BekleyenVer & ") — güncellemek için dokunun"
            Dim olcu As SizeF = TextRenderer.MeasureText(LblGuncellemeBanner.Text, LblGuncellemeBanner.Font)
            LblGuncellemeBanner.Width = CInt(olcu.Width) + S(36)
            LblGuncellemeBanner.Height = S(36)
            YuvarlakYap(LblGuncellemeBanner, S(18))
            LblGuncellemeBanner.Visible = True
            AdjustControlPositions()
        Catch
        End Try
    End Sub

    Private Sub LblGuncellemeBanner_Click(sender As Object, e As EventArgs) Handles LblGuncellemeBanner.Click
        If Not GithubGuncelleme.HazirBekliyor Then Exit Sub
        Dim ver As String = GithubGuncelleme.BekleyenVer
        Dim yanit As DialogResult = MessageBox.Show(Me,
            "v" & ver & " güncellemesi şimdi yüklensin mi?" & vbCrLf & vbCrLf &
            "Tahta kısa süreliğine kapanıp yeni sürümle yeniden açılacak.",
            "Güncelleme Hazır", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If yanit = DialogResult.Yes Then
            LblGuncellemeBanner.Visible = False
            AgGuncelleme.HataKaydet("E424", "kullanici guncellemeyi onayladi v" & ver)
            GithubGuncelleme.YukleneniUygula()
        Else
            ' Hayir: banner kalir (kullanici sonra dokunup tekrar sorabilir); yalnizca loglanir.
            AgGuncelleme.HataKaydet("E424", "kullanici guncellemeyi erteledi v" & ver)
        End If
    End Sub

    Private Function SanalMakineMi() As Boolean
        Try
            Dim m As String = AgGuncelleme.CihazModel().ToLowerInvariant()
            Return m.Contains("vmware") OrElse m.Contains("virtualbox") OrElse m.Contains("qemu") OrElse
                   m.Contains("innotek") OrElse m.Contains("virtual machine")
        Catch
            Return False
        End Try
    End Function

    ' Efekt test dugmeleri (yalnizca sanal makinedeki test kurulumunda gorunur).
    Private Sub EfektTest_Click(sender As Object, e As EventArgs)
        Try
            Dim tip As Integer = CInt(DirectCast(sender, Button).Tag)
            _efektTip = tip
            _efektIlklendi = False
            If tip > 0 Then
                FlowForecast.Visible = True
                LblWeatherCredit.Visible = True
            End If
            HavaEfektiGuncelle()
            AdjustControlPositions()
            AgGuncelleme.HataKaydet("E425", "efekt test dugmesi: tip=" & tip)
        Catch
        End Try
    End Sub

    ' Sifre paneli: cam gorunumlu kenarlik + acilista 10 karelik kayma animasyonu.
    Private Sub PnlPassword_Paint(sender As Object, e As PaintEventArgs)
        Try
            Dim yaricap As Integer = Math.Max(0, Math.Min(S(22), Math.Min(PnlPassword.Width, PnlPassword.Height) \ 2))
            If yaricap <= 0 Then Return
            Dim d As Integer = yaricap * 2
            Using yol As New Drawing2D.GraphicsPath()
                yol.AddArc(1, 1, d, d, 180, 90)
                yol.AddArc(PnlPassword.Width - d - 2, 1, d, d, 270, 90)
                yol.AddArc(PnlPassword.Width - d - 2, PnlPassword.Height - d - 2, d, d, 0, 90)
                yol.AddArc(1, PnlPassword.Height - d - 2, d, d, 90, 90)
                yol.CloseFigure()
                e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                Using pen As New Pen(Color.FromArgb(95, 125, 175), 1.5F)
                    e.Graphics.DrawPath(pen, yol)
                End Using
            End Using
        Catch
        End Try
    End Sub

    Private Sub SifrePaneliGoster()
        Try
            AdjustControlPositions()
            _animHedefTop = PnlPassword.Top
            _animBaslangicTop = _animHedefTop + S(26)
            PnlPassword.Visible = True
            PnlPassword.Top = _animBaslangicTop
            PnlPassword.BringToFront()
            _animAdim = 0
            _animToplam = 10
            TimerPanelAnim.Interval = 24
            TimerPanelAnim.Start()
        Catch
            PnlPassword.Visible = True
        End Try
    End Sub

    Private Sub TimerPanelAnim_Tick(sender As Object, e As EventArgs) Handles TimerPanelAnim.Tick
        Try
            _animAdim += 1
            Dim oran As Single = CSng(_animAdim) / CSng(Math.Max(1, _animToplam))
            Dim kolay As Single = CSng(1.0 - Math.Pow(1.0 - oran, 2))
            PnlPassword.Top = _animBaslangicTop - CInt((_animBaslangicTop - _animHedefTop) * kolay)
            If _animAdim >= _animToplam Then
                PnlPassword.Top = _animHedefTop
                TimerPanelAnim.Stop()
            End If
        Catch
            TimerPanelAnim.Stop()
        End Try
    End Sub

    ' Kalibrasyon: kilit acilmadan vendor aracini calistirir (kilit formu
    ' gecici gizlenir, arac bitince geri doner). E425 log.
    Private Sub BtnKalibrasyon_Click(sender As Object, e As EventArgs) Handles BtnKalibrasyon.Click
        If Not IsScreenLocked OrElse _kalibrasyonSuruyor Then Exit Sub
        Dim yol As String = Dokunmatik.KalibrasyonYolu()
        If yol = "" Then
            AgGuncelleme.HataKaydet("E425", "kalibrasyon araci bulunamadi")
            MessageBox.Show(Me, "Kalibrasyon programı bulunamadı.", "Tahta Kilit", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Exit Sub
        End If
        AgGuncelleme.HataKaydet("E425", "kalibrasyon baslatiliyor: " & yol)
        TimerHavaEfekti.Stop()
        _kalibrasyonSuruyor = True
        ' Once gizle: arac (ve varsa UAC) bos masaustune acilsin, perde arkaya gecmesin.
        Me.Visible = False
        Task.Run(Sub()
                     ' Adaylari sirayla dene: Cal2 aninda kapaniyorsa Cal.exe'ye gec.
                     ' Yukseltilmis surecin WaitForExit'i guvenlik nedeniyle hata verebilir;
                     ' bu yuzden surec ADIYLA (Cal2/Cal) yoklayarak bekle.
                     Dim adaylar As List(Of String) = Dokunmatik.KalibrasyonAdaylari()
                     Dim basari As Boolean = False
                     Dim genelBaslangic As DateTime = DateTime.Now
                     For Each adayYol As String In adaylar
                         If basari Then Exit For
                         Dim pid As Integer = -1
                         Dim cikisKodu As String = "?"
                         Dim baslatmaHatasi As String = ""
                         Try
                             Dim psi As New ProcessStartInfo(adayYol) With {
                                 .UseShellExecute = True,
                                 .Verb = "runas",
                                 .WorkingDirectory = Path.GetDirectoryName(adayYol)}
                             Dim p0 As Process = Process.Start(psi)
                             If p0 IsNot Nothing Then
                                 pid = p0.Id
                                 Try : p0.Dispose() : Catch : End Try
                             End If
                         Catch ex As Exception
                             baslatmaHatasi = ex.Message
                         End Try
                         If baslatmaHatasi <> "" Then
                             AgGuncelleme.HataKaydet("E425", "kalibrasyon baslatilamadi (" & Path.GetFileName(adayYol) & "): " & baslatmaHatasi)
                             Continue For
                         End If
                         AgGuncelleme.HataKaydet("E425", "kalibrasyon baslatildi: " & adayYol & " (pid=" & pid & ")")
                         Dim gorulen As Boolean = False
                         Dim bosSayac As Integer = 0
                         While (DateTime.Now - genelBaslangic).TotalMinutes < 15
                             Threading.Thread.Sleep(250)
                             Dim varMi As Boolean = False
                             For Each ad As String In {"Cal2", "Cal"}
                                 Dim ps As Process() = Nothing
                                 Try
                                     ps = Process.GetProcessesByName(ad)
                                     If ps IsNot Nothing AndAlso ps.Length > 0 Then varMi = True
                                 Catch
                                 Finally
                                     If ps IsNot Nothing Then
                                         For Each px As Process In ps
                                             Try : px.Dispose() : Catch : End Try
                                         Next
                                     End If
                                 End Try
                             Next
                             If varMi Then
                                 gorulen = True
                                 bosSayac = 0
                             Else
                                 bosSayac += 1
                             End If
                             If gorulen AndAlso bosSayac >= 8 Then Exit While
                             If Not gorulen AndAlso bosSayac >= 12 Then Exit While
                         End While
                         If gorulen Then
                             AgGuncelleme.HataKaydet("E425", "kalibrasyon sureci calisti ve bitti: " & adayYol)
                             basari = True
                         Else
                             Try
                                 Dim px2 As Process = Process.GetProcessById(pid)
                                 cikisKodu = px2.ExitCode.ToString()
                                 px2.Dispose()
                             Catch
                             End Try
                             AgGuncelleme.HataKaydet("E425", "kalibrasyon sureci hic gorulmedi (" & Path.GetFileName(adayYol) & " pid=" & pid & " cikis=" & cikisKodu & "), sonraki aday deneniyor")
                         End If
                     Next
                     If Not basari Then
                         AgGuncelleme.HataKaydet("E425", "kalibrasyon araci hicbiri calismadi (adaylar tukendi)")
                     End If
                     Try
                         Me.BeginInvoke(Sub()
                                            _kalibrasyonSuruyor = False
                                            Me.Visible = True
                                            Me.TopMost = True
                                            Me.BringToFront()
                                            Try
                                                NativeMethods.SetForegroundWindow(Me.Handle)
                                            Catch
                                            End Try
                                            AdjustControlPositions()
                                            HavaEfektiGuncelle()
                                            AgGuncelleme.HataKaydet("E425", "kalibrasyon bitti, kilit ekrani dondu")
                                        End Sub)
                     Catch
                         _kalibrasyonSuruyor = False
                     End Try
                 End Sub)
    End Sub

    ' --- Diğer Yardımcılar ---
    Private Sub DisplayVersionInfo()
        ' Artik tek kaynak: AppVersionString (CalculateAppVersion). Assembly
        ' surumu her zaman 1.0.0.0 oldugu icin buradaki eski hesap kaldirildi.
        Try
            LblVersiyon.Text = AppVersionString
            AdjustControlPositions()
        Catch
        End Try
    End Sub

    Private Function IsRunningUnderDebugger() As Boolean
        Return System.Diagnostics.Debugger.IsAttached
    End Function

    Private Async Sub SetupDevelopmentMode()
        Me.FormBorderStyle = FormBorderStyle.Sizable
        Me.WindowState = FormWindowState.Normal
        Me.TopMost = False
        Dim assembly As Assembly = Assembly.GetExecutingAssembly()
        Dim version As Version = assembly.GetName().Version
        Me.Text = $"Akıllı Tahta Kilit - GELİŞTİRME (v{version.Major}.{version.Minor}.{version.Build}.{version.Revision})"
        BtnKapat.Visible = True
        LblGelistirmeUyarisi.Visible = True
        TimerSaat.Start()
        TimerHavaDurumu.Start()
        AdjustControlPositions()
        Await GetWeatherAsync(DEFAULT_CITY)
    End Sub

    Private Sub BtnKapat_Click(sender As Object, e As EventArgs) Handles BtnKapat.Click
        DevCikisYap()
    End Sub

    Private Function IsFirstRun() As Boolean
        Dim key As RegistryKey = Nothing
        Try
            key = Registry.LocalMachine.OpenSubKey(RUN_KEY, False)
        Catch
        End Try
        Return key Is Nothing OrElse key.GetValue("AkilliTahtaKilit") Is Nothing
    End Function

    Private Sub SetupFirstRunWizard()
        SetAutoStart()
        KilitKapat()
    End Sub

    Private Async Function SetBingBackground() As Task
        If _bingLoading Then Exit Function
        _bingLoading = True
        Try
            Dim url As String = "https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=tr-TR"
            Dim responseStr As String = Await client.GetStringAsync(url).ConfigureAwait(False)
            Dim bingData As BingImageResponse = JsonSerializer.Deserialize(Of BingImageResponse)(responseStr)
            If bingData Is Nothing OrElse bingData.images Is Nothing OrElse bingData.images.Length = 0 Then Exit Function
            Dim firstUrl As String = bingData.images(0)?.url
            If String.IsNullOrWhiteSpace(firstUrl) Then Exit Function
            Dim imageUrl As String = "https://www.bing.com" & firstUrl
            Dim imgBytes As Byte() = Await client.GetByteArrayAsync(imageUrl).ConfigureAwait(False)
            If imgBytes Is Nothing OrElse imgBytes.Length = 0 Then Exit Function
            Using ms As New MemoryStream(imgBytes)
                ' RAM: tam cozunurluk yerine ekran boyutuna indirgenmis kopya tutulur.
                Using src As Image = Image.FromStream(ms)
                    Dim sw As Integer = Screen.PrimaryScreen.Bounds.Width
                    Dim sh As Integer = Screen.PrimaryScreen.Bounds.Height
                    If sw <= 0 Then sw = 1920
                    If sh <= 0 Then sh = 1080
                    Dim img As New Bitmap(src, sw, sh)
                    If Me.IsDisposed OrElse Not Me.IsHandleCreated Then
                        img.Dispose()
                        Exit Function
                    End If
                    If Me.InvokeRequired Then
                        Me.Invoke(Sub()
                                      Dim old As Image = Me.BackgroundImage
                                      Me.BackgroundImage = img
                                      If old IsNot Nothing Then old.Dispose()
                                  End Sub)
                    Else
                        Dim old As Image = Me.BackgroundImage
                        Me.BackgroundImage = img
                        If old IsNot Nothing Then old.Dispose()
                    End If
                End Using
            End Using
        Catch ex As Exception
            If Not Me.IsDisposed AndAlso Me.IsHandleCreated Then
                If Me.InvokeRequired Then
                    Me.Invoke(Sub() ClearBackground())
                Else
                    ClearBackground()
                End If
            End If
        Finally
            _bingLoading = False
        End Try
    End Function

    ' Open-Meteo WMO hava kodunu emoji'ye cevirir (internet gerekmez, net gorunur).
    Private Function HavaEmoji(kod As Integer) As String
        Select Case kod
            Case 0
                Return "☀️"
            Case 1
                Return "🌤️"
            Case 2
                Return "⛅"
            Case 3
                Return "☁️"
            Case 45, 48
                Return "🌫️"
            Case 51, 53, 55, 56, 57, 61, 63, 65, 66, 67
                Return "🌧️"
            Case 71, 73, 75, 77, 85, 86
                Return "❄️"
            Case 80, 81, 82
                Return "🌦️"
            Case 95, 96, 97, 99
                Return "⛈️"
            Case Else
                Return "🌡️"
        End Select
    End Function

    ' ===== Hava durumu efektleri: onceden hazir sprite'lar, dusuk FPS, az sayida parcacik.
    ' Tip: 0 yok, 1 kar, 2 yagmur, 3 firtina (yagmur+simsek), 4 gunes parlamasi.
    Private Function EfektTipKoddan(kod As Integer) As Integer
        Select Case kod
            Case 71, 73, 75, 77, 85, 86
                Return 1
            Case 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 80, 81, 82
                Return 2
            Case 95, 96, 97, 99
                Return 3
            Case 0, 1
                Return 4
            Case Else
                Return 0
        End Select
    End Function

    Private Function EfektSartlariUygun() As Boolean
        Return _efektTip > 0 AndAlso Not _animasyonKapali AndAlso FlowForecast.Visible AndAlso
               Me.Visible AndAlso IsScreenLocked AndAlso _arkaPlanMod <> 2 AndAlso Not PnlPassword.Visible
    End Function

    Private Sub HavaEfektiGuncelle()
        Try
            If EfektSartlariUygun() Then
                Dim w As Integer = Me.ClientSize.Width, h As Integer = Me.ClientSize.Height
                If Not _efektIlklendi OrElse _efGenislik <> w OrElse _efYukseklik <> h Then
                    EfektParcacikIlklendir(w, h)
                End If
                If DxHazirOlmayiDene() Then
                    DxGoster(True)
                    TimerHavaEfekti.Interval = If(_efektTip = 4, 50, 16)
                Else
                    TimerHavaEfekti.Interval = If(_efektTip = 4, 50, 33)
                End If
                If Not TimerHavaEfekti.Enabled Then TimerHavaEfekti.Start()
            Else
                DxGoster(False)
                TimerHavaEfekti.Stop()
            End If
        Catch
        End Try
    End Sub

    Private Sub EfektParcacikIlklendir(w As Integer, h As Integer)
        Dim adet As Integer = If(_efektTip = 1, 55, If(_efektTip = 3, 55, 45))
        ReDim _efX(adet - 1) : ReDim _efY(adet - 1) : ReDim _efHiz(adet - 1)
        ReDim _efBoyut(adet - 1) : ReDim _efFaz(adet - 1)
        For i As Integer = 0 To adet - 1
            _efX(i) = _efRandom.Next(0, Math.Max(1, w))
            _efY(i) = _efRandom.Next(0, Math.Max(1, h))
            If _efektTip = 1 Then
                _efHiz(i) = CSng(28 + _efRandom.NextDouble() * 42)
                _efBoyut(i) = CSng(6 + _efRandom.Next(0, 12))
            Else
                _efHiz(i) = CSng(320 + _efRandom.Next(0, 300))
                _efBoyut(i) = CSng(_efRandom.Next(0, 3))
            End If
            _efFaz(i) = CSng(_efRandom.NextDouble() * 6.283)
        Next
        _efGenislik = w : _efYukseklik = h : _efektIlklendi = True
        _simsekKalan = 0 : _simsekSayac = 140 + _efRandom.Next(0, 200)
    End Sub

    Private Function KarSprite() As Bitmap
        If _karSprite IsNot Nothing Then Return _karSprite
        _karSprite = New Bitmap(16, 16)
        Using g As Graphics = Graphics.FromImage(_karSprite)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            g.Clear(Color.Transparent)
            Using b1 As New SolidBrush(Color.FromArgb(45, 255, 255, 255))
                g.FillEllipse(b1, 0, 0, 16, 16)
            End Using
            Using b2 As New SolidBrush(Color.FromArgb(110, 255, 255, 255))
                g.FillEllipse(b2, 3, 3, 10, 10)
            End Using
            Using b3 As New SolidBrush(Color.FromArgb(200, 255, 255, 255))
                g.FillEllipse(b3, 5, 5, 6, 6)
            End Using
            Using b4 As New SolidBrush(Color.FromArgb(255, 255, 255, 255))
                g.FillEllipse(b4, 6, 6, 4, 4)
            End Using
        End Using
        Return _karSprite
    End Function

    Private Function YagmurSpriteFor(v As Integer) As Bitmap
        If _yagmurSprites Is Nothing Then
            ReDim _yagmurSprites(2)
            Dim boyutlar As Size() = {New Size(14, 18), New Size(20, 26), New Size(26, 34)}
            Dim alfas As Integer() = {90, 150, 205}
            Dim kalinliklar As Single() = {1.0F, 2.0F, 2.5F}
            For k As Integer = 0 To 2
                Dim bmp As New Bitmap(boyutlar(k).Width, boyutlar(k).Height)
                Using g As Graphics = Graphics.FromImage(bmp)
                    g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                    g.Clear(Color.Transparent)
                    Dim x1 As Single = CSng(boyutlar(k).Width - 3), y1 As Single = 2
                    Dim x2 As Single = 4, y2 As Single = CSng(boyutlar(k).Height - 3)
                    Using p1 As New Pen(Color.FromArgb(alfas(k), 170, 205, 240), kalinliklar(k)) With {.StartCap = Drawing2D.LineCap.Round, .EndCap = Drawing2D.LineCap.Round}
                        g.DrawLine(p1, x1, y1, x2, y2)
                    End Using
                    Using p2 As New Pen(Color.FromArgb(Math.Min(255, alfas(k) + 60), 220, 240, 255), 1.0F) With {.StartCap = Drawing2D.LineCap.Round, .EndCap = Drawing2D.LineCap.Round}
                        g.DrawLine(p2, x1 - 1, y1 + 2, x2 + 1, y2 - 2)
                    End Using
                End Using
                _yagmurSprites(k) = bmp
            Next
        End If
        Return _yagmurSprites(Math.Max(0, Math.Min(2, v)))
    End Function

    Private Function YagmurSprite() As Bitmap
        Return YagmurSpriteFor(1)
    End Function

    Private Function GunesSprite() As Bitmap
        If _gunesSprite IsNot Nothing Then Return _gunesSprite
        _gunesSprite = New Bitmap(256, 256)
        Using g As Graphics = Graphics.FromImage(_gunesSprite)
            g.Clear(Color.Transparent)
            Using yol As New Drawing2D.GraphicsPath()
                yol.AddEllipse(0, 0, 256, 256)
                Using pg As New Drawing2D.PathGradientBrush(yol)
                    pg.CenterPoint = New PointF(118, 112)
                    pg.CenterColor = Color.FromArgb(160, 255, 222, 150)
                    pg.SurroundColors = New Color() {Color.FromArgb(0, 255, 190, 90)}
                    g.FillPath(pg, yol)
                End Using
            End Using
        End Using
        Return _gunesSprite
    End Function

    Private Sub EfektCiz(g As Graphics)
        If _efektTip = 0 OrElse Not _efektIlklendi OrElse _efX Is Nothing OrElse _animasyonKapali OrElse
           Not FlowForecast.Visible OrElse _arkaPlanMod = 2 OrElse Not IsScreenLocked Then Return
        Select Case _efektTip
            Case 1
                Dim spr As Bitmap = KarSprite()
                For i As Integer = 0 To _efX.Length - 1
                    Dim b As Integer = CInt(_efBoyut(i))
                    If b < 3 Then b = 3
                    g.DrawImage(spr, CInt(_efX(i) - b / 2), CInt(_efY(i) - b / 2), b, b)
                Next
            Case 2, 3
                For i As Integer = 0 To _efX.Length - 1
                    Dim v As Integer = CInt(_efBoyut(i))
                    Dim spr As Bitmap = YagmurSpriteFor(v)
                    Dim sz As Size = If(v <= 0, New Size(14, 18), If(v = 1, New Size(20, 26), New Size(26, 34)))
                    g.DrawImage(spr, CInt(_efX(i)), CInt(_efY(i)), sz.Width, sz.Height)
                Next
                If _efektTip = 3 AndAlso _simsekKalan > 0 Then
                    Using br As New SolidBrush(Color.FromArgb(65, 195, 210, 255))
                        g.FillRectangle(br, 0, 0, _efGenislik, _efYukseklik)
                    End Using
                End If
            Case 4
                Dim olcek As Single = CSng(1.0 + 0.05 * Math.Sin(_efTick * 0.06))
                Dim boyut As Integer = CInt(430 * olcek)
                g.DrawImage(GunesSprite(), New Rectangle(-110, -120, boyut, boyut))
        End Select
    End Sub

    ' Akiskanlik: hizlar px/sn; timer 33ms (30fps). Tam ekran yerine yalnizca
    ' parcaciklarin eski+yeni konumlarindaki kucuk dikdortgenler tazelenir
    ' (cocuklar yalnizca bu alanlarla kesisirse yeniden cizilir).
    Private Sub TimerHavaEfekti_Tick(sender As Object, e As EventArgs) Handles TimerHavaEfekti.Tick
        Try
            If Not EfektSartlariUygun() Then
                TimerHavaEfekti.Stop()
                Return
            End If
            _efTick += 1
            Dim w As Integer = Me.ClientSize.Width, h As Integer = Me.ClientSize.Height
            Dim dt As Single = CSng(TimerHavaEfekti.Interval) / 1000.0F
            Dim tam As Boolean = False
            If _efektTip = 1 AndAlso _efX IsNot Nothing Then
                For i As Integer = 0 To _efX.Length - 1
                    Dim b As Integer = CInt(_efBoyut(i))
                    Dim eski As New Rectangle(CInt(_efX(i) - b - 2), CInt(_efY(i) - b - 2), b * 2 + 4, b * 2 + 4)
                    _efY(i) += _efHiz(i) * dt
                    _efX(i) += CSng(Math.Sin(_efTick * 0.045 + _efFaz(i)) * dt * 26)
                    If _efY(i) > h + 16 Then
                        _efY(i) = -16
                        _efX(i) = _efRandom.Next(0, Math.Max(1, w))
                    End If
                    If _efX(i) < -16 Then _efX(i) = w + 16
                    If _efX(i) > w + 16 Then _efX(i) = -16
                    Dim yeni As New Rectangle(CInt(_efX(i) - b - 2), CInt(_efY(i) - b - 2), b * 2 + 4, b * 2 + 4)
                    If Not _dxHazir Then
                        Me.Invalidate(eski, False)
                        Me.Invalidate(yeni, False)
                    End If
                Next
            ElseIf (_efektTip = 2 OrElse _efektTip = 3) AndAlso _efX IsNot Nothing Then
                For i As Integer = 0 To _efX.Length - 1
                    Dim eski As New Rectangle(CInt(_efX(i) - 2), CInt(_efY(i) - 2), 30, 38)
                    _efY(i) += _efHiz(i) * dt
                    _efX(i) -= _efHiz(i) * dt * 0.22F
                    If _efY(i) > h + 30 OrElse _efX(i) < -30 Then
                        _efY(i) = -30 - _efRandom.Next(0, 60)
                        _efX(i) = _efRandom.Next(0, Math.Max(1, w + 120))
                    End If
                    Dim yeni As New Rectangle(CInt(_efX(i) - 2), CInt(_efY(i) - 2), 30, 38)
                    If Not _dxHazir Then
                        Me.Invalidate(eski, False)
                        Me.Invalidate(yeni, False)
                    End If
                Next
                If _efektTip = 3 Then
                    If _simsekKalan > 0 Then
                        _simsekKalan -= 1
                        tam = True
                    Else
                        _simsekSayac -= 1
                        If _simsekSayac <= 0 Then
                            _simsekKalan = 2
                            _simsekSayac = 180 + _efRandom.Next(0, 280)
                            tam = True
                        End If
                    End If
                End If
            ElseIf _efektTip = 4 AndAlso Not _dxHazir Then
                Dim r As New Rectangle(-110, -120, 480, 480)
                Dim kesisim As Rectangle = Rectangle.Intersect(r, Me.ClientRectangle)
                If Not kesisim.IsEmpty Then Me.Invalidate(kesisim, False)
            End If
            If _dxHazir Then
                _bulutX1 -= dt * 14.0F
                _bulutX2 -= dt * 8.0F
                If _bulutX1 < -820 Then _bulutX1 += 820
                If _bulutX2 < -1052 Then _bulutX2 += 1052
                DxRender()
            ElseIf tam Then
                Me.Invalidate()
            End If
        Catch
        End Try
    End Sub

    Private Async Function GetWeatherAsync(city As String) As Task
        ' Open-Meteo: API anahtari gerekmez (ucretsiz katman, CC BY 4.0).
        ' city parametresi artik kullanilmaz; konum sabit Iznik koordinati.
        If _weatherLoading Then Exit Function
        _weatherLoading = True
        Try
            Dim url As String = "https://api.open-meteo.com/v1/forecast?latitude=40.429&longitude=29.722&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=Europe%2FIstanbul&forecast_days=6"
            Using response As HttpResponseMessage = Await client.GetAsync(url).ConfigureAwait(False)
                If Not response.IsSuccessStatusCode Then Exit Function
                Dim jsonString As String = Await response.Content.ReadAsStringAsync().ConfigureAwait(False)
                If String.IsNullOrWhiteSpace(jsonString) Then Exit Function
                Dim liste As New List(Of GunTahmini)()
                Using doc As JsonDocument = JsonDocument.Parse(jsonString)
                    Dim daily As JsonElement = doc.RootElement.GetProperty("daily")
                    Dim n As Integer = Math.Min(5, daily.GetProperty("time").GetArrayLength())
                    For i As Integer = 0 To n - 1
                        Dim t As DateTime
                        If Not DateTime.TryParse(daily.GetProperty("time")(i).GetString(), t) Then Continue For
                        liste.Add(New GunTahmini With {
                            .Tarih = t,
                            .MaxSicaklik = daily.GetProperty("temperature_2m_max")(i).GetDouble(),
                            .MinSicaklik = daily.GetProperty("temperature_2m_min")(i).GetDouble(),
                            .Kod = daily.GetProperty("weather_code")(i).GetInt32()})
                    Next
                End Using
                If liste.Count = 0 Then Exit Function
                If Me.IsDisposed OrElse Not Me.IsHandleCreated Then Exit Function
                _efektTip = EfektTipKoddan(liste(0).Kod)
                _efektIlklendi = False
                If Me.InvokeRequired Then
                    Me.Invoke(Sub() RenderForecast(liste))
                Else
                    RenderForecast(liste)
                End If
                Try
                    If Me.InvokeRequired Then
                        Me.BeginInvoke(Sub() HavaEfektiGuncelle())
                    Else
                        HavaEfektiGuncelle()
                    End If
                Catch
                End Try
            End Using
        Catch
        Finally
            _weatherLoading = False
        End Try
    End Function

    Private Sub RenderForecast(dailyForecasts As List(Of GunTahmini))
        If Me.IsDisposed Then Exit Sub
        FlowForecast.SuspendLayout()
        ' Eski ikonlarin GDI handle'larini serbest birak (Clear tek basina yetmez)
        For Each c As Control In FlowForecast.Controls
            For Each ic As Control In c.Controls
                Dim pb As PictureBox = TryCast(ic, PictureBox)
                If pb IsNot Nothing AndAlso pb.Image IsNot Nothing Then
                    Dim im As Image = pb.Image
                    pb.Image = Nothing
                    im.Dispose()
                End If
            Next
            c.Dispose()
        Next
        FlowForecast.Controls.Clear()
        For Each item In dailyForecasts
            If item Is Nothing Then Continue For
            Dim dateObj As DateTime = item.Tarih

            ' Modern koyu, yuvarlak gun karti (ikon = emoji, internet gerekmez)
            Dim dayPanel As New Panel()
            dayPanel.Size = New Size(S(104), S(170))
            dayPanel.BackColor = Color.FromArgb(30, 40, 62)
            dayPanel.Margin = New Padding(S(6))

            Dim emoji As New Label()
            emoji.Text = HavaEmoji(item.Kod)
            emoji.Font = GetScaledFont("Segoe UI Emoji", 26, FontStyle.Regular)
            emoji.ForeColor = Color.White
            emoji.TextAlign = ContentAlignment.MiddleCenter
            emoji.Dock = DockStyle.Fill
            emoji.BackColor = Color.Transparent

            Dim dateLabel As New Label()
            dateLabel.Text = dateObj.ToString("dd MMM") & vbCrLf & dateObj.ToString("ddd")
            dateLabel.ForeColor = Color.FromArgb(176, 192, 216)
            dateLabel.Font = GetScaledFont("Segoe UI", 9.5, FontStyle.Regular)
            dateLabel.TextAlign = ContentAlignment.MiddleCenter
            dateLabel.Dock = DockStyle.Top
            dateLabel.AutoSize = False
            dateLabel.Height = S(46)
            dateLabel.BackColor = Color.Transparent

            Dim tempLabel As New Label()
            tempLabel.Text = $"{CInt(Math.Round(item.MaxSicaklik))}° / {CInt(Math.Round(item.MinSicaklik))}°"
            tempLabel.ForeColor = Color.FromArgb(240, 246, 255)
            tempLabel.Font = GetScaledFont("Segoe UI", 13, FontStyle.Bold)
            tempLabel.AutoSize = False
            tempLabel.Height = S(38)
            tempLabel.TextAlign = ContentAlignment.MiddleCenter
            tempLabel.Dock = DockStyle.Bottom
            tempLabel.BackColor = Color.Transparent

            dayPanel.Controls.Add(emoji)
            dayPanel.Controls.Add(dateLabel)
            dayPanel.Controls.Add(tempLabel)
            YuvarlakYap(dayPanel, S(14))
            FlowForecast.Controls.Add(dayPanel)
        Next
        FlowForecast.ResumeLayout(True)
        AdjustControlPositions()
    End Sub

    ' --- KLAVYE HOOK YARDIMCILARI ---
    Private Function HookCallback(ByVal nCode As Integer, ByVal wParam As IntPtr, ByVal lParam As IntPtr) As IntPtr
        If nCode >= 0 AndAlso IsScreenLocked Then
            Dim msg As Integer = wParam.ToInt32()
            Dim vkCode As Integer = Marshal.ReadInt32(lParam)
            Dim flags As Integer = Marshal.ReadInt32(lParam, 8)
            ' Kendi sentetik tuşlarımız (bekçi ESC / masa geri yürütme) geçsin
            If (flags And NativeMethods.LLKHF_INJECTED) <> 0 Then
                Return NativeMethods.CallNextHookEx(_hookID, nCode, wParam, lParam)
            End If
            Dim down As Boolean = (msg = NativeMethods.WM_KEYDOWN OrElse msg = NativeMethods.WM_SYSKEYDOWN)
            Dim up As Boolean = (msg = NativeMethods.WM_KEYUP OrElse msg = NativeMethods.WM_SYSKEYUP)
            ' Ctrl/Shift durumunu hook içinde takip et (ModifierKeys'e güvenme)
            If vkCode = NativeMethods.VK_CONTROL Then
                If down Then _hookCtrlDown = True
                If up Then _hookCtrlDown = False
            End If
            ' Ctrl+T -> sonra 2.5 sn icinde K: 10 dk gecici kilit acma.
            ' (Kilitliyken hook zaten yalnizca burada calisir.)
            If vkCode = NativeMethods.VK_T Then
                If up Then _hookTDown = False
                If down Then
                    _hookTDown = _hookCtrlDown
                    _hookTTick = Environment.TickCount
                End If
            ElseIf vkCode = NativeMethods.VK_K AndAlso down AndAlso _hookCtrlDown AndAlso _hookTDown Then
                Dim gecen As Integer = Environment.TickCount - _hookTTick
                If gecen >= 0 AndAlso gecen <= 2500 Then
                    _hookTDown = False
                    Try
                        ' Hook icinden KilitAc/Unhook cagirmayalim: once callback bitsin.
                        Me.BeginInvoke(New Action(AddressOf KlavyeKisaYolKilitAc))
                    Catch
                    End Try
                End If
            End If
            If down Then
                Dim block As Boolean = False
                Select Case vkCode
                    Case NativeMethods.VK_LWIN, NativeMethods.VK_RWIN
                        block = True ' Win tuşları (Başlat, Win+Tab dahil)
                    Case NativeMethods.VK_TAB
                        block = (Control.ModifierKeys And Keys.Alt) = Keys.Alt ' Sadece Alt+Tab
                    Case NativeMethods.VK_ESCAPE
                        block = _hookCtrlDown ' Ctrl+Esc ve Ctrl+Shift+Esc
                    Case NativeMethods.VK_F4
                        block = (Control.ModifierKeys And Keys.Alt) = Keys.Alt ' Alt+F4
                End Select
                If block Then Return CType(1, IntPtr)
            End If
        End If
        Return NativeMethods.CallNextHookEx(_hookID, nCode, wParam, lParam)
    End Function

    ' Ctrl+T+K: tahtayi 10 dakika acar; sure bitince otomatik kilitlenir.
    ' Sifre/TOTP istemez (ders sirasinda hizli mola). Yalnizca kilitliyken.
    Private Sub KlavyeKisaYolKilitAc()
        If Not IsScreenLocked OrElse _kilitSuruyor Then Exit Sub
        ' Acik bir modal pencere (sure secimi vb.) varsa karistirmayalim.
        Try
            For Each f As Form In Application.OpenForms
                If f IsNot Me AndAlso f.Modal Then Exit Sub
            Next
        Catch
        End Try
        Try
            AgGuncelleme.HataKaydet("E420", "klavye-kisayol-gecici-ac (10 dk)")
        Catch
        End Try
        ' Sifre paneli acik kaldiysa kapat.
        Try
            PnlPassword.Visible = False
            TxtPassword.Clear()
        Catch
        End Try
        ' KilitAc, "10 dakika sonra otomatik kilitlenecek" balonunu gosterir.
        KilitAc(10)
    End Sub

    Private Sub SetHook()
        If _hookID <> IntPtr.Zero Then Exit Sub
        Try
            ' LL hook için hMod = IntPtr.Zero modern .NET'te güvenilir çalışır.
            For i As Integer = 1 To 3
                _hookID = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, IntPtr.Zero, 0)
                If _hookID <> IntPtr.Zero Then Exit For
                Threading.Thread.Sleep(500)
            Next
            If _hookID = IntPtr.Zero Then
                Using curProcess As Process = Process.GetCurrentProcess()
                    Using curModule As ProcessModule = curProcess.MainModule
                        _hookID = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, NativeMethods.GetModuleHandle(curModule.ModuleName), 0)
                    End Using
                End Using
            End If
        Catch
        End Try
    End Sub

    Private Sub Unhook()
        If _hookID <> IntPtr.Zero Then
            NativeMethods.UnhookWindowsHookEx(_hookID)
            _hookID = IntPtr.Zero
        End If
        _hookCtrlDown = False
        _hookTDown = False
    End Sub

    Private Sub Form1_FormClosed(sender As Object, e As FormClosedEventArgs) Handles Me.FormClosed
        AnaOrnek = Nothing
        Try
            RemoveHandler Microsoft.Win32.SystemEvents.DisplaySettingsChanged, AddressOf EkranDegisti
        Catch
        End Try
        Try
            AgGuncelleme.Stop()
        Catch
        End Try
        Try
            Unhook()
        Catch
        End Try
        Try
            TaskbarVisible(True)
        Catch
        End Try
        Try
            If _rozet IsNot Nothing Then _rozet.Dispose()
        Catch
        End Try
        DisposeClockFont()
    End Sub

    Private Sub Form1_FormClosing(sender As Object, e As FormClosingEventArgs) Handles Me.FormClosing
        ' Kilitliyken Alt+F4 ve benzeri kapatma girişimlerini engelle (ClassroomControl LockOverlay ile aynı).
        ' Şifreli çıkış (MnuExitApp) ve kilit açıkken kapanış serbesttir.
        If IsScreenLocked AndAlso Not _kapanisaIzinVer Then e.Cancel = True
        If Not e.Cancel Then
            ' Kapanista LibVLC motorunu serbest birak (normalde on-isitilmis halde tutulur).
            Try
                VideoOynatmayiDurdur()
            Catch
            End Try
            Try
                If _vlc IsNot Nothing Then
                    DirectCast(_vlc, IDisposable).Dispose()
                    _vlc = Nothing
                End If
            Catch
            End Try
        End If
    End Sub

    ' =========================================================================
    ' 12. KİLİT BEKÇİSİ (ClassroomControl LockdownWatchdog uyarlaması)
    ' Klavye kancasını atlatıp öne geçen Başlat / Görev Görünümü / Arama gibi
    ' sistem pencerelerini kapatır, dokunmatik jestle açılan sanal masaüstünde
    ' perdeyi takip ettirir. 500ms'de bir süpürür, yalnızca kilitliyken çalışır.
    ' =========================================================================

    Private Sub TaskbarVisible(show As Boolean)
        Try
            Dim h As IntPtr = NativeMethods.FindWindowW("Shell_TrayWnd", Nothing)
            If h <> IntPtr.Zero Then NativeMethods.ShowWindow(h, If(show, NativeMethods.SW_RESTORE, NativeMethods.SW_HIDE))
            Dim h2 As IntPtr = NativeMethods.FindWindowW("Shell_SecondaryTrayWnd", Nothing)
            If h2 <> IntPtr.Zero Then NativeMethods.ShowWindow(h2, If(show, NativeMethods.SW_RESTORE, NativeMethods.SW_HIDE))
        Catch
        End Try
    End Sub

    Private Sub TimerKilitBekcisi_Tick(sender As Object, e As EventArgs) Handles TimerKilitBekcisi.Tick
        If _soruAcik Then Exit Sub ' soru suruklenirken one-alma/COM yuku yok
        Try
            BekciSweep()
        Catch
        End Try
    End Sub

    Private Sub BekciSweep()
        If _kalibrasyonSuruyor Then Return
        If Not IsScreenLocked Then Return
        ' Önce masa kontrolü: kullanıcı başka masadaysa geri yürüt, perdeyi takip ettir
        If BekciMasaFarkliysaGeriYurut() Then Return
        Dim fg As IntPtr = NativeMethods.GetForegroundWindow()
        If fg = IntPtr.Zero Then Return
        Dim pid As UInteger = 0
        NativeMethods.GetWindowThreadProcessId(fg, pid)
        Dim selfPid As UInteger = CUInt(Process.GetCurrentProcess().Id)
        ' Kendi pencerelerimiz serbest (kilit formu, TOTP/şifre/yedekCode dialogları)
        If pid = selfPid Then
            BekciPerdeyiTasi()
            Return
        End If
        Dim cls As String = BekciClassOf(fg)
        Dim title As String = BekciTitleOf(fg)
        If BekciSistemUiMi(cls, title) Then
            If fg.Equals(_bekciAyniHwnd) Then
                _bekciAyniSayac += 1
            Else
                _bekciAyniHwnd = fg
                _bekciAyniSayac = 1
            End If
            BekciEscGonder()
            If _bekciAyniSayac >= 3 Then
                Try
                    NativeMethods.ShowWindow(fg, NativeMethods.SW_HIDE)
                Catch
                End Try
            End If
            Try
                Me.BringToFront()
            Catch
            End Try
            BekciPerdeyiTasi()
        Else
            _bekciAyniHwnd = IntPtr.Zero
            _bekciAyniSayac = 0
            Try
                Me.BringToFront()
            Catch
            End Try
            BekciPerdeyiTasi()
        End If
    End Sub

    Private Function BekciSistemUiMi(cls As String, title As String) As Boolean
        Dim c As String = If(cls, "").ToLowerInvariant()
        Dim t As String = If(title, "").ToLowerInvariant()
        ' Başlat menüsü, arama, görev görünümü, widget, bildirim merkezi
        If c.Contains("corewindow") OrElse c.Contains("xamlexplorerhostisland") OrElse
           c.Contains("windows.ui.") OrElse c.Contains("searchui") OrElse
           c.Contains("shellexperiencehost") OrElse c.Contains("startmenu") OrElse
           c.Contains("taskview") OrElse c.Contains("launcher") Then
            Return True
        End If
        If t = "başlat" OrElse t = "start" OrElse t = "search" OrElse t = "ara" OrElse
           t = "widgets" OrElse t = "görev görünümü" OrElse t = "task view" OrElse
           t = "bildirim merkezi" OrElse t = "action center" OrElse
           t = "hızlı ayarlar" OrElse t = "quick settings" Then
            Return True
        End If
        Return False
    End Function

    Private Function BekciMasaFarkliysaGeriYurut() As Boolean
        Try
            Dim hwnd As IntPtr = Me.Handle
            If hwnd = IntPtr.Zero OrElse Not Me.Visible Then Return False
            Dim mgr As New NativeMethods.VirtualDesktopManager()
            Dim vm As NativeMethods.IVirtualDesktopManager = DirectCast(mgr, NativeMethods.IVirtualDesktopManager)
            Dim win As Guid = Guid.Empty, cur As Guid = Guid.Empty
            vm.GetWindowDesktopId(hwnd, win)
            vm.GetCurrentDesktop(cur)
            If win.Equals(cur) OrElse win.Equals(Guid.Empty) OrElse cur.Equals(Guid.Empty) Then
                _bekciGeriYurutme = 0
                Return False
            End If
            If _bekciGeriYurutme < 8 Then
                _bekciGeriYurutme += 1
                BekciCtrlWinSol()
            Else
                Try
                    vm.MoveWindowToDesktop(hwnd, cur)
                Catch
                End Try
            End If
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Sub BekciPerdeyiTasi()
        Try
            Dim hwnd As IntPtr = Me.Handle
            If hwnd = IntPtr.Zero OrElse Not Me.Visible Then Exit Sub
            Dim mgr As New NativeMethods.VirtualDesktopManager()
            Dim vm As NativeMethods.IVirtualDesktopManager = DirectCast(mgr, NativeMethods.IVirtualDesktopManager)
            Dim win As Guid = Guid.Empty, cur As Guid = Guid.Empty
            vm.GetWindowDesktopId(hwnd, win)
            vm.GetCurrentDesktop(cur)
            If Not win.Equals(cur) AndAlso Not win.Equals(Guid.Empty) Then
                vm.MoveWindowToDesktop(hwnd, cur)
            End If
        Catch
        End Try
    End Sub

    Private Sub BekciEscGonder()
        Try
            Dim inp(1) As NativeMethods.INPUT
            inp(0).type = 1
            inp(0).ki.wVk = NativeMethods.VK_ESCAPE
            inp(1).type = 1
            inp(1).ki.wVk = NativeMethods.VK_ESCAPE
            inp(1).ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP
            NativeMethods.SendInput(2, inp, Marshal.SizeOf(GetType(NativeMethods.INPUT)))
        Catch
        End Try
    End Sub

    Private Sub BekciCtrlWinSol()
        Try
            ' Ctrl + Win + Sol: kanca enjekte tuşları geçirir (LLKHF_INJECTED kontrolü)
            Dim dizi(5) As NativeMethods.INPUT
            dizi(0).type = 1 : dizi(0).ki.wVk = NativeMethods.VK_CONTROL
            dizi(1).type = 1 : dizi(1).ki.wVk = NativeMethods.VK_LWIN
            dizi(2).type = 1 : dizi(2).ki.wVk = NativeMethods.VK_LEFT
            dizi(3).type = 1 : dizi(3).ki.wVk = NativeMethods.VK_LEFT : dizi(3).ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP
            dizi(4).type = 1 : dizi(4).ki.wVk = NativeMethods.VK_LWIN : dizi(4).ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP
            dizi(5).type = 1 : dizi(5).ki.wVk = NativeMethods.VK_CONTROL : dizi(5).ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP
            NativeMethods.SendInput(6, dizi, Marshal.SizeOf(GetType(NativeMethods.INPUT)))
        Catch
        End Try
    End Sub

    Private Function BekciClassOf(h As IntPtr) As String
        Try
            Dim sb As New System.Text.StringBuilder(256)
            NativeMethods.GetClassNameW(h, sb, sb.Capacity)
            Return sb.ToString()
        Catch
            Return ""
        End Try
    End Function

    Private Function BekciTitleOf(h As IntPtr) As String
        Try
            Dim sb As New System.Text.StringBuilder(256)
            NativeMethods.GetWindowTextW(h, sb, sb.Capacity)
            Return sb.ToString()
        Catch
            Return ""
        End Try
    End Function

    ' --- AYAR YARDIMCILARI ---
    Private Sub SaveRegistrySetting(name As String, value As Object)
        Try
            Using key As RegistryKey = ConfigYaz()
                If key IsNot Nothing Then key.SetValue(name, value)
            End Using
        Catch
        End Try
    End Sub

    Private Function GetRegistrySetting(name As String, defaultValue As Object) As Object
        Try
            Using key As RegistryKey = ConfigOku()
                If key IsNot Nothing Then
                    Dim val = key.GetValue(name)
                    If val IsNot Nothing Then Return val
                End If
            End Using
        Catch
        End Try
        Return defaultValue
    End Function
End Class

' =========================================================================
' 11. NativeMethods
' =========================================================================

Friend Class NativeMethods
    Public Const WM_DEVICECHANGE As Integer = &H219
    Public Const DBT_DEVICEARRIVAL As Integer = &H8000
    Public Const DBT_DEVICEREMOVECOMPLETE As Integer = &H8004

    <DllImport("user32.dll")>
    Public Shared Function SetForegroundWindow(ByVal hWnd As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Public Shared Function GetForegroundWindow() As IntPtr
    End Function

    Public Const WH_KEYBOARD_LL As Integer = 13
    Public Const WM_KEYDOWN As Integer = &H100
    Public Const WM_SYSKEYDOWN As Integer = &H104
    Public Const WM_KEYUP As Integer = &H101
    Public Const WM_SYSKEYUP As Integer = &H105
    Public Const LLKHF_INJECTED As Integer = &H10

    Public Const VK_TAB As Integer = 9
    Public Const VK_ESCAPE As Integer = 27
    Public Const VK_F4 As Integer = 115
    Public Const VK_LWIN As Integer = 91
    Public Const VK_RWIN As Integer = 92
    Public Const VK_CONTROL As Integer = &H11
    Public Const VK_T As Integer = &H54
    Public Const VK_K As Integer = &H4B
    Public Const VK_LEFT As Integer = &H25
    Public Const SW_HIDE As Integer = 0
    Public Const SW_RESTORE As Integer = 9
    Public Const KEYEVENTF_KEYUP As UInteger = 2

    Public Delegate Function LowLevelKeyboardProc(ByVal nCode As Integer, ByVal wParam As IntPtr, ByVal lParam As IntPtr) As IntPtr

    <DllImport("user32.dll", CharSet:=CharSet.Auto, SetLastError:=True)>
    Public Shared Function SetWindowsHookEx(ByVal idHook As Integer, ByVal lpfn As LowLevelKeyboardProc, ByVal hMod As IntPtr, ByVal dwThreadId As UInteger) As IntPtr
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Auto, SetLastError:=True)>
    Public Shared Function UnhookWindowsHookEx(ByVal hhk As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Auto, SetLastError:=True)>
    Public Shared Function CallNextHookEx(ByVal hhk As IntPtr, ByVal nCode As Integer, ByVal wParam As IntPtr, ByVal lParam As IntPtr) As IntPtr
    End Function

    <DllImport("kernel32.dll", SetLastError:=True)>
    Public Shared Function GetModuleHandle(ByVal lpModuleName As String) As IntPtr
    End Function

    <DllImport("shell32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Public Shared Function SetCurrentProcessExplicitAppUserModelID(ByVal appID As String) As Integer
    End Function

    <DllImport("shell32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Public Shared Function SHGetPropertyStoreFromParsingName(ByVal pszPath As String, ByVal pbc As IntPtr, ByVal flags As Integer, ByRef riid As Guid, <[Out]> ByRef ppv As IPropertyStore) As Integer
    End Function

    <DllImport("ole32.dll")>
    Public Shared Function PropVariantClear(ByRef pvar As PROPVARIANT) As Integer
    End Function

    <StructLayout(LayoutKind.Sequential)>
    Public Structure PROPERTYKEY
        Public fmtid As Guid
        Public pid As UInteger
    End Structure

    <StructLayout(LayoutKind.Explicit)>
    Public Structure PROPVARIANT
        <FieldOffset(0)> Public vt As UShort
        <FieldOffset(8)> Public pszVal As IntPtr
    End Structure

    <ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF74"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Public Interface IPropertyStore
        Function GetCount(<[Out]> ByRef cProps As UInteger) As Integer
        Function GetAt(iProp As UInteger, <[Out]> ByRef pkey As PROPERTYKEY) As Integer
        Function [GetValue](<[In]> ByRef pk As PROPERTYKEY, <[Out]> ByRef pv As PROPVARIANT) As Integer
        Function [SetValue](<[In]> ByRef pk As PROPERTYKEY, <[In]> ByRef propvar As PROPVARIANT) As Integer
        Function Commit() As Integer
    End Interface

    Public Structure SYSTEMTIME
        Public wYear As Short
        Public wMonth As Short
        Public wDayOfWeek As Short
        Public wDay As Short
        Public wHour As Short
        Public wMinute As Short
        Public wSecond As Short
        Public wMilliseconds As Short
    End Structure

    <DllImport("kernel32.dll", SetLastError:=True)>
    Public Shared Function SetSystemTime(ByRef st As SYSTEMTIME) As Boolean
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Public Shared Function FindWindowW(ByVal cls As String, ByVal title As String) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Public Shared Function ShowWindow(ByVal h As IntPtr, ByVal cmd As Integer) As Boolean
    End Function

    <DllImport("user32.dll", SetLastError:=True, CharSet:=CharSet.Auto)>
    Public Shared Function SendMessageTimeout(ByVal hWnd As IntPtr, ByVal msg As UInteger, ByVal wParam As IntPtr, ByVal lParam As String, ByVal fuFlags As UInteger, ByVal uTimeout As UInteger, ByRef lpdwResult As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Public Shared Function GetWindowThreadProcessId(ByVal h As IntPtr, ByRef pid As UInteger) As UInteger
    End Function

    <DllImport("user32.dll")>
    Public Shared Function IsZoomed(ByVal h As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Public Shared Function GetWindowRect(ByVal h As IntPtr, ByRef r As RECT) As Boolean
    End Function

    <StructLayout(LayoutKind.Sequential)>
    Public Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Public Shared Function GetClassNameW(ByVal h As IntPtr, ByVal sb As System.Text.StringBuilder, ByVal n As Integer) As Integer
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Public Shared Function GetWindowTextW(ByVal h As IntPtr, ByVal sb As System.Text.StringBuilder, ByVal n As Integer) As Integer
    End Function

    <DllImport("user32.dll")>
    Public Shared Function SendInput(ByVal n As UInteger, ByVal inp As INPUT(), ByVal size As Integer) As UInteger
    End Function

    <StructLayout(LayoutKind.Sequential)>
    Public Structure INPUT
        Public type As Integer
        Public ki As KEYBDINPUT
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Public Structure KEYBDINPUT
        Public wVk As UShort
        Public wScan As UShort
        Public dwFlags As UInteger
        Public time As UInteger
        Public dwExtraInfo As IntPtr
    End Structure

    <ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")>
    Public Class VirtualDesktopManager
    End Class

    <ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB4F4B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Public Interface IVirtualDesktopManager
        Function IsWindowOnCurrentVirtualDesktop(ByVal topLevelWindow As IntPtr, ByRef onCurrentDesktop As Boolean) As Integer
        Function GetWindowDesktopId(ByVal topLevelWindow As IntPtr, ByRef desktopId As Guid) As Integer
        Function MoveWindowToDesktop(ByVal topLevelWindow As IntPtr, ByRef desktopId As Guid) As Integer
        Function GetCurrentDesktop(ByRef desktopId As Guid) As Integer
    End Interface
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
        Me.BackColor = Color.FromArgb(38, 51, 76)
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
