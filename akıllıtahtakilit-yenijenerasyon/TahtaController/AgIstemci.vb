' =========================================================================
' AgIstemci.vb - Tahta guncelleme protokol istemcisi (push gonderici tarafi)
' AgGuncelleme.vb'deki tahta dinleyiciyle eslesir: ping/begin/chunk/end/abort,
' HMAC-SHA256(TotpSecret) imza + 48KB parcalar. Ayrica alt-ag taramasi.
' =========================================================================
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Net.NetworkInformation
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json

Module AgIstemci
    Public Const VARSAYILAN_PORT As Integer = 47820
    Public Const AJAN_PORT As Integer = 47821
    Private Const PARCA As Integer = 48 * 1024

    Public Class GuncellemePaketi
        Public Property Surum As String
        Public Property Zip As Byte()
        Public Property Sha As String
    End Class

    Public Class TahtaBilgi
        Public Property Ad As String
        Public Property Ip As String
        Public Property OzelAd As String = ""
        Public Property Surum As String = "?"
        Public Property Model As String = ""
        Public Property Panel As String = ""
        Public Property Touch As String = ""
        Public Property Kilit As String = "?"
        Public Property SonHata As String = ""
        Public Property Ajan As String = "?"
        Public Property Durum As String = ""
    End Class

    Public Function Base32Coz(s As String) As Byte()
        Const ALPH As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        Dim clean As String = s.Trim().Replace(" ", "").ToUpperInvariant().TrimEnd("="c)
        Dim out As New List(Of Byte)()
        Dim bits As Integer = 0, val As Integer = 0
        For Each ch As Char In clean
            Dim idx As Integer = ALPH.IndexOf(ch)
            If idx < 0 Then Throw New FormatException("Base32 disi karakter")
            val = (val << 5) Or idx
            bits += 5
            If bits >= 8 Then
                bits -= 8
                out.Add(CByte((val >> bits) And &HFF))
            End If
        Next
        Return out.ToArray()
    End Function

    Public Function HmacHex(sec As Byte(), veri As String) As String
        Using h As New HMACSHA1(sec)
            Return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(veri))).Replace("-", "")
        End Using
    End Function

    Public Function Base32Kodla(data As Byte()) As String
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

    ' 20 bayt (160 bit) rastgele anahtar -> 32 karakter Base32.
    Public Function YeniSecretUret() As String
        Dim b(19) As Byte
        Using rng As RandomNumberGenerator = RandomNumberGenerator.Create()
            rng.GetBytes(b)
        End Using
        Return Base32Kodla(b)
    End Function

    Public Function ShaHex(b As Byte()) As String
        Using s As SHA256 = SHA256.Create()
            Return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "")
        End Using
    End Function

    Public Function SurumKarsilastir(a As String, b As String) As Integer
        Try
            Dim va As New Version(a.Trim().TrimStart("v"c, "V"c))
            Dim vb As New Version(b.Trim().TrimStart("v"c, "V"c))
            Return va.CompareTo(vb)
        Catch
            Return 0
        End Try
    End Function

    Private Async Function SatirOku(rd As StreamReader, ct As Threading.CancellationToken) As Task(Of String)
        Dim t As Task(Of String) = rd.ReadLineAsync()
        Dim bitir As Task = Task.Delay(30000, ct)
        Dim ilk As Task = Await Task.WhenAny(t, bitir)
        If ilk IsNot t Then Throw New TimeoutException("Tahta yanit vermedi (30sn)")
        Return Await t
    End Function

    Private Function YanitOkuEx(json As String) As (ok As Boolean, msg As String, model As String, panel As String, touch As String)
        Try
            Using d As JsonDocument = JsonDocument.Parse(json)
                Dim r As JsonElement = d.RootElement
                Dim mdl As String = "", pnl As String = "", tch As String = ""
                Try : mdl = r.GetProperty("model").GetString() : Catch : End Try
                Try : pnl = r.GetProperty("panel").GetString() : Catch : End Try
                Try : tch = r.GetProperty("touch").GetString() : Catch : End Try
                Return (r.GetProperty("ok").GetBoolean(), r.GetProperty("msg").GetString(), If(mdl, ""), If(pnl, ""), If(tch, ""))
            End Using
        Catch
            Return (False, "Bozuk yanit", "", "", "")
        End Try
    End Function

    Private Function YanitOku(json As String) As (ok As Boolean, msg As String)
        Dim r = YanitOkuEx(json)
        Return (r.ok, r.msg)
    End Function

    Private Async Function KomutAsync(ip As String, port As Integer, json As String) As Task(Of (ok As Boolean, msg As String))
        Dim c As New TcpClient()
        Try
            Dim baglan As Task = c.ConnectAsync(ip, port)
            If Await Task.WhenAny(baglan, Task.Delay(8000)) IsNot baglan Then Return (False, "Baglanamadi")
            Await baglan
            Using s As NetworkStream = c.GetStream()
                Using wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True},
                      rd As New StreamReader(s, Encoding.UTF8)
                    Await wr.WriteLineAsync(json)
                    Dim ln As String = Await SatirOku(rd, Threading.CancellationToken.None)
                    If ln Is Nothing Then Return (False, "Yanitsiz")
                    Return YanitOku(ln)
                End Using
            End Using
        Catch ex As Exception
            Return (False, ex.Message)
        Finally
            Try
                c.Close()
            Catch
            End Try
        End Try
    End Function

    Public Async Function DurumAsync(ip As String, port As Integer) As Task(Of (ok As Boolean, msg As String))
        Return Await KomutAsync(ip, port, "{""cmd"":""status""}")
    End Function

    Public Async Function AjanPingAsync(ip As String) As Task(Of (ok As Boolean, msg As String))
        Return Await KomutAsync(ip, AJAN_PORT, "{""cmd"":""ping""}")
    End Function

    Public Async Function KilitKomutAsync(ip As String, port As Integer, sec As Byte(), kilitle As Boolean) As Task(Of (ok As Boolean, msg As String))
        Dim islem As String = If(kilitle, "lock", "unlock")
        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        Dim auth As String = HmacHex(sec, islem & "|" & ts)
        Dim json As String = JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"cmd", islem}, {"ts", ts}, {"auth", auth}})
        Return Await KomutAsync(ip, port, json)
    End Function

    Public Async Function DuyuruAsync(ip As String, port As Integer, sec As Byte(), metin As String, sureDk As Integer, gorselB64 As String, gorselAd As String, gorselSha As String, mod_ As String) As Task(Of (ok As Boolean, msg As String))
        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        Dim auth As String = HmacHex(sec, "duyuru|" & metin & "|" & sureDk & "|" & gorselSha & "|" & mod_ & "|" & ts)
        Dim json As String = JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"cmd", "duyuru"}, {"text", metin}, {"sureDk", sureDk}, {"gorsel", gorselB64}, {"gorselAd", gorselAd}, {"mod", mod_}, {"ts", ts}, {"auth", auth}})
        Return Await KomutAsync(ip, port, json)
    End Function

    Public Function Sha256Hex(veri As Byte()) As String
        If veri Is Nothing Then veri = New Byte() {}
        Using sh As SHA256 = SHA256.Create()
            Return BitConverter.ToString(sh.ComputeHash(veri)).Replace("-", "")
        End Using
    End Function

    Public Async Function LogOkuAsync(ip As String, port As Integer, sec As Byte(), limit As Integer) As Task(Of (ok As Boolean, msg As String, satirlar As List(Of String)))
        If limit <= 0 Then limit = 100
        If limit > 500 Then limit = 500
        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        Dim auth As String = HmacHex(sec, "logs|" & ts)
        Dim json As String = JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"cmd", "logs"}, {"ts", ts}, {"auth", auth}, {"limit", limit}})
        Dim c As New TcpClient()
        Try
            Dim baglan As Task = c.ConnectAsync(ip, port)
            If Await Task.WhenAny(baglan, Task.Delay(8000)) IsNot baglan Then Return (False, "Baglanamadi", New List(Of String)())
            Await baglan
            Using s As NetworkStream = c.GetStream()
                Using wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True},
                      rd As New StreamReader(s, Encoding.UTF8)
                    Await wr.WriteLineAsync(json)
                    Dim ln As String = Await SatirOku(rd, Threading.CancellationToken.None)
                    If ln Is Nothing Then Return (False, "Yanitsiz", New List(Of String)())
                    Try
                        Using d As JsonDocument = JsonDocument.Parse(ln)
                            Dim r As JsonElement = d.RootElement
                            Dim ok As Boolean = r.GetProperty("ok").GetBoolean()
                            Dim msg As String = r.GetProperty("msg").GetString()
                            Dim liste As New List(Of String)()
                            Dim data As JsonElement = Nothing
                            If r.TryGetProperty("data", data) AndAlso data.ValueKind = JsonValueKind.Array Then
                                For Each el As JsonElement In data.EnumerateArray()
                                    liste.Add(If(el.GetString(), ""))
                                Next
                            End If
                            Return (ok, msg, liste)
                        End Using
                    Catch
                        Return (False, "Bozuk yanit", New List(Of String)())
                    End Try
                End Using
            End Using
        Catch ex As Exception
            Return (False, ex.Message, New List(Of String)())
        Finally
            Try
                c.Close()
            Catch
            End Try
        End Try
    End Function

    Public Async Function LogTemizleAsync(ip As String, port As Integer, sec As Byte()) As Task(Of (ok As Boolean, msg As String))
        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        Dim auth As String = HmacHex(sec, "clearlogs|" & ts)
        Dim json As String = JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"cmd", "clearlogs"}, {"ts", ts}, {"auth", auth}})
        Return Await KomutAsync(ip, port, json)
    End Function

    ' Yeni okul secret'ini tahtaya gonderir. Imza MEVCUT anahtarla (sec) uretilir;
    ' tahta once imzayi dogrular, sonra yeni anahtari kaydeder.
    Public Async Function SecretGonderAsync(ip As String, port As Integer, sec As Byte(), yeniBase32 As String) As Task(Of (ok As Boolean, msg As String))
        Dim yeni As String = yeniBase32.Trim().Replace(" ", "").ToUpperInvariant()
        Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        Dim auth As String = HmacHex(sec, "secret|" & yeni & "|" & ts)
        Dim json As String = JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
            {"cmd", "secret"}, {"newSecret", yeni}, {"ts", ts}, {"auth", auth}})
        Return Await KomutAsync(ip, port, json)
    End Function

    Public Async Function PingAsync(ip As String, port As Integer) As Task(Of (ok As Boolean, msg As String, model As String, panel As String, touch As String))
        Dim c As New TcpClient()
        Try
            Dim baglan As Task = c.ConnectAsync(ip, port)
            If Await Task.WhenAny(baglan, Task.Delay(4000)) IsNot baglan Then Return (False, "Baglanamadi", "", "", "")
            Await baglan
            Using s As NetworkStream = c.GetStream()
                Using wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True},
                      rd As New StreamReader(s, Encoding.UTF8)
                    Await wr.WriteLineAsync("{""cmd"":""ping""}")
                    Dim ln As String = Await SatirOku(rd, Threading.CancellationToken.None)
                    If ln Is Nothing Then Return (False, "Yanitsiz", "", "", "")
                    Return YanitOkuEx(ln)
                End Using
            End Using
        Catch ex As Exception
            Return (False, ex.Message, "", "", "")
        Finally
            Try
                c.Close()
            Catch
            End Try
        End Try
    End Function

    Public Async Function GonderAsync(ip As String, port As Integer, sec As Byte(), paket As GuncellemePaketi,
                                      ilerleme As IProgress(Of Integer),
                                      ct As Threading.CancellationToken) As Task(Of (ok As Boolean, msg As String))
        Dim c As New TcpClient()
        Try
            Dim baglan As Task = c.ConnectAsync(ip, port)
            If Await Task.WhenAny(baglan, Task.Delay(8000, ct)) IsNot baglan Then Return (False, "Baglanamadi")
            Await baglan
            Using s As NetworkStream = c.GetStream()
                Using wr As New StreamWriter(s, Encoding.UTF8) With {.AutoFlush = True},
                      rd As New StreamReader(s, Encoding.UTF8)
                    Dim ts As Long = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                    Dim auth As String = HmacHex(sec, paket.Surum & "|" & paket.Zip.Length & "|" & paket.Sha & "|" & ts)
                    Await wr.WriteLineAsync(JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
                        {"cmd", "begin"}, {"version", paket.Surum}, {"total", paket.Zip.Length},
                        {"sha", paket.Sha}, {"ts", ts}, {"auth", auth}}))
                    Dim b = YanitOku(Await SatirOku(rd, ct))
                    If Not b.ok Then Return (False, "BEGIN: " & b.msg)
                    If b.msg.StartsWith("Zaten guncel") Then Return (True, b.msg)
                    Dim i As Integer = 0, idx As Integer = 0
                    While i < paket.Zip.Length
                        ct.ThrowIfCancellationRequested()
                        Dim k As Integer = Math.Min(PARCA, paket.Zip.Length - i)
                        Dim b64 As String = Convert.ToBase64String(paket.Zip, i, k)
                        Await wr.WriteLineAsync(JsonSerializer.Serialize(New Dictionary(Of String, Object) From {
                            {"cmd", "chunk"}, {"index", idx}, {"base64", b64}}))
                        Dim r = YanitOku(Await SatirOku(rd, ct))
                        If Not r.ok Then Return (False, "CHUNK " & idx & ": " & r.msg)
                        i += k : idx += 1
                        ilerleme?.Report(CInt(CLng(i) * 100 \ paket.Zip.Length))
                    End While
                    Await wr.WriteLineAsync("{""cmd"":""end""}")
                    Dim e = YanitOku(Await SatirOku(rd, ct))
                    If e.ok Then Return (True, e.msg)
                    Return (False, "END: " & e.msg)
                End Using
            End Using
        Catch ex As Exception
            Return (False, ex.Message)
        Finally
            Try
                c.Close()
            Catch
            End Try
        End Try
    End Function

    ''' <summary>Yerel /24 alt aglarda 47820 portunu dinleyen tahtalari bulur.</summary>
    Public Async Function TaraAsync(ilerleme As IProgress(Of String),
                                    ct As Threading.CancellationToken) As Task(Of List(Of TahtaBilgi))
        Dim bulunan As New List(Of TahtaBilgi)()
        Dim aglar As New List(Of String)()
        Try
            For Each ni As NetworkInterface In NetworkInterface.GetAllNetworkInterfaces()
                If ni.OperationalStatus <> OperationalStatus.Up Then Continue For
                If ni.NetworkInterfaceType = NetworkInterfaceType.Loopback Then Continue For
                For Each ua As UnicastIPAddressInformation In ni.GetIPProperties().UnicastAddresses
                    If ua.Address.AddressFamily = Sockets.AddressFamily.InterNetwork Then
                        Dim b As Byte() = ua.Address.GetAddressBytes()
                        aglar.Add(b(0) & "." & b(1) & "." & b(2) & ".")
                    End If
                Next
            Next
        Catch
        End Try
        aglar = aglar.Distinct().ToList()
        Dim sem As New Threading.SemaphoreSlim(64)
        Dim isler As New List(Of Task)()
        Dim kilit As New Object()
        For Each ag As String In aglar
            For host As Integer = 1 To 254
                ct.ThrowIfCancellationRequested()
                Dim ip As String = ag & host
                Await sem.WaitAsync(ct)
                isler.Add(Task.Run(Async Function() As Task
                                       Try
                                           Using cc As New TcpClient()
                                               Dim bg As Task = cc.ConnectAsync(ip, VARSAYILAN_PORT)
                                               If Await Task.WhenAny(bg, Task.Delay(500, ct)) Is bg Then
                                                   Try
                                                       Await bg
                                                   Catch
                                                       Return
                                                   End Try
                                                   cc.Close()
                                                   Dim p = Await PingAsync(ip, VARSAYILAN_PORT)
                                                   Dim surum As String = If(p.ok, p.msg.TrimStart("v"c, "V"c), "?")
                                                   SyncLock kilit
                                                       bulunan.Add(New TahtaBilgi With {.Ad = "Tahta-" & ip, .Ip = ip, .Surum = surum, .Model = If(p.model, ""), .Panel = If(p.panel, ""), .Touch = If(p.touch, "")})
                                                   End SyncLock
                                                   ilerleme?.Report(ip)
                                               End If
                                           End Using
                                       Catch
                                       Finally
                                           sem.Release()
                                       End Try
                                   End Function, ct))
            Next
        Next
        Await Task.WhenAll(isler)
        Return bulunan.OrderBy(Function(x) x.Ip).ToList()
    End Function
End Module
