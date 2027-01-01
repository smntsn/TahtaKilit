Imports System.IO
Imports System.Net
Imports System.Text
Imports System.Threading
Imports System.Runtime.InteropServices

' Telefonda QR -> tarayici upload -> tahta HTTP alici (sadece yerel ag, 47822/TCP).
' Guvenlik: her kilitlenmede yenilenen tek jeton (URL icinde); imzasiz erisim yok.
' Sadece JPG/PNG/PDF/video (MP4/MOV/WebM), sihirli bayt + uzanti dogrulamali.
Module DosyaPaylasim
    Public Const DOSYA_PORT As Integer = 47822

    ' Etkileşimli (oturum açmış) kullanıcının Belgeler klasörünü döndürür.
    ' Süreç yükseltilmiş (admin) çalışsa bile oturumdaki kullanıcıya ait Belgeler'e kaydedilir.
    Public Function BelgelerKlasoru() As String
        Try
            Dim sid As Integer = WTSGetActiveConsoleSessionId()
            If sid >= 0 Then
                Dim buf As IntPtr = IntPtr.Zero
                Dim bytes As Integer = 0
                If WTSQuerySessionInformation(IntPtr.Zero, sid, WTSUserName, buf, bytes) Then
                    Dim user As String = Marshal.PtrToStringAuto(buf)
                    Try
                        WTSFreeMemory(buf)
                    Catch
                    End Try
                    If Not String.IsNullOrWhiteSpace(user) Then
                        Dim cand As String = Path.Combine("C:\Users", user.Trim(), "Documents")
                        If Directory.Exists(cand) Then Return cand
                        ' Belgeler klasörü yoksa oluşturmayı dene
                        Try
                            Directory.CreateDirectory(cand)
                            If Directory.Exists(cand) Then Return cand
                        Catch
                        End Try
                    End If
                End If
            End If
        Catch
        End Try
        Return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
    End Function

    <DllImport("kernel32.dll")>
    Private Function WTSGetActiveConsoleSessionId() As Integer
    End Function

    <DllImport("wtsapi32.dll", CharSet:=CharSet.Auto)>
    Private Function WTSQuerySessionInformation(ByVal hServer As IntPtr, ByVal sessionId As Integer, ByVal wtsInfoClass As Integer, ByRef ppBuffer As IntPtr, ByRef pBytesReturned As Integer) As Boolean
    End Function

    <DllImport("wtsapi32.dll")>
    Private Sub WTSFreeMemory(ByVal pMemory As IntPtr)
    End Sub

    Private Const WTSUserName As Integer = 5
    Public Const AZAMI_BOYUT As Long = 25L * 1024 * 1024
    Public Const AZAMI_VIDEO As Long = 100L * 1024 * 1024
    Public Const AZAMI_MUTLAK As Long = 450L * 1024 * 1024

    Private _dinleyici As HttpListener = Nothing
    Private _calisiyor As Boolean = False
    Private _jeton As String = ""
    Private ReadOnly _kapi As New Object()
    ' Bu kilit oturumunda basariyla alinan dosya adlari -> alinma zamani (unix sn).
    ' Boylece liste EN YENI en ustte olacak sekilde siralanabilir.
    Private ReadOnly _alinanAdlar As New Dictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _alinanKapi As New Object()

    Public Function AdZatenAlindiMi(ad As String) As Boolean
        If String.IsNullOrWhiteSpace(ad) Then Return False
        SyncLock _alinanKapi
            Return _alinanAdlar.ContainsKey(ad)
        End SyncLock
    End Function

    Public Sub AdKaydet(ad As String)
        If String.IsNullOrWhiteSpace(ad) Then Return
        SyncLock _alinanKapi
            _alinanAdlar(ad) = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        End SyncLock
    End Sub

    Public Sub AdSerbest(ad As String)
        If String.IsNullOrWhiteSpace(ad) Then Return
        SyncLock _alinanKapi
            _alinanAdlar.Remove(ad)
        End SyncLock
    End Sub

    Public Sub AlinanAdlariTemizle()
        SyncLock _alinanKapi
            _alinanAdlar.Clear()
        End SyncLock
    End Sub

    ' Bu kilit oturumunda basariyla alinan dosya adlari, EN YENI en ustte.
    Public Function AlinanAdlarListesi() As List(Of String)
        SyncLock _alinanKapi
            Dim gecici As New List(Of KeyValuePair(Of String, Long))(_alinanAdlar)
            gecici.Sort(Function(a, b) b.Value.CompareTo(a.Value))
            Dim cikti As New List(Of String)(gecici.Count)
            For Each kv In gecici
                cikti.Add(kv.Key)
            Next
            Return cikti
        End SyncLock
    End Function

    Public Event YuklemeBasladi(dosyaAd As String, toplam As Long)
    Public Event YuklemeIlerleme(alinan As Long, toplam As Long)
    Public Event YuklemeBitti(yol As String, ozgunAd As String, tur As String)
    Public Event YuklemeHata(mesaj As String)

    ' Kilitliyken dosya kabul edilsin mi? Form tarafindan baglanir.
    Public KilitKontrolu As Func(Of Boolean) = Nothing

    Public Function Jeton() As String
        SyncLock _kapi
            Return _jeton
        End SyncLock
    End Function

    Public Function YeniJeton() As String
        SyncLock _kapi
            Dim b(15) As Byte
            Using r As System.Security.Cryptography.RandomNumberGenerator = System.Security.Cryptography.RandomNumberGenerator.Create()
                r.GetBytes(b)
            End Using
            _jeton = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant()
            ' Yeni kilit oturumu: ayni isim gonderim gecmisi sifirlanir.
            AlinanAdlariTemizle()
            Return _jeton
        End SyncLock
    End Function

    Private Function AzamiBoyut(uzanti As String) As Long
        If uzanti = ".mp4" OrElse uzanti = ".mov" OrElse uzanti = ".webm" Then Return AZAMI_VIDEO
        Return AZAMI_BOYUT
    End Function

    ' Goruntuleme icin dosya kaydi: token -> tam yol
    Private ReadOnly _goruntule As New Dictionary(Of String, String)()
    Private ReadOnly _goruntuleKapi As New Object()

    ' Bir dosyayi yerel HTTP uzerinden gostermek icin URL dondurur (WebView2 icin).
    Public Function GoruntuleUrl(yol As String) As String
        Dim t As String = Guid.NewGuid().ToString("N")
        SyncLock _goruntuleKapi
            _goruntule(t) = yol
            If _goruntule.Count > 40 Then
                Try
                    Dim ilk As String = _goruntule.Keys.First()
                    _goruntule.Remove(ilk)
                Catch
                End Try
            End If
        End SyncLock
        Return "http://127.0.0.1:" & DOSYA_PORT & "/u/g/" & t
    End Function

    Private Sub GoruntuleVer(ctx As HttpListenerContext, token As String)
        Dim yol As String = Nothing
        SyncLock _goruntuleKapi
            If Not String.IsNullOrEmpty(token) Then _goruntule.TryGetValue(token, yol)
        End SyncLock
        If String.IsNullOrEmpty(yol) OrElse Not File.Exists(yol) Then
            ctx.Response.StatusCode = 404
            YaziYaz(ctx, "Bulunamadi.")
            Return
        End If
        Try
            Dim b As Byte() = File.ReadAllBytes(yol)
            Dim ext As String = Path.GetExtension(yol).ToLowerInvariant()
            Dim ct As String = "application/octet-stream"
            If ext = ".pdf" Then
                ct = "application/pdf"
            ElseIf ext = ".jpg" OrElse ext = ".jpeg" Then
                ct = "image/jpeg"
            ElseIf ext = ".png" Then
                ct = "image/png"
            End If
            ctx.Response.StatusCode = 200
            ctx.Response.ContentType = ct
            ctx.Response.ContentLength64 = b.Length
            ctx.Response.OutputStream.Write(b, 0, b.Length)
        Catch ex As Exception
            Try
                ctx.Response.StatusCode = 500
                YaziYaz(ctx, "Sunucu hatasi.")
            Catch
            End Try
        End Try
    End Sub

    Private Function TurBul(uzanti As String) As String
        If uzanti = ".pdf" Then Return "pdf"
        If uzanti = ".mp4" OrElse uzanti = ".mov" OrElse uzanti = ".webm" Then Return "video"
        Return "resim"
    End Function

    Private Function BuyukOnayVar(veri As Byte()) As Boolean
        Try
            Dim tum As String = Encoding.ASCII.GetString(veri)
            Dim pb As Integer = tum.IndexOf("name=""buyuk""", StringComparison.OrdinalIgnoreCase)
            If pb < 0 Then Return False
            Dim hb As Integer = tum.IndexOf(vbCrLf & vbCrLf, pb)
            If hb < 0 Then Return False
            Dim bas As Integer = hb + 4
            Dim son As Integer = tum.IndexOf(vbCrLf, bas)
            If son < 0 OrElse son - bas > 8 Then Return False
            Return tum.Substring(bas, son - bas).Trim() = "1"
        Catch
            Return False
        End Try
    End Function

    Public Sub Baslat()
        SyncLock _kapi
            If _calisiyor Then Return
            Try
                _dinleyici = New HttpListener()
                _dinleyici.Prefixes.Add("http://+:" & DOSYA_PORT & "/u/")
                _dinleyici.Start()
                ' Buyuk/yavas yuklemelerde zaman asimina takilmamak icin sureleri uzat.
                Try
                    Dim tm As Net.HttpListenerTimeoutManager = _dinleyici.TimeoutManager
                    tm.IdleConnection = TimeSpan.FromMinutes(30)
                    tm.EntityBody = TimeSpan.FromMinutes(30)
                    tm.HeaderWait = TimeSpan.FromMinutes(5)
                    tm.MinSendBytesPerSecond = 0
                Catch
                End Try
                _calisiyor = True
            Catch ex As Exception
                RaiseEvent YuklemeHata("Dosya alma baslatilamadi: " & ex.Message)
                Try
                    _dinleyici = Nothing
                Catch
                End Try
                Return
            End Try
        End SyncLock
        Dim t As New Thread(AddressOf Dongu)
        t.IsBackground = True
        t.Start()
    End Sub

    Private Sub Dongu()
        While True
            Dim calisiyor As Boolean
            SyncLock _kapi
                calisiyor = _calisiyor
            End SyncLock
            If Not calisiyor Then Exit While
            Try
                Dim ctx As HttpListenerContext = _dinleyici.GetContext()
                ' Her istegi ayri is parcaciginda isle: yavas/takilan bir istek
                ' tum dosya-alma sunucusunu bloke etmesin.
                Dim isci As New Thread(Sub() IstekIsle(ctx))
                isci.IsBackground = True
                isci.Start()
            Catch
                Thread.Sleep(500)
            End Try
        End While
    End Sub

    Private Sub IstekIsle(ctx As HttpListenerContext)
        Try
            IstegeBak(ctx)
        Catch ex As Exception
            Try
                RaiseEvent YuklemeHata("Istek islenemedi: " & ex.GetType().Name & ": " & ex.Message)
            Catch
            End Try
            Try
                ctx.Response.StatusCode = 500
                YaziYaz(ctx, "Sunucu hatasi.")
            Catch
            End Try
        Finally
            Try
                ctx.Response.OutputStream.Close()
            Catch
            End Try
        End Try
    End Sub

    Private Function JetonGecerliMi(ctx As HttpListenerContext) As Boolean
        Try
            Dim segs As String() = ctx.Request.Url.Segments
            If segs Is Nothing OrElse segs.Length < 3 Then Return False
            Dim gelen As String = segs(segs.Length - 1).Trim("/"c).ToLowerInvariant()
            Dim aktif As String
            SyncLock _kapi
                aktif = _jeton
            End SyncLock
            If String.IsNullOrEmpty(aktif) OrElse String.IsNullOrEmpty(gelen) Then Return False
            If gelen.Length <> aktif.Length Then Return False
            Dim fark As Integer = 0
            For i As Integer = 0 To gelen.Length - 1
                fark = fark Or (AscW(gelen(i)) Xor AscW(aktif(i)))
            Next
            Return fark = 0
        Catch
            Return False
        End Try
    End Function

    Private Function KilitliMi() As Boolean
        Try
            If KilitKontrolu IsNot Nothing Then Return KilitKontrolu()
        Catch
        End Try
        Return True
    End Function

    Private Sub IstegeBak(ctx As HttpListenerContext)
        ' Goruntuleme rotasi: http://127.0.0.1:47822/u/g/<token> -> kayitli dosyayi sun
        Try
            Dim segs0 As String() = ctx.Request.Url.Segments
            If segs0 IsNot Nothing AndAlso segs0.Length >= 4 AndAlso segs0(1) = "u/" AndAlso segs0(2) = "g/" Then
                If ctx.Request.HttpMethod <> "GET" Then
                    ctx.Response.StatusCode = 405
                    YaziYaz(ctx, "Desteklenmiyor.")
                    Return
                End If
                GoruntuleVer(ctx, segs0(segs0.Length - 1).Trim("/"c))
                Return
            End If
        Catch
        End Try
        If Not JetonGecerliMi(ctx) Then
            ctx.Response.StatusCode = 404
            YaziYaz(ctx, "Bulunamadi.")
            Return
        End If
        If ctx.Request.HttpMethod = "GET" Then
            ctx.Response.StatusCode = 200
            YaziYaz(ctx, YuklemeSayfasi(SunucuIp(ctx)), "text/html; charset=utf-8")
            Return
        End If
        If ctx.Request.HttpMethod <> "POST" Then
            ctx.Response.StatusCode = 405
            YaziYaz(ctx, "Desteklenmiyor.")
            Return
        End If
        If Not KilitliMi() Then
            ctx.Response.StatusCode = 403
            YaziYaz(ctx, "Tahta kilitli degil; dosya gondermek icin once kilitleyin.", "text/html; charset=utf-8")
            Return
        End If
        DosyaAl(ctx)
    End Sub

    Private Sub YaziYaz(ctx As HttpListenerContext, metin As String, Optional tur As String = "text/plain; charset=utf-8")
        Try
            Dim b As Byte() = Encoding.UTF8.GetBytes(metin)
            ctx.Response.ContentType = tur
            ctx.Response.ContentLength64 = b.Length
            ctx.Response.OutputStream.Write(b, 0, b.Length)
        Catch
        End Try
    End Sub

    ' Istegin geldigi yerel adres = telefonun baglandigi tahta IP'si.
    Private Function SunucuIp(ctx As HttpListenerContext) As String
        Try
            Dim ep As Net.IPEndPoint = TryCast(ctx.Request.LocalEndPoint, Net.IPEndPoint)
            If ep IsNot Nothing AndAlso ep.Address IsNot Nothing Then
                Dim adr As Net.IPAddress = ep.Address
                If adr.AddressFamily = Net.Sockets.AddressFamily.InterNetworkV6 AndAlso adr.IsIPv4MappedToIPv6 Then
                    adr = adr.MapToIPv4()
                End If
                Return adr.ToString()
            End If
        Catch
        End Try
        Return ""
    End Function

    Private Function YuklemeSayfasi(ipYazi As String) As String
        Dim ipHtml As String = ""
        If Not String.IsNullOrWhiteSpace(ipYazi) Then
            ipHtml = "<div class='ip'>🖥 Tahta IP: " & System.Net.WebUtility.HtmlEncode(ipYazi) & "</div>"
        End If
        ' Bu oturumda gonderilenler (liste + tekrar kontrolu icin).
        Dim adlarJson As String = "[]"
        Try
            adlarJson = System.Text.Json.JsonSerializer.Serialize(AlinanAdlarListesi())
        Catch
        End Try
        Return "<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'>" &
            "<meta name='viewport' content='width=device-width, initial-scale=1, viewport-fit=cover'>" &
            "<meta name='theme-color' content='#0f172a'>" &
            "<title>Tahtaya Dosya Gönder</title>" &
            "<style>" &
            ":root{--card:rgba(30,41,59,.72);--txt:#e2e8f0;--muted:#94a3b8;--ok:#22c55e;}" &
            "*{box-sizing:border-box}" &
            "body{margin:0;min-height:100vh;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;" &
            "color:var(--txt);background:radial-gradient(1200px 600px at 50% -10%,#1d4ed8 0%,transparent 55%),linear-gradient(160deg,#0f172a,#1e293b);" &
            "display:flex;flex-direction:column;align-items:center;justify-content:center;padding:20px 18px 64px;position:relative}" &
            ".kutu{width:100%;max-width:480px;background:var(--card);border:1px solid rgba(148,163,184,.18);border-radius:20px;" &
            "padding:26px 22px;box-shadow:0 20px 50px rgba(0,0,0,.45);text-align:center;-webkit-backdrop-filter:blur(10px);backdrop-filter:blur(10px)}" &
            ".logo{width:56px;height:56px;border-radius:16px;margin:0 auto 14px;display:flex;align-items:center;justify-content:center;" &
            "background:linear-gradient(135deg,#22c55e,#0ea5e9);font-size:28px;box-shadow:0 8px 24px rgba(34,197,94,.35)}" &
            "h1{font-size:20px;margin:0 0 6px;font-weight:700}" &
            ".alt{color:var(--muted);font-size:14px;margin:0 0 14px}" &
            ".ip{display:inline-block;margin:0 0 16px;background:rgba(148,163,184,.15);border:1px solid rgba(148,163,184,.25);" &
            "border-radius:999px;padding:6px 14px;font-size:13px;color:var(--txt);font-family:ui-monospace,Consolas,monospace}" &
            ".drop{display:block;border:2px dashed rgba(148,163,184,.4);border-radius:14px;padding:24px 14px;transition:.2s;cursor:pointer;margin-bottom:16px}" &
            ".drop:hover,.drop.aktif{border-color:var(--ok);background:rgba(34,197,94,.08)}" &
            ".drop b{display:block;font-size:15px;margin-bottom:4px;word-break:break-all}" &
            ".drop span{color:var(--muted);font-size:12.5px}" &
            "input[type=file]{display:none}" &
            "button{width:100%;border:0;border-radius:12px;padding:15px;font-size:16px;font-weight:700;color:#04210f;" &
            "background:linear-gradient(135deg,#34d399,#22c55e);cursor:pointer;transition:.15s;box-shadow:0 10px 24px rgba(34,197,94,.3)}" &
            "button:active{transform:translateY(1px)}button[disabled]{opacity:.55;cursor:not-allowed;box-shadow:none}" &
            "#bar{width:100%;background:rgba(148,163,184,.2);border-radius:10px;margin-top:16px;height:12px;overflow:hidden;display:none}" &
            "#dolgu{height:100%;width:0%;background:linear-gradient(90deg,#34d399,#0ea5e9);border-radius:10px;transition:width .15s}" &
            "#yuzde{margin-top:8px;font-size:13px;color:var(--muted)}" &
            "#sonuc{margin-top:14px;font-size:14px;font-weight:600}" &
            ".uyari{margin-top:14px;background:rgba(234,179,8,.12);border:1px solid rgba(234,179,8,.35);color:#fde68a;border-radius:12px;padding:11px 13px;font-size:12.5px;line-height:1.4}" &
            ".gonderilen{display:none;margin-top:16px;text-align:left;background:rgba(148,163,184,.08);border:1px solid rgba(148,163,184,.18);border-radius:14px;padding:12px 14px}" &
            ".gk-baslik{font-size:12px;color:var(--muted);margin-bottom:6px;text-transform:uppercase;letter-spacing:.5px}" &
            ".gonderilen ul{margin:0;padding:0;list-style:none}" &
            ".gonderilen li{font-size:14px;padding:7px 0 7px 22px;position:relative;border-top:1px solid rgba(148,163,184,.12);word-break:break-all;color:var(--txt)}" &
            ".gonderilen li:first-child{border-top:0}" &
            ".gonderilen li:before{content:'✓';position:absolute;left:0;color:var(--ok);font-weight:700}" &
            "footer{position:absolute;bottom:14px;left:0;right:0;text-align:center;color:#64748b;font-size:11px;letter-spacing:.2px}" &
            "</style></head>" &
            "<body><div class='kutu'>" &
            "<div class='logo'>📤</div>" &
            "<h1>Tahtaya Dosya Gönder</h1>" &
            "<p class='alt'>Telefondan tahtaya kolayca dosya aktarın</p>" &
            ipHtml &
            "<label class='drop' id='drop' for='d'><b>📎 Dosya seçmek için dokunun</b><span>JPG · PNG · PDF · MP4 · MOV · WebM</span></label>" &
            "<input type='file' id='d' accept='.jpg,.jpeg,.png,.pdf,.mp4,.mov,.webm'>" &
            "<button id='btn' onclick='gonder()'>Gönder</button>" &
            "<div id='bar'><div id='dolgu'></div></div><div id='yuzde'></div><div id='sonuc'></div>" &
            "<div class='uyari'>⚠️ Gönderim bitene kadar telefon ekranını kapatmayın.</div>" &
            "<div id='gonderilenKutu' class='gonderilen'><div class='gk-baslik'>Bu oturumda gönderilenler</div><ul id='gonderilenListe'></ul></div>" &
            "</div><footer>© 2026 Osman TOSUN</footer>" &
            "<script>var kilit=null;" &
            "try{if(navigator.wakeLock){navigator.wakeLock.request('screen').then(function(l){kilit=l;}).catch(function(){});}}catch(e){}" &
            "var d=document.getElementById('d'),drop=document.getElementById('drop'),btn=document.getElementById('btn'),gonderilenler=" & adlarJson & ";" &
            "function listeyeEkle(ad,enUst){var l=document.getElementById('gonderilenListe');if(!l)return;var li=document.createElement('li');li.textContent=ad;if(enUst){l.insertBefore(li,l.firstChild);}else{l.appendChild(li);}document.getElementById('gonderilenKutu').style.display='block';}" &
            "function secimiSifirla(){try{drop.querySelector('b').innerText='📎 Dosya seçmek için dokunun';d.value='';document.getElementById('bar').style.display='none';document.getElementById('dolgu').style.width='0%';document.getElementById('yuzde').innerText='';}catch(e){}}" &
            "for(var gi=0;gi<gonderilenler.length;gi++){listeyeEkle(gonderilenler[gi],false);}" &
            "d.addEventListener('change',function(){if(d.files[0]){drop.querySelector('b').innerText='📎 '+d.files[0].name;}});" &
            "['dragenter','dragover'].forEach(function(ev){drop.addEventListener(ev,function(e){e.preventDefault();drop.classList.add('aktif');});});" &
            "['dragleave','drop'].forEach(function(ev){drop.addEventListener(ev,function(e){e.preventDefault();drop.classList.remove('aktif');});});" &
            "drop.addEventListener('drop',function(e){if(e.dataTransfer.files.length){d.files=e.dataTransfer.files;d.dispatchEvent(new Event('change'));}});" &
            "function gonder(){var f=d.files[0];" &
            "if(!f){document.getElementById('sonuc').innerText='Önce bir dosya seçin.';return;}" &
            "if(gonderilenler.indexOf(f.name)>=0){document.getElementById('sonuc').innerText='Bu dosya zaten gönderildi: '+f.name;return;}" &
            "var buyuk='0';" &
            "if(f.size>100*1024*1024){if(!confirm('Bu dosya 100 MB üzerinde ('+Math.round(f.size/1048576)+' MB). Yükleme uzun sürebilir. Devam edilsin mi?')){return;}buyuk='1';}" &
            "btn.disabled=true;btn.innerText='Gönderiliyor...';" &
            "var x=new XMLHttpRequest();x.open('POST','',true);" &
            "x.upload.onprogress=function(e){if(e.lengthComputable){var p=Math.round(e.loaded*100/e.total);" &
            "document.getElementById('bar').style.display='block';" &
            "document.getElementById('dolgu').style.width=p+'%';" &
            "document.getElementById('yuzde').innerText='%'+p;}};" &
            "x.onload=function(){try{if(kilit){kilit.release();}}catch(e){}var r=x.responseText;document.getElementById('sonuc').innerText=r;if(x.status>=200&&x.status<300){gonderilenler.push(f.name);listeyeEkle(f.name,true);secimiSifirla();}btn.disabled=false;btn.innerText='Gönder';};" &
            "x.onerror=function(){try{if(kilit){kilit.release();}}catch(e){}document.getElementById('sonuc').innerText='Gönderim başarısız oldu.';btn.disabled=false;btn.innerText='Gönder';};" &
            "var fd=new FormData();fd.append('buyuk',buyuk);fd.append('dosya',f);x.send(fd);}</script>" &
            "</body></html>"
    End Function

    Private Sub DosyaAl(ctx As HttpListenerContext)
        Try
            Dim icerikTuru As String = If(ctx.Request.ContentType, "")
            Dim bnd As Integer = icerikTuru.IndexOf("boundary=", StringComparison.OrdinalIgnoreCase)
            If bnd < 0 Then
                ctx.Response.StatusCode = 400
                YaziYaz(ctx, "Hatali yukleme.")
                RaiseEvent YuklemeHata("Hatali yukleme (boundary yok).")
                Return
            End If
            Dim sinir As String = "--" & icerikTuru.Substring(bnd + 9).Trim().Trim(""""c)
            If ctx.Request.ContentLength64 <= 0 OrElse ctx.Request.ContentLength64 > AZAMI_MUTLAK + 2 * 1024 * 1024 Then
                ctx.Response.StatusCode = 413
                YaziYaz(ctx, "Dosya cok buyuk (en fazla 450MB).")
                RaiseEvent YuklemeHata("Dosya cok buyuk.")
                Return
            End If
            Dim toplam As Long = ctx.Request.ContentLength64
            Dim ms As New MemoryStream(CInt(Math.Min(toplam, Integer.MaxValue)))
            Dim alinan As Long = 0
            Try
                Dim tampon(65535) As Byte
                Dim okunan As Integer
                RaiseEvent YuklemeBasladi("dosya", toplam)
                While True
                    okunan = ctx.Request.InputStream.Read(tampon, 0, tampon.Length)
                    If okunan <= 0 Then Exit While
                    alinan += okunan
                    If alinan > AZAMI_MUTLAK + 2 * 1024 * 1024 Then
                        ctx.Response.StatusCode = 413
                        YaziYaz(ctx, "Dosya cok buyuk (en fazla 450MB).")
                        RaiseEvent YuklemeHata("Dosya cok buyuk.")
                        Return
                    End If
                    ms.Write(tampon, 0, okunan)
                    RaiseEvent YuklemeIlerleme(alinan, toplam)
                End While
                ' Istemci baglantiyi yarida kesti mi? Eksik veriyi kaydetmeyelim.
                If alinan < toplam Then
                    RaiseEvent YuklemeHata("Baglanti kesildi: " & alinan & "/" & toplam & " bayt alindi.")
                    ctx.Response.StatusCode = 400
                    YaziYaz(ctx, "Gönderim yarıda kesildi. Lütfen tekrar deneyin.")
                    Return
                End If
                Dim veri As Byte() = ms.ToArray()
                ParcayiCoz(ctx, veri, sinir)
            Finally
                Try
                    ms.Dispose()
                Catch
                End Try
            End Try
        Catch ex As Exception
            RaiseEvent YuklemeHata("Alim hatasi: " & ex.Message)
            Try
                ctx.Response.StatusCode = 400
                YaziYaz(ctx, "Gönderim yarıda kesildi. Lütfen tekrar deneyin.")
            Catch
            End Try
        End Try
    End Sub

    Private Sub ParcayiCoz(ctx As HttpListenerContext, veri As Byte(), sinir As String)
        Try
            Dim sinirBayt As Byte() = Encoding.ASCII.GetBytes(sinir)
            Dim crlf2 As Byte() = Encoding.ASCII.GetBytes(vbCrLf & vbCrLf)
            ' Cok parcali form-data: filename iceren parcayi bul (buyuk onay parcasi atlanir).
            Dim sinirKonumlar As New List(Of Integer)
            Dim poz As Integer = 0
            While True
                Dim k As Integer = Ara(veri, sinirBayt, poz)
                If k < 0 Then Exit While
                sinirKonumlar.Add(k)
                poz = k + sinirBayt.Length
            End While

            Dim baslik As String = ""
            Dim govdeBas As Integer = -1
            Dim govdeSon As Integer = -1
            For i As Integer = 0 To sinirKonumlar.Count - 1
                Dim partStart As Integer = sinirKonumlar(i) + sinirBayt.Length
                If partStart + 2 <= veri.Length AndAlso veri(partStart) = 13 AndAlso veri(partStart + 1) = 10 Then partStart += 2
                Dim hdrEnd As Integer = Ara(veri, crlf2, partStart)
                If hdrEnd < 0 Then Continue For
                Dim h As String = Encoding.UTF8.GetString(veri, partStart, hdrEnd - partStart)
                If h.IndexOf("filename", StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
                baslik = h
                govdeBas = hdrEnd + 4
                Dim nextBoundary As Integer
                If i + 1 < sinirKonumlar.Count Then
                    nextBoundary = sinirKonumlar(i + 1)
                Else
                    nextBoundary = veri.Length
                End If
                govdeSon = nextBoundary
                If govdeSon >= 2 AndAlso veri(govdeSon - 2) = 13 AndAlso veri(govdeSon - 1) = 10 Then govdeSon -= 2
                Exit For
            Next

            ' Fallback: tek parca (filename ilk partta)
            If govdeBas < 0 Then
                Dim bas As Integer = Ara(veri, crlf2, 0)
                If bas < 0 Then
                    ctx.Response.StatusCode = 400
                    YaziYaz(ctx, "Hatali yukleme.")
                    RaiseEvent YuklemeHata("Hatali yukleme.")
                    Return
                End If
                baslik = Encoding.UTF8.GetString(veri, 0, bas)
                govdeBas = bas + 4
                Dim son As Integer = AraSon(veri, sinirBayt)
                If son < 0 OrElse son <= govdeBas Then
                    ctx.Response.StatusCode = 400
                    YaziYaz(ctx, "Hatali yukleme.")
                    RaiseEvent YuklemeHata("Hatali yukleme.")
                    Return
                End If
                govdeSon = son
                If govdeSon >= 2 AndAlso veri(govdeSon - 2) = 13 AndAlso veri(govdeSon - 1) = 10 Then govdeSon -= 2
            End If

            Dim ad As String = ""
            Dim idxFn As Integer = baslik.IndexOf("filename", StringComparison.OrdinalIgnoreCase)
            If idxFn >= 0 Then
                Dim eq As Integer = baslik.IndexOf("="c, idxFn)
                If eq >= 0 Then
                    Dim anahtar As String = baslik.Substring(idxFn, eq - idxFn).Trim().ToLowerInvariant()
                    Dim deger As String = baslik.Substring(eq + 1).Trim()
                    If anahtar = "filename*" Then
                        Dim t1 As Integer = deger.IndexOf("'"c)
                        If t1 >= 0 Then
                            Dim t2 As Integer = deger.IndexOf("'"c, t1 + 1)
                            If t2 >= 0 Then deger = deger.Substring(t2 + 1)
                        End If
                        Try
                            ad = Uri.UnescapeDataString(deger.Trim().Trim(""""c))
                        Catch
                            ad = deger.Trim().Trim(""""c)
                        End Try
                    Else
                        If deger.StartsWith("""") Then
                            Dim endq As Integer = deger.IndexOf("""", 1)
                            If endq > 0 Then ad = deger.Substring(1, endq - 1)
                        Else
                            Dim endIdx As Integer = deger.IndexOf(";"c)
                            If endIdx < 0 Then endIdx = deger.Length
                            Dim endNl As Integer = deger.IndexOfAny({vbCr, vbLf})
                            If endNl >= 0 AndAlso endNl < endIdx Then endIdx = endNl
                            ad = deger.Substring(0, endIdx).Trim()
                        End If
                    End If
                End If
            End If
            If String.IsNullOrWhiteSpace(ad) Then
                ctx.Response.StatusCode = 400
                YaziYaz(ctx, "Dosya adi alinamadi.")
                RaiseEvent YuklemeHata("Dosya adi alinamadi. Baslik: " & baslik.Replace(vbCrLf, " | ").Replace(vbTab, " ").Substring(0, Math.Min(200, baslik.Length)))
                Return
            End If
            ad = ad.Replace("\", "/")
            If ad.Contains("/") Then ad = ad.Substring(ad.LastIndexOf("/") + 1)
            ad = GuvenliAd(ad)
            Dim uzanti As String = Path.GetExtension(ad).ToLowerInvariant()
            If uzanti <> ".jpg" AndAlso uzanti <> ".jpeg" AndAlso uzanti <> ".png" AndAlso uzanti <> ".pdf" AndAlso uzanti <> ".mp4" AndAlso uzanti <> ".mov" AndAlso uzanti <> ".webm" Then
                ctx.Response.StatusCode = 415
                YaziYaz(ctx, "Yalnizca JPG, PNG, PDF veya video (MP4/MOV/WebM) gonderilebilir.")
                RaiseEvent YuklemeHata("Desteklenmeyen dosya turu.")
                Return
            End If
            Dim boy As Integer = govdeSon - govdeBas
            Dim tur0 As String = TurBul(uzanti)
            Dim ustSinir As Long = AzamiBoyut(uzanti)
            Dim buyukOnay As Boolean = BuyukOnayVar(veri)
            If boy <= 0 OrElse CLng(boy) > AZAMI_MUTLAK Then
                ctx.Response.StatusCode = 413
                YaziYaz(ctx, "Dosya cok buyuk (en fazla 450MB).")
                RaiseEvent YuklemeHata("Dosya cok buyuk.")
                Return
            ElseIf CLng(boy) > ustSinir AndAlso Not buyukOnay Then
                ctx.Response.StatusCode = 413
                If tur0 = "video" Then
                    YaziYaz(ctx, "100MB uzeri video icin telefonda buyuk dosya onayi gerekli. Lutfen onaylayip tekrar gonderin.", "text/html; charset=utf-8")
                Else
                    YaziYaz(ctx, "100MB uzeri dosya icin telefonda buyuk dosya onayi gerekli. Lutfen onaylayip tekrar gonderin.", "text/html; charset=utf-8")
                End If
                RaiseEvent YuklemeHata("Buyuk dosya onayi gerekli.")
                Return
            End If
            Dim dosya As Byte() = New Byte(boy - 1) {}
            Buffer.BlockCopy(veri, govdeBas, dosya, 0, boy)
            If Not SihirDogruMu(dosya, uzanti) Then
                ctx.Response.StatusCode = 415
                YaziYaz(ctx, "Dosya icerigi uzantiyla uyusmuyor.")
                RaiseEvent YuklemeHata("Dosya icerigi uzantiyla uyusmuyor.")
                Return
            End If
            ' Ayni isim bu kilit oturumunda basariyla alindiysa tekrar gönderilemez.
            ' (Gonderim basarisiz olduysa kayit yoktur, ayni isim yine gönderilebilir.)
            If AdZatenAlindiMi(ad) Then
                ctx.Response.StatusCode = 409
                YaziYaz(ctx, "Bu dosya zaten gönderildi: " & ad & ". Aynı dosyayı tekrar göndermenize gerek yok.", "text/html; charset=utf-8")
                ' Tahtada uyari kutusu cikmasin; yalnizca logla.
                AgGuncelleme.HataKaydet("E423", "ayni isim tekrar gonderildi (reddedildi): " & ad)
                Return
            End If
            Dim hedefKlasor As String = BelgelerKlasoru()
            Try
                Directory.CreateDirectory(hedefKlasor)
            Catch
            End Try
            Dim yol As String = BenzersizYol(hedefKlasor, ad)
            File.WriteAllBytes(yol, dosya)
            Dim tur As String = TurBul(uzanti)
            RaiseEvent YuklemeBitti(yol, ad, tur)
            AdKaydet(ad)
            ctx.Response.StatusCode = 200
            YaziYaz(ctx, "Dosya alindi ve belgelere kaydedildi: " & ad & " (" & (boy \ 1024) & " KB).", "text/html; charset=utf-8")
        Catch ex As Exception
            RaiseEvent YuklemeHata("Cozumleme hatasi: " & ex.Message)
            Try
                ctx.Response.StatusCode = 500
                YaziYaz(ctx, "Cozumleme hatasi.")
            Catch
            End Try
        End Try
    End Sub

    Private Function Ara(veri As Byte(), parca As Byte(), baslangic As Integer) As Integer
        Try
            For i As Integer = baslangic To veri.Length - parca.Length
                Dim eslesti As Boolean = True
                For j As Integer = 0 To parca.Length - 1
                    If veri(i + j) <> parca(j) Then
                        eslesti = False
                        Exit For
                    End If
                Next
                If eslesti Then Return i
            Next
        Catch
        End Try
        Return -1
    End Function

    Private Function AraSon(veri As Byte(), parca As Byte()) As Integer
        Try
            For i As Integer = veri.Length - parca.Length To 0 Step -1
                Dim eslesti As Boolean = True
                For j As Integer = 0 To parca.Length - 1
                    If veri(i + j) <> parca(j) Then
                        eslesti = False
                        Exit For
                    End If
                Next
                If eslesti Then Return i
            Next
        Catch
        End Try
        Return -1
    End Function

    Private Function GuvenliAd(ad As String) As String
        Try
            Dim sb As New StringBuilder()
            For Each ch As Char In ad.Trim()
                If Char.IsLetterOrDigit(ch) OrElse ch = "."c OrElse ch = "-"c OrElse ch = "_"c OrElse ch = " "c Then sb.Append(ch)
            Next
            Dim s As String = sb.ToString().Trim().Trim("."c)
            If s = "" Then s = "dosya"
            If s.Length > 80 Then s = s.Substring(s.Length - 80)
            Return s
        Catch
            Return "dosya"
        End Try
    End Function

    Public Function BenzersizYol(klasor As String, ad As String) As String
        Try
            Dim yol As String = Path.Combine(klasor, ad)
            If Not File.Exists(yol) Then Return yol
            Dim govde As String = Path.GetFileNameWithoutExtension(ad)
            Dim uz As String = Path.GetExtension(ad)
            Dim i As Integer = 2
            While True
                yol = Path.Combine(klasor, govde & " (" & i & ")" & uz)
                If Not File.Exists(yol) Then Return yol
                i += 1
                If i > 999 Then Return Path.Combine(klasor, Guid.NewGuid().ToString("N") & uz)
            End While
        Catch
            Return Path.Combine(klasor, Guid.NewGuid().ToString("N") & ".bin")
        End Try
    End Function

    Private Function SihirDogruMu(dosya As Byte(), uzanti As String) As Boolean
        Try
            If dosya Is Nothing OrElse dosya.Length < 12 Then Return False
            If uzanti = ".jpg" OrElse uzanti = ".jpeg" Then
                Return dosya(0) = &HFF AndAlso dosya(1) = &HD8
            ElseIf uzanti = ".png" Then
                Return dosya(0) = &H89 AndAlso dosya(1) = &H50 AndAlso dosya(2) = &H4E AndAlso dosya(3) = &H47
            ElseIf uzanti = ".pdf" Then
                Return dosya(0) = AscW("%"c) AndAlso dosya(1) = AscW("P"c) AndAlso dosya(2) = AscW("D"c) AndAlso dosya(3) = AscW("F"c)
            ElseIf uzanti = ".mp4" OrElse uzanti = ".mov" Then
                Return dosya(4) = AscW("f"c) AndAlso dosya(5) = AscW("t"c) AndAlso dosya(6) = AscW("y"c) AndAlso dosya(7) = AscW("p"c)
            ElseIf uzanti = ".webm" Then
                Return dosya(0) = &H1A AndAlso dosya(1) = &H45 AndAlso dosya(2) = &HDF AndAlso dosya(3) = &HA3
            End If
        Catch
        End Try
        Return False
    End Function
End Module
