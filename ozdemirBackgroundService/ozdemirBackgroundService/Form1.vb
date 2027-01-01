Imports Microsoft.Win32
Imports System.Runtime.InteropServices
Imports System.IO ' Dosya yolu işlemleri için

Public Class Form1

    ' Arkaplanı değiştirmek için Windows API sabitleri ve fonksiyonu
    Private Const SPI_SETDESKWALLPAPER As Integer = 20
    Private Const SPIF_UPDATEINIFILE As Integer = &H1
    Private Const SPIF_SENDCHANGE As Integer = &H2

    ' user32.dll'den SystemParametersInfo fonksiyonunu içeri aktar
    <DllImport("user32.dll", CharSet:=CharSet.Auto)>
    Private Shared Function SystemParametersInfo(ByVal uAction As Integer, ByVal uParam As Integer, ByVal lpvParam As String, ByVal fuWinIni As Integer) As Integer
    End Function

    ' Otomatik Başlatma İçin Kayıt Defteri Anahtarı
    Private Const RUN_KEY As String = "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"

    ' **[YENİ]** Şirket görselinin tam yolu bu değişkende tutulacak.
    Private ReadOnly COMPANY_WALLPAPER_PATH As String = Path.Combine(Application.StartupPath, "arkaplan.jpg")

    Private Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load

        ' **[EK KONTROL]** Dosyanın varlığını kontrol et
        If Not File.Exists(COMPANY_WALLPAPER_PATH) Then
            ' Dosya yoksa, uygulamayı başlatmadan bir hata mesajı gösterebiliriz (gizli çalıştığı için zorunlu değil)
            ' Ancak burada sadece loglama veya sessizce çıkış yapma en iyisidir.
            MessageBox.Show($"Hata: Arka plan dosyası bulunamadı. Lütfen '{COMPANY_WALLPAPER_PATH}' yolunu kontrol edin.", "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Me.Close()
            Exit Sub
        End If

        ' Uygulama başladığında ilk olarak şirket görselini ayarla
        SetWallpaper(COMPANY_WALLPAPER_PATH)

        ' Otomatik başlatma ayarını yap
        SetStartup()

        ' Ana pencereyi hemen gizle
        Me.Visible = False
        Me.ShowInTaskbar = False

        ' Sistem tepsisi simgesini göster
        TrayIcon.Visible = True
        TrayIcon.Text = "Şirket Arka Plan Koruyucu"

        ' Zamanlayıcıyı başlat
        WallpaperTimer.Interval = 5000 ' 5 saniye (5000 ms)
        WallpaperTimer.Start()
    End Sub

    ' Zamanlayıcı olayı: Her 5 saniyede bir çalışır
    Private Sub WallpaperTimer_Tick(sender As Object, e As EventArgs) Handles WallpaperTimer.Tick
        CheckAndEnforceWallpaper()
    End Sub

    ' Arka planı kontrol eden ve geri yükleyen ana mantık
    Private Sub CheckAndEnforceWallpaper()
        Try
            ' Kayıt defterini aç ve mevcut duvar kağıdı yolunu oku (HKEY_CURRENT_USER)
            Using key As RegistryKey = Registry.CurrentUser.OpenSubKey("Control Panel\Desktop")
                Dim currentWallpaper As String = key?.GetValue("WallPaper")?.ToString()

                ' Mevcut görsel, şirket görseli değilse
                If String.IsNullOrEmpty(currentWallpaper) OrElse Not currentWallpaper.Equals(COMPANY_WALLPAPER_PATH, StringComparison.OrdinalIgnoreCase) Then
                    ' Değişiklik algılandı, geri yükle
                    SetWallpaper(COMPANY_WALLPAPER_PATH)
                End If
            End Using
        Catch ex As Exception
            ' Hata yönetimi
        End Try
    End Sub

    ' Duvar kağıdını ayarlayan metot
    Private Sub SetWallpaper(ByVal path As String)
        Try
            Using key As RegistryKey = Registry.CurrentUser.OpenSubKey("Control Panel\Desktop", True)
                ' WallPaper değerini ayarla
                key?.SetValue("WallPaper", path)
                ' Stil ayarlarını da ayarla (2 = Uzat/Stretch)
                key?.SetValue("TileWallpaper", "0")
                key?.SetValue("WallpaperStyle", "2")
            End Using

            ' Windows'a arka planın değiştiğini bildir ve yenilenmesini sağla.
            SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE Or SPIF_SENDCHANGE)
        Catch ex As Exception
            ' Hata yönetimi
        End Try
    End Sub

    ' Uygulamanın her Windows açılışında otomatik başlamasını sağlayan metot
    Private Sub SetStartup()
        Dim appPath As String = Application.ExecutablePath

        Using rk As RegistryKey = Registry.CurrentUser.OpenSubKey(RUN_KEY, True)
            If rk IsNot Nothing Then
                rk.SetValue("ŞirketArkaplanZorlayıcı", appPath)
            End If
        End Using
    End Sub

    ' Form kapatma tuşuna basıldığında uygulamayı kapatmak yerine gizle
    Private Sub Form1_FormClosing(sender As Object, e As FormClosingEventArgs) Handles MyBase.FormClosing
        ' Kullanıcı kapatmaya çalışıyorsa (X tuşu)
        If e.CloseReason = CloseReason.UserClosing Then
            e.Cancel = True      ' Kapatma işlemini iptal et
            Me.Visible = False   ' Formu gizle
            Me.ShowInTaskbar = False ' Görev çubuğundan kaldır
            TrayIcon.Visible = True  ' Sistem tepsisi simgesini göster
        End If
    End Sub
End Class