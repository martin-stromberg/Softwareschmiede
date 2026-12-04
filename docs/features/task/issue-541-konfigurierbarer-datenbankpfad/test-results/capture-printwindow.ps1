param(
    [Parameter(Mandatory=$true)][Int64]$Hwnd,
    [Parameter(Mandatory=$true)][string]$Path
)

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class PrintWindowNative {
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
}
"@

$hwndPtr = [IntPtr]::new($Hwnd)
$rect = New-Object PrintWindowNative+RECT
[void][PrintWindowNative]::GetWindowRect($hwndPtr, [ref]$rect)
$width = $rect.Right - $rect.Left
$height = $rect.Bottom - $rect.Top
if ($width -le 0 -or $height -le 0) { throw "invalid window dimensions" }
$bitmap = New-Object System.Drawing.Bitmap($width, $height)
try {
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $hdc = $graphics.GetHdc()
        try {
            # 2 = PW_RENDERFULLCONTENT
            $ok = [PrintWindowNative]::PrintWindow($hwndPtr, $hdc, 2)
            if (-not $ok) { throw "PrintWindow returned false" }
        }
        finally { $graphics.ReleaseHdc($hdc) }
    }
    finally { $graphics.Dispose() }
    $directory = [System.IO.Path]::GetDirectoryName($Path)
    if ($directory -and -not (Test-Path $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
}
finally {
    $bitmap.Dispose()
}
