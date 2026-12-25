/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace SiaUpdater;

/// <summary>
/// Отрисовка канонических SVG path Стандарта №1 (viewBox 24×24) средствами GDI+.
/// Поддержаны команды эталонных иконок: M/L/H/V/C/A/Z; дуги преобразуются в GraphicsPath.AddArc.
/// </summary>
internal static class SvgIcon
{
    public static void Draw(Graphics g, string data, RectangleF box, Color color, float strokeWidth = 1.75f)
    {
        if (box.Width <= 0 || box.Height <= 0 || string.IsNullOrWhiteSpace(data)) return;
        var scale = Math.Min(box.Width, box.Height) / 24f;
        using var path = Parse(data, scale, box.X + box.Width / 2f - 12f * scale, box.Y + box.Height / 2f - 12f * scale);
        using var pen = new Pen(color, Math.Max(1f, strokeWidth * scale))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        g.DrawPath(pen, path);
    }

    private static List<string> Tokenize(string data)
    {
        var result = new List<string>();
        var i = 0;
        while (i < data.Length)
        {
            char c = data[i];
            if (char.IsLetter(c)) { result.Add(c.ToString()); i++; continue; }
            if (c == ',' || char.IsWhiteSpace(c)) { i++; continue; }
            int start = i;
            if (c == '+' || c == '-') i++;
            bool dot = false;
            while (i < data.Length)
            {
                char d = data[i];
                if (char.IsDigit(d)) { i++; continue; }
                if (d == '.' && !dot) { dot = true; i++; continue; }
                if ((d == 'e' || d == 'E') && i + 1 < data.Length)
                {
                    i++;
                    if (i < data.Length && (data[i] == '+' || data[i] == '-')) i++;
                    continue;
                }
                break;
            }
            if (i == start) { i++; continue; }
            result.Add(data.Substring(start, i - start));
        }
        return result;
    }

