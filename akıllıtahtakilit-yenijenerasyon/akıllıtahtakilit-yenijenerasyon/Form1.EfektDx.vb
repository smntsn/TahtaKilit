' =========================================================================
' Form1.EfektDx.vb - DirectComposition + Direct2D hava efekti katmani.
' Ayri bir tiklama-gecirgen (WS_EX_TRANSPARENT) pencere GPU ile cizilir;
' baslatilamazsa mevcut GDI sprite yolu otomatik yedek olarak kalir.
' Vaat: Samsung tarzi sahne - suruklenen bulut katmanlari, gunes isinlari,
' derinlikli kar/yagmur, simsek. Hedef: 60fps'de dusuk CPU (GPU present).
' =========================================================================
Imports System.IO
Imports System.Runtime.InteropServices
Imports Vortice.Direct2D1
Imports Vortice.Direct3D11
Imports Vortice.DXGI
Imports Vortice.DirectComposition
Imports Vortice.Mathematics
Imports Vortice.DCommon
Imports System.Numerics

Partial Public Class Form1

    Private Delegate Function DxWndProcDelegate(hWnd As IntPtr, Msg As UInteger, wParam As IntPtr, lParam As IntPtr) As IntPtr

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure WNDCLASSEXW
        Public cbSize As Integer
        Public style As UInteger
        Public lpfnWndProc As IntPtr
        Public cbClsExtra As Integer
        Public cbWndExtra As Integer
        Public hInstance As IntPtr
        Public hIcon As IntPtr
        Public hCursor As IntPtr
        Public hbrBackground As IntPtr
        Public lpszMenuName As String
        Public lpszClassName As String
        Public hIconSm As IntPtr
    End Structure

    Private Declare Unicode Function RegisterClassExW Lib "user32.dll" (ByRef wc As WNDCLASSEXW) As UShort
    Private Declare Unicode Function CreateWindowExW Lib "user32.dll" (dwExStyle As UInteger, lpClassName As String, lpWindowName As String, dwStyle As UInteger, x As Integer, y As Integer, nWidth As Integer, nHeight As Integer, hWndParent As IntPtr, hMenu As IntPtr, hInstance As IntPtr, lpParam As IntPtr) As IntPtr
    Private Declare Unicode Function DefWindowProcW Lib "user32.dll" (hWnd As IntPtr, Msg As UInteger, wParam As IntPtr, lParam As IntPtr) As IntPtr
    Private Declare Unicode Function GetModuleHandleW Lib "kernel32.dll" (lpModuleName As String) As IntPtr
    Private Declare Function ShowWindow Lib "user32.dll" (hWnd As IntPtr, nCmdShow As Integer) As Boolean
    Private Declare Function DestroyWindow Lib "user32.dll" (hWnd As IntPtr) As Boolean

    Private _dxDenendi As Boolean = False
    Private _dxHazir As Boolean = False
    Private _dxZorlaWarp As Boolean = False
    Private _dxYenidenGerekli As Boolean = False
    Private _dxHwnd As IntPtr = IntPtr.Zero
    Private _dxProc As DxWndProcDelegate = Nothing
    Private _dxDevice As ID3D11Device = Nothing
    Private _dxContext11 As ID3D11DeviceContext = Nothing
    Private _dxFactory As ID2D1Factory1 = Nothing
    Private _dxD2DContext As ID2D1DeviceContext = Nothing
    Private _dxSwap As IDXGISwapChain1 = Nothing
    Private _dxDcomp As IDCompositionDevice = Nothing
    Private _dxFactory2 As IDXGIFactory2 = Nothing
    Private _dxVisual As IDCompositionVisual = Nothing
    Private _dxCompTarget As IDCompositionTarget = Nothing
    Private _dxBackIndex As Integer = 0
    Private _dxBeyazBrush As ID2D1SolidColorBrush = Nothing
    Private _dxKarBmp As ID2D1Bitmap1 = Nothing
    Private _dxYagmurBmp As ID2D1Bitmap1() = Nothing
    Private _dxGunesBmp As ID2D1Bitmap1 = Nothing
    Private _dxBulutBmp As ID2D1Bitmap1 = Nothing
    Private _bulutX1 As Single = 0
    Private _bulutX2 As Single = 300
    Private _dxAsama As String = ""

    Private Function DxWndProc(hWnd As IntPtr, Msg As UInteger, wParam As IntPtr, lParam As IntPtr) As IntPtr
        If Msg = &H5 Then
            _dxYenidenGerekli = True
            Return IntPtr.Zero
        End If
        If Msg = &HF Then Return IntPtr.Zero
        If Msg = &H14 Then Return New IntPtr(1)
        Return DefWindowProcW(hWnd, Msg, wParam, lParam)
    End Function

    Private Function DxHazirOlmayiDene() As Boolean
        If _dxDenendi Then Return _dxHazir
        _dxDenendi = True
        Try
            ' Guvenlik: DX yalnizca EfektDxAcik=1 ile acilir (VM'de reset/cokus riski gozlendi).
            If Convert.ToInt32(GetRegistrySetting("EfektDxKapali", 0)) = 1 OrElse
               Convert.ToInt32(GetRegistrySetting("EfektDxAcik", 0)) <> 1 Then
                AgGuncelleme.HataKaydet("E425", "DX registry ile kapali (EfektDxAcik=1 gerekli), GDI yolu aktif")
                Return False
            End If
        Catch
        End Try
        DxBaslat()
        Return _dxHazir
    End Function

    Private Sub DxBaslat()
        Try
            Dim bounds As Rectangle = Screen.PrimaryScreen.Bounds
            _dxProc = AddressOf DxWndProc
            Dim wc As New WNDCLASSEXW With {
                .cbSize = Marshal.SizeOf(Of WNDCLASSEXW)(),
                .style = &H20UI,
                .lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_dxProc),
                .hInstance = GetModuleHandleW(Nothing),
                .lpszClassName = "TahtaKilitEfektDx"}
            If RegisterClassExW(wc) = 0 AndAlso Marshal.GetLastWin32Error() <> 1410 Then
                AgGuncelleme.HataKaydet("E425", "DX sinif kaydi basarisiz, GDI yedege dusuldu")
                Return
            End If
            Const WS_EX_TRANSPARENT As UInteger = &H20UI
            Const WS_EX_LAYERED As UInteger = &H80000UI
            Const WS_EX_TOOLWINDOW As UInteger = &H80UI
            Const WS_EX_TOPMOST As UInteger = &H8UI
            Const WS_EX_NOACTIVATE As UInteger = &H8000000UI
            Const WS_EX_NOREDIRECTIONBITMAP As UInteger = &H200000UI
            _dxHwnd = CreateWindowExW(WS_EX_TRANSPARENT Or WS_EX_LAYERED Or WS_EX_TOOLWINDOW Or WS_EX_TOPMOST Or WS_EX_NOACTIVATE Or WS_EX_NOREDIRECTIONBITMAP,
                                      "TahtaKilitEfektDx", "", &H80000000UI,
                                      bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                                      Me.Handle, IntPtr.Zero, GetModuleHandleW(Nothing), IntPtr.Zero)
            If _dxHwnd = IntPtr.Zero Then
                AgGuncelleme.HataKaydet("E425", "DX overlay penceresi acilamadi, GDI yedege dusuldu")
                Return
            End If
            Dim ilkTur As Vortice.Direct3D.DriverType = If(_dxZorlaWarp, Vortice.Direct3D.DriverType.Warp, Vortice.Direct3D.DriverType.Hardware)
            Dim ikinciTur As Vortice.Direct3D.DriverType = If(_dxZorlaWarp, Vortice.Direct3D.DriverType.Hardware, Vortice.Direct3D.DriverType.Warp)
            Dim hr As SharpGen.Runtime.Result = D3D11.D3D11CreateDevice(IntPtr.Zero, ilkTur,
                                                      DeviceCreationFlags.BgraSupport, Vortice.Direct3D.FeatureLevel.Level_11_0,
                                                      _dxDevice, _dxContext11)
            If hr.Failure Then
                hr = D3D11.D3D11CreateDevice(IntPtr.Zero, ikinciTur,
                                             DeviceCreationFlags.BgraSupport, Vortice.Direct3D.FeatureLevel.Level_11_0,
                                             _dxDevice, _dxContext11)
            End If
            If hr.Failure OrElse _dxDevice Is Nothing Then
                AgGuncelleme.HataKaydet("E425", "DX aygit kurulamadi (0x" & hr.Code.ToString("X8") & "), GDI yedege dusuldu")
                DxTemizle()
                Return
            End If
            Dim dxgiDevice As IDXGIDevice = _dxDevice.QueryInterface(Of IDXGIDevice)()
            _dxFactory2 = DXGI.CreateDXGIFactory1(Of IDXGIFactory2)()
            Dim desc As New SwapChainDescription1 With {
                .Width = CUInt(bounds.Width),
                .Height = CUInt(bounds.Height),
                .Format = Format.B8G8R8A8_UNorm,
                .SampleDescription = SampleDescription.Default,
                .BufferUsage = Usage.RenderTargetOutput,
                .BufferCount = 2,
                .Scaling = Scaling.Stretch,
                .SwapEffect = SwapEffect.FlipSequential,
                .AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
                .Flags = SwapChainFlags.None}
            _dxSwap = _dxFactory2.CreateSwapChainForComposition(dxgiDevice, desc)
            _dxDcomp = DComp.DCompositionCreateDevice(Of IDCompositionDevice)(dxgiDevice)
            _dxDcomp.CreateTargetForHwnd(_dxHwnd, True, _dxCompTarget)
            _dxVisual = _dxDcomp.CreateVisual()
            _dxVisual.SetContent(_dxSwap)
            _dxCompTarget.SetRoot(_dxVisual)
            _dxDcomp.Commit()
            _dxFactory = D2D1.D2D1CreateFactory(Of ID2D1Factory1)(FactoryType.SingleThreaded)
            Dim d2dBase As ID2D1Device = _dxFactory.CreateDevice(dxgiDevice)
            Dim d2dDevice As ID2D1Device1 = d2dBase.QueryInterface(Of ID2D1Device1)()
            _dxD2DContext = d2dDevice.CreateDeviceContext(DeviceContextOptions.None)
            d2dDevice.Dispose()
            d2dBase.Dispose()
            dxgiDevice.Dispose()
            _dxBeyazBrush = _dxD2DContext.CreateSolidColorBrush(New Color4(1.0F, 1.0F, 1.0F, 1.0F))
            DxSpriteOlustur()
            _dxHazir = True
            AgGuncelleme.HataKaydet("E425", "DX efekt katmani hazir (" & bounds.Width & "x" & bounds.Height & ")")
        Catch ex As Exception
            Dim kod As String = ""
            Dim ce As COMException = TryCast(ex, COMException)
            If ce IsNot Nothing Then kod = " HRESULT=0x" & ce.ErrorCode.ToString("X8")
            AgGuncelleme.HataKaydet("E425", "DX baslatilamadi, GDI yedek kullanilacak: " & ex.Message & kod)
            DxTemizle()
        End Try
    End Sub

    Private Sub DxTemizle()
        _dxHazir = False
        Try
            If _dxBeyazBrush IsNot Nothing Then _dxBeyazBrush.Dispose()
        Catch
        End Try
        Try
            If _dxKarBmp IsNot Nothing Then _dxKarBmp.Dispose()
        Catch
        End Try
        Try
            If _dxGunesBmp IsNot Nothing Then _dxGunesBmp.Dispose()
        Catch
        End Try
        Try
            If _dxBulutBmp IsNot Nothing Then _dxBulutBmp.Dispose()
        Catch
        End Try
        Try
            If _dxYagmurBmp IsNot Nothing Then
                For Each b As ID2D1Bitmap1 In _dxYagmurBmp
                    Try
                        If b IsNot Nothing Then b.Dispose()
                    Catch
                    End Try
                Next
            End If
        Catch
        End Try
        Try
            If _dxD2DContext IsNot Nothing Then _dxD2DContext.Dispose()
        Catch
        End Try
        Try
            If _dxFactory IsNot Nothing Then _dxFactory.Dispose()
        Catch
        End Try
        Try
            If _dxVisual IsNot Nothing Then _dxVisual.Dispose()
        Catch
        End Try
        Try
            If _dxCompTarget IsNot Nothing Then _dxCompTarget.Dispose()
        Catch
        End Try
        Try
            If _dxSwap IsNot Nothing Then _dxSwap.Dispose()
        Catch
        End Try
        Try
            If _dxFactory2 IsNot Nothing Then _dxFactory2.Dispose()
        Catch
        End Try
        Try
            If _dxDcomp IsNot Nothing Then _dxDcomp.Dispose()
        Catch
        End Try
        Try
            If _dxContext11 IsNot Nothing Then _dxContext11.Dispose()
        Catch
        End Try
        Try
            If _dxDevice IsNot Nothing Then _dxDevice.Dispose()
        Catch
        End Try
        _dxBeyazBrush = Nothing
        _dxKarBmp = Nothing
        _dxGunesBmp = Nothing
        _dxBulutBmp = Nothing
        _dxYagmurBmp = Nothing
        _dxD2DContext = Nothing
        _dxFactory = Nothing
        _dxSwap = Nothing
        _dxDcomp = Nothing
        _dxFactory2 = Nothing
        _dxVisual = Nothing
        _dxCompTarget = Nothing
        _dxContext11 = Nothing
        _dxDevice = Nothing
        Try
            If _dxHwnd <> IntPtr.Zero Then
                DestroyWindow(_dxHwnd)
                _dxHwnd = IntPtr.Zero
            End If
        Catch
        End Try
    End Sub

    Private Sub DxGoster(goster As Boolean)
        If _dxHwnd = IntPtr.Zero Then Return
        Try
            If goster Then
                ShowWindow(_dxHwnd, 4)
            Else
                ShowWindow(_dxHwnd, 0)
            End If
        Catch
        End Try
    End Sub

    Private Function DxBitmapOlustur(w As Integer, h As Integer, bgra As Byte()) As ID2D1Bitmap1
        Dim pin As GCHandle = GCHandle.Alloc(bgra, GCHandleType.Pinned)
        Try
            Dim props As New BitmapProperties1(New PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None)
            Return _dxD2DContext.CreateBitmap(New SizeI(w, h), pin.AddrOfPinnedObject(), w * 4, props)
        Finally
            pin.Free()
        End Try
    End Function

    Private Sub DxSpriteOlustur()
        ' Kar tanesi sprite (yumusak radyal nokta)
        Dim kb(32 * 32 * 4 - 1) As Byte
        For y As Integer = 0 To 31
            For x As Integer = 0 To 31
                Dim dx As Double = (x - 15.5) / 15.5, dy As Double = (y - 15.5) / 15.5
                Dim d As Double = Math.Sqrt(dx * dx + dy * dy)
                Dim a As Integer = CInt(Math.Max(0.0, 1.0 - d) * (1.0 - d) * 255)
                Dim o As Integer = (y * 32 + x) * 4
                kb(o) = CByte(a) : kb(o + 1) = CByte(a) : kb(o + 2) = CByte(a) : kb(o + 3) = CByte(a)
            Next
        Next
        _dxKarBmp = DxBitmapOlustur(32, 32, kb)
        ' Yagmur varyantlari (ince/orta/kogin egik cizgi)
        Dim yBoyut As Size() = {New Size(14, 18), New Size(20, 26), New Size(26, 34)}
        Dim yAlfa As Integer() = {90, 150, 205}
        ReDim _dxYagmurBmp(2)
        For v As Integer = 0 To 2
            Dim w As Integer = yBoyut(v).Width, h As Integer = yBoyut(v).Height
            Dim yb(w * h * 4 - 1) As Byte
            For yy As Integer = 0 To h - 1
                For xx As Integer = 0 To w - 1
                    Dim t As Double = yy / Math.Max(1, h - 1)
                    Dim lx As Double = (w - 3) + (4 - (w - 3)) * t
                    Dim dist As Double = Math.Abs(xx - lx)
                    Dim a As Integer = CInt(Math.Max(0.0, 1.0 - dist / 2.2) * yAlfa(v))
                    Dim o As Integer = (yy * w + xx) * 4
                    yb(o) = CByte(a * 220 \ 255) : yb(o + 1) = CByte(a * 235 \ 255) : yb(o + 2) = CByte(a) : yb(o + 3) = CByte(a)
                Next
            Next
            _dxYagmurBmp(v) = DxBitmapOlustur(w, h, yb)
        Next
        ' Gunes parlamasi sprite'i
        Dim gb(256 * 256 * 4 - 1) As Byte
        For y As Integer = 0 To 255
            For x As Integer = 0 To 255
                Dim dx As Double = (x - 118) / 128.0, dy As Double = (y - 112) / 128.0
                Dim d As Double = Math.Sqrt(dx * dx + dy * dy)
                Dim a As Double = Math.Max(0.0, 1.0 - d)
                a = a * a * (3 - 2 * a)
                Dim o As Integer = (y * 256 + x) * 4
                gb(o) = CByte(90 * a) : gb(o + 1) = CByte(190 * a) : gb(o + 2) = CByte(255 * a) : gb(o + 3) = CByte(160 * a)
            Next
        Next
        _dxGunesBmp = DxBitmapOlustur(256, 256, gb)
        ' Bulut dokusu: birkac radyal lekenin birlesimi (bir kez uretilir)
        Dim cw As Integer = 512, ch As Integer = 256
        Dim bb(cw * ch * 4 - 1) As Byte
        Dim rnd As New Random(42)
        Dim lekeler As New List(Of Single())
        For i As Integer = 0 To 15
            lekeler.Add(New Single() {CSng(60 + rnd.Next(0, cw - 120)), CSng(70 + rnd.Next(0, ch - 140)), CSng(45 + rnd.Next(0, 75))})
        Next
        For y As Integer = 0 To ch - 1
            For x As Integer = 0 To cw - 1
                Dim enBuyuk As Double = 0
                For Each L As Single() In lekeler
                    Dim dx As Double = x - L(0), dy As Double = (y - L(1)) * 1.6
                    Dim d As Double = Math.Sqrt(dx * dx + dy * dy) / L(2)
                    If d < 1.0 Then
                        Dim a As Double = (1.0 - d) * (1.0 - d)
                        If a > enBuyuk Then enBuyuk = a
                    End If
                Next
                Dim o As Integer = (y * cw + x) * 4
                Dim a2 As Integer = CInt(enBuyuk * 200)
                bb(o) = CByte(a2 * 0.92) : bb(o + 1) = CByte(a2 * 0.96) : bb(o + 2) = CByte(a2) : bb(o + 3) = CByte(a2)
            Next
        Next
        _dxBulutBmp = DxBitmapOlustur(cw, ch, bb)
    End Sub

    Private Sub DxRender()
        If Not _dxHazir OrElse _dxSwap Is Nothing OrElse _dxD2DContext Is Nothing Then Return
        Try
            Dim bounds As Rectangle = Screen.PrimaryScreen.Bounds
            If _dxYenidenGerekli Then
                _dxYenidenGerekli = False
                _dxSwap.ResizeBuffers(2, CUInt(bounds.Width), CUInt(bounds.Height), Format.B8G8R8A8_UNorm, SwapChainFlags.None)
            End If
            Dim props As New BitmapProperties1(New PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target Or BitmapOptions.CannotDraw)
            _dxAsama = "GetBuffer"
            Using surfTex As ID3D11Texture2D = _dxSwap.GetBuffer(Of ID3D11Texture2D)(_dxBackIndex)
                _dxAsama = "QI-Surface"
                Using surf As IDXGISurface = surfTex.QueryInterface(Of IDXGISurface)()
                    _dxAsama = "CreateTargetBitmap"
                    Using target As ID2D1Bitmap1 = _dxD2DContext.CreateBitmapFromDxgiSurface(surf, props)
                        _dxD2DContext.Target = target
                        _dxAsama = "BeginDraw"
                        _dxD2DContext.BeginDraw()
                        _dxD2DContext.Clear(New Color4(0, 0, 0, 0))
                        _dxAsama = "DxCiz"
                        DxCiz(bounds)
                        _dxAsama = "EndDraw"
                        _dxD2DContext.EndDraw()
                        _dxD2DContext.Target = Nothing
                    End Using
                End Using
            End Using
            _dxAsama = "Present"
            _dxSwap.Present(0, PresentFlags.None)
            _dxBackIndex = 1 - _dxBackIndex
        Catch ex As Exception
            If Not _dxZorlaWarp AndAlso (_dxAsama = "CreateTargetBitmap" OrElse _dxAsama = "DxCiz" OrElse _dxAsama = "BeginDraw") Then
                AgGuncelleme.HataKaydet("E425", "DX cizim hatasi [" & _dxAsama & "], WARP ile tekrar deneniyor: " & ex.Message)
                DxTemizle()
                _dxZorlaWarp = True
                _dxDenendi = False
                If DxHazirOlmayiDene() Then DxGoster(True)
            Else
                AgGuncelleme.HataKaydet("E425", "DX cizim hatasi [" & _dxAsama & "], GDI yedege dusuldu: " & ex.Message)
                DxTemizle()
            End If
        End Try
    End Sub

    Private Sub DxImg(bmp As ID2D1Bitmap1, x As Single, y As Single, w As Single, h As Single, op As Single)
        ' Vortice 3.9 DrawImage: (image, offset?, destinationRect?, interpolation, composite) - opacity yok.
        _dxD2DContext.DrawImage(bmp, Nothing, New Vortice.RawRectF(x, y, x + w, y + h), InterpolationMode.Linear, Vortice.Direct2D1.CompositeMode.SourceOver)
    End Sub

    Private Sub DxCiz(bounds As Rectangle)
        Dim w As Single = CSng(bounds.Width)
        Dim ctx As ID2D1DeviceContext = _dxD2DContext
        ' Gunes: parlamada + yavas donen isinlar (bulutlarin ustunden)
        If _efektTip = 4 AndAlso _dxGunesBmp IsNot Nothing Then
            Dim olcek As Single = CSng(1.0 + 0.06 * Math.Sin(_efTick * 0.06))
            Dim boyut As Single = 430 * olcek
            DxImg(_dxGunesBmp, -110, -120, boyut, boyut, 0.95F)
            ctx.Transform = Matrix3x2.CreateTranslation(95, 85)
            For k As Integer = 0 To 5
                Dim aci As Single = CSng(k * Math.PI / 3.0 + Math.Sin(_efTick * 0.02) * 0.12)
                ctx.Transform = Matrix3x2.CreateTranslation(95, 85) * Matrix3x2.CreateRotation(aci)
                DxImg(_dxGunesBmp, 0, -26, 560, 52, 0.16F)
            Next
            ctx.Transform = Matrix3x2.Identity
        End If
        ' Bulutlar: iki katman suruklenme (tip>0 ise; kar'da cok soluk)
        If _dxBulutBmp IsNot Nothing AndAlso _efektTip > 0 Then
            Dim op1 As Single = If(_efektTip = 1, 0.08F, 0.20F)
            Dim op2 As Single = If(_efektTip = 1, 0.05F, 0.12F)
            Dim bw As Single = 640, bh As Single = 320
            Dim x1 As Single = _bulutX1
            While x1 < w
                DxImg(_dxBulutBmp, x1, 10, bw, bh, op1)
                DxImg(_dxBulutBmp, x1 - bw, 10, bw, bh, op1)
                x1 += bw + 180
            End While
            Dim x2 As Single = _bulutX2
            While x2 < w
                DxImg(_dxBulutBmp, x2, -50, bw * 1.3F, bh * 0.8F, op2)
                DxImg(_dxBulutBmp, x2 - bw * 1.3F, -50, bw * 1.3F, bh * 0.8F, op2)
                x2 += bw * 1.3F + 220
            End While
        End If
        ' Kar / yagmur parcaciklari
        If _efX IsNot Nothing Then
            If _efektTip = 1 AndAlso _dxKarBmp IsNot Nothing Then
                For i As Integer = 0 To _efX.Length - 1
                    Dim b As Single = _efBoyut(i)
                    Dim op As Single = CSng(0.55 + 0.45 * Math.Abs(Math.Sin(_efFaz(i))))
                    DxImg(_dxKarBmp, _efX(i) - b / 2, _efY(i) - b / 2, b * 2, b * 2, op)
                Next
            ElseIf (_efektTip = 2 OrElse _efektTip = 3) AndAlso _dxYagmurBmp IsNot Nothing Then
                For i As Integer = 0 To _efX.Length - 1
                    Dim v As Integer = Math.Max(0, Math.Min(2, CInt(_efBoyut(i))))
                    Dim sz As Size = If(v = 0, New Size(14, 18), If(v = 1, New Size(20, 26), New Size(26, 34)))
                    Dim op As Single = If(v = 0, 0.55F, If(v = 1, 0.8F, 1.0F))
                    DxImg(_dxYagmurBmp(v), _efX(i), _efY(i), sz.Width, sz.Height, op)
                Next
                If _efektTip = 3 AndAlso _simsekKalan > 0 Then
                    Using br As ID2D1SolidColorBrush = ctx.CreateSolidColorBrush(New Color4(1.0F, 1.0F, 1.0F, 0.22F))
                        ctx.QueryInterface(Of ID2D1RenderTarget)().FillRectangle(New Rect(0, 0, w, CSng(bounds.Height)), br)
                    End Using
                End If
            End If
        End If
    End Sub
End Class
