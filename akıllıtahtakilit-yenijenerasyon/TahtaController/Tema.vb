' =========================================================================
' Tema.vb - Controller icin ortak modern koyu tema (MainForm + diyaloglar).
' =========================================================================
Imports System.Drawing
Imports System.Windows.Forms

Public Module Tema
    Public ReadOnly C_BG As Color = Color.FromArgb(11, 18, 32)
    Public ReadOnly C_PANEL As Color = Color.FromArgb(17, 26, 46)
    Public ReadOnly C_PANEL2 As Color = Color.FromArgb(24, 35, 58)
    Public ReadOnly C_BTN As Color = Color.FromArgb(28, 37, 59)
    Public ReadOnly C_LINE As Color = Color.FromArgb(40, 54, 80)
    Public ReadOnly C_TXT As Color = Color.FromArgb(230, 237, 247)
    Public ReadOnly C_MUTED As Color = Color.FromArgb(147, 164, 189)
    Public ReadOnly C_ACCENT As Color = Color.FromArgb(99, 102, 241)
    Public ReadOnly C_OK As Color = Color.FromArgb(34, 197, 94)
    Public ReadOnly C_WARN As Color = Color.FromArgb(245, 158, 11)
    Public ReadOnly C_BAD As Color = Color.FromArgb(239, 68, 68)
    Public ReadOnly C_INFO As Color = Color.FromArgb(56, 189, 248)
    Public ReadOnly C_FIELD As Color = Color.FromArgb(10, 19, 38)
    Public ReadOnly C_LOG As Color = Color.FromArgb(7, 13, 24)

    ' Bir butonu koyu temaya uyarlar. renk = vurgu rengi (opsiyonel), birincil = dolu aksan.
    Public Sub StilBtn(b As Button, renk As Color?, Optional birincil As Boolean = False)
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

    ' Bir formu ve icindeki standart kontrolleri koyu temaya uyarlar.
    Public Sub KoyuUygula(f As Form)
        f.AutoScaleMode = AutoScaleMode.None
        f.BackColor = C_BG
        f.ForeColor = C_TXT
        f.Font = New Font("Segoe UI", 9.0F, FontStyle.Regular)
        KoyuKontroller(f.Controls)
    End Sub

    Private Sub KoyuKontroller(controls As Control.ControlCollection)
        For Each c As Control In controls
            Try
                If TypeOf c Is RichTextBox Then
                    c.BackColor = C_LOG : c.ForeColor = C_MUTED
                ElseIf TypeOf c Is TextBox Then
                    c.BackColor = C_FIELD : c.ForeColor = C_TXT
                ElseIf TypeOf c Is ListBox Then
                    c.BackColor = C_PANEL : c.ForeColor = C_TXT
                ElseIf TypeOf c Is NumericUpDown Then
                    c.BackColor = C_FIELD : c.ForeColor = C_TXT
                ElseIf TypeOf c Is Button Then
                    StilBtn(DirectCast(c, Button), Nothing)
                ElseIf TypeOf c Is Label Then
                    c.ForeColor = C_MUTED
                ElseIf TypeOf c Is RadioButton OrElse TypeOf c Is CheckBox Then
                    c.ForeColor = C_TXT
                ElseIf TypeOf c Is GroupBox Then
                    c.ForeColor = C_MUTED
                End If
                If c.HasChildren Then KoyuKontroller(c.Controls)
            Catch
            End Try
        Next
    End Sub
End Module