    private static GraphicsPath Parse(string data, float scale, float ox, float oy)
    {
        var tokens = Tokenize(data);
        var path = new GraphicsPath(FillMode.Winding);
        int pos = 0;
        char cmd = '\0';
        double cx = 0, cy = 0, sx = 0, sy = 0;
        double D(int index) => double.Parse(tokens[index], CultureInfo.InvariantCulture);
        bool Number() => pos < tokens.Count && (char.IsDigit(tokens[pos][0]) || tokens[pos][0] == '.' || tokens[pos][0] == '-' || tokens[pos][0] == '+');
        while (pos < tokens.Count)
        {
            if (!Number())
            {
                cmd = tokens[pos][0];
                pos++;
                if (cmd == 'Z' || cmd == 'z')
                {
                    path.CloseFigure();
                    cx = sx; cy = sy; cmd = '\0';
                    continue;
                }
            }
            if (cmd == '\0') { pos++; continue; }
            bool rel = char.IsLower(cmd);
            char C = char.ToUpperInvariant(cmd);
            if (C == 'M')
            {
                double x = D(pos++), y = D(pos++);
                if (rel) { x += cx; y += cy; }
                path.StartFigure();
                cx = sx = x; cy = sy = y;
                cmd = rel ? 'l' : 'L';
                continue;
            }
            if (C == 'L')
            {
                double x = D(pos++), y = D(pos++);
                if (rel) { x += cx; y += cy; }
                path.AddLine((float)(ox + cx * scale), (float)(oy + cy * scale),
                    (float)(ox + x * scale), (float)(oy + y * scale));
                cx = x; cy = y; continue;
            }
            if (C == 'H')
            {
                double x = D(pos++);
                if (rel) x += cx;
                path.AddLine((float)(ox + cx * scale), (float)(oy + cy * scale),
                    (float)(ox + x * scale), (float)(oy + cy * scale));
                cx = x; continue;
            }
            if (C == 'V')
            {
                double y = D(pos++);
                if (rel) y += cy;
                path.AddLine((float)(ox + cx * scale), (float)(oy + cy * scale),
                    (float)(ox + cx * scale), (float)(oy + y * scale));
                cy = y; continue;
            }
            if (C == 'C')
            {
                double x1 = D(pos++), y1 = D(pos++);
                double x2 = D(pos++), y2 = D(pos++);
                double x = D(pos++), y = D(pos++);
                if (rel)
                {
                    x1 += cx; y1 += cy;
                    x2 += cx; y2 += cy;
                    x += cx; y += cy;
                }
                path.AddBezier(
                    (float)(ox + cx * scale), (float)(oy + cy * scale),
                    (float)(ox + x1 * scale), (float)(oy + y1 * scale),
                    (float)(ox + x2 * scale), (float)(oy + y2 * scale),
                    (float)(ox + x * scale), (float)(oy + y * scale));
                cx = x; cy = y; continue;
            }
            if (C == 'A')
            {
                double rx = Math.Abs(D(pos++)), ry = Math.Abs(D(pos++));
                pos++; // x-axis-rotation: эталонные иконки используют 0
                bool large = D(pos++) != 0;
                bool sweep = D(pos++) != 0;
                double x = D(pos++), y = D(pos++);
                if (rel) { x += cx; y += cy; }
                if (rx < 1e-9 || ry < 1e-9) { path.AddLine((float)(ox + cx * scale), (float)(oy + cy * scale), (float)(ox + x * scale), (float)(oy + y * scale)); cx = x; cy = y; continue; }
                double dx = (cx - x) / 2, dy = (cy - y) / 2;
                double lambda = dx * dx / (rx * rx) + dy * dy / (ry * ry);
                if (lambda > 1) { double f = Math.Sqrt(lambda); rx *= f; ry *= f; }
                double num = rx * rx * ry * ry - rx * rx * dy * dy - ry * ry * dx * dx;
                double den = rx * rx * dy * dy + ry * ry * dx * dx;
                double coef = den <= 1e-12 ? 0 : Math.Sqrt(Math.Max(0, num / den));
                if (large == sweep) coef = -coef;
                double mx = (cx + x) / 2, my = (cy + y) / 2;
                double ccx = mx + coef * rx * dy / ry;
                double ccy = my - coef * ry * dx / rx;
                double ux = (cx - ccx) / rx, uy = (cy - ccy) / ry;
                double vx = (x - ccx) / rx, vy = (y - ccy) / ry;
                double start = Math.Atan2(uy, ux);
                double delta = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
                if (!sweep && delta > 0) delta -= Math.PI * 2;
                if (sweep && delta < 0) delta += Math.PI * 2;
                var arc = new RectangleF(
                    (float)(ox + (ccx - rx) * scale), (float)(oy + (ccy - ry) * scale),
                    (float)(2 * rx * scale), (float)(2 * ry * scale));
                path.AddArc(arc, (float)(start * 180 / Math.PI), (float)(delta * 180 / Math.PI));
                cx = x; cy = y; continue;
            }
            // Неизвестная команда: пропускаем её параметры до следующей команды.
            cmd = '\0';
        }
        path.Flatten(null, 0.08f);
        return path;
    }

    public const string Update = "M21 12a9 9 0 1 1-2.64-6.36L21 8 M21 3v5h-5";
    public const string Settings = "M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z";
    public const string Privacy = "M3 3l18 18 M10.6 5.2A10.8 10.8 0 0 1 12 5c4.4 0 8 3.3 10 7-0.9 1.6-2.2 3.2-3.8 4.4 M6.3 6.3C4.2 7.8 2.8 10 2 12c2 3.7 5.6 7 10 7 1.5 0 3-.4 4.3-1 M9.9 9.9a3 3 0 0 0 4.2 4.2";
    public const string Eye = "M10.6 5.2A10.8 10.8 0 0 1 12 5c4.4 0 8 3.3 10 7-0.9 1.6-2.2 3.2-3.8 4.4 M6.3 6.3C4.2 7.8 2.8 10 2 12c2 3.7 5.6 7 10 7 1.5 0 3-.4 4.3-1 M9.9 9.9a3 3 0 0 0 4.2 4.2";
    public const string Minimize = "M5 18h14";
    public const string Maximize = "M5 5h14v14H5z";
    public const string Restore = "M9 9h10v10H9z M5 15V5h10";
    public const string Close = "M6 6l12 12 M18 6L6 18";
}
