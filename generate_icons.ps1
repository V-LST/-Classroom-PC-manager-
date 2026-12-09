Add-Type -AssemblyName System.Drawing

function New-AppIcon($outPath, $bg1, $bg2, $badgeColor, $symbol) {
    $sizes = @(32, 48, 256)
    $pngs = @()
    foreach ($sz in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = [int]($sz * 0.06)
        $w = $sz - $pad * 2
        $rect = New-Object System.Drawing.Rectangle($pad, $pad, $w, $w)
        $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, [System.Drawing.ColorTranslator]::FromHtml($bg1), [System.Drawing.ColorTranslator]::FromHtml($bg2), 45)
        $r = [int]($sz * 0.22)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc($rect.X, $rect.Y, $r, $r, 180, 90)
        $path.AddArc($rect.Right - $r, $rect.Y, $r, $r, 270, 90)
        $path.AddArc($rect.Right - $r, $rect.Bottom - $r, $r, $r, 0, 90)
        $path.AddArc($rect.X, $rect.Bottom - $r, $r, $r, 90, 90)
        $path.CloseFigure()
        $g.FillPath($grad, $path)

        # Экран монитора
        $mw = [int]($sz * 0.62); $mh = [int]($sz * 0.42)
        $mx = [int](($sz - $mw) / 2); $my = [int]($sz * 0.20)
        $penW = [Math]::Max(2, [int]($sz * 0.055))
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
        $g.DrawRectangle($pen, $mx, $my, $mw, $mh)
        $g.FillRectangle([System.Drawing.Brushes]::White, [int]($sz * 0.44), $my + $mh, [int]($sz * 0.12), [int]($sz * 0.11))
        $g.FillRectangle([System.Drawing.Brushes]::White, [int]($sz * 0.30), $my + $mh + [int]($sz * 0.10), [int]($sz * 0.40), [int]([Math]::Max(2, $sz * 0.06)))

        # Бейдж
        $bsz = [int]($sz * 0.34)
        $bx = $sz - $bsz - $pad; $by = $sz - $bsz - $pad
        $bBrush = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml($badgeColor))
        $g.FillEllipse($bBrush, $bx, $by, $bsz, $bsz)
        $bPen = New-Object System.Drawing.Pen([System.Drawing.ColorTranslator]::FromHtml($bg2), [Math]::Max(1, [int]($sz * 0.04)))
        $g.DrawEllipse($bPen, $bx, $by, $bsz, $bsz)

        $font = New-Object System.Drawing.Font("Segoe UI", [float]($bsz * 0.48), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object System.Drawing.StringFormat
        $sf.Alignment = [System.Drawing.StringAlignment]::Center
        $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
        $g.DrawString($symbol, $font, [System.Drawing.Brushes]::White, [System.Drawing.RectangleF]::new($bx, $by, $bsz, $bsz), $sf)

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngs += ,$ms.ToArray()
        $g.Dispose(); $bmp.Dispose()
    }

    $fs = [System.IO.File]::Create($outPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $sz = $sizes[$i]
        $b = if ($sz -eq 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($b); $bw.Write($b); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$pngs[$i].Length)
        $bw.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    $bw.Close(); $fs.Close()
}

New-AppIcon "$PSScriptRoot\StudentAgent\app.ico" "#2563eb" "#1e3a8a" "#22c55e" "S"
New-AppIcon "$PSScriptRoot\TeacherAdmin\app.ico" "#7c3aed" "#1e1b4b" "#f59e0b" "T"
Write-Host "Icons generated successfully!"